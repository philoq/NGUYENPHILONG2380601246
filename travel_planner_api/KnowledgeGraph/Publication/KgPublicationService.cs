using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgPublishChoice(Guid CandidateId, string PreviewToken, string Kind, int? TargetId = null, bool ApproveTarget = false);
public sealed record KgPublishBatch(List<KgPublishChoice> Items, string Note);
public sealed record KgMatch(int Id, string Name, string Revision, double? DistanceMeters, bool SameName, bool CanLink,
    bool RequiresApproval, string Status, string[] Reasons, CatalogDraft ExistingDraft);
public sealed record KgPublicationPreview(Guid CandidateId, string Label, string ExternalId, string Token,
    CatalogDraft Draft, List<KgMatch> Matches, string[] Blockers, int? PublishedCatalogId, string? PublishedRevision);

// The immutable KG snapshot is the source of truth. Catalog audits are the publication ledger;
// no staged facts are modified and no inferred price, hours or entrance is published.
public sealed class KgPublicationService(KnowledgeGraphDbContext kg, TravelPlannerDbContext db, CatalogAccess access, IKgCatalogSynchronizer? synchronizer = null)
{
    private const string Action = "kg_publish_v1";
    private sealed record Receipt(Guid CandidateId, Guid SourceId, string ExternalId, Guid DocumentVersionId,
        string SourceRevision, string ParserVersion, Guid[] FactIds, Guid[] EvidenceIds, string Note, string Revision, CatalogDraft Draft);
    private IQueryable<LocationCatalogEntry> Entries() => db.LocationCatalogEntries.Include(e => e.Location).Include(e => e.Aliases);
    private async Task<List<(int EntryId, Receipt Receipt)>> Receipts(CancellationToken ct)
    {
        var rows = await db.LocationCatalogAudits.AsNoTracking().Where(a => a.Action == Action).OrderBy(a => a.Id).Take(2001).ToListAsync(ct);
        if (rows.Count > 2000) throw new InvalidOperationException("Vượt phạm vi thử nghiệm KG-3; cần chỉ mục liên kết nguồn trước khi mở rộng.");
        return rows.Select(a => (a.EntryId!.Value, JsonSerializer.Deserialize<Receipt>(a.After!)!)).ToList();
    }
    public async Task<List<KgPublicationPreview>> Preview(List<Guid> ids, CancellationToken ct)
    {
        access.RequireEditor();
        if (ids == null || ids.Count is < 1 or > 30 || ids.Distinct().Count() != ids.Count)
            throw new ArgumentException("Chọn từ 1 đến 30 bản ghi khác nhau.");
        var results = new List<KgPublicationPreview>();
        foreach (var id in ids) results.Add(await Build(id, ct));
        return results;
    }
    private async Task<KgPublicationPreview> Build(Guid id, CancellationToken ct)
    {
        var c = await kg.StagedEntities.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct)
            ?? throw new KeyNotFoundException("Không tìm thấy bản ghi nguồn.");
        var blockers = new List<string>();
        if (c.Status != "pending") blockers.Add("Bản ghi bị cách ly; cần xử lý mâu thuẫn nguồn trước.");
        if (await kg.StagedEntities.AnyAsync(e => e.SourceId == c.SourceId && e.ExternalId == c.ExternalId && e.CreatedAt > c.CreatedAt, ct))
            blockers.Add("Có bản trích xuất mới hơn; hãy chọn bản mới nhất.");
        var v = await kg.DocumentVersions.AsNoTracking().SingleAsync(e => e.Id == c.DocumentVersionId, ct);
        var p = await kg.Policies.AsNoTracking().SingleAsync(e => e.Id == v.PolicyId, ct);
        var source = await kg.Sources.AsNoTracking().SingleAsync(e => e.Id == c.SourceId, ct);
        if (source.SourceKey != WikidataClient.SourceKey || p.SourceId != c.SourceId || p.Status != "approved" ||
            !p.AllowDisplay || !p.AllowModelInference || p.ExpiresAt <= DateTime.UtcNow || v.FetchedAt == null)
            blockers.Add("Nguồn chưa đủ quyền công bố và sử dụng để gợi ý.");
        var facts = await kg.StagedFacts.AsNoTracking().Where(f => f.CandidateId == id).OrderBy(f => f.Id).ToListAsync(ct);
        foreach (var f in facts) WikidataParser.ValidateFact(f);
        var evidenceIds = facts.Select(f => f.EvidenceId).Distinct().ToArray();
        if (await kg.Evidence.CountAsync(e => evidenceIds.Contains(e.Id) && e.DocumentVersionId == c.DocumentVersionId, ct) != evidenceIds.Length)
            blockers.Add("Bằng chứng không khớp snapshot nguồn.");
        string Text(KgStagedFact f) { using var j = JsonDocument.Parse(f.ValueJson); return j.RootElement.GetProperty("text").GetString()!; }
        var names = facts.Where(f => f.FieldCode is "name" or "alias").OrderBy(f => f.Language == "vi" ? 0 : 1).Select(Text).ToArray();
        var addresses = facts.Where(f => f.FieldCode == "address").Select(Text).Distinct().ToArray();
        if (addresses.Length > 1) blockers.Add("Có nhiều địa chỉ; cần đối chiếu riêng trước khi duyệt.");
        var coords = facts.Where(f => f.FieldCode == "coordinate").ToArray();
        double? lat = null, lon = null;
        if (coords.Length == 1 && coords[0].Status == "pending")
        { using var j = JsonDocument.Parse(coords[0].ValueJson); lat = j.RootElement.GetProperty("latitude").GetDouble(); lon = j.RootElement.GetProperty("longitude").GetDouble(); }
        else blockers.Add("Cần đúng một tọa độ hợp lệ để đối chiếu địa điểm.");
        var draft = new CatalogDraft { Name = c.Label, City = "Đà Lạt", Address = addresses.FirstOrDefault() ?? "",
            Aliases = names.Where(n => LocationCatalogService.Key(n) != LocationCatalogService.Key(c.Label))
                .Where(n => !PlaceNameSearch.DinhOrdinal(n).HasValue || PlaceNameSearch.CompatibleOrdinal(c.Label, n))
                .DistinctBy(LocationCatalogService.Key).Take(20).ToArray(),
            Latitude = lat, Longitude = lon, SourceUrl = $"https://www.wikidata.org/w/index.php?title={c.ExternalId}&oldid={c.SourceRevision}",
            SourceReviewedOn = DateOnly.FromDateTime(DateTime.UtcNow), VerificationScope = "name_only", SeedKey = "kg:wikidata:" + c.ExternalId };
        var entries = await Entries().AsNoTracking().Where(e => e.CityKey == "dalat" || e.SeedKey == draft.SeedKey).OrderBy(e => e.Id).Take(2001).ToListAsync(ct);
        if (entries.Count > 2000) blockers.Add("Danh mục vượt giới hạn đối chiếu thử nghiệm.");
        var receipts = await Receipts(ct);
        var binding = receipts.LastOrDefault(r => r.Receipt.SourceId == c.SourceId && r.Receipt.ExternalId == c.ExternalId);
        var published = binding.Receipt == null ? entries.FirstOrDefault(e => e.SeedKey == draft.SeedKey) : entries.FirstOrDefault(e => e.Id == binding.EntryId);
        if (binding.Receipt != null && published == null) blockers.Add("Liên kết nguồn đã tồn tại nhưng không tìm thấy danh mục; cần kiểm tra riêng.");
        var matches = new List<KgMatch>();
        foreach (var e in entries)
        {
            var same = NamesEqual(c.Label, names, e.Location.Name, e.Aliases.Select(a => a.Name));
            var distance = lat.HasValue && e.Location.Latitude.HasValue && e.Location.Longitude.HasValue
                ? Distance(lat.Value, lon!.Value, e.Location.Latitude.Value, e.Location.Longitude.Value) : (double?)null;
            if (same || distance <= 150 || e.Id == published?.Id)
            {
                var reasons = new List<string>();
                if (!same) reasons.Add("Tên hoặc số thứ tự không khớp; không xác nhận cùng địa điểm.");
                if (!distance.HasValue) reasons.Add("Thiếu tọa độ ở bản nguồn hoặc hồ sơ danh mục để đối chiếu.");
                else if (distance > 300) reasons.Add($"Hai vị trí cách khoảng {Math.Round(distance.Value)} m, vượt ngưỡng đối chiếu 300 m.");
                if (!e.IsActive) reasons.Add("Hồ sơ danh mục đang ngừng hoạt động.");
                if (e.Status is not ("pending" or "approved")) reasons.Add("Hồ sơ đã từ chối hoặc lưu trữ; cần xem xét khôi phục riêng.");
                try { LocationCatalogService.Validate(LocationCatalogService.Draft(e)); }
                catch (ArgumentException ex) { reasons.Add("Hồ sơ danh mục chưa hợp lệ: " + ex.Message); }
                matches.Add(new(e.Id, e.Location.Name, e.Revision, distance, same, reasons.Count == 0, e.Status == "pending",
                    e.Status, reasons.ToArray(), LocationCatalogService.Draft(e)));
            }
        }
        var token = KgOntology.Hash(JsonSerializer.Serialize(new { c.Id, c.SourceRevision, c.ParserVersion, v.ContentHash,
            Policy = p, Draft = draft, Matches = matches, Blockers = blockers, PublishedId = published?.Id, PublishedRevision = published?.Revision }));
        return new(c.Id, c.Label, c.ExternalId, token, draft, matches, blockers.ToArray(), published?.Id, published?.Revision);
    }
    public static bool NamesEqual(string left, IEnumerable<string> aliases, string right, IEnumerable<string> otherAliases)
    {
        var a = PlaceNameSearch.DinhOrdinal(left); var b = PlaceNameSearch.DinhOrdinal(right);
        if (a.HasValue && b.HasValue && a != b) return false;
        return aliases.Append(left).Any(n => otherAliases.Append(right).Any(m => PlaceNameSearch.Matches(n, m, true)));
    }
    private static double Distance(double a, double b, double c, double d)
    {
        var x = (c - a) * Math.PI / 180; var y = (d - b) * Math.PI / 180;
        return 6371000 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(Math.Pow(Math.Sin(x / 2), 2) + Math.Cos(a * Math.PI / 180) * Math.Cos(c * Math.PI / 180) * Math.Pow(Math.Sin(y / 2), 2), 0, 1)));
    }
    public async Task<object> Publish(KgPublishBatch request, CancellationToken ct,
        Func<CancellationToken,Task>? validateDecision=null,string? decisionReceipt=null,bool synchronize=true)
    {
        access.RequireEditor();
        if (request.Items == null || request.Items.Count is < 1 or > 30 || request.Items.Select(i => i.CandidateId).Distinct().Count() != request.Items.Count ||
            string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 1000) throw new ArgumentException("Chọn 1–30 mục và ghi chú đối chiếu tối đa 1000 ký tự.");
        var items = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            db.ChangeTracker.Clear();
            await using var tx = db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct)
                : await db.Database.BeginTransactionAsync(ct);
            if (db.Database.IsSqlServer()) await db.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:Publish',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Publication busy.',1;", ct);
            // Controlled KG-6 batches lock source/policy reads in the same serializable SQL transaction as catalog writes.
            var shared=validateDecision!=null && db.Database.IsSqlServer() && kg.Database.IsSqlServer();
            var original=shared?kg.Database.GetConnectionString():null;
            try
            {
            if(shared){kg.Database.SetDbConnection(db.Database.GetDbConnection(),false);await kg.Database.UseTransactionAsync(tx.GetDbTransaction(),ct);}
            if(validateDecision!=null)await validateDecision(ct);
            var results = new List<object>();
            // Re-preview each item inside the transaction: earlier items in this batch also participate in duplicate checks.
            foreach (var choice in request.Items)
            {
                var preview = await Build(choice.CandidateId, ct);
                if (preview.PublishedCatalogId.HasValue)
                { results.Add(new { choice.CandidateId, CatalogId = preview.PublishedCatalogId.Value, Status = "already_linked" }); continue; }
                if (preview.Token != choice.PreviewToken) throw new DbUpdateConcurrencyException("Dữ liệu đối chiếu đã đổi; tải lại bản xem trước.");
                if (preview.Blockers.Length > 0) throw new InvalidOperationException(string.Join(" ", preview.Blockers));
                LocationCatalogEntry entry; string? before = null;
                if (choice.TargetId.HasValue)
                {
                    if (!preview.Matches.Any(m => m.Id == choice.TargetId && m.CanLink)) throw new ArgumentException("Chỉ liên kết khi tên phù hợp và tọa độ cách nhau tối đa 300m; mục mâu thuẫn cần kiểm tra riêng.");
                    entry = await Entries().SingleAsync(e => e.Id == choice.TargetId, ct);
                    if (entry.Revision != preview.Matches.Single(m => m.Id == entry.Id).Revision)
                        throw new DbUpdateConcurrencyException("Hồ sơ đối chiếu đã thay đổi.");
                    before = JsonSerializer.Serialize(new { entry.Revision, entry.Status, Draft = LocationCatalogService.Draft(entry) });
                    if (entry.Status == "pending")
                    {
                        if (!choice.ApproveTarget) throw new ArgumentException("Hồ sơ đang chờ duyệt. Cần chọn Duyệt và liên kết để xác nhận cùng một lần.");
                        LocationCatalogService.Validate(LocationCatalogService.Draft(entry));
                        entry.Status = "approved"; entry.ApprovedBy = access.UserId; entry.ApprovedAt = DateTime.UtcNow;
                        db.LocationCatalogAudits.Add(new() { EntryId = entry.Id, ActorId = access.UserId, Action = "kg_approve_target_v1", Before = before,
                            After = JsonSerializer.Serialize(new { choice.CandidateId, request.Note, entry.Status, Draft = LocationCatalogService.Draft(entry) }), CreatedAt = DateTime.UtcNow });
                    }
                    // Link evidence only. Never replace a reviewed name/address/coordinate silently.
                }
                else
                {
                    if (preview.Matches.Count > 0) throw new InvalidOperationException("Có địa điểm có thể trùng; cần đối chiếu riêng, không tự tạo thêm.");
                    preview.Draft.Kind = choice.Kind; LocationCatalogService.Validate(preview.Draft);
                    entry = new() { Location = new Location { CreatedAt = DateTime.UtcNow } };
                    LocationCatalogService.Apply(entry, preview.Draft); entry.Status = "approved"; entry.ApprovedBy = access.UserId; entry.ApprovedAt = DateTime.UtcNow;
                    db.LocationCatalogEntries.Add(entry);
                }
                entry.Revision = Guid.NewGuid().ToString("N"); entry.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                var c = await kg.StagedEntities.AsNoTracking().SingleAsync(e => e.Id == choice.CandidateId, ct);
                var facts = await kg.StagedFacts.AsNoTracking().Where(e => e.CandidateId == c.Id).OrderBy(e => e.Id).ToListAsync(ct);
                var receipt = new Receipt(c.Id, c.SourceId, c.ExternalId, c.DocumentVersionId, c.SourceRevision, c.ParserVersion,
                    facts.Select(f => f.Id).ToArray(), facts.Select(f => f.EvidenceId).Distinct().ToArray(), request.Note.Trim(), entry.Revision, LocationCatalogService.Draft(entry));
                db.LocationCatalogAudits.Add(new() { EntryId = entry.Id, ActorId = access.UserId, Action = Action, Before = before,
                    After = JsonSerializer.Serialize(receipt), CreatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync(ct); results.Add(new { choice.CandidateId, CatalogId = entry.Id, Status = "published" });
            }
            if(decisionReceipt!=null)
            {
                var first=JsonSerializer.SerializeToElement(results[0]).GetProperty("CatalogId").GetInt32();
                db.LocationCatalogAudits.Add(new(){EntryId=first,ActorId=access.UserId,Action="kg63_batch_v1",CreatedAt=DateTime.UtcNow,
                    After=JsonSerializer.Serialize(new{Decision=JsonSerializer.Deserialize<JsonElement>(decisionReceipt),Items=results})});
                await db.SaveChangesAsync(ct);
            }
            await tx.CommitAsync(ct); return results;
            }
            finally
            {
                if(shared){await kg.Database.UseTransactionAsync(null,CancellationToken.None);kg.Database.SetDbConnection(new Microsoft.Data.SqlClient.SqlConnection(original!),true);}
            }
        });
        return new { Items = items, Sync = !synchronize || synchronizer == null ? null : await synchronizer.Sync(ct) };
    }
}
