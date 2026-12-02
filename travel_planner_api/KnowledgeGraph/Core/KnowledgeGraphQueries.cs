using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphService
{
    public async Task<object> Search(string? query, int limit, CancellationToken ct)
    {
        access.RequireEditor();
        if (query?.Length > 200) throw new ArgumentException("Tìm tối đa 200 ký tự.");
        var roots = kg.Entities.AsNoTracking().Where(e => e.TypeCode == "Place" || e.TypeCode == "BusinessBranch");
        var numbered = !string.IsNullOrWhiteSpace(query) && PlaceNameSearch.DinhOrdinal(query).HasValue;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var variants = PlaceNameSearch.LookupKeys(query);
            var key = numbered ? "dinh" : variants.FirstOrDefault() ?? "";
            if (key.Length < 2) return Array.Empty<object>();
            roots = roots.Where(e => kg.Assertions.Any(a => a.SubjectId == e.Id && a.RecordedTo == null && a.PredicateCode == "NAMED_AS" &&
                kg.Names.Any(n => n.EntityId == a.ObjectId && n.NormalizedText.Contains(key))));
        }
        var found = await roots.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).Take(numbered ? 300 : Math.Clamp(limit, 1, 100)).ToListAsync(ct);
        var ids = found.Select(e => e.Id).ToArray();
        var names = await (from a in kg.Assertions.AsNoTracking() join n in kg.Names.AsNoTracking() on a.ObjectId equals n.EntityId
            where ids.Contains(a.SubjectId) && a.RecordedTo == null && a.PredicateCode == "NAMED_AS"
            select new { a.SubjectId, n.Text, n.NameKind }).ToListAsync(ct);
        var bindings = await kg.LegacyBindings.AsNoTracking().Where(b => ids.Contains(b.EntityId)).ToListAsync(ct);
        return found.Select(e => new { Entity = e, Name = names.FirstOrDefault(n => n.SubjectId == e.Id && n.NameKind == "primary")?.Text,
                Rank = numbered ? PlaceNameSearch.Rank(query!, names.FirstOrDefault(n => n.SubjectId == e.Id && n.NameKind == "primary")?.Text ?? "",
                    names.Where(n => n.SubjectId == e.Id).Select(n => n.Text)) : 0 })
            .Where(row => row.Rank.HasValue).OrderBy(row => row.Rank).Take(Math.Clamp(limit, 1, 100))
            .Select(row => new { row.Entity.Id, row.Entity.TypeCode, row.Entity.Visibility, row.Entity.Lifecycle, row.Name,
                LegacyBindings = bindings.Where(b => b.EntityId == row.Entity.Id).Select(b => new { b.LegacyTable, b.LegacyId, b.ClassificationBasis }) });
    }

    public async Task<object> Detail(Guid id, CancellationToken ct)
    {
        access.RequireEditor();
        var entity = await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new KeyNotFoundException("Không tìm thấy thực thể.");
        var assertions = await kg.Assertions.AsNoTracking().Where(a => a.SubjectId == id || a.ObjectId == id).OrderByDescending(a => a.RecordedAt).Take(500).ToListAsync(ct);
        var accessIds = assertions.Where(a => a.SubjectId == id && a.PredicateCode == "HAS_ACCESS_POINT" && a.RecordedTo == null && a.ObjectId.HasValue).Select(a => a.ObjectId!.Value).ToArray();
        var related = await kg.Assertions.AsNoTracking().Where(a => accessIds.Contains(a.SubjectId) && a.RecordedTo == null).ToListAsync(ct);
        assertions = assertions.Concat(related).DistinctBy(a => a.Id).ToList();
        var assertionIds = assertions.Select(a => a.Id).ToArray();
        var refs = await (from link in kg.AssertionEvidence.AsNoTracking()
            join evidence in kg.Evidence.AsNoTracking() on link.EvidenceId equals evidence.Id
            join version in kg.DocumentVersions.AsNoTracking() on evidence.DocumentVersionId equals version.Id
            join document in kg.Documents.AsNoTracking() on version.DocumentId equals document.Id
            where assertionIds.Contains(link.AssertionId)
            select new { link.AssertionId, link.Relation, EvidenceId = evidence.Id, evidence.Basis, evidence.Locator,
                VersionId = version.Id, version.ContentHash, version.CaptureKind, version.RecordedAt, version.FetchedAt,
                version.LegacyReviewedOn, version.RetentionDeadline, document.CanonicalUrl, version.ReferenceUrl,
                ReviewNoteJson = evidence.Basis == "manual_source_review" && (version.RetentionDeadline==null || version.RetentionDeadline>DateTime.UtcNow) ? version.ContentJson : null }).ToListAsync(ct);
        var targetIds = assertions.Where(a => a.ObjectId.HasValue).Select(a => a.ObjectId!.Value).Append(id).Distinct().ToArray();
        return new { Entity = entity, LegacyBindings = await kg.LegacyBindings.AsNoTracking().Where(b => b.EntityId == id).ToListAsync(ct),
            Names = await kg.Names.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
            Addresses = await kg.Addresses.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
            Positions = await kg.Positions.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
            AccessPoints = await kg.AccessPoints.AsNoTracking().Where(n => accessIds.Contains(n.EntityId)).ToListAsync(ct),
            Operations = new {
                Schedules = await kg.OpeningSchedules.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Exceptions = await kg.ScheduleExceptions.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Windows = await kg.OpeningWindows.AsNoTracking().Where(n => targetIds.Contains(n.OwnerEntityId)).ToListAsync(ct),
                Prices = await kg.PriceOffers.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Admission = await kg.AdmissionPolicies.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Eligibility = await kg.EligibilityRules.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Statuses = await kg.OperationalStatuses.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Modes = await kg.TravelModes.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct),
                Routes = await kg.RouteEstimates.AsNoTracking().Where(n => targetIds.Contains(n.EntityId)).ToListAsync(ct)
            },
            Assertions = assertions.Select(a => new { Assertion = a, Evidence = refs.Where(r => r.AssertionId == a.Id).ToList() }),
            ReviewDecisions = await kg.ReviewDecisions.AsNoTracking().Where(r => assertionIds.Contains(r.AssertionId)).ToListAsync(ct),
            Warning = "Bằng chứng legacy_record chỉ xác nhận dữ liệu đã nhập từ bản ghi nội bộ. Dữ liệu thu thập trực tiếp được xem riêng trong hàng chờ KG-2; chưa công bố fact cho AI." };
    }
    public async Task<object> LegacyDetail(string table, int id, CancellationToken ct)
    {
        access.RequireEditor();
        if (table is not ("Locations" or "LocationCatalogEntries" or "Properties") || id <= 0) throw new ArgumentException("Khóa legacy không hợp lệ.");
        var binding = await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b => b.LegacyTable == table && b.LegacyId == id, ct)
            ?? throw new KeyNotFoundException("Bản ghi này chưa được ánh xạ sang đồ thị.");
        return await Detail(binding.EntityId, ct);
    }
}
