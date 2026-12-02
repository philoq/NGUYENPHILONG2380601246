using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgLakeContext(int CatalogId, string Name, string PositionRole, double Latitude, double Longitude,
    string PositionSourceUrl, string CandidateName, double CandidateLatitude, double CandidateLongitude,
    string CandidateKind, string[] CandidateSources, string Note);

// These are control records for review. Candidate access points never become documented
// car entrances or change the catalog's AccessLatitude/AccessLongitude automatically.
public sealed class KgLakeContextService(KnowledgeGraphDbContext kg, CatalogAccess access)
{
    public async Task<object> Record(KgLakeContext input, CancellationToken ct)
    {
        access.RequireEditor();
        static bool Url(string s) => s.Length <= 1000 && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https";
        static bool Point(double a, double b) => double.IsFinite(a) && double.IsFinite(b) && a is >= -90 and <= 90 && b is >= -180 and <= 180 && (a != 0 || b != 0);
        if (input.PositionRole is not ("centroid" or "viewpoint") || input.CandidateKind is not ("unknown" or "boarding") ||
            !Point(input.Latitude, input.Longitude) || !Point(input.CandidateLatitude, input.CandidateLongitude) ||
            !Url(input.PositionSourceUrl) || input.CandidateSources.Length is < 1 or > 5 || input.CandidateSources.Any(s => !Url(s)) ||
            string.IsNullOrWhiteSpace(input.CandidateName) || input.CandidateName.Length > 255 || string.IsNullOrWhiteSpace(input.Note))
            throw new ArgumentException("Ngữ cảnh hồ hoặc nguồn điểm tiếp cận chưa hợp lệ.");
        var origin = "lake-context:catalog:" + input.CatalogId;
        var json = JsonSerializer.Serialize(input); var hash = KgOntology.Hash(json);
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            kg.ChangeTracker.Clear();
            await using var tx = await kg.Database.BeginTransactionAsync(ct);
            if (kg.Database.IsSqlServer()) await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:LakeContext',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Lake context busy.',1;", ct);
            var binding = await kg.LegacyBindings.SingleAsync(b => b.LegacyTable == "LocationCatalogEntries" && b.LegacyId == input.CatalogId, ct);
            var root = await kg.Entities.SingleAsync(e => e.Id == binding.EntityId, ct);
            var names = await (from a in kg.Assertions join n in kg.Names on a.ObjectId equals n.EntityId
                where a.SubjectId == root.Id && a.RecordedTo == null && a.PredicateCode == "NAMED_AS" && n.NameKind == "primary" select n.Text).ToListAsync(ct);
            if (root.TypeCode != "Place" || !names.Any(n => PlaceNameSearch.Matches(input.Name, n, true))) throw new ArgumentException("Không khớp danh tính hồ đã đồng bộ.");
            if (await kg.Assertions.AnyAsync(a => a.OriginKey == origin && a.OriginRevision == hash && a.RecordedTo == null, ct))
            { await tx.CommitAsync(ct); return (object)new { Committed = false, Unchanged = true }; }
            var now = DateTime.UtcNow; var ontology = KgOntology.Default;
            foreach (var old in await kg.Assertions.Where(a => a.OriginKey == origin && a.RecordedTo == null).ToListAsync(ct)) old.RecordedTo = now;
            var source = await kg.Sources.SingleOrDefaultAsync(s => s.SourceKey == "internal:manual-lake-review", ct);
            if (source == null) { source = new() { SourceKey = "internal:manual-lake-review", Publisher = "TravelPlanner editor review", SourceType = "internal_review", CreatedAt = now }; kg.Sources.Add(source); }
            var policy = await kg.Policies.SingleOrDefaultAsync(p => p.SourceId == source.Id && p.Version == "manual-lake-review-v1", ct);
            if (policy == null) { policy = new() { SourceId = source.Id, Version = "manual-lake-review-v1", Status = "approved", AllowStoreMetadata = true,
                AllowStoreContent = true, AllowDisplay = true, RightsBasis = "User-authorized internal review note and factual observations with source links. No external article/media snapshot, fetch rights or training rights inferred.", RecordedAt = now }; kg.Policies.Add(policy); }
            var run = new KgImportRun { Kind = "manual_lake_review", ContractVersion = ontology.Version, ActorKey = $"user:{access.UserId}", StartedAt = now, CompletedAt = now, Status = "completed", RecordsImported = 1 };
            kg.ImportRuns.Add(run);
            var docKey = KgOntology.Hash(origin);
            var doc = await kg.Documents.SingleOrDefaultAsync(d => d.SourceId == source.Id && d.DocumentKey == docKey, ct);
            if (doc == null) { doc = new() { SourceId = source.Id, DocumentKey = docKey, CanonicalUrl = "urn:travelplanner:review:" + origin, CreatedAt = now }; kg.Documents.Add(doc); }
            var version = await kg.DocumentVersions.SingleOrDefaultAsync(v => v.DocumentId == doc.Id && v.ContentHash == hash, ct);
            if (version == null) { version = new() { DocumentId = doc.Id, PolicyId = policy.Id, ImportRunId = run.Id, ContentJson = json, ContentHash = hash,
                ReferenceUrl = input.PositionSourceUrl, CaptureKind = "legacy_record", RecordedAt = now }; kg.DocumentVersions.Add(version); }
            var evidence = await kg.Evidence.SingleOrDefaultAsync(e => e.DocumentVersionId == version.Id && e.Locator == "$", ct);
            if (evidence == null) { evidence = new() { DocumentVersionId = version.Id, ContentHash = hash, Locator = "$", Basis = "manual_source_review" }; kg.Evidence.Add(evidence); }
            KgEntity Node(string type) { var e = new KgEntity { TypeCode = type, ContractVersion = ontology.Version, CreatedAt = now }; kg.Entities.Add(e); return e; }
            void Relation(string predicate, KgEntity from, KgEntity to, string context, bool candidate)
            {
                var a = new KgAssertion { SubjectId = from.Id, ObjectId = to.Id, PredicateCode = predicate, ContractVersion = ontology.Version,
                    ContextJson = context, ContextHash = KgOntology.Hash(context), OriginKey = origin, OriginRevision = hash, RecordedAt = now,
                    KnowledgeClass = candidate ? "planning_assumption" : "derived", ReviewState = "extracted", EvidenceStatus = "insufficient" };
                kg.Assertions.Add(a); kg.AssertionEvidence.Add(new() { AssertionId = a.Id, EvidenceId = evidence.Id });
            }
            var display = Node("GeoPosition"); kg.Positions.Add(new() { EntityId = display.Id, Latitude = input.Latitude, Longitude = input.Longitude, Role = input.PositionRole });
            Relation("HAS_POSITION", root, display, KgOntology.Context(("positionRole", input.PositionRole)), false);
            var candidate = Node("AccessPoint"); kg.AccessPoints.Add(new() { EntityId = candidate.Id, AccessKind = input.CandidateKind, Status = "unknown", Mode = "unknown" });
            Relation("HAS_ACCESS_POINT", root, candidate, KgOntology.Context(), true);
            var name = Node("NameVariant"); kg.Names.Add(new() { EntityId = name.Id, Text = input.CandidateName, NormalizedText = LocationCatalogService.Key(input.CandidateName), NameKind = "primary", Language = "vi" });
            Relation("NAMED_AS", candidate, name, KgOntology.Context(("language", "vi"), ("nameKind", "primary")), true);
            var point = Node("GeoPosition"); kg.Positions.Add(new() { EntityId = point.Id, Latitude = input.CandidateLatitude, Longitude = input.CandidateLongitude, Role = "point" });
            Relation("HAS_POSITION", candidate, point, KgOntology.Context(("positionRole", "point")), true);
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            return (object)new { Committed = true, RootId = root.Id, CandidateId = candidate.Id, CandidateStatus = "unknown" };
        });
    }
}
