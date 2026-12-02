using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.KnowledgeGraph;

// Separate application use contract: approved values only, public attribution and deterministic
// distance estimates. Does not extend capture rights or permit source text in model prompts.
public sealed record ApprovedPlaceProof(string Field, Guid DecisionId, Guid BatchId, string SourceUrl,
    string Attribution, string LicenseUrl, DateTime ValidUntil, string UsePolicy);
public sealed record EffectivePlaceFields(string? HouseNumber, string? Street, string Address,
    double? Latitude, double? Longitude, ApprovedPlaceProof[] Proofs);

public sealed class KgApprovedPlaceFields(KnowledgeGraphDbContext kg, KgOsmSupplement previews,
    KgSupplementReview review, IConfiguration config, TimeProvider? clock = null)
{
    public const string UsePolicy = "kg654-approved-search-deterministic-planning-v1";
    bool Enabled => config["KnowledgeGraph:SupplementalPhoton:ApprovedFieldUsePolicy"] == UsePolicy &&
        config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled", true);
    DateTime Now => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    // Used to include addresses that are absent from the original catalog search index.
    public async Task<int[]> CatalogIds(CancellationToken ct = default)
    {
        if (!Enabled) return [];
        var ids = await kg.SupplementFieldDecisions.AsNoTracking().Where(d => d.Action == "accept")
            .Select(d => d.CatalogId).Distinct().OrderBy(id => id).Take(201).ToArrayAsync(ct);
        if (ids.Length > 200) throw new InvalidOperationException("Cần phân vùng lớp địa điểm bổ sung trước khi mở rộng quá 200 địa điểm.");
        return ids;
    }
    public async Task<Dictionary<int, EffectivePlaceFields>> Resolve(IEnumerable<LocationCatalogEntry> entries, CancellationToken ct = default)
    {
        var result = new Dictionary<int, EffectivePlaceFields>();
        if (!Enabled) return result;
        KgSourcePolicy policy;
        try { policy = await KgPhotonPolicy.Require(kg, Now, ct); }
        catch (InvalidOperationException) { return result; }
        var ids = (await CatalogIds(ct)).ToHashSet();
        foreach (var e in entries.Where(e => ids.Contains(e.Id) && e.Status == "approved" && e.IsActive && e.CityKey == "dalat"))
        {
            try
            {
                var target = await previews.ReadTarget(e.Id, ct);
                // Compare the actual entries used by this caller as well as the staged revision.
                if (target.CatalogRevision != e.Revision || target.Name != e.Location.Name ||
                    target.Address != e.Location.Address || target.Latitude != e.Location.Latitude || target.Longitude != e.Location.Longitude) continue;
                var fields = (await review.Project(target, policy, ct)).Where(f => f.Readable && f.Value != null &&
                    f.RetentionDeadline > Now && f.SourceUrl != null && f.Attribution != null && f.LicenseUrl != null).ToArray();
                string? Value(string key) => fields.SingleOrDefault(f => f.Field == "photon." + key)?.Value;
                var house = Value("housenumber"); var street = Value("street");
                var lat = fields.SingleOrDefault(f => f.Field == "photon.latitude");
                var lon = fields.SingleOrDefault(f => f.Field == "photon.longitude");
                var located = lat != null && lon != null && lat.BatchId == lon.BatchId &&
                    double.TryParse(lat.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude) &&
                    double.TryParse(lon.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude) &&
                    double.IsFinite(latitude) && double.IsFinite(longitude) && OsmSupplementClient.InScope(latitude, longitude);
                var used = fields.Where(f => f.Field is "photon.housenumber" or "photon.street" ||
                    located && (f.Field is "photon.latitude" or "photon.longitude")).ToArray();
                if (used.Length == 0) continue;
                // Do not synthesize an address from half a pair or replace an existing full address.
                // Structured fields still participate in exact address matching independently.
                var address = e.Location.Address ?? "";
                if (string.IsNullOrWhiteSpace(address) && house != null && street != null &&
                    fields.Single(f => f.Field == "photon.housenumber").BatchId == fields.Single(f => f.Field == "photon.street").BatchId)
                    address = house + " " + street;
                result[e.Id] = new(house ?? e.HouseNumber, street ?? e.Street, address,
                    located ? double.Parse(lat!.Value!, CultureInfo.InvariantCulture) : e.Location.Latitude,
                    located ? double.Parse(lon!.Value!, CultureInfo.InvariantCulture) : e.Location.Longitude,
                    used.Select(f => new ApprovedPlaceProof(f.Field, f.DecisionId, f.BatchId, f.SourceUrl!, f.Attribution!,
                        f.LicenseUrl!, f.RetentionDeadline!.Value, UsePolicy)).ToArray());
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
            { /* Invalid/expired evidence falls back to base data, never to an older accepted value. */ }
        }
        return result;
    }
}
