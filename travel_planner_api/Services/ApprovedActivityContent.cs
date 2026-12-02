using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Reviewed paraphrases and explicitly labelled recommendations. No model prose is promoted to source facts.
public static class ApprovedActivityContent
{
    private sealed record Profile(string SeedKey,string Name,string Address,string SourceUrl,string ReviewedOn,string Fact,string Activity,string Caution);
    private static readonly Lazy<Profile[]> Profiles=new(()=>{
        using var stream=typeof(ApprovedActivityContent).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.nha-trang-activity-profiles.json")!;
        return JsonSerializer.Deserialize<Profile[]>(stream,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
    });
    public static string? Resolve(string? seedKey,string name,string address,string sourceUrl)
    {
        var p=Profiles.Value.SingleOrDefault(p=>p.SeedKey==seedKey && p.Name==name && p.Address==address && p.SourceUrl==sourceUrl);
        return p==null?null:$"Thông tin địa điểm: {p.Fact} {p.Activity} {p.Caution} Giờ mở cửa và giá ngày đi: Chưa xác định. Thời gian di chuyển: Chưa xác định. Nguồn mô tả: {p.SourceUrl} (đối chiếu {p.ReviewedOn}; không phải ngày hiệu lực).";
    }
    public static string Fallback=>"Chưa có mô tả hoạt động đã đối chiếu cho hồ sơ này. Gợi ý kiểm tra thông tin tại cơ sở trước khi chọn hoạt động. Giờ mở cửa, giá và thời gian di chuyển: Chưa xác định.";
    public static async Task Apply(TravelPlannerDbContext db,AiItineraryResponse plan)
    {
        var ids=plan.Days.SelectMany(d=>d.Destinations).Select(d=>d.PlaceValidation?.CatalogId).Where(id=>id.HasValue).Select(id=>id!.Value).Distinct().ToArray();
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>ids.Contains(e.Id) && e.IsActive && e.Status=="approved" && e.VerificationScope=="name_address").ToArrayAsync();
        foreach(var item in plan.Days.SelectMany(d=>d.Destinations)) {
            if(item.PlaceValidation is not{Status:"catalog_matched",CatalogId:{} id})continue;
            var e=entries.SingleOrDefault(e=>e.Id==id && e.Location.Name==item.LocationName && e.Location.Address==item.Address);
            item.Notes=e==null?Fallback:Resolve(e.SeedKey,e.Location.Name,e.Location.Address??"",e.SourceUrl)??Fallback;
            item.ActivitySummary=null;item.AlternativeSuggestion=null;
        }
    }
}
