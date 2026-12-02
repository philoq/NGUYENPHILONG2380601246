using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

public sealed class CandidateChangeConflictException(string message):Exception(message);
public sealed class CandidateChangeCache:IDisposable
{
    internal readonly MemoryCache Entries=new(new MemoryCacheOptions{SizeLimit=8*1024*1024});
    public void Dispose()=>Entries.Dispose();
}

public sealed class AiCandidateChangeService(TravelPlannerDbContext db,AiPlaceCandidates candidates,
    CandidateChangeCache cache,IDataProtectionProvider protection,KgApprovedPlaceFields? supplements=null,
    KgPlannerValidation? knowledge=null,TimeProvider? clock=null)
{
    private readonly IDataProtector protector=protection.CreateProtector("TravelPlanner.CandidateChoice.v1");
    private DateTimeOffset Now=>(clock??TimeProvider.System).GetUtcNow();
    private sealed record Choice(int UserId,DateTimeOffset ExpiresAt,AiPlaceCandidate Candidate);
    private sealed record Entry(int UserId,string BaseHash,AiCandidateChangeRequest Request,
        AiCandidateChangePreview Preview,string ResultHash);
    private static T Copy<T>(T value)=>JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private static string Hash(object value)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    private static AiItineraryDestination Target(AiCandidateChangeRequest request)
    {
        AiItineraryService.ValidateGeneratedData(new(){GeneratedData=request.Plan});
        var day=request.Plan.Days.SingleOrDefault(d=>d.DayNumber==request.DayNumber);
        if(day==null || request.DestinationIndex<0 || request.DestinationIndex>=day.Destinations.Count)
            throw new ArgumentException("Vị trí địa điểm không còn hợp lệ; hãy mở lại phương án.");
        return day.Destinations[request.DestinationIndex];
    }
    private static string StableHash(AiItineraryResponse plan)
    {
        var node=JsonSerializer.SerializeToNode(plan)!;
        void Strip(JsonNode? n) {
            if(n is JsonObject o)foreach(var property in o.ToArray()) {
                if(property.Key is "CheckedAt" or "CalculatedAt" or "GenerationReceipt" or "PlanSnapshot" or "PlaceCandidates" or "CandidateChoiceReceipt")o.Remove(property.Key);
                else Strip(property.Value);
            }
            else if(n is JsonArray a)foreach(var child in a)Strip(child);
        }
        Strip(node);return Hash(node);
    }
    private Choice ReadChoice(AiItineraryDestination item,int userId)
    {
        Choice? choice;
        try { choice=JsonSerializer.Deserialize<Choice>(protector.Unprotect(item.CandidateChoiceReceipt!)); }
        catch(Exception ex)when(ex is CryptographicException or JsonException or FormatException)
        {throw new CandidateChangeConflictException("Bằng chứng chọn ứng viên không hợp lệ; hãy xem trước lại.");}
        if(choice==null || choice.UserId!=userId || choice.ExpiresAt<=Now)
            throw new CandidateChangeConflictException("Bằng chứng chọn ứng viên hết hạn hoặc khác tài khoản; hãy xem trước lại.");
        return choice;
    }
    public void ValidateForSave(AiItineraryDestination item,int userId,bool restoreCoordinates=false)
    {
        if(string.IsNullOrEmpty(item.CandidateChoiceReceipt))return;
        var c=ReadChoice(item,userId).Candidate;
        var id=c.Provider=="catalog"?"catalog:"+c.CatalogId:"photon:"+c.SourceUrl;
        if(item.LocationName!=c.Name || item.Address!=c.Address || item.SourceUrl!=c.SourceUrl || item.PlaceId!=id ||
            !restoreCoordinates && (item.Latitude!=c.Latitude || item.Longitude!=c.Longitude))
            throw new CandidateChangeConflictException("Địa điểm đã thay đổi sau khi chọn ứng viên; hãy đối chiếu lại trước khi lưu.");
        if(restoreCoordinates && c.Provider=="photon") {item.Latitude=c.Latitude;item.Longitude=c.Longitude;}
    }

    public async Task<AiCandidateChangePreview> Preview(AiCandidateChangeRequest request,int userId)
    {
        if(userId<=0)throw new UnauthorizedAccessException();
        var bytes=JsonSerializer.SerializeToUtf8Bytes(request);
        if(bytes.Length>512*1024)throw new ArgumentException("Phương án quá lớn để xem trước thay địa điểm.");
        var clone=Copy(request);
        var (plan,preview)=await Build(clone,userId,Guid.NewGuid());
        cache.Entries.Set(preview.PreviewId,new Entry(userId,Hash(request.Plan),clone,preview,StableHash(plan)),
            new MemoryCacheEntryOptions{Size=bytes.Length*3L,AbsoluteExpirationRelativeToNow=TimeSpan.FromMinutes(5)});
        return preview;
    }
    public async Task<AiItineraryResponse> Apply(AiCandidateApplyRequest request,int userId)
    {
        if(!cache.Entries.TryGetValue(request.PreviewId,out Entry? entry) || entry==null || entry.UserId!=userId || entry.Preview.ExpiresAt<=Now)
            throw new CandidateChangeConflictException("Bản xem trước đã hết hạn hoặc không thuộc tài khoản này. Hãy xem trước lại.");
        if(Hash(request.Plan)!=entry.BaseHash)throw new CandidateChangeConflictException("Phương án đã thay đổi từ lúc xem trước; chưa áp dụng. Hãy xem trước lại.");
        if(!entry.Preview.CanApply)throw new CandidateChangeConflictException("Bản xem trước còn vấn đề cần xử lý, chưa thể áp dụng.");
        var (fresh,check)=await Build(entry.Request,userId,request.PreviewId);
        if(!check.CanApply || Hash(check.Candidate)!=Hash(entry.Preview.Candidate) || StableHash(fresh)!=entry.ResultHash)
            throw new CandidateChangeConflictException("Nguồn hoặc kết quả kiểm tra đã thay đổi; phương án cũ được giữ nguyên. Hãy xem trước lại.");
        return fresh;
    }

    private async Task<(AiItineraryResponse,AiCandidateChangePreview)> Build(AiCandidateChangeRequest request,int userId,Guid previewId)
    {
        var original=Target(request);
        var input=request.Plan.PlanningInput??throw new ArgumentException("Phương án thiếu đầu vào. Hãy tạo lại lịch.");
        if(request.Provider is not("catalog" or "photon") || request.SourceUrl?.Length>500)
            throw new ArgumentException("Nguồn ứng viên không hợp lệ.");
        var search=new AiItineraryResponse{Days=[new(){DayNumber=1,Destinations=[Copy(original)]}]};
        search.Days[0].Destinations[0].PlaceValidation=new("unverified",[]);
        await candidates.Apply(input,search);
        var found=search.Days[0].Destinations[0].PlaceCandidates?.Items.Where(c=>c.Provider==request.Provider &&
            (c.Provider=="catalog"?c.CatalogId==request.CatalogId:c.SourceUrl==request.SourceUrl)).ToArray()??[];
        if(found.Length!=1)throw new CandidateChangeConflictException("Ứng viên không còn trong kết quả nguồn hiện có. Hãy tìm và xem trước lại.");
        var selected=found[0];
        var proposed=Copy(request.Plan);var target=Target(request with{Plan=proposed});
        target.LocationName=selected.Name;target.Address=selected.Address;target.Latitude=selected.Latitude;target.Longitude=selected.Longitude;
        target.PlaceId=selected.Provider=="catalog"?"catalog:"+selected.CatalogId:"photon:"+selected.SourceUrl;
        target.LocationId=null;target.SourceUrl=selected.SourceUrl;target.SourceReviewedOn=null;
        target.KnowledgeCheck=null;target.SupplementalProofs=null;target.RouteEvidence=null;target.RouteChecked=null;
        target.OpeningHoursChecked=null;target.AccessStatus=null;target.CostEstimation=null;target.Condition=null;target.AlternativeSuggestion=null;
        target.ActivityType="visit";target.ActivitySummary=null;target.PlaceCandidates=null;
        target.Notes="Địa điểm do người dùng chọn từ ứng viên "+(selected.Provider=="catalog"?"danh mục":"Photon/OpenStreetMap, chưa duyệt")+
            ". Thời lượng giữ lại là dự trù; cần kiểm tra điều kiện tham quan, giờ và giá trước khi đi. Tọa độ đại diện chưa phải cổng vào."+
            (selected.Provider=="photon"?"\n© OpenStreetMap contributors · ODbL: https://www.openstreetmap.org/copyright":"");
        target.CandidateChoiceReceipt=protector.Protect(JsonSerializer.Serialize(new Choice(userId,Now.AddHours(24),selected)));
        var checkedPlan=Copy(proposed);
        foreach(var d in checkedPlan.Days.SelectMany(d=>d.Destinations))ValidateForSave(d,userId);
        await new PlannerPlaceBinding(db,supplements).Apply(input,checkedPlan);
        foreach(var d in checkedPlan.Days.SelectMany(d=>d.Destinations))ValidateForSave(d,userId,true);
        var issues=new List<string>();var warnings=new List<string>();
        if(knowledge!=null) {
            foreach(var d in checkedPlan.Days.SelectMany(d=>d.Destinations))d.KnowledgeCheck=null;
            checkedPlan=await knowledge.Apply(input,checkedPlan);
            if(checkedPlan.KnowledgeCheck?.RemovedActivities>0)issues.Add("Dữ liệu KG không còn phù hợp với một số hoạt động; cần tạo lại lịch.");
        }
        await new AiPlaceQuality(db).Apply(input.Destination,checkedPlan);
        if(checkedPlan.PlaceValidation?.Conflicts>0)issues.Add("Phương án còn địa điểm mâu thuẫn tỉnh/thành.");
        var checkedTarget=Target(request with{Plan=checkedPlan});
        foreach(var d in checkedPlan.Days.SelectMany(d=>d.Destinations).Where(d=>!ReferenceEquals(d,checkedTarget))) {
            if(d.PlaceId!=null && d.PlaceId==checkedTarget.PlaceId ||
                PlaceNameSearch.Key(d.LocationName)==PlaceNameSearch.Key(checkedTarget.LocationName) && !string.IsNullOrWhiteSpace(d.Address) &&
                LocationCatalogService.Key(d.Address)==LocationCatalogService.Key(checkedTarget.Address))
                issues.Add("Địa điểm được chọn đã xuất hiện trong phương án; chưa áp dụng trùng điểm.");
        }
        long maxEnd=-1,lastStart=-1;
        foreach(var slot in checkedPlan.Days.SelectMany(day=>day.Destinations.Select(d=>(Day:day.DayNumber,Item:d)))
            .OrderBy(x=>x.Day).ThenBy(x=>x.Item.ExpectedArrivalTime,StringComparer.Ordinal)) {
            if(string.IsNullOrWhiteSpace(slot.Item.ExpectedArrivalTime)){warnings.Add("Có hoạt động thiếu giờ; chưa kiểm tra đầy đủ chồng giờ.");continue;}
            var t=ActivityScheduleGuard.ParseTime(slot.Item.ExpectedArrivalTime);var start=slot.Day*1440L+t.Hour*60+t.Minute;
            if(start<maxEnd || start==lastStart)issues.Add("Các khoảng hoạt động chồng giờ; cần điều chỉnh trước khi áp dụng.");
            if(slot.Item.DurationMinutes==null)warnings.Add("Có hoạt động thiếu thời lượng; chưa kiểm tra đầy đủ giờ kết thúc.");
            maxEnd=Math.Max(maxEnd,start+(slot.Item.DurationMinutes??0));lastStart=start;
        }
        try {await new TripEstimateService(db).Apply(input,checkedPlan,allowVerifiedPrices:knowledge!=null,saving:true);}
        catch(ArgumentException ex){issues.Add(ex.Message);checkedPlan.Estimation=null;}
        static bool GeneratedSlot(AiItineraryDestination a)=>a.EstimateSlot is "travel" or "spare" or "recovery";
        static object Schedule(AiItineraryResponse p)=>p.Days.Select(d=>new{d.DayNumber,Items=d.Destinations.Where(a=>!GeneratedSlot(a)).Select(a=>new{a.LocationName,a.ExpectedArrivalTime,a.DurationMinutes})});
        var unchangedSchedule=Hash(Schedule(proposed));
        if(unchangedSchedule!=Hash(Schedule(checkedPlan)))
            issues.Add("Kết quả cần đổi giờ hoặc hoạt động khác; chưa áp dụng tự động.");
        if(checkedPlan.Estimation?.NeedsAdjustment==true)issues.Add("Thời gian di chuyển dự trù không vừa lịch.");
        if(checkedPlan.Estimation?.BudgetStatus is "partial_over" or "partial_risk")warnings.Add("Các khoản dự trù có nguy cơ vượt ngân sách; chưa gồm mọi chi phí.");
        warnings.Add("Giữ nguyên giờ và thời lượng; không tự xác nhận giờ mở cửa, giá vé hoặc quyền tiếp cận.");
        if(selected.Provider=="photon")warnings.Add("Ứng viên Photon chưa được duyệt vào danh mục/KG; nguồn được tìm lại có thể dùng cache tối đa năm phút.");
        if(checkedPlan.Estimation==null)warnings.Add("Chưa có bộ dự trù phù hợp ngoài Đà Lạt; chưa kết luận đủ thời gian di chuyển hoặc ngân sách.");
        else if(checkedPlan.Estimation.Missing.Count>0)warnings.Add("Dự trù chỉ gồm các khoản đã ước lượng; còn khoản chưa tính, chưa kết luận đủ ngân sách hoặc thời gian di chuyển.");
        proposed.Estimation=checkedPlan.Estimation;proposed.PlaceValidation=checkedPlan.PlaceValidation;proposed.KnowledgeSelection=null;
        proposed.KnowledgeCheck=checkedPlan.KnowledgeCheck;
        var scheduleChanges=new List<string>();
        if(issues.Count==0)foreach(var day in proposed.Days) {
            var checkedDay=checkedPlan.Days.Single(d=>d.DayNumber==day.DayNumber);
            string[] Slots(AiItineraryDay d)=>d.Destinations.Where(GeneratedSlot).Select(a=>$"{a.ExpectedArrivalTime} · {a.LocationName} · {a.DurationMinutes} phút").ToArray();
            var oldSlots=Slots(day);var newSlots=Slots(checkedDay);
            if(!oldSlots.SequenceEqual(newSlots)) {
                scheduleChanges.Add($"Ngày {day.DayNumber} · khoảng di chuyển/chờ cũ: "+(oldSlots.Length==0?"không có":string.Join("; ",oldSlots)));
                scheduleChanges.Add($"Ngày {day.DayNumber} · tính lại: "+(newSlots.Length==0?"không có":string.Join("; ",newSlots)));
            }
            var originals=day.Destinations.Where(a=>!GeneratedSlot(a)).ToArray();
            var verified=checkedDay.Destinations.Where(a=>!GeneratedSlot(a)).ToArray();
            for(var j=0;j<originals.Length;j++) {
                originals[j].PlaceValidation=verified[j].PlaceValidation;originals[j].CostEstimation=verified[j].CostEstimation;
                originals[j].KnowledgeCheck=verified[j].KnowledgeCheck;
            }
            day.Destinations=originals.Concat(checkedDay.Destinations.Where(GeneratedSlot)).OrderBy(a=>a.ExpectedArrivalTime,StringComparer.Ordinal).ToList();
        }
        return (proposed,new(previewId,original.LocationName,original.Address,original.Latitude,original.Longitude,selected,issues.Count==0,issues.Distinct().Take(20).ToArray(),
            warnings.Distinct().ToArray(),checkedPlan.Estimation?.Days.SelectMany(d=>d.Legs).Where(l=>l.From==selected.Name||l.To==selected.Name).ToArray()??[],
            request.Plan.Estimation?.Total,checkedPlan.Estimation?.Total,Now.AddMinutes(5),scheduleChanges.ToArray()));
    }
}
