using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgImportRequest(bool Commit = false, string? PreviewHash = null);
public sealed record KgBridgePreview(string ContractVersion, string PreviewHash, int CatalogEntries, int Properties,
    int CatalogAuditRecords, int CatalogProposals, int UncataloguedLocations, int NewEntities, int UpdatedEntities,
    int UnchangedEntities, IReadOnlyList<string> Conflicts);
public sealed record KgBridgeResult(bool Committed, KgBridgePreview Preview, Guid? RunId, int ImportedRecords, int UnchangedRecords);

public sealed partial class KnowledgeGraphService(KnowledgeGraphDbContext kg, TravelPlannerDbContext legacy, CatalogAccess access, KgOntology ontology)
{
    private sealed record BridgeRecord(string OriginKey, string LegacyTable, int LegacyId, int? LocationId, string Type,
        string Kind, string Name, string? Address, string? HouseNumber, string? Street, string[] Aliases,
        double? Latitude, double? Longitude, double? AccessLatitude, double? AccessLongitude, string? AccessMode,
        string? ReferenceUrl, DateOnly? ReviewedOn, string Status, bool IsActive, string VerificationScope,
        int? ApprovedBy, DateTime? ApprovedAt, string Area, int? SuggestedMinutes, string Json)
    { public string Revision => KgOntology.Hash(Json); }
    private sealed record ArchiveRecord(string Key, string Json);
    private sealed record BridgeInput(List<BridgeRecord> Records, List<ArchiveRecord> Archives, int AuditCount, int ProposalCount, int UncataloguedLocations);

    public async Task InitializeContract(CancellationToken ct)
        => await RegisterContract(ontology, ct);

    public async Task InitializeOperationalContract(CancellationToken ct)
        => await RegisterContract(KgOntology.Operations, ct);

    public async Task InitializePricingContract(CancellationToken ct)
        => await RegisterContract(KgOntology.Pricing, ct);

    private async Task RegisterContract(KgOntology ontology, CancellationToken ct)
    {
        access.RequireEditor();
        var current = await kg.Contracts.FindAsync(new object[] { ontology.Version }, ct);
        if (current != null)
        {
            if (current.ContentHash != ontology.ContentHash) throw new InvalidOperationException("Nội dung ontology đã đổi nhưng chưa tăng version. Không ghi đè hợp đồng đã đăng ký.");
            return;
        }
        kg.Contracts.Add(new() { Version = ontology.Version, ContentHash = ontology.ContentHash, RegisteredAt = DateTime.UtcNow });
        foreach (var (code, node) in ontology.Nodes)
            kg.EntityTypes.Add(new() { Code = code, ContractVersion = ontology.Version, Group = node.GetProperty("group").GetString()!,
                Visibility = node.GetProperty("visibility").GetString()!, IsImplemented = ontology.ImplementedTypes.Contains(code),
                RequiredPropertiesJson = node.GetProperty("requiredProperties").GetRawText() });
        foreach (var (code, relation) in ontology.Relations)
        {
            var cardinality = relation.GetProperty("cardinality");
            kg.Predicates.Add(new() { Code = code, ContractVersion = ontology.Version, IsImplemented = ontology.ImplementedRelations.Contains(code),
                DomainJson = relation.GetProperty("from").GetRawText(), RangeJson = relation.GetProperty("to").GetRawText(),
                ContextKeysJson = relation.GetProperty("contextKeys").GetRawText(), OutMin = cardinality.GetProperty("outMin").GetInt32(),
                OutMax = cardinality.GetProperty("outMax").ValueKind == JsonValueKind.Null ? null : cardinality.GetProperty("outMax").GetInt32() });
        }
        foreach (var (code, scalar) in ontology.Scalars)
            kg.Predicates.Add(new() { Code = code, ContractVersion = ontology.Version, IsImplemented = true,
                ValueKind = scalar.GetProperty("valueKind").GetString()!, DomainJson = scalar.GetProperty("from").GetRawText(),
                ContextKeysJson = scalar.GetProperty("contextKeys").GetRawText(), OutMax = scalar.GetProperty("outMax").GetInt32(),
                UnitCode = scalar.GetProperty("unitCode").GetString() });
        await kg.SaveChangesAsync(ct);
    }

    public async Task<object> Status(CancellationToken ct)
    {
        access.RequireEditor();
        if (kg.Database.IsRelational() && (await kg.Database.GetPendingMigrationsAsync(ct)).Any())
            return new { Ready = false, ContractVersion = ontology.Version, Message = "Chưa nâng cấp schema kho tri thức." };
        return new { Ready = await kg.Contracts.AnyAsync(c => c.Version == ontology.Version && c.ContentHash == ontology.ContentHash, ct),
            OperationalContractVersion = KgOntology.Operations.Version,
            PricingContractVersion = KgOntology.Pricing.Version,
            PricingContractReady = await kg.Contracts.AnyAsync(c=>c.Version==KgOntology.Pricing.Version && c.ContentHash==KgOntology.Pricing.ContentHash,ct),
            OperationalContractReady = await kg.Contracts.AnyAsync(c => c.Version == KgOntology.Operations.Version && c.ContentHash == KgOntology.Operations.ContentHash, ct),
            ContractVersion = ontology.Version, NodeTypes = ontology.Nodes.Count, RelationshipTypes = ontology.Relations.Count,
            ScalarPredicates = ontology.Scalars.Count, Entities = await kg.Entities.CountAsync(ct), Bindings = await kg.LegacyBindings.CountAsync(ct),
            Assertions = await kg.Assertions.CountAsync(ct), CurrentAssertions = await kg.Assertions.CountAsync(a => a.RecordedTo == null, ct),
            Sources = await kg.Sources.CountAsync(ct), Documents = await kg.Documents.CountAsync(ct), EvidenceFragments = await kg.Evidence.CountAsync(ct),
            PublicationEnabled = false, CatalogPublicationAvailable = true, IngestionAvailable = true };
    }

    private async Task<BridgeInput> ReadInput(CancellationToken ct)
    {
        var entries = await legacy.LocationCatalogEntries.AsNoTracking().Include(e => e.Location).Include(e => e.Aliases).OrderBy(e => e.Id).Take(1001).ToListAsync(ct);
        var properties = await legacy.Properties.AsNoTracking().OrderBy(p => p.PropertyId).Take(1001).ToListAsync(ct);
        var audits = await legacy.LocationCatalogAudits.AsNoTracking().OrderBy(a => a.Id).Take(10001).ToListAsync(ct);
        var proposals = await legacy.LocationCatalogProposals.AsNoTracking().OrderBy(a => a.Id).Take(10001).ToListAsync(ct);
        if (entries.Count > 1000 || properties.Count > 1000 || audits.Count > 10000 || proposals.Count > 10000)
            throw new InvalidOperationException("Vượt phạm vi bridge KG-1; cần chuyển sang nhập theo checkpoint, không cắt bỏ dữ liệu âm thầm.");
        var records = entries.Select(e => new BridgeRecord($"catalog:{e.Id}", "LocationCatalogEntries", e.Id, e.LocationId,
            e.Kind is "cafe" or "restaurant" or "hotel" ? "BusinessBranch" : "Place", e.Kind, e.Location.Name, e.Location.Address,
            e.HouseNumber, e.Street, e.Aliases.OrderBy(a => a.Id).Select(a => a.Name).ToArray(), e.Location.Latitude, e.Location.Longitude,
            e.AccessLatitude, e.AccessLongitude, e.AccessVehicle, e.SourceUrl, e.SourceReviewedOn, e.Status, e.IsActive, e.VerificationScope,
            e.ApprovedBy, e.ApprovedAt, e.Area, e.SuggestedMinutes, JsonSerializer.Serialize(new {
                e.Id, e.LocationId, e.Kind, e.City, e.CityKey, e.Area, e.SuggestedMinutes, e.HouseNumber, e.Street, e.SeedKey,
                e.Status, e.IsActive, e.VerificationScope, e.SourceUrl, e.SourceReviewedOn, e.CoordinateStatus,
                e.AccessLatitude, e.AccessLongitude, e.AccessVehicle, e.AccessSourceUrl, e.AccessReviewedOn,
                e.ApprovedBy, e.ApprovedAt, e.UpdatedAt, e.Revision,
                Location = new { e.Location.Name, e.Location.Address, e.Location.Latitude, e.Location.Longitude },
                Aliases = e.Aliases.OrderBy(a => a.Id).Select(a => new { a.Id, a.Name, a.NormalizedName }) }))).ToList();
        records.AddRange(properties.Select(p => new BridgeRecord($"property:{p.PropertyId}", "Properties", p.PropertyId, null,
            "BusinessBranch", "lodging", p.Name, p.Address, null, null, Array.Empty<string>(), (double)p.Latitude, (double)p.Longitude,
            null, null, null, null, null, "unreviewed", p.IsActive, "none", null, null, "", null,
            // Owner, guests, bookings and payments are deliberately not copied into this snapshot.
            JsonSerializer.Serialize(new { p.PropertyId, p.Name, p.Address, p.Latitude, p.Longitude, p.PropertyType, p.IsActive,
                Classification = new { Kind = "lodging", Basis = "legacy_table:Properties", RuleVersion = "property-listing-v1" },
                LegacyOnly = new { p.PricePerNight, p.CheckInTime, p.CheckOutTime, p.MaxGuests, p.TotalRooms },
                Warning = "Listing metadata, not verified operating status, a live quote, room availability or hotel policy." }))));
        var archives = audits.Select(a => new ArchiveRecord($"catalog-audit:{a.Id}", JsonSerializer.Serialize(a))).ToList();
        archives.AddRange(proposals.Select(p => new ArchiveRecord($"catalog-proposal:{p.Id}", JsonSerializer.Serialize(p))));
        return new(records, archives, audits.Count, proposals.Count,
            await legacy.Locations.CountAsync(ct) - entries.Select(e => e.LocationId).Distinct().Count());
    }

    private async Task<KgBridgePreview> BuildPreview(BridgeInput input, CancellationToken ct)
    {
        var bindings = await kg.LegacyBindings.AsNoTracking().ToListAsync(ct);
        var entityTypes = await kg.Entities.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.TypeCode, ct);
        var conflicts = new List<string>(); var added = 0; var changed = 0; var same = 0;
        foreach (var record in input.Records)
        {
            var binding = bindings.SingleOrDefault(b => b.LegacyTable == record.LegacyTable && b.LegacyId == record.LegacyId);
            if (record.Kind is not ("attraction" or "transport" or "cafe" or "restaurant" or "hotel" or "lodging")) conflicts.Add($"{record.OriginKey}: loại chưa được phân loại.");
            if (binding == null) added++;
            else if (entityTypes[binding.EntityId] != record.Type) conflicts.Add($"{record.OriginKey}: đổi loại thực thể; cần kiểm tra danh tính, chưa tự thay mapping.");
            else if (binding.OriginRevision == record.Revision) same++; else changed++;
        }
        var digest = KgOntology.Hash(string.Join("\n", new[] { ontology.ContentHash }
            .Concat(input.Records.Select(r => r.OriginKey + ":" + r.Revision))
            .Concat(input.Archives.Select(r => r.Key + ":" + KgOntology.Hash(r.Json)))));
        return new(ontology.Version, digest, input.Records.Count(r => r.LegacyTable == "LocationCatalogEntries"),
            input.Records.Count(r => r.LegacyTable == "Properties"), input.AuditCount, input.ProposalCount, input.UncataloguedLocations, added, changed, same, conflicts);
    }

    public async Task<KgBridgeResult> Import(KgImportRequest request, CancellationToken ct)
    {
        access.RequireEditor();
        var input = await ReadInput(ct); var preview = await BuildPreview(input, ct);
        if (!request.Commit) return new(false, preview, null, 0, 0);
        if (request.PreviewHash != preview.PreviewHash) throw new InvalidOperationException("Cần xem trước dữ liệu hiện tại trước khi nhập; hãy tải lại bản xem trước.");
        if (preview.Conflicts.Count != 0) throw new InvalidOperationException(string.Join(" ", preview.Conflicts));
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            kg.ChangeTracker.Clear();
            await using var transaction = await kg.Database.BeginTransactionAsync(ct);
            if (kg.Database.IsSqlServer())
                await kg.Database.ExecuteSqlRawAsync("DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'TravelPlanner:KG:LegacyBridge', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=10000; IF @result < 0 THROW 51000, 'KG bridge is busy; retry later.', 1;", ct);
            var latestInput = await ReadInput(ct);
            var latestPreview = await BuildPreview(latestInput, ct);
            if (latestPreview.PreviewHash != request.PreviewHash || latestPreview.Conflicts.Count != 0)
                throw new InvalidOperationException("Dữ liệu hoặc mapping đã thay đổi; xem trước lại trước khi nhập.");
            await InitializeContract(ct);
            var result = await ImportCore(latestInput, latestPreview, ct);
            await transaction.CommitAsync(ct); return result;
        });
    }
}
