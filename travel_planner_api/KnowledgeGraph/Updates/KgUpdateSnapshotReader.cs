using System.Text.Json;
using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgUpdateSnapshot(KgStagedEntity Candidate,string Hash,string PolicyVersion,Guid PolicyId,string PolicyHash,
    (string Field,KgUpdateValue Value)[] Values,string[] Issues);
// Reparse authorized stored snapshots; never fetch URLs or call a model during update preview.
public sealed class KgUpdateSnapshotReader(KnowledgeGraphDbContext kg)
{
    public async Task<KgUpdateSnapshot> Read(Guid id,CancellationToken ct)
    {
        var c=await kg.StagedEntities.AsNoTracking().SingleAsync(x=>x.Id==id,ct);
        var v=await kg.DocumentVersions.AsNoTracking().SingleAsync(x=>x.Id==c.DocumentVersionId,ct);
        var d=await kg.Documents.AsNoTracking().SingleAsync(x=>x.Id==v.DocumentId,ct);
        var p=await kg.Policies.AsNoTracking().SingleAsync(x=>x.Id==v.PolicyId,ct);var now=DateTime.UtcNow;
        KgUpdateSnapshot Held(string reason)=>new(c,"","",Guid.Empty,"",[],[reason]);
        if(!await kg.Sources.AnyAsync(s=>s.Id==c.SourceId && s.SourceKey==WikidataClient.SourceKey,ct) || d.SourceId!=c.SourceId || p.SourceId!=c.SourceId ||
            p.Status!="approved" || !p.AllowStoreMetadata || !p.AllowStoreContent || !p.AllowDisplay || p.ExpiresAt<=now || p.RecordedAt>now ||
            await kg.Policies.AnyAsync(x=>x.SourceId==p.SourceId && x.Id!=p.Id && x.RecordedAt>=p.RecordedAt,ct))return Held("source_policy_unavailable");
        if(v.RetentionDeadline<=now || v.FetchedAt==null || v.FetchedAt>now || v.CaptureKind!="wikidata_json" || v.ContentJson==null ||
            v.ContentHash!=KgOntology.Hash(v.ContentJson) || !WikidataClient.IsQid(c.ExternalId) || d.CanonicalUrl!=WikidataClient.EntityUrl(c.ExternalId))return Held("snapshot_unavailable_or_invalid");
        if(c.ParserVersion!=WikidataParser.Version)return Held("parser_version_requires_review");
        var extraction=await kg.ExtractionRuns.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==c.ExtractionRunId,ct);
        if(extraction==null || extraction.DocumentVersionId!=v.Id || extraction.ExternalId!=c.ExternalId || extraction.SourceRevision!=c.SourceRevision || extraction.ParserVersion!=c.ParserVersion)
            return Held("extraction_lineage_mismatch");
        ParsedWikidataEntity parsed;
        try{parsed=WikidataParser.Parse(v.ContentJson,c.ExternalId);}catch(Exception ex)when(ex is JsonException or ArgumentException or InvalidDataException){return Held("source_reparse_failed");}
        if(parsed.Revision!=c.SourceRevision || parsed.Label!=c.Label)return Held("source_revision_or_label_mismatch");
        var facts=await kg.StagedFacts.AsNoTracking().Where(x=>x.CandidateId==c.Id).OrderBy(x=>x.Id).Take(301).ToArrayAsync(ct);
        if(facts.Length>300)return Held("fact_limit");
        var evidenceIds=facts.Select(f=>f.EvidenceId).ToArray();var evidence=await kg.Evidence.AsNoTracking().Where(e=>evidenceIds.Contains(e.Id)).ToArrayAsync(ct);
        var result=new List<(string Field,KgUpdateValue Value)>();var expected=new HashSet<string>();
        foreach(var f in facts)
        {
            try{WikidataParser.ValidateFact(f);}catch(Exception ex)when(ex is ArgumentException or JsonException or KeyNotFoundException){return Held("staged_fact_invalid");}
            var proof=evidence.SingleOrDefault(e=>e.Id==f.EvidenceId);
            if(f.ValueHash!=WikidataParser.FactHash(f.FieldCode,f.Language,f.ValueJson) || proof==null || proof.DocumentVersionId!=v.Id || proof.ContentHash!=v.ContentHash ||
                !parsed.Facts.Any(x=>x.FieldCode==f.FieldCode && x.Language==f.Language && x.ValueJson==f.ValueJson && x.Locator==proof.Locator && (x.Quarantined?"quarantined":"pending")==f.Status))return Held("staged_evidence_mismatch");
            expected.Add(JsonSerializer.Serialize(new{f.FieldCode,f.Language,f.ValueJson,proof.Locator}));
            result.Add((f.FieldCode,new(f.Id,f.EvidenceId,v.Id,v.ContentHash,f.Language,f.ValueJson,proof.Locator)));
        }
        if(!expected.SetEquals(parsed.Facts.Select(f=>JsonSerializer.Serialize(new{f.FieldCode,f.Language,f.ValueJson,f.Locator}))))return Held("staged_fact_set_mismatch");
        return new(c,v.ContentHash,p.Version,p.Id,KgOntology.Hash(JsonSerializer.Serialize(p)),result.ToArray(),parsed.Quarantined || c.Status!="pending"?["source_quarantined"]:[]);
    }
}
