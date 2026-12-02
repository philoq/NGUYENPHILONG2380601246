using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public static class KgPricingReadiness
{
    // Completeness screening only; neither source truth nor a valid guest-specific quote.
    public static string[] Gaps(KgPricingDraft d)
    {
        var gaps=new List<string>(d.SourceReviewFlags??Array.Empty<string>());
        if(!d.ValidFrom.HasValue || !d.ValidTo.HasValue) gaps.Add("evidence_validity_missing");
        if(!d.Terms.UseFrom.HasValue || !d.Terms.UseUntil.HasValue) gaps.Add("use_dates_missing");
        if(d.Terms.EligibilityState=="unknown") gaps.Add("eligibility_unknown");
        if(d.Price.ParticipantCategory=="unknown" || d.Price.ParticipantCategory is "adult" or "child" && !d.Rules.Any(r=>r.MinAge.HasValue || r.MaxAge.HasValue || r.MinHeightCm.HasValue || r.MaxHeightCm.HasValue)) gaps.Add("participant_rule_missing");
        if(d.Price.Tax!="included") gaps.Add("tax_not_complete");
        if(d.Price.Mandatory==null) gaps.Add("mandatory_unknown");
        if(d.Terms.FeesState!="complete") gaps.Add("fees_incomplete");
        if(d.Terms.ComponentsState!="complete") gaps.Add("components_incomplete");
        if(d.Price.ChargeUnit is "per_room_per_night" or "per_vehicle" or "per_group" && d.Terms.Capacity==null) gaps.Add("capacity_unknown");
        if(d.Price.Basis=="quote" && (d.Terms.BookingFrom==null || d.Terms.BookingUntil==null || d.Price.BookingChannel==null)) gaps.Add("quote_scope_missing");
        if(d.Price.PriceKind is "from" or "estimate") gaps.Add("not_bounded_verified_price");
        if(DateTimeOffset.UtcNow-d.SourceCheckedAt>TimeSpan.FromHours(336) || d.SourceCheckedAt>DateTimeOffset.UtcNow) gaps.Add("source_check_not_current");
        if(d.ValidTo<=DateTimeOffset.UtcNow) gaps.Add("evidence_expired");
        var today=DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow,d.Terms.Timezone).DateTime);
        if(d.Terms.UseUntil<=today) gaps.Add("use_period_expired");
        return gaps.Distinct().ToArray();
    }
}
public sealed record KgPricingIntakeRow(int CatalogId,string Name,KgPricingDraft Draft);
public sealed record KgPricingIntakeRequest(KgPricingIntakeRow[] Items,bool Commit=false,string? PreviewHash=null);
public sealed record KgPricingIntakeResultRow(int CatalogId,string Name,string OfferKey,string[] DataGaps,string? Error,Guid? VersionId=null,string? State=null,KgPricingDraft? Draft=null);
public sealed record KgPricingIntakeResult(bool Committed,string PreviewHash,KgPricingIntakeResultRow[] Items,int ReadyFields,int NeedsData);
public sealed record KgPricingBatchRequest(KgPricingDecision[] Items);
public sealed record KgPricingBatchResult(Guid VersionId,bool Applied,string? State,string? Error);

public sealed class KgPricingIntake(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgPricingReview review,CatalogAccess access)
{
    public async Task<KgPricingIntakeResult> Import(KgPricingIntakeRequest request,CancellationToken ct)
    {
        access.RequireEditor();
        if(request.Items==null || request.Items.Length is <1 or >50 || request.Items.Any(i=>i==null || i.Draft==null || string.IsNullOrWhiteSpace(i.Name)))
            throw new ArgumentException("Mỗi lô cần 1–50 hồ sơ có tên và dữ liệu giá.");
        var rows=new List<KgPricingIntakeResultRow>(); var drafts=new List<KgPricingDraft>(); var stamps=new List<string>();
        foreach(var item in request.Items)
        {
            var entry=await legacy.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).SingleOrDefaultAsync(e=>e.Id==item.CatalogId,ct);
            var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==item.CatalogId,ct);
            var root=binding==null?null:await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==binding.EntityId,ct);
            string? error=null; var draft=item.Draft;
            if(entry?.Status!="approved" || !entry.IsActive || binding==null || root==null || root.Lifecycle!="active" || root.Visibility=="private" || root.TypeCode is not ("Place" or "BusinessBranch") ||
                !PlaceNameSearch.Matches(item.Name,entry.Location.Name,true) || draft.EntityId!=Guid.Empty && draft.EntityId!=binding.EntityId) error="Tên/ID không khớp danh tính đang hoạt động đã duyệt.";
            else
            {
                draft=draft with { EntityId=binding.EntityId };
                try { KgPricingReview.Validate(draft); } catch(ArgumentException ex) { error=ex.Message; }
            }
            if(error==null && drafts.Any(d=>d.EntityId==draft.EntityId && d.OfferKey==draft.OfferKey && d.SourceUrl==draft.SourceUrl)) error="Trùng mã giá/nguồn trong cùng lô.";
            var gaps=error==null?KgPricingReadiness.Gaps(draft):Array.Empty<string>();
            rows.Add(new(item.CatalogId,item.Name,draft.OfferKey,gaps,error,Draft:draft)); drafts.Add(draft);
            stamps.Add(entry?.Revision+"|"+entry?.Status+"|"+entry?.IsActive+"|"+root?.Id+"|"+root?.Lifecycle+"|"+root?.Visibility);
        }
        var hash=KgOntology.Hash(JsonSerializer.Serialize(new { Drafts=drafts,Stamps=stamps }));
        if(request.Commit)
        {
            if(request.PreviewHash!=hash) throw new DbUpdateConcurrencyException("Nội dung hoặc danh tính đã đổi; xem trước lại lô nhập.");
            if(rows.Any(r=>r.Error!=null)) throw new ArgumentException("Lô có hồ sơ lỗi; sửa trước khi nhập. Chưa ghi hồ sơ nào.");
            // Each submission is atomic/idempotent; failures are reported per row and may be retried.
            for(var i=0;i<drafts.Count;i++)
            {
                try { var saved=await review.Submit(drafts[i],ct); rows[i]=rows[i] with { VersionId=saved.VersionId,State=saved.State }; }
                catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or DbUpdateConcurrencyException)
                { rows[i]=rows[i] with { Error=ex.Message }; }
            }
        }
        return new(request.Commit,hash,rows.ToArray(),rows.Count(r=>r.Error==null && r.DataGaps.Length==0),rows.Count(r=>r.Error==null && r.DataGaps.Length>0));
    }
    public async Task<KgPricingBatchResult[]> ReviewBatch(KgPricingBatchRequest request,CancellationToken ct)
    {
        access.RequireEditor();
        if(request.Items==null || request.Items.Length is <1 or >20 || request.Items.Any(i=>i==null) || request.Items.Select(i=>i.VersionId).Distinct().Count()!=request.Items.Length)
            throw new ArgumentException("Chọn 1–20 hồ sơ khác nhau cho mỗi lần quyết định.");
        var results=new List<KgPricingBatchResult>();
        foreach(var item in request.Items)
        {
            try
            {
                var preview=await review.Preview(item.VersionId,ct);
                if(item.Decision=="approve" && (preview.DataGaps?.Length??0)>0) throw new InvalidOperationException("Hồ sơ thiếu dữ liệu; không đủ điều kiện duyệt theo nhóm.");
                var result=await review.Review(item,ct); results.Add(new(item.VersionId,true,result.State,null));
            }
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException or DbUpdateConcurrencyException or KeyNotFoundException)
            { results.Add(new(item.VersionId,false,null,ex.Message)); }
        }
        return results.ToArray();
    }
}
