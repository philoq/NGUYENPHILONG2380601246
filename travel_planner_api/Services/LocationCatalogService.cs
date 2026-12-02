using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

public sealed class LocationCatalogService(TravelPlannerDbContext db, CatalogAccess access, IKgCatalogSynchronizer? synchronizer = null, KgApprovedPlaceFields? supplements = null,KgAddressDiscovery? addressProposals=null)
{
    public static string Key(string? text)
    {
        var value = Regex.Replace((text ?? "").ToLowerInvariant(), @"\b3\s*/\s*4\b", "3 thang 4")
            .Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        return new string(value.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray()).Replace("bathangtu", "3thang4");
    }
    private static bool Https(string? url) => url?.Length <= 1000 && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https";
    private static bool Coordinates(double? lat, double? lon) => lat.HasValue == lon.HasValue &&
        (!lat.HasValue || double.IsFinite(lat.Value) && double.IsFinite(lon!.Value) && Math.Abs(lat.Value) <= 90 && Math.Abs(lon.Value) <= 180);
    public static void Validate(CatalogDraft d)
    {
        if (d == null || string.IsNullOrWhiteSpace(d.Name) || d.Name.Trim().Length > 255 || d.Address?.Length > 500 ||
            string.IsNullOrWhiteSpace(d.City) || d.City.Length > 100 || d.Area?.Length > 200 ||
            d.Kind is not ("attraction" or "restaurant" or "cafe" or "hotel" or "transport") ||
            d.SuggestedMinutes is < 5 or > 720 || d.HouseNumber?.Length > 40 || d.Street?.Length > 200 ||
            d.SeedKey?.Length > 100 || d.Aliases == null || d.Aliases.Length > 20 || d.Aliases.Any(a => string.IsNullOrWhiteSpace(a) || a.Length > 255))
            throw new ArgumentException("Tên, địa chỉ, loại địa điểm hoặc danh sách tên thay thế không hợp lệ.");
        if (d.AttractionType != null && (d.Kind != "attraction" ||
            d.AttractionType is not ("public_space" or "museum_palace" or "religious_site" or "managed_attraction")))
            throw new ArgumentException("Loại tham quan chi tiết không hợp lệ.");
        if (!Https(d.SourceUrl) || d.SourceReviewedOn == null || d.SourceReviewedOn > DateOnly.FromDateTime(DateTime.UtcNow) ||
            d.VerificationScope is not ("name_only" or "name_address") || !Coordinates(d.Latitude, d.Longitude) ||
            !Coordinates(d.AccessLatitude, d.AccessLongitude)) throw new ArgumentException("Cần nguồn HTTPS, ngày đối chiếu hợp lệ và cặp tọa độ đúng định dạng.");
        if (Key(d.Name).Length < 2 || d.VerificationScope == "name_address" && string.IsNullOrWhiteSpace(d.Address))
            throw new ArgumentException("Cần tên có nghĩa và địa chỉ nếu chọn phạm vi tên/địa chỉ.");
        if (d.AccessLatitude.HasValue && (!Https(d.AccessSourceUrl) || d.AccessReviewedOn == null ||
            d.AccessReviewedOn > DateOnly.FromDateTime(DateTime.UtcNow) || d.AccessVehicle is not ("car" or "motorbike" or "foot")))
            throw new ArgumentException("Điểm tiếp cận cần nguồn, ngày xác minh và phương tiện phù hợp.");
    }

    internal static CatalogDraft Draft(LocationCatalogEntry e) => new()
    {
        Name = e.Location.Name, Address = e.Location.Address ?? "", City = e.City, Kind = e.Kind, AttractionType = e.AttractionType, Area = e.Area,
        SuggestedMinutes = e.SuggestedMinutes, HouseNumber = e.HouseNumber, Street = e.Street,
        Aliases = e.Aliases.Select(a => a.Name).ToArray(), SourceUrl = e.SourceUrl, SourceReviewedOn = e.SourceReviewedOn,
        VerificationScope = e.VerificationScope, Latitude = e.Location.Latitude, Longitude = e.Location.Longitude,
        AccessLatitude = e.AccessLatitude, AccessLongitude = e.AccessLongitude, AccessSourceUrl = e.AccessSourceUrl,
        AccessReviewedOn = e.AccessReviewedOn, AccessVehicle = e.AccessVehicle, SeedKey = e.SeedKey
    };
    internal static void Apply(LocationCatalogEntry e, CatalogDraft d)
    {
        e.Location.Name = d.Name.Trim(); e.Location.Address = d.Address?.Trim();
        e.Location.Latitude = d.Latitude; e.Location.Longitude = d.Longitude;
        e.City = d.City.Trim(); e.CityKey = Key(d.City); e.Kind = d.Kind; e.Area = d.Area ?? "";
        e.AttractionType = d.AttractionType;
        e.SuggestedMinutes = d.SuggestedMinutes; e.HouseNumber = d.HouseNumber?.Trim(); e.Street = d.Street?.Trim();
        e.NormalizedName = Key(d.Name); e.SourceUrl = d.SourceUrl; e.SourceReviewedOn = d.SourceReviewedOn;
        e.VerificationScope = d.VerificationScope; e.AccessLatitude = d.AccessLatitude; e.AccessLongitude = d.AccessLongitude;
        e.AccessSourceUrl = d.AccessSourceUrl; e.AccessReviewedOn = d.AccessReviewedOn; e.AccessVehicle = d.AccessVehicle;
        e.SeedKey = string.IsNullOrWhiteSpace(d.SeedKey) ? "local:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(Key(d.Name) + "|" + Key(d.Address) + "|" + Key(d.City)))) : d.SeedKey.Trim();
        e.CoordinateStatus = d.AccessLatitude.HasValue ? "access_documented" : "unverified";
        e.Aliases = d.Aliases.DistinctBy(Key).Where(a => Key(a) != e.NormalizedName)
            .Select(a => new LocationCatalogAlias { Name = a.Trim(), NormalizedName = Key(a) }).ToList();
        e.SearchText = string.Join(" ", new[] { Key(d.Name), Key(d.Address), Key(d.City), Key(d.Area), Key(d.HouseNumber), Key(d.Street) }.Concat(e.Aliases.Select(a => a.NormalizedName)));
        if (e.SearchText.Length > 4000) throw new ArgumentException("Thông tin tìm kiếm quá dài.");
        e.Status = "pending"; e.IsActive = true; e.ApprovedBy = null; e.ApprovedAt = null;
        e.UpdatedAt = DateTime.UtcNow; e.Revision = Guid.NewGuid().ToString("N");
    }
    private IQueryable<LocationCatalogEntry> Full() => db.LocationCatalogEntries.Include(e => e.Location).Include(e => e.Aliases);
    private async Task<LocationCatalogEntry> Find(int id, CancellationToken ct) => await Full().SingleOrDefaultAsync(e => e.Id == id, ct)
        ?? throw new KeyNotFoundException("Không tìm thấy hồ sơ danh mục.");
    private void Audit(LocationCatalogEntry e, string action, string? before = null)
        => db.LocationCatalogAudits.Add(new() { EntryId = e.Id, ActorId = access.UserId, Action = action, Before = before,
            After = JsonSerializer.Serialize(new { e.Status, e.IsActive, Draft = Draft(e) }), CreatedAt = DateTime.UtcNow });
    private static object View(LocationCatalogEntry e, KgCatalogSyncResult? sync = null) => new { e.Id, e.LocationId, e.Status, e.IsActive, e.Revision,
        e.ApprovedBy, e.ApprovedAt, e.UpdatedAt, e.CoordinateStatus, Draft = Draft(e), Sync = sync,
        ReviewEvidence = DanangCatalogReview.ForEntry(e) };

    public async Task<List<CatalogSearchResult>> Search(string query, string? city, int limit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return new();
        if (query.Trim().Length is < 2 or > 200) throw new ArgumentException("Nhập từ 2 đến 200 ký tự để tìm địa điểm.");
        limit = Math.Clamp(limit, 1, 20);
        var key = Key(query);
        if (key.Length < 2) return new();
        var filtered = Full().AsNoTracking().Where(e => e.Status == "approved" && e.IsActive);
        if (!string.IsNullOrWhiteSpace(city)) { var cityKey = Key(city); filtered = filtered.Where(e => e.CityKey == cityKey); }
        // Limit work before ranking; city/status indexes constrain the initial catalog.
        var addressQuery = Regex.IsMatch(query.Trim(), @"^\d");
        var numberedName = !addressQuery && PlaceNameSearch.DinhOrdinal(query).HasValue;
        var queryWords = (addressQuery ? query.Split(',')[0] : query).ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        queryWords = new string(queryWords.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        queryWords = Regex.Replace(queryWords, @"\bba\s+thang\s+tu\b|\b3\s*/\s*4\b", "3 thang 4");
        var ignored = new[] { "duong", "phuong", "thanh", "pho", "tinh", "viet", "nam" };
        var words = Regex.Split(queryWords, @"[\s,]+", RegexOptions.None).Select(Key).Where(w => w.Length > 0 && !ignored.Contains(w)).Distinct().Take(8).ToArray();
        if (numberedName) words = PlaceNameSearch.CandidateWords(query).Where(w => !ignored.Contains(w)).Take(8).ToArray();
        if (words.Length == 0) return new();
        var supplementaryIds = supplements == null ? [] : await supplements.CatalogIds(ct);
        foreach (var word in words) filtered = filtered.Where(e => e.SearchText.Contains(word));
        var candidates = await filtered.OrderBy(e => e.NormalizedName == key ? 0 : 1).ThenBy(e => e.Id).Take(200).ToListAsync(ct);
        // Keep accepted-source candidates outside the base index limit; apply every search term below.
        var extra = await Full().AsNoTracking().Where(e => supplementaryIds.Contains(e.Id) && e.IsActive && e.Status == "approved" && e.CityKey == "dalat").ToArrayAsync(ct);
        candidates = candidates.Concat(extra.Where(e => string.IsNullOrWhiteSpace(city) || e.CityKey == Key(city))).DistinctBy(e => e.Id).ToList();
        var effective = supplements == null ? new Dictionary<int, EffectivePlaceFields>() : await supplements.Resolve(candidates, ct);
        string SearchText(LocationCatalogEntry e) => e.SearchText + (effective.TryGetValue(e.Id, out var p) ? " " + Key(p.HouseNumber) + " " + Key(p.Street) + " " + Key(p.Address) : "");
        string Address(LocationCatalogEntry e) => effective.TryGetValue(e.Id, out var p) ? p.Address : e.Location.Address ?? "";
        return candidates.Where(e => words.All(w => SearchText(e).Contains(w))).Where(e => !numberedName || PlaceNameSearch.Rank(query, e.Location.Name, e.Aliases.Select(a => a.Name)).HasValue)
            .Where(e => addressQuery || PlaceNameSearch.CompatibleBranch(query, e.Location.Name, e.Aliases.Select(a => a.Name)))
            .Where(e => !addressQuery || PlaceSearchPolicy.Matches(query,
                new(e.Location.Name, Address(e), 0, 0, "", 0, effective.GetValueOrDefault(e.Id)?.HouseNumber ?? e.HouseNumber, effective.GetValueOrDefault(e.Id)?.Street ?? e.Street)))
            .Select(e => new { Entry = e, Rank = numberedName
                ? PlaceNameSearch.Rank(query, e.Location.Name, e.Aliases.Select(a => a.Name))!.Value
                : e.NormalizedName == key ? 0
                : e.Aliases.Any(a => a.NormalizedName == key) || PlaceNameSearch.MatchesBranchBaseName(query, e.Location.Name) ? 1
                : addressQuery ? 2 : 3 })
            .OrderBy(e => e.Rank).ThenBy(e => e.Entry.Id).Take(limit)
            .Select(x => new CatalogSearchResult(x.Entry.LocationId, x.Entry.Id, x.Entry.Location.Name, Address(x.Entry), x.Entry.City,
                x.Entry.Kind, effective.TryGetValue(x.Entry.Id, out var p) ? p.Latitude : x.Entry.Location.Latitude,
                effective.TryGetValue(x.Entry.Id, out p) ? p.Longitude : x.Entry.Location.Longitude, x.Entry.SourceUrl, x.Entry.SourceReviewedOn,
                x.Entry.VerificationScope, x.Entry.CoordinateStatus, x.Rank < 2 ? "name" : addressQuery ? "address" : "suggestion",
                SupplementalProofs: effective.GetValueOrDefault(x.Entry.Id)?.Proofs)).ToList();
    }
    public async Task<List<string>> SearchDestinations(CancellationToken ct)
    {
        access.RequireEditor();
        var cities = await db.LocationCatalogEntries.AsNoTracking()
            .Where(e => e.IsActive && e.Status == "approved" && e.CityKey != "")
            .GroupBy(e => e.CityKey).Select(group => group.Min(e => e.City)).ToListAsync(ct);
        return cities.OfType<string>().OrderBy(city => city, StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true)).ToList();
    }

    public async Task<object> BrowseDestination(string city, int page, CancellationToken ct)
    {
        access.RequireEditor();
        const int pageSize = 20;
        if (string.IsNullOrWhiteSpace(Key(city)) || city.Length > 100 || page < 1 || page > int.MaxValue / pageSize)
            throw new ArgumentException("Điểm đến hoặc số trang không hợp lệ.");
        var key = Key(city);
        var entries = await db.LocationCatalogEntries.AsNoTracking()
            .Where(e => e.IsActive && e.Status == "approved" && e.CityKey == key)
            .OrderBy(e => e.NormalizedName).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).Include(e => e.Location).ToListAsync(ct);
        var rows = entries.Take(pageSize).ToArray();
        var effective = supplements == null ? new Dictionary<int, EffectivePlaceFields>() : await supplements.Resolve(rows, ct);
        var items = rows.Select(e =>
        {
            var fields = effective.GetValueOrDefault(e.Id);
            return new CatalogSearchResult(e.LocationId, e.Id, e.Location.Name, fields?.Address ?? e.Location.Address ?? "",
                e.City, e.Kind, fields == null ? e.Location.Latitude : fields.Latitude,
                fields == null ? e.Location.Longitude : fields.Longitude, e.SourceUrl, e.SourceReviewedOn,
                e.VerificationScope, e.CoordinateStatus, "destination", SupplementalProofs: fields?.Proofs);
        }).ToList();
        return new { Items = items, Page = page, HasNext = entries.Count > pageSize };
    }

    public async Task<object> List(string? status, CancellationToken ct)
    {
        access.RequireEditor();
        var q = Full().AsNoTracking();
        if (!string.IsNullOrEmpty(status)) q = q.Where(e => e.Status == status);
        return (await q.OrderByDescending(e => e.UpdatedAt).Take(200).ToListAsync(ct)).Select(e => View(e)).ToList();
    }

    public async Task<object> GetEntry(int id, CancellationToken ct)
    {
        access.RequireEditor();
        return View(await Find(id, ct));
    }

    public async Task<object> Import(CatalogImportRequest request, CancellationToken ct)
    {
        access.RequireEditor();
        if (request.Items == null || request.Items.Count is < 1 or > 100) throw new ArgumentException("Mỗi lần nhập cần từ 1 đến 100 địa điểm.");
        var rows = new List<object>(); var pending = new List<CatalogDraft>(); var errors = 0;
        var batch = new HashSet<string>();
        foreach (var item in request.Items)
        {
            try
            {
                Validate(item);
                var identity = Key(item.Name) + "|" + Key(item.Address) + "|" + Key(item.City);
                if (!batch.Add(identity)) throw new ArgumentException("Trùng địa điểm trong tập nhập.");
                if (!string.IsNullOrWhiteSpace(item.SeedKey) && request.Items.Count(x => x.SeedKey == item.SeedKey) > 1)
                    throw new ArgumentException("Trùng mã nhập trong tập dữ liệu.");
                var normalized = Key(item.Name); var cityKey = Key(item.City);
                var existing = await Full().AsNoTracking().Where(e => item.SeedKey != null && e.SeedKey == item.SeedKey ||
                    e.NormalizedName == normalized && e.CityKey == cityKey && e.Location.Address == item.Address).FirstOrDefaultAsync(ct);
                var state = existing == null ? "new" : "duplicate";
                rows.Add(new { item.Name, Status = state, ExistingId = existing?.Id });
                if (existing == null) pending.Add(item);
            }
            catch (ArgumentException e) { errors++; rows.Add(new { Name = item?.Name, Status = "error", Error = e.Message }); }
        }
        if (!request.Commit || errors > 0) return new { Committed = false, Errors = errors, NewCount = pending.Count, Rows = rows };
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var created = new List<LocationCatalogEntry>();
            foreach (var d in pending)
            {
                // Recheck idempotency under the retry strategy; unique seed index is the final guard.
                if (d.SeedKey != null && await db.LocationCatalogEntries.AnyAsync(e => e.SeedKey == d.SeedKey, ct)) continue;
                var e = new LocationCatalogEntry { Location = new Location { CreatedAt = DateTime.UtcNow } };
                Apply(e, d); db.LocationCatalogEntries.Add(e); created.Add(e);
            }
            await db.SaveChangesAsync(ct);
            foreach (var entry in created) Audit(entry, "import_pending");
            await db.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
            return (object)new { Committed = true, Errors = 0, NewCount = created.Count, Rows = rows };
        });
    }
    public async Task<object> Update(int id, CatalogUpdateRequest request, CancellationToken ct)
    {
        access.RequireEditor(); Validate(request.Draft); var e = await Find(id, ct);
        if (e.Revision != request.Revision) throw new DbUpdateConcurrencyException("Dữ liệu đã được thay đổi. Hãy tải lại trước khi sửa.");
        AddressProposalForm? proposal=null;
        if(request.AddressProposalRunId is Guid runId)
        {
            if(!request.SourceConfirmed)throw new ArgumentException("Cần mở nguồn và xác nhận đối chiếu địa chỉ trước khi lưu.");
            proposal=await (addressProposals??throw new InvalidOperationException("Chưa có dịch vụ đề xuất địa chỉ.")).ProposalForm(runId,ct);
            if(proposal.BranchConfirmationRequired && !request.BranchConfirmed)throw new ArgumentException("Cần xác nhận hồ sơ này thuộc đúng chi nhánh được đề xuất; không xác nhận tọa độ bằng địa chỉ.");
            if(proposal.CatalogId!=id || proposal.Revision!=request.Revision || JsonSerializer.Serialize(proposal.Draft)!=JsonSerializer.Serialize(request.Draft))
                throw new DbUpdateConcurrencyException("Đề xuất hoặc biểu mẫu đã đổi; nạp lại trước khi lưu.");
        }
        var before = JsonSerializer.Serialize(View(e));
        var seedKey = e.SeedKey;
        db.LocationCatalogAliases.RemoveRange(e.Aliases); Apply(e, request.Draft); e.SeedKey = seedKey;
        Audit(e, "edit_pending", before);
        if(proposal!=null)Audit(e,"address_source_prefill",JsonSerializer.Serialize(new{proposal.RunId,proposal.Policy,proposal.Revision,
            Source=new{proposal.Source.Url,proposal.Source.DocumentHash,proposal.Source.Locator,proposal.Source.FetchedAt},proposal.ExpiresAt,proposal.AddressPreserved,SourceConfirmed=true,proposal.BranchConfirmationRequired,request.BranchConfirmed,proposal.ReviewNote}));
        await db.SaveChangesAsync(ct); return View(e);
    }
    public async Task<object> Review(int id, CatalogReviewRequest request, CancellationToken ct)
    {
        access.RequireEditor();
        if (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 1000 || request.Action is not ("approve" or "reject" or "archive"))
            throw new ArgumentException("Chọn thao tác và nhập ghi chú duyệt tối đa 1000 ký tự.");
        var e = await Find(id, ct);
        if (request.Revision != e.Revision) throw new DbUpdateConcurrencyException("Dữ liệu đã thay đổi. Hãy tải lại trước khi duyệt.");
        if (request.Action == "approve") Validate(Draft(e));
        var before = JsonSerializer.Serialize(new { Entry = View(e), request.Note });
        e.Status = request.Action == "approve" ? "approved" : request.Action == "reject" ? "rejected" : "archived";
        e.IsActive = request.Action == "approve"; e.ApprovedBy = request.Action == "approve" ? access.UserId : null;
        e.ApprovedAt = request.Action == "approve" ? DateTime.UtcNow : null;
        e.Revision = Guid.NewGuid().ToString("N"); e.UpdatedAt = DateTime.UtcNow;
        Audit(e, request.Action, before); await db.SaveChangesAsync(ct);
        return View(e, synchronizer == null ? null : await synchronizer.Sync(ct));
    }
    public async Task<object> Propose(CatalogProposalRequest request, CancellationToken ct)
    {
        if (access.UserId <= 0) throw new UnauthorizedAccessException("Cần đăng nhập để đề xuất địa điểm.");
        Validate(request.Draft);
        if (request.EntryId.HasValue && !await db.LocationCatalogEntries.AnyAsync(e => e.Id == request.EntryId, ct)) throw new KeyNotFoundException("Không tìm thấy địa điểm.");
        var proposal = new LocationCatalogProposal { SubmittedBy = access.UserId, EntryId = request.EntryId,
            Payload = JsonSerializer.Serialize(request.Draft), CreatedAt = DateTime.UtcNow };
        db.LocationCatalogProposals.Add(proposal); await db.SaveChangesAsync(ct);
        return new { proposal.Id, proposal.Status };
    }
    public async Task<object> Proposals(CancellationToken ct)
    {
        access.RequireEditor(); return await db.LocationCatalogProposals.AsNoTracking().OrderByDescending(p => p.CreatedAt).Take(100).ToListAsync(ct);
    }
    public async Task<object> RejectProposal(int id, CatalogProposalReview request, CancellationToken ct)
    {
        access.RequireEditor();
        if (request.Action != "reject" || string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 1000) throw new ArgumentException("Nhập lý do từ chối đề xuất.");
        var p = await db.LocationCatalogProposals.FindAsync(new object[] { id }, ct) ?? throw new KeyNotFoundException("Không tìm thấy đề xuất.");
        if (p.Status != "pending") throw new InvalidOperationException("Đề xuất đã được xử lý.");
        p.Status = "rejected"; p.ReviewNote = request.Note; p.ReviewedAt = DateTime.UtcNow; p.ReviewedBy = access.UserId;
        db.LocationCatalogAudits.Add(new() { ActorId = access.UserId, Action = "reject_proposal", EntryId = p.EntryId, After = JsonSerializer.Serialize(new { p.Id, request.Note }), CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct); return new { p.Id, p.Status };
    }
    public async Task<object> AuditTrail(int id, CancellationToken ct)
    {
        access.RequireEditor(); return await db.LocationCatalogAudits.AsNoTracking().Where(a => a.EntryId == id).OrderByDescending(a => a.Id).Take(100).ToListAsync(ct);
    }
}
