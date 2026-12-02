using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgVisitReference(Guid AssertionId,Guid EvidenceId,string? ReferenceUrl,string Locator,DateTime RecordedAt);
public sealed record KgVisitInspection(Guid EntityId,KgVisitRequest Request,KgVisitResult Result,KgVisitReference[] References,
    string Notice="Kiểm tra giờ, quyền tham quan và tình trạng hoạt động theo nguồn; chưa xác nhận tuyến, giá, thời tiết hoặc đặt chỗ.");

public sealed class KgVisitValidation(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,CatalogAccess access)
{
    public Task<KgVisitInspection> Inspect(Guid entityId,KgVisitRequest request,CancellationToken ct)
    { access.RequireEditor(); return Core(entityId,request,ct,false); }
    internal Task<KgVisitInspection> ForPlanner(Guid entityId,KgVisitRequest request,CancellationToken ct)=>Core(entityId,request,ct,true);
    private async Task<KgVisitInspection> Core(Guid entityId,KgVisitRequest request,CancellationToken ct,bool publicOnly)
    {
        KgVisitCalendar.Validate(request);
        var root=await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==entityId,ct) ?? throw new KeyNotFoundException("Không có thực thể KG.");
        if(root.Visibility=="private" || root.TypeCode is not ("Place" or "BusinessBranch")) throw new UnauthorizedAccessException("Không kiểm tra dữ liệu riêng tư hoặc nút không phải địa điểm.");
        if(publicOnly && root.Visibility!="public") throw new ArgumentException("Danh tính chưa công khai.");
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==entityId && b.LegacyTable=="LocationCatalogEntries",ct);
        var catalogActive=binding!=null && await legacy.LocationCatalogEntries.AsNoTracking().AnyAsync(e=>e.Id==binding.LegacyId && e.Status=="approved" && e.IsActive,ct);
        var facts=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==entityId && a.RecordedTo==null && a.ReviewState=="validated" &&
            (!publicOnly || kg.Entities.Any(e=>e.Id==a.ObjectId && e.Visibility=="public" && e.Lifecycle=="active")) &&
            (a.PredicateCode=="HAS_OPENING_SCHEDULE" || a.PredicateCode=="HAS_ADMISSION_POLICY" || a.PredicateCode=="HAS_OPERATIONAL_STATUS")).Take(101).ToArrayAsync(ct);
        if(facts.Length>100) throw new InvalidOperationException("Quá nhiều khẳng định vận hành; cần truy vấn theo phạm vi nhỏ hơn.");
        var finish=request.Arrival.AddMinutes(request.DurationMinutes+request.ExitBufferMinutes);
        var evidence=new KgOperatingEvidence(kg); var calendars=new List<KgCalendarClaim>(); var admissions=new List<KgAdmissionClaim>(); var operations=new List<KgOperationClaim>();
        var publicProofs=new HashSet<Guid>();
        foreach(var fact in facts)
        {
            using var context=JsonDocument.Parse(fact.ContextJson);
            if(context.RootElement.TryGetProperty("referenceOnly",out var referenceOnly) && referenceOnly.ValueKind==JsonValueKind.String && referenceOnly.GetString()=="true") continue;
            if(context.RootElement.TryGetProperty("serviceScope",out var scope) && scope.GetString()!=request.ServiceScope) continue;
            var span=FactSpan(fact,request.Arrival,finish);
            var check=await evidence.Check(fact,span.Start,span.End,fact.PredicateCode=="HAS_OPERATIONAL_STATUS"?168:720,ct);
            if(check.Status=="valid") publicProofs.UnionWith(check.EvidenceIds);
            if(fact.PredicateCode=="HAS_OPENING_SCHEDULE")
            {
                var schedule=await kg.OpeningSchedules.AsNoTracking().SingleAsync(s=>s.EntityId==fact.ObjectId,ct);
                if(schedule.ServiceScope!=request.ServiceScope) continue;
                var windows=await kg.OpeningWindows.AsNoTracking().Where(w=>w.OwnerEntityId==schedule.EntityId).ToArrayAsync(ct);
                if(windows.Length!=schedule.WindowCount) check=check with { Status="unknown",Reasons=check.Reasons.Append("incomplete_typed_payload").ToArray() };
                var links=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==schedule.EntityId && a.PredicateCode=="HAS_SCHEDULE_EXCEPTION" && a.RecordedTo==null && a.ReviewState=="validated").Take(101).ToArrayAsync(ct);
                if(links.Length>100) throw new InvalidOperationException("Quá nhiều ngoại lệ lịch.");
                var exceptions=new List<KgCalendarExceptionClaim>();
                foreach(var link in links)
                {
                    var payload=await kg.ScheduleExceptions.AsNoTracking().SingleAsync(s=>s.EntityId==link.ObjectId,ct);
                    var slots=await kg.OpeningWindows.AsNoTracking().Where(w=>w.OwnerEntityId==payload.EntityId).ToArrayAsync(ct);
                    var exceptionSpan=FactSpan(link,request.Arrival,finish);
                    var proof=await evidence.Check(link,exceptionSpan.Start,exceptionSpan.End,720,ct);
                    if(proof.Status=="valid") publicProofs.UnionWith(proof.EvidenceIds);
                    if(slots.Length!=payload.WindowCount) proof=proof with { Status="unknown",Reasons=proof.Reasons.Append("incomplete_typed_payload").ToArray() };
                    using var exceptionContext=JsonDocument.Parse(link.ContextJson);
                    exceptions.Add(new(link,payload,slots,proof,NoCutoff(exceptionContext.RootElement)));
                }
                calendars.Add(new(fact,schedule,windows,context.RootElement.TryGetProperty("calendarTier",out var tier)?tier.GetString()??"weekly":"weekly",check,exceptions.ToArray(),NoCutoff(context.RootElement)));
            }
            else if(fact.PredicateCode=="HAS_ADMISSION_POLICY")
            { var p=await kg.AdmissionPolicies.AsNoTracking().SingleAsync(p=>p.EntityId==fact.ObjectId,ct); if(p.ServiceScope==request.ServiceScope) admissions.Add(new(p,check)); }
            else operations.Add(new(await kg.OperationalStatuses.AsNoTracking().SingleAsync(s=>s.EntityId==fact.ObjectId,ct),check));
        }
        var result=KgVisitCalendar.Evaluate(request,calendars.ToArray(),admissions.ToArray(),operations.ToArray(),root.Lifecycle=="active" && catalogActive);
        if(publicOnly && result.Status!="invalid" && await kg.Assertions.AnyAsync(a=>a.SubjectId==entityId && a.RecordedTo==null && a.ReviewState=="validated" &&
            !a.ContextJson.Contains("\"referenceOnly\":\"true\"") &&
            (a.PredicateCode=="HAS_OPENING_SCHEDULE" || a.PredicateCode=="HAS_ADMISSION_POLICY" || a.PredicateCode=="HAS_OPERATIONAL_STATUS") &&
            kg.Entities.Any(e=>e.Id==a.ObjectId && e.Visibility!="public"),ct))
            result=result with { Status="unknown",HoursStatus="unknown",AdmissionStatus="unknown",OperationStatus="unknown",Reasons=new[]{"operational_evidence_not_publishable"} };
        var ids=result.AssertionIds;
        var references=await (from link in kg.AssertionEvidence.AsNoTracking() join e in kg.Evidence.AsNoTracking() on link.EvidenceId equals e.Id
            join doc in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals doc.Id where ids.Contains(link.AssertionId) && (!publicOnly || publicProofs.Contains(e.Id))
            select new KgVisitReference(link.AssertionId,e.Id,doc.ReferenceUrl,e.Locator,doc.RecordedAt)).Distinct().ToArrayAsync(ct);
        return new(entityId,request,result,references);
    }
    private static (DateTimeOffset Start,DateTimeOffset End) FactSpan(KgAssertion fact,DateTimeOffset start,DateTimeOffset end)
    {
        if(fact.PredicateCode is not ("HAS_OPENING_SCHEDULE" or "HAS_SCHEDULE_EXCEPTION")) return (start,end);
        var a=fact.ValidFrom.HasValue?new DateTimeOffset(DateTime.SpecifyKind(fact.ValidFrom.Value,DateTimeKind.Utc)):start;
        var b=fact.ValidTo.HasValue?new DateTimeOffset(DateTime.SpecifyKind(fact.ValidTo.Value,DateTimeKind.Utc)):end;
        var clippedStart=start>a?start:a; var clippedEnd=end<b?end:b;
        // Evidence for a dated exception may be needed to cut spillover from the preceding day.
        return clippedStart<clippedEnd ? (clippedStart,clippedEnd) : (a,b);
    }
    private static bool NoCutoff(JsonElement context)=>context.TryGetProperty("lastAdmissionPolicy",out var policy) && policy.GetString()=="not_applicable";
}
