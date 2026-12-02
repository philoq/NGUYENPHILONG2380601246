using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Server-owned selection data, independent of model prose and provincial place names.
public sealed record PlannerPlaceCandidate(string CityKey,string Kind,string Name,string Address,
    double? Latitude=null,double? Longitude=null,int? SuggestedMinutes=null,bool Approved=true,bool Active=true,
    bool IdentityRisk=false,bool OperationRisk=false,bool RiskStatusAvailable=true,string[]? Tags=null);

public static class PlannerPlaceSelection
{
    public static string HoldLabel(string? reason)=>reason switch {
        "not_approved"=>"chưa được duyệt hoặc ngừng sử dụng", "risk_unavailable"=>"chưa đọc được trạng thái cảnh báo",
        "held_operation"=>"có cảnh báo hoạt động", "held_identity"=>"có mâu thuẫn danh tính/chi nhánh",
        "missing_coordinates"=>"thiếu tọa độ hợp lệ", "ordinal_mismatch"=>"khác số thứ tự địa điểm yêu cầu",
        _=>"thông tin nhận dạng chưa khớp"
    };
    public static bool Located(PlannerPlaceCandidate? p)=>p?.Latitude is double lat && p.Longitude is double lon &&
        double.IsFinite(lat) && double.IsFinite(lon) && lat is >=-90 and <=90 && lon is >=-180 and <=180;
    public static string? HoldReason(bool approved=true,bool active=true,bool operationRisk=false,bool identityRisk=false,bool riskAvailable=true) =>
        !approved || !active?"not_approved":!riskAvailable?"risk_unavailable":operationRisk?"held_operation":identityRisk?"held_identity":null;
    public static string? HoldReason(ModelCatalogChoice choice,string city,string? preferences=null)
    {
        if(choice.Planning is not {} p)return null; // Compatibility for older server-only fixtures/callers.
        var hold=HoldReason(p.Approved,p.Active,p.OperationRisk,p.IdentityRisk,p.RiskStatusAvailable);
        if(hold!=null)return hold;
        if(p.CityKey!=city || string.IsNullOrWhiteSpace(p.Address) || p.Kind!=choice.Kind || p.Name!=choice.Name || p.Address!=choice.Address)return "identity_mismatch";
        if(p.Kind=="attraction" && !Located(p))return "missing_coordinates";
        var wanted=PlaceNameSearch.DinhOrdinal(preferences??"");var actual=PlaceNameSearch.DinhOrdinal(choice.Name);
        return wanted.HasValue && actual.HasValue && wanted!=actual?"ordinal_mismatch":null;
    }
    public static bool AlreadySelected(string id,IReadOnlySet<string> selected)=>selected.Contains(id);
    public static double? Distance(PlannerPlaceCandidate? a,PlannerPlaceCandidate? b)=>Located(a)&&Located(b)
        ?TripEstimateService.StraightKm(a!.Latitude!.Value,a.Longitude!.Value,b!.Latitude!.Value,b.Longitude!.Value):null;
    public static int PreferenceScore(string name,string kind,IEnumerable<string>? tags,string? preferences)
    {
        var query=PlaceNameSearch.Key(preferences??"");if(query.Length==0)return 0;
        var nameKey=PlaceNameSearch.Key(name);
        var score=query.Contains(nameKey,StringComparison.Ordinal)?100:0;
        foreach(var tag in tags??[]) {var key=PlaceNameSearch.Key(tag);if(key.Length>=3 && query.Contains(key,StringComparison.Ordinal))score+=10;}
        if(kind=="cafe" && (query.Contains("caphe") || query.Contains("coffee")))score+=10;
        return score;
    }
    // Complete-link groups: every pair must be close; a chain of nearby points cannot span the city.
    public static Dictionary<string,string> Groups(IEnumerable<ModelCatalogChoice> choices,double radiusKm)
    {
        if(!double.IsFinite(radiusKm) || radiusKm<=0)throw new ArgumentException("Bán kính nhóm địa điểm không hợp lệ.");
        var groups=choices.Where(c=>Located(c.Planning)).OrderBy(c=>c.PlaceId,StringComparer.Ordinal).Select(c=>new List<ModelCatalogChoice>{c}).ToList();
        while(true) {
            int left=-1,right=-1;double best=double.MaxValue;
            for(var i=0;i<groups.Count;i++)for(var j=i+1;j<groups.Count;j++) {
                if(groups[i][0].Planning!.CityKey!=groups[j][0].Planning!.CityKey)continue;
                var max=groups[i].SelectMany(a=>groups[j].Select(b=>Distance(a.Planning,b.Planning)!.Value)).Max();
                if(max<=radiusKm && max<best){best=max;left=i;right=j;}
            }
            if(left<0)break;
            groups[left].AddRange(groups[right]);groups.RemoveAt(right);
        }
        return groups.SelectMany(g=>g.Select(c=>(c.PlaceId,Group:"geo:"+g.Select(p=>p.PlaceId).OrderBy(id=>id,StringComparer.Ordinal).First())))
            .ToDictionary(p=>p.PlaceId,p=>p.Group,StringComparer.Ordinal);
    }
    public static IEnumerable<ModelCatalogChoice> Rank(IEnumerable<ModelCatalogChoice> pool,string? preferences,IReadOnlyList<string?> preferred,
        PlannerPlaceCandidate? anchor,IReadOnlyDictionary<string,string> groups,string? anchorId=null)
    {
        int ModelRank(string id){for(var i=0;i<preferred.Count;i++)if(preferred[i]==id)return i;return int.MaxValue;}
        var group=anchorId==null?null:groups.GetValueOrDefault(anchorId);
        return pool.OrderByDescending(c=>PreferenceScore(c.Name,c.Kind??"",c.Planning?.Tags,preferences))
            .ThenByDescending(c=>Located(c.Planning))
            .ThenByDescending(c=>group!=null && groups.GetValueOrDefault(c.PlaceId)==group)
            .ThenBy(c=>Distance(anchor,c.Planning)??double.MaxValue)
            .ThenBy(c=>ModelRank(c.PlaceId)).ThenBy(c=>c.PlaceId,StringComparer.Ordinal);
    }
}
