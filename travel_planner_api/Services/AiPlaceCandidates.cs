using System.Text.Json;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

// Suggestions only: never replace an itinerary item or promote a provider response to verified evidence.
public sealed class AiPlaceCandidates(LocationCatalogService catalog, PhotonClient photon, IConfiguration config,
    IHttpContextAccessor accessor)
{
    private static string Key(string? value) => LocationCatalogService.Key(value);
    private static string CompareAddress(string? requested,string? found) => string.IsNullOrWhiteSpace(requested) ? "missing_requested_address"
        : string.IsNullOrWhiteSpace(found) ? "missing_source_address" : Key(requested)==Key(found) ? "same" : "different_text";
    private static string CityKey(string value)
    {
        var key=Key(value);
        return key.StartsWith("thanhpho") ? key[8..] : key.StartsWith("tp") ? key[2..] : key;
    }
    public async Task Apply(AiItineraryRequest input, AiItineraryResponse plan)
    {
        var requestCt=accessor.HttpContext?.RequestAborted??CancellationToken.None;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(requestCt);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        var lookups=new Dictionary<string,AiPlaceCandidateLookup>();
        var externalCalls=0;
        foreach(var item in plan.Days.SelectMany(d=>d.Destinations))
        {
            item.PlaceCandidates=null;
            if(item.PlaceValidation is not {Status:"unverified" or "conflict"})continue;
            var name=item.LocationName.Trim();var city=input.Destination.Trim();
            var key=PlaceNameSearch.Key(name)+"|"+CityKey(city)+"|"+Key(item.Address);
            if(lookups.TryGetValue(key,out var previous)){item.PlaceCandidates=previous;continue;}
            AiPlaceCandidateLookup Result(string status,string message,AiPlaceCandidate[]? items=null)=>new(status,items??[],message,DateTimeOffset.UtcNow);
            AiPlaceCandidateLookup result;
            if(name.Length is <2 or >200 || Key(name).Length<2 || city.Length is <2 or >80 || Key(city).Length<2 ||
                name.Contains("http",StringComparison.OrdinalIgnoreCase) || AiPlaceQuality.IsGenericName(name))
                result=Result("requires_specific_name","Tên chưa đủ cụ thể để tìm đúng cơ sở. Chưa tìm nguồn ngoài hoặc tự chọn nhà hàng thay thế.");
            else if(lookups.Count>=8)
                result=Result("limit_reached","Đã đạt giới hạn tự đối chiếu tám tên địa điểm/lượt; mục này chưa được tìm ứng viên.");
            else
            {
                // Reuse catalog aliases, branch/ordinal guards and approved supplemental-field resolution.
                var local=await catalog.Search(name,city,5,requestCt);
                var candidates=local.Where(p=>CityKey(p.City)==CityKey(city) && PlaceNameSearch.CompatibleOrdinal(name,p.Name))
                    .Select(p=>new AiPlaceCandidate(p.Name,p.Address,p.City,p.Latitude,p.Longitude,"catalog",
                        p.MatchType=="suggestion" ? "similar_name" : "name_or_alias",p.SourceUrl,p.CatalogId,p.VerificationScope,CompareAddress(item.Address,p.Address)))
                    .DistinctBy(p=>p.CatalogId).OrderBy(p=>p.AddressComparison=="same"?0:1).Take(3).ToArray();
                if(candidates.Length>0)
                    result=Result("catalog_candidates","Đã tìm thấy ứng viên trong danh mục cùng thành phố. Chưa thay địa điểm hoặc xác nhận cùng cơ sở; cần đối chiếu địa chỉ/chi nhánh.",candidates);
                else if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))
                    result=Result("source_disabled","Danh mục chưa có ứng viên; nguồn Photon đang tắt.");
                else if(externalCalls>=2 || budget.IsCancellationRequested)
                    result=Result("provider_limit_reached","Danh mục chưa có ứng viên; đã hết giới hạn hai lượt nguồn ngoài hoặc thời gian tìm nguồn của phương án.");
                else
                {
                    externalCalls++;
                    try
                    {
                        // Only a public place name and requested city are sent; no hotel/home address, notes or preferences.
                        var (fetch,cached)=await photon.Discover($"{name} {city}",[],budget.Token);
                        if(fetch.Body==null || fetch.ErrorCode!=null)
                            result=Result("source_unavailable","Danh mục chưa có ứng viên; Photon chưa trả được dữ liệu hoặc chưa đủ cấu hình/quyền nguồn. Không đồng nghĩa địa điểm không tồn tại.");
                        else
                        {
                            var found=ReadPhoton(fetch.Body,name,city,item.Address);
                            if(!cached)photon.Remember(fetch);
                            result=found.Length>0
                                ?Result("provider_candidates","Ứng viên Photon/OpenStreetMap có tên phù hợp và trường thành phố khớp; chưa duyệt danh tính/địa chỉ, chưa xác nhận giờ, giá hoặc cổng vào.",found)
                                :Result("no_candidates","Chưa có ứng viên vượt đối chiếu tên, chi nhánh và thành phố. Không tự lấy kết quả gần giống ở tỉnh khác.");
                        }
                    }
                    catch(OperationCanceledException)when(!requestCt.IsCancellationRequested)
                    { result=Result("source_timeout","Đã hết thời gian tìm nguồn; lịch và trạng thái chưa xác minh được giữ nguyên."); }
                    catch(Exception ex)when(ex is JsonException or InvalidDataException or InvalidOperationException or FormatException or KeyNotFoundException)
                    { result=Result("invalid_source_response","Phản hồi nguồn thiếu hoặc không hợp lệ; chưa dùng làm ứng viên."); }
                }
            }
            item.PlaceCandidates=result;
            // Keep memory bounded even if a malformed model emits many different names.
            if(lookups.Count<8)lookups[key]=result;
        }
    }

    private static AiPlaceCandidate[] ReadPhoton(string body,string query,string city,string? requestedAddress)
    {
        using var doc=JsonDocument.Parse(body,new JsonDocumentOptions {MaxDepth=24});
        if(!doc.RootElement.TryGetProperty("features",out var features) || features.ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException("Missing features.");
        var found=new List<AiPlaceCandidate>();
        foreach(var feature in features.EnumerateArray().Take(35))
        {
            if(!feature.TryGetProperty("properties",out var p) || p.ValueKind!=JsonValueKind.Object ||
                !feature.TryGetProperty("geometry",out var geometry) || !geometry.TryGetProperty("coordinates",out var coordinates) ||
                coordinates.ValueKind!=JsonValueKind.Array || coordinates.GetArrayLength()!=2 ||
                !coordinates[0].TryGetDouble(out var lon) || !coordinates[1].TryGetDouble(out var lat) ||
                !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat)>90 || Math.Abs(lon)>180)continue;
            string Read(string field)=>p.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
            var name=Read("name");var locality=Read("city");
            if(CityKey(locality)!=CityKey(city) || name.Length is <2 or >250 ||
                !(Read("countrycode").Equals("VN",StringComparison.OrdinalIgnoreCase) || Key(Read("country"))=="vietnam"))continue;
            var type=Read("osm_type") switch {"N"=>"node","W"=>"way","R"=>"relation",_=>""};
            if(type.Length==0 || !p.TryGetProperty("osm_id",out var osmId) || !osmId.TryGetInt64(out var id) || id<=0)continue;
            var address=string.Join(", ",new[]{Read("housenumber"),Read("street"),Read("district"),locality,Read("state"),Read("country")}.Where(v=>v.Length>0));
            var place=new MapPlace(name,address,lat,lon,type,id,Read("housenumber"),Read("street"));
            if(!PlaceSearchPolicy.Matches(query,place) || !PlaceNameSearch.CompatibleBranch(query,name,[]))continue;
            if(CityKey(city)=="dalat" && (lat is <11.75 or >12.1 || lon is <108.25 or >108.65))continue;
            found.Add(new(name,address,locality,lat,lon,"photon","name_and_source_city",$"https://www.openstreetmap.org/{type}/{id}",AddressComparison:CompareAddress(requestedAddress,address)));
        }
        return found.DistinctBy(p=>p.SourceUrl).OrderBy(p=>p.AddressComparison=="same"?0:1).Take(3).ToArray();
    }
}
