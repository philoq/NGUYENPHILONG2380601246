using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgReferenceHint(string Kind,string Text,string SourceUrl,DateTimeOffset CheckedAt,string Status="reference_only",
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ProfileHash=null,
    int? StartMinute=null,int? EndMinute=null);

// Published observations, not operational truth for the trip date. Cautions may restrict candidate selection;
// reference hours/prices never become verified calendar/price inputs or raw model context.
public sealed class KgPublicReferences(KnowledgeGraphDbContext kg,TimeProvider? clock=null)
{
    // Unresolved published identity/operation cautions do not disappear merely because observations age.
    // Read() still withholds stale prices/hours; this path is used only for conservative candidate ranking.
    public async Task<HashSet<int>> IdentityRisks(int[] catalogIds,CancellationToken ct)
        => await CautionRisks(catalogIds,"identity",ct);
    public async Task<HashSet<int>> OperationRisks(int[] catalogIds,CancellationToken ct)
        => await CautionRisks(catalogIds,"operation",ct);
    private async Task<HashSet<int>> CautionRisks(int[] catalogIds,string kind,CancellationToken ct)
    {
        if(catalogIds.Length>100) throw new ArgumentException("Tối đa 100 ứng viên.");
        var candidates=await (from b in kg.LegacyBindings.AsNoTracking()
            join a in kg.Assertions.AsNoTracking() on b.EntityId equals a.SubjectId
            join l in kg.AssertionEvidence.AsNoTracking() on a.Id equals l.AssertionId
            join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id
            join d in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals d.Id
            where b.LegacyTable=="LocationCatalogEntries" && catalogIds.Contains(b.LegacyId) &&
                a.RecordedTo==null && a.PredicateCode=="HAS_OPENING_SCHEDULE" &&
                d.ContentJson!=null && d.ContentJson.Contains("\""+kind+"\"")
            select new {b.LegacyId,b.EntityId}).Distinct().ToArrayAsync(ct);
        var result=new HashSet<int>();
        foreach(var c in candidates)
            if((await Read(c.EntityId,ct,true)).Any(h=>h.Kind==kind)) result.Add(c.LegacyId);
        return result;
    }
    public async Task<KgReferenceHint[]> Read(Guid entityId,CancellationToken ct,bool includeStaleIdentity=false,string? serviceScope=null)
    {
        var observedNow=(clock??TimeProvider.System).GetUtcNow();
        var now=observedNow.UtcDateTime;
        var docs=await (from a in kg.Assertions.AsNoTracking()
            join root in kg.Entities.AsNoTracking() on a.SubjectId equals root.Id
            join target in kg.Entities.AsNoTracking() on a.ObjectId equals target.Id
            join l in kg.AssertionEvidence.AsNoTracking() on a.Id equals l.AssertionId
            join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id
            join d in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals d.Id
            join sourceDoc in kg.Documents.AsNoTracking() on d.DocumentId equals sourceDoc.Id
            join p in kg.Policies.AsNoTracking() on d.PolicyId equals p.Id
            join run in kg.ImportRuns.AsNoTracking() on d.ImportRunId equals run.Id
            where a.SubjectId==entityId && a.PredicateCode=="HAS_OPENING_SCHEDULE" && a.RecordedTo==null && a.ReviewState=="validated" &&
                a.EvidenceStatus=="supported" && a.KnowledgeClass=="sourced" && l.Relation=="supports" && run.Kind=="operating_proposal" &&
                root.Visibility=="public" && root.Lifecycle=="active" && target.Visibility=="public" && target.Lifecycle=="active" &&
                (serviceScope==null || kg.Set<KgOpeningSchedule>().Any(s=>s.EntityId==target.Id && s.ServiceScope==serviceScope)) &&
                p.SourceId==sourceDoc.SourceId && p.Status=="approved" && p.AllowStoreMetadata && p.AllowStoreContent && p.AllowDisplay && (!p.ExpiresAt.HasValue || p.ExpiresAt>now) &&
                p.RecordedAt<=now && (!d.RetentionDeadline.HasValue || d.RetentionDeadline>now) &&
                !kg.Policies.Any(other=>other.SourceId==p.SourceId && other.Id!=p.Id && other.RecordedAt>=p.RecordedAt) &&
                !kg.AssertionEvidence.Any(other=>other.AssertionId==a.Id && other.Relation=="refutes") &&
                kg.ReviewDecisions.Any(r=>r.AssertionId==a.Id && r.Action=="approve_operational_v1" && r.PolicyVersion=="kg4-eligibility-v1" && r.ActorKey!="")
            select new { d.Id,d.ContentJson }).Distinct().Take(21).ToArrayAsync(ct);
        if(docs.Length>20) return Array.Empty<KgReferenceHint>();
        var hints=new List<KgReferenceHint>();
        foreach(var doc in docs)
        {
            KgOperatingDraft? draft;
            try { draft=JsonSerializer.Deserialize<KgOperatingDraft>(doc.ContentJson!,KgOperatingReview.Json); if(draft!=null) KgOperatingReview.Validate(draft); }
            catch(Exception ex) when(ex is JsonException or ArgumentException) { continue; }
            if(draft==null || draft.EntityId!=entityId || (serviceScope==null?draft.ServiceScope is not ("visiting" or "reference_visiting"):
                serviceScope!="reference_experience" || draft.ServiceScope!=serviceScope) || draft.SourceCheckedAt>observedNow ||
                !Uri.TryCreate(draft.SourceUrl,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo!="" || uri.Query!="") continue;
            var stale=observedNow-draft.SourceCheckedAt>TimeSpan.FromDays(30);
            if(stale && !includeStaleIdentity) continue;
            // Only explicitly reviewed reference facts are projected. Raw editor notes never leave this boundary.
            if(!stale && draft.ReportedHours is {} hours)
            {
                static string Clock(int minute)=>$"{minute/60:00}:{minute%60:00}";
                hints.Add(new("hours",$"Giờ nguồn công bố: {Clock(hours.StartMinute)}–{Clock(hours.EndMinute)}. {hours.ScopeNote}",draft.SourceUrl,draft.SourceCheckedAt,
                    StartMinute:hours.StartMinute,EndMinute:hours.EndMinute));
            }
            foreach(var fact in draft.ReferenceFacts??Array.Empty<KgPublicReferenceFact>())
                if(!stale || fact.Kind is "identity" or "operation") hints.Add(new(fact.Kind,fact.Text,fact.SourceUrl??draft.SourceUrl,draft.SourceCheckedAt,
                    ProfileHash:draft.ServiceScope==KgTravelProfiles.Scope?draft.AppProfileHash:null));
        }
        return hints.DistinctBy(h=>new { h.Kind,h.Text,h.SourceUrl }).OrderBy(h=>h.Kind).ThenBy(h=>h.SourceUrl,StringComparer.Ordinal).Take(12).ToArray();
    }
}
