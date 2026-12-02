using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgPriceReference(Guid AssertionId,Guid EvidenceId,string? SourceUrl,string Locator);
public sealed record KgPriceInspection(KgPriceCalculationResult Calculation,KgPriceReference[] References,
    string Notice="Chỉ tính giá cơ sở từng khoản; chưa cộng phụ phí, thuế chưa gồm hoặc tổng ngân sách; không bảo đảm tồn phòng/vé.");

public sealed class KgPricingService(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,CatalogAccess access)
{
    public async Task<KgPriceInspection> Calculate(KgPriceCalculationRequest input,CancellationToken ct)
        =>(await CalculateCore(input,ct)).Inspection;

    public async Task<KgBudgetInspection> CalculateBudget(KgBudgetRequest input,CancellationToken ct)
    {
        access.RequireEditor(); KgBudgetCalculator.Validate(input);
        var result=await CalculateCore(input.Pricing,ct);
        return new(KgBudgetCalculator.Calculate(input,result.Inspection.Calculation,result.Claims),result.Inspection.References);
    }

    internal async Task<KgPriceInspection> ForPlanner(KgPriceCalculationRequest input,CancellationToken ct)
    {
        KgPriceCalculator.Validate(input); var ids=input.Trip.Requirements.Select(r=>r.ScopeEntityId).ToArray();
        if(await kg.Assertions.AnyAsync(a=>ids.Contains(a.SubjectId) && a.PredicateCode=="PRICED_BY" && a.RecordedTo==null && a.ReviewState=="validated" &&
            kg.Entities.Any(e=>e.Id==a.ObjectId && e.Visibility!="public"),ct))
            return new(new(input.Trip.Requirements.Select(r=>new KgPricedItem(r.OccurrenceKey,"unknown",Array.Empty<KgPriceSlice>())).ToArray(),DateTimeOffset.UtcNow),Array.Empty<KgPriceReference>());
        return (await CalculateCore(input,ct,true)).Inspection;
    }
    private async Task<(KgPriceInspection Inspection,KgPriceClaim[] Claims)> CalculateCore(KgPriceCalculationRequest input,CancellationToken ct,bool publicOnly=false)
    {
        if(!publicOnly) access.RequireEditor(); KgPriceCalculator.Validate(input);
        if(!await kg.Contracts.AnyAsync(c=>c.Version==KgPricingContract.Version && c.ContentHash==KgOntology.Pricing.ContentHash,ct))
            throw new InvalidOperationException("Cần nâng cấp hợp đồng giá 1.2 trước khi tính.");
        var ids=input.Trip.Requirements.Select(r=>r.ScopeEntityId).Distinct().ToArray();
        var bindings=await kg.LegacyBindings.AsNoTracking().Where(b=>ids.Contains(b.EntityId) && b.LegacyTable=="LocationCatalogEntries").ToArrayAsync(ct);
        var legacyIds=bindings.Select(b=>b.LegacyId).ToArray();
        var approved=await legacy.LocationCatalogEntries.AsNoTracking().Where(e=>legacyIds.Contains(e.Id) && e.IsActive && e.Status=="approved").Select(e=>e.Id).ToArrayAsync(ct);
        var roots=await kg.Entities.AsNoTracking().Where(e=>ids.Contains(e.Id)).ToArrayAsync(ct);
        var active=ids.ToDictionary(id=>id,id=>roots.Any(e=>e.Id==id && e.Visibility=="public" && e.Lifecycle=="active" && e.TypeCode is "Place" or "BusinessBranch") &&
            bindings.Any(b=>b.EntityId==id && approved.Contains(b.LegacyId)));
        var keys=input.Trip.Requirements.Select(r=>r.ItemKey).Distinct().ToArray();
        var rows=await (from a in kg.Assertions.AsNoTracking()
            join p in kg.PriceOffers.AsNoTracking() on a.ObjectId equals p.EntityId
            join t in kg.PriceTerms.AsNoTracking() on p.EntityId equals t.EntityId
            where ids.Contains(a.SubjectId) && keys.Contains(t.ItemKey) && a.PredicateCode=="PRICED_BY" && a.ContractVersion=="1.2.0" &&
                a.RecordedTo==null && a.ReviewState=="validated" && (!publicOnly || kg.Entities.Any(e=>e.Id==p.EntityId && e.Visibility=="public" && e.Lifecycle=="active")) select new { Assertion=a,Price=p,Terms=t }).Take(101).ToArrayAsync(ct);
        if(rows.Length>100) throw new InvalidOperationException("Có hơn 100 giá ứng viên; thu hẹp phạm vi kiểm tra.");
        var dates=KgPriceCalculator.Dates(input.Trip); var evidence=new KgOperatingEvidence(kg); var claims=new List<KgPriceClaim>(); var proofBudget=0;
        foreach(var row in rows)
        {
            ct.ThrowIfCancellationRequested(); if(!active.GetValueOrDefault(row.Assertion.SubjectId)) continue;
            var components=await kg.PriceComponents.AsNoTracking().Where(c=>c.PriceEntityId==row.Price.EntityId).Take(101).ToArrayAsync(ct);
            var links=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==row.Price.EntityId && a.PredicateCode=="HAS_ELIGIBILITY" && a.RecordedTo==null).Take(101).ToArrayAsync(ct);
            if(links.Length>100 || components.Length>100) throw new InvalidOperationException("Bộ điều kiện hoặc thành phần giá vượt giới hạn.");
            var rules=new List<KgPriceRuleClaim>();
            foreach(var link in links)
            {
                var rule=await kg.EligibilityRules.AsNoTracking().SingleOrDefaultAsync(r=>r.EntityId==link.ObjectId,ct);
                if(rule!=null) rules.Add(new(rule,await Checks(link,false)));
            }
            var checks=await Checks(row.Assertion,row.Price.PriceKind=="estimate" && row.Price.Basis=="planning_estimate");
            var expected=row.Price.ChargeUnit switch { "per_person"=>"person", "per_group"=>"group", "per_room_per_night"=>"room_night", "per_vehicle"=>"vehicle", "per_trip"=>"trip", _=>"unknown" };
            if(row.Terms.ScopeEntityId!=row.Assertion.SubjectId || row.Terms.QuantityBasis!=expected || components.Length!=row.Terms.ComponentCount ||
                links.Length!=row.Terms.EligibilityCount || rules.Count!=links.Length || links.Select(l=>l.ObjectId).Distinct().Count()!=links.Length ||
                (row.Terms.EligibilityState=="rules")!=(rules.Count>0) || rules.Any(r=>r.Rule.RuleVersion!="v1"))
                foreach(var day in dates) checks[day]=checks[day] with { Status="unknown",Reasons=new[]{"incomplete_or_unsupported_price_terms"} };
            claims.Add(new(row.Assertion,row.Price,row.Terms,components,rules.ToArray(),checks));

            async Task<Dictionary<DateOnly,KgOperationalCheck>> Checks(KgAssertion fact,bool estimate)
            {
                var result=new Dictionary<DateOnly,KgOperationalCheck>();
                var zone=TimeZoneInfo.FindSystemTimeZoneById(input.Trip.Timezone);
                foreach(var date in dates)
                {
                    if(++proofBudget>512) throw new InvalidOperationException("Vượt 512 lượt đối chiếu nguồn; chia nhỏ danh sách dịch vụ hoặc số ngày kiểm tra.");
                    var start=date.ToDateTime(TimeOnly.MinValue,DateTimeKind.Unspecified); var end=start.AddDays(1);
                    if(zone.IsInvalidTime(start) || zone.IsAmbiguousTime(start) || zone.IsInvalidTime(end) || zone.IsAmbiguousTime(end))
                        result[date]=new("unknown",new[]{"local_date_boundary_unresolved"},new[]{fact.Id},Array.Empty<Guid>());
                    else result[date]=await evidence.Check(fact,new(start,zone.GetUtcOffset(start)),new(end,zone.GetUtcOffset(end)),336,ct,estimate);
                }
                return result;
            }
        }
        var calculation=KgPriceCalculator.Calculate(input,claims.ToArray(),active);
        var assertionIds=calculation.Items.SelectMany(i=>i.Slices).SelectMany(s=>s.Cost.AssertionIds).Distinct().ToArray();
        var references=await (from a in kg.AssertionEvidence.AsNoTracking() join e in kg.Evidence.AsNoTracking() on a.EvidenceId equals e.Id
            join d in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals d.Id where assertionIds.Contains(a.AssertionId)
            select new KgPriceReference(a.AssertionId,e.Id,d.ReferenceUrl,e.Locator)).Distinct().ToArrayAsync(ct);
        return (new(calculation,references),claims.ToArray());
    }
}
