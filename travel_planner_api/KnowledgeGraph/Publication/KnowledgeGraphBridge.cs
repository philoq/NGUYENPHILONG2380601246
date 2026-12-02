using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphService
{
    private async Task<KgBridgeResult> ImportCore(BridgeInput input, KgBridgePreview preview, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var run = new KgImportRun { ContractVersion = ontology.Version, ActorKey = $"user:{access.UserId}", StartedAt = now };
        kg.ImportRuns.Add(run);
        var sources = (await kg.Sources.ToListAsync(ct)).ToDictionary(s => s.SourceKey);
        var policies = (await kg.Policies.ToListAsync(ct)).ToDictionary(p => (p.SourceId, p.Version));
        var documents = (await kg.Documents.ToListAsync(ct)).ToDictionary(d => (d.SourceId, d.DocumentKey));
        var versions = (await kg.DocumentVersions.ToListAsync(ct)).ToDictionary(v => (v.DocumentId, v.ContentHash));
        var fragments = (await kg.Evidence.ToListAsync(ct)).ToDictionary(e => (e.DocumentVersionId, e.Locator));
        var bindings = (await kg.LegacyBindings.ToListAsync(ct)).ToDictionary(b => (b.LegacyTable, b.LegacyId));

        (KgSource Source, KgSourcePolicy Policy) Source(string key, bool local)
        {
            if (!sources.TryGetValue(key, out var source))
            {
                source = new() { SourceKey = key, Publisher = local ? "TravelPlanner local catalog/listings" : key["external:".Length..],
                    SourceType = local ? "internal_legacy" : "external_reference", CreatedAt = now };
                sources.Add(key, source); kg.Sources.Add(source);
            }
            var version = local ? "legacy-local-v1" : "unreviewed-reference-v1";
            if (!policies.TryGetValue((source.Id, version), out var policy))
            {
                policy = new() { SourceId = source.Id, Version = version, AllowStoreMetadata = true,
                    AllowStoreContent = local, Status = local ? "approved" : "unreviewed", RecordedAt = now,
                    RightsBasis = local ? "User-authorized local database bridge. Internal record snapshot only; no external page fetched or license inferred."
                        : "Reference URL supplied by legacy catalog. External content rights not reviewed; fetch, content storage, display, inference, embeddings and training denied." };
                policies.Add((source.Id, version), policy); kg.Policies.Add(policy);
            }
            return (source, policy);
        }
        KgSourceDocument Document(KgSource source, string url)
        {
            var key = KgOntology.Hash(url);
            if (!documents.TryGetValue((source.Id, key), out var doc))
            {
                doc = new() { SourceId = source.Id, DocumentKey = key, CanonicalUrl = url, CreatedAt = now };
                documents.Add((source.Id, key), doc); kg.Documents.Add(doc);
            }
            return doc;
        }
        void ExternalReference(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme != "https" || url.Length > 1000)
                throw new ArgumentException("Nguồn tham khảo cũ không phải URL HTTPS hợp lệ; cần sửa danh mục trước.");
            var (source, _) = Source("external:" + parsed.IdnHost.ToLowerInvariant(), false);
            Document(source, url); // Metadata reference only: no DocumentVersion or fake fetchedAt.
        }
        (KgDocumentVersion Version, bool Added) Snapshot(string sourceKey, string key, string json, string? reference = null, DateOnly? reviewedOn = null)
        {
            var (source, policy) = Source(sourceKey, true);
            if (!policy.AllowStoreContent || policy.Status != "approved" || policy.ExpiresAt <= now)
                throw new InvalidOperationException("Policy không cho lưu snapshot nội bộ.");
            var document = Document(source, "urn:travelplanner:legacy:" + key);
            var hash = KgOntology.Hash(json);
            if (versions.TryGetValue((document.Id, hash), out var existing)) return (existing, false);
            var version = new KgDocumentVersion { DocumentId = document.Id, PolicyId = policy.Id, ImportRunId = run.Id,
                ContentHash = hash, ContentJson = json, ReferenceUrl = reference, LegacyReviewedOn = reviewedOn, RecordedAt = now };
            versions.Add((document.Id, hash), version); kg.DocumentVersions.Add(version); return (version, true);
        }
        KgEvidenceFragment Evidence(KgDocumentVersion version, string locator)
        {
            if (fragments.TryGetValue((version.Id, locator), out var existing)) return existing;
            var fragment = new KgEvidenceFragment { DocumentVersionId = version.Id, Locator = locator, ContentHash = version.ContentHash };
            fragments.Add((version.Id, locator), fragment); kg.Evidence.Add(fragment); return fragment;
        }
        KgEntity Entity(string type)
        {
            var entity = new KgEntity { TypeCode = type, ContractVersion = ontology.Version, CreatedAt = now };
            ontology.ValidateEntity(entity); kg.Entities.Add(entity); return entity;
        }
        void Bind(string table, int id, KgEntity entity, string revision, string basis)
        {
            if (!bindings.TryGetValue((table, id), out var binding))
            {
                binding = new() { LegacyTable = table, LegacyId = id, EntityId = entity.Id, CreatedAt = now, ClassificationBasis = basis };
                bindings.Add((table, id), binding); kg.LegacyBindings.Add(binding);
            }
            if (binding.EntityId != entity.Id) throw new InvalidOperationException("Mapping legacy xung đột; cần kiểm tra thay vì tự gộp.");
            binding.OriginRevision = revision; binding.LastSeenAt = now;
        }

        foreach (var record in input.Records)
        {
            ct.ThrowIfCancellationRequested();
            if (bindings.TryGetValue((record.LegacyTable, record.LegacyId), out var binding) && binding.OriginRevision == record.Revision)
            { run.RecordsUnchanged++; continue; }
            ExternalReference(record.ReferenceUrl);
            var (version, _) = Snapshot(record.LegacyTable == "Properties" ? "internal:property-listings" : "internal:location-catalog",
                record.OriginKey, record.Json, record.ReferenceUrl, record.ReviewedOn);
            KgEntity root;
            if (binding != null) root = await kg.Entities.FindAsync(new object[] { binding.EntityId }, ct) ?? throw new InvalidOperationException("Mapping thiếu thực thể.");
            else
            {
                root = Entity(record.Type);
                if (record.Type == "Place") kg.Places.Add(new() { EntityId = root.Id, PlaceKind = record.Kind });
                else kg.Branches.Add(new() { EntityId = root.Id, BranchKind = record.Kind });
            }
            if (root.TypeCode != record.Type) throw new InvalidOperationException("Loại thực thể thay đổi; không được đổi ID âm thầm.");
            Bind(record.LegacyTable, record.LegacyId, root, record.Revision, "explicit_legacy_record_type");
            if (record.LocationId.HasValue) Bind("Locations", record.LocationId.Value, root, record.Revision, "explicit_catalog_location_fk");
            foreach (var assertion in await kg.Assertions.Where(a => a.OriginKey == record.OriginKey && a.RecordedTo == null).ToListAsync(ct))
                assertion.RecordedTo = now; // System history closes; valid time is not invented.

            KgAssertion Add(string predicate, KgEntity subject, KgEntity? target, string context, string locator,
                string? scalarText = null, int? scalarInteger = null, bool reviewed = false, bool assumption = false, string? knowledgeClass = null)
            {
                var a = new KgAssertion { SubjectId = subject.Id, ObjectId = target?.Id, PredicateCode = predicate,
                    ContractVersion = ontology.Version, ContextJson = context, ContextHash = KgOntology.Hash(context),
                    ScalarText = scalarText, ScalarInteger = scalarInteger, ScalarType = scalarText != null ? "text" : scalarInteger.HasValue ? "integer" : null,
                    UnitCode = scalarInteger.HasValue ? "minute" : null, KnowledgeClass = knowledgeClass ?? (assumption ? "planning_assumption" : "sourced"),
                    ReviewState = reviewed ? "validated" : "extracted", EvidenceStatus = "insufficient",
                    OriginKey = record.OriginKey, OriginRevision = record.Revision, RecordedAt = now };
                ontology.ValidateAssertion(a, subject, target); kg.Assertions.Add(a);
                kg.AssertionEvidence.Add(new() { AssertionId = a.Id, EvidenceId = Evidence(version, locator).Id });
                if (reviewed && record.ApprovedBy.HasValue && record.ApprovedAt.HasValue)
                    kg.ReviewDecisions.Add(new() { AssertionId = a.Id, ActorKey = $"legacy-user:{record.ApprovedBy}", Action = "legacy_scope_approval",
                        PolicyVersion = "legacy-catalog-scope-v1", DecidedAt = DateTime.SpecifyKind(record.ApprovedAt.Value, DateTimeKind.Utc),
                        Note = "Ghi nhận phạm vi duyệt cũ; chỉ có snapshot bản ghi nội bộ, chưa có bằng chứng đã tải từ trang ngoài. Không tự publish." });
                return a;
            }
            var approved = record.Status == "approved" && record.IsActive;
            void Name(string text, string kind, string locator)
            {
                if (string.IsNullOrWhiteSpace(text) || text.Trim().Length > 255) throw new ArgumentException("Tên legacy không hợp lệ.");
                var name = Entity("NameVariant");
                kg.Names.Add(new() { EntityId = name.Id, Text = text.Trim(), NormalizedText = LocationCatalogService.Key(text), NameKind = kind });
                Add("NAMED_AS", root, name, KgOntology.Context(("language", "und"), ("nameKind", kind)), locator,
                    reviewed: approved && kind == "primary" && record.VerificationScope is "name_only" or "name_address");
            }
            Name(record.Name, "primary", record.LegacyTable == "Properties" ? "$.Name" : "$.Location.Name");
            foreach (var alias in record.Aliases.Distinct(StringComparer.Ordinal)) Name(alias, "alias", "$.Aliases");
            if (!string.IsNullOrWhiteSpace(record.Address))
            {
                if (record.Address.Length > 500 || record.HouseNumber?.Length > 40 || record.Street?.Length > 200) throw new ArgumentException("Địa chỉ legacy vượt giới hạn hợp đồng.");
                var address = Entity("Address"); kg.Addresses.Add(new() { EntityId = address.Id, DisplayText = record.Address,
                    HouseNumber = record.HouseNumber, Street = record.Street });
                Add("HAS_ADDRESS", root, address, KgOntology.Context(("addressRole", "service")), record.LegacyTable == "Properties" ? "$.Address" : "$.Location.Address",
                    reviewed: approved && record.VerificationScope == "name_address");
            }
            void Position(KgEntity subject, double? lat, double? lon, string locator)
            {
                // Preserve invalid/missing/placeholder values only in the control snapshot, not as routable facts.
                if (!lat.HasValue || !lon.HasValue || !double.IsFinite(lat.Value) || !double.IsFinite(lon.Value) ||
                    Math.Abs(lat.Value) > 90 || Math.Abs(lon.Value) > 180 || lat == 0 && lon == 0) return;
                var point = Entity("GeoPosition"); kg.Positions.Add(new() { EntityId = point.Id, Latitude = lat.Value, Longitude = lon.Value });
                Add("HAS_POSITION", subject, point, KgOntology.Context(("positionRole", "point")), locator);
            }
            // HAS_POSITION is a physical-place property; branch listing coordinates remain in its snapshot.
            if (root.TypeCode == "Place") Position(root, record.Latitude, record.Longitude, "$.Location");
            if (record.AccessLatitude.HasValue && record.AccessLongitude.HasValue && record.AccessMode is "car" or "motorbike" or "foot")
            {
                if (!double.IsFinite(record.AccessLatitude.Value) || !double.IsFinite(record.AccessLongitude.Value) ||
                    Math.Abs(record.AccessLatitude.Value) > 90 || Math.Abs(record.AccessLongitude.Value) > 180)
                    throw new ArgumentException("Tọa độ điểm tiếp cận legacy không hợp lệ.");
                var point = Entity("AccessPoint");
                kg.AccessPoints.Add(new() { EntityId = point.Id, Mode = record.AccessMode, Status = "documented" });
                if (root.TypeCode == "Place") Add("HAS_ACCESS_POINT", root, point, KgOntology.Context(), "$");
                else Add("SERVES_BRANCH", point, root, KgOntology.Context(("accessRole", "unspecified")), "$");
                Position(point, record.AccessLatitude, record.AccessLongitude, "$");
            }
            Add("LEGACY_KIND", root, null,
                KgOntology.Context(("classificationBasis", record.LegacyTable == "Properties" ? "legacy_table:Properties" : "legacy_record"), ("ruleVersion", record.LegacyTable == "Properties" ? "property-listing-v1" : "catalog-record-v1")),
                record.LegacyTable == "Properties" ? "$.Classification" : "$.Kind", scalarText: record.Kind,
                knowledgeClass: record.LegacyTable == "Properties" ? "derived" : "sourced");
            if (!string.IsNullOrWhiteSpace(record.Area)) Add("PLANNING_AREA_LABEL", root, null, KgOntology.Context(("ruleVersion", "legacy-v1")), "$.Area", scalarText: record.Area, assumption: true);
            if (record.SuggestedMinutes.HasValue) Add("SUGGESTED_VISIT_MINUTES", root, null,
                KgOntology.Context(("pace", "unspecified"), ("ruleVersion", "legacy-v1")), "$.SuggestedMinutes", scalarInteger: record.SuggestedMinutes, assumption: true);
            run.RecordsImported++;
        }
        foreach (var archive in input.Archives)
        {
            var (_, added) = Snapshot("internal:location-catalog", archive.Key, archive.Json);
            if (added) run.RecordsImported++; else run.RecordsUnchanged++;
        }
        run.Status = "completed"; run.CompletedAt = DateTime.UtcNow;
        await kg.SaveChangesAsync(ct);
        return new(true, preview, run.Id, run.RecordsImported, run.RecordsUnchanged);
    }
}
