using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record ParsedWikidataFact(string FieldCode, string? Language, string ValueJson, string Locator, bool Quarantined, string[] Diagnostics);
public sealed record ParsedWikidataEntity(string Id, string Revision, string Label, bool Quarantined, string[] Diagnostics, IReadOnlyList<ParsedWikidataFact> Facts);

public static class WikidataParser
{
    public const string Version = "wikidata-structured-v2";
    public static IReadOnlyList<string> Discovery(string body, int limit)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("results", out var results) || !results.TryGetProperty("bindings", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() > limit)
            throw new InvalidDataException("invalid_discovery_schema");
        var ids = new List<string>();
        foreach (var row in rows.EnumerateArray())
        {
            if (!row.TryGetProperty("item", out var item) || !item.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("invalid_discovery_item");
            var url = value.GetString()!;
            var match = Regex.Match(url, @"\Ahttps?://www\.wikidata\.org/entity/(Q[1-9][0-9]{0,17})\z");
            if (!match.Success) throw new InvalidDataException("invalid_discovery_id");
            ids.Add(match.Groups[1].Value);
        }
        return ids.Distinct(StringComparer.Ordinal).ToArray();
    }

    public static ParsedWikidataEntity Parse(string body, string expectedId)
    {
        if (!WikidataClient.IsQid(expectedId)) throw new InvalidDataException("invalid_entity_id");
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Object || !entities.TryGetProperty(expectedId, out var entity) ||
            entity.TryGetProperty("missing", out _) || !entity.TryGetProperty("id", out var id) || id.GetString() != expectedId ||
            !entity.TryGetProperty("lastrevid", out var revision) || !revision.TryGetInt64(out var revisionNumber) || revisionNumber <= 0)
            throw new InvalidDataException("missing_or_invalid_entity");
        var facts = new List<ParsedWikidataFact>(); var diagnostics = new HashSet<string>();
        var basePath = "$.entities." + expectedId;
        string? viName = null, enName = null;
        void Text(string field, string? language, JsonElement raw, string locator, int maxLength)
        {
            if (raw.ValueKind != JsonValueKind.String) { diagnostics.Add("invalid_" + field); return; }
            var value = raw.GetString()!.Normalize(NormalizationForm.FormC).Trim();
            if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl)) { diagnostics.Add("invalid_" + field); return; }
            facts.Add(new(field, language, JsonSerializer.Serialize(new { text = value }), locator, false, Array.Empty<string>()));
            if (field == "name") { if (language == "vi") viName = value; else enName = value; }
        }
        if (entity.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Object)
            foreach (var language in new[] { "vi", "en" })
                if (labels.TryGetProperty(language, out var label) && label.TryGetProperty("value", out var text)) Text("name", language, text, basePath + ".labels." + language + ".value", 255);
        if (entity.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Object)
            foreach (var language in new[] { "vi", "en" })
                if (aliases.TryGetProperty(language, out var values) && values.ValueKind == JsonValueKind.Array)
                {
                    if (values.GetArrayLength() > 20) diagnostics.Add("alias_list_limited");
                    var index = 0;
                    foreach (var alias in values.EnumerateArray().Take(20))
                    {
                        if (alias.TryGetProperty("value", out var text)) Text("alias", language, text, $"{basePath}.aliases.{language}[{index}].value", 255);
                        index++;
                    }
                }
        JsonElement claims = default;
        var hasClaims = entity.TryGetProperty("claims", out claims) && claims.ValueKind == JsonValueKind.Object;
        IEnumerable<(JsonElement Claim, int Index)> Best(string property)
        {
            if (!hasClaims || !claims.TryGetProperty(property, out var list) || list.ValueKind != JsonValueKind.Array) return Array.Empty<(JsonElement, int)>();
            var indexed = list.EnumerateArray().Select((claim, index) => (Claim: claim, Index: index))
                .Where(x => !x.Claim.TryGetProperty("rank", out var rank) || rank.GetString() != "deprecated").ToArray();
            if (indexed.Any(x => x.Claim.TryGetProperty("rank", out var rank) && rank.GetString() == "preferred"))
                indexed = indexed.Where(x => x.Claim.TryGetProperty("rank", out var rank) && rank.GetString() == "preferred").ToArray();
            if (indexed.Length > 20) diagnostics.Add("claim_list_limited");
            return indexed.Take(20);
        }
        bool Value(JsonElement claim, string property, out JsonElement value)
        {
            value = default;
            if (!claim.TryGetProperty("mainsnak", out var snak) || !snak.TryGetProperty("snaktype", out var type) || type.GetString() != "value" ||
                !snak.TryGetProperty("datavalue", out var data) || !data.TryGetProperty("value", out value))
            { diagnostics.Add(property + "_unknown_value"); return false; }
            return true;
        }
        foreach (var (claim, index) in Best("P969"))
            if (Value(claim, "P969", out var value)) Text("address", null, value, $"{basePath}.claims.P969[{index}].mainsnak.datavalue.value", 500);
        foreach (var (claim, index) in Best("P6375"))
            if (Value(claim, "P6375", out var value) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("text", out var text) &&
                value.TryGetProperty("language", out var language) && language.ValueKind == JsonValueKind.String && ValidLanguage(language.GetString()))
                Text("address", language.GetString(), text, $"{basePath}.claims.P6375[{index}].mainsnak.datavalue.value.text", 500);
        foreach (var (claim, index) in Best("P31"))
            if (Value(claim, "P31", out var value) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("id", out var typeId) && WikidataClient.IsQid(typeId.GetString()))
            {
                if (typeId.GetString() == "Q5") diagnostics.Add("not_a_place");
                facts.Add(new("instance_of", null, JsonSerializer.Serialize(new { qid = typeId.GetString() }),
                    $"{basePath}.claims.P31[{index}].mainsnak.datavalue.value", false, Array.Empty<string>()));
            }
        var coordinateValues = new HashSet<string>();
        foreach (var (claim, index) in Best("P625"))
        {
            if (!Value(claim, "P625", out var value) || value.ValueKind != JsonValueKind.Object) continue;
            double? Number(string key) => value.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetDouble(out var d) && double.IsFinite(d) ? d : null;
            var lat = Number("latitude"); var lon = Number("longitude"); var precision = Number("precision");
            var globe = value.TryGetProperty("globe", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null;
            var issues = new List<string>();
            if (!lat.HasValue || !lon.HasValue || Math.Abs(lat.Value) > 90 || Math.Abs(lon.Value) > 180 || lat == 0 && lon == 0) issues.Add("coordinate_invalid");
            if (globe is not ("http://www.wikidata.org/entity/Q2" or "https://www.wikidata.org/entity/Q2")) issues.Add("coordinate_unknown_globe");
            // This is a conservative pilot-region check, not an administrative boundary or route calculation.
            if (lat.HasValue && lon.HasValue && DistanceKm(lat.Value, lon.Value, 11.9404, 108.4419) > 35) issues.Add("coordinate_outside_pilot_area");
            if (precision.HasValue && precision <= 0) issues.Add("coordinate_invalid_precision");
            var json = JsonSerializer.Serialize(new { latitude = lat, longitude = lon, crs = "EPSG:4326", role = "point", globe, precisionDegrees = precision });
            coordinateValues.Add(json);
            facts.Add(new("coordinate", null, json, $"{basePath}.claims.P625[{index}].mainsnak.datavalue.value", issues.Count > 0, issues.ToArray()));
            foreach (var issue in issues) diagnostics.Add(issue);
        }
        if (coordinateValues.Count > 1) diagnostics.Add("multiple_current_coordinates");
        if (viName == null && enName == null) diagnostics.Add("missing_name");
        if (!facts.Any(f => f.FieldCode == "address")) diagnostics.Add("missing_address");
        if (coordinateValues.Count == 0) diagnostics.Add("missing_coordinate");
        var severe = diagnostics.Any(d => d is "not_a_place" or "missing_name" or "coordinate_invalid" or "coordinate_outside_pilot_area" or "coordinate_unknown_globe" or "multiple_current_coordinates");
        return new(expectedId, revisionNumber.ToString(CultureInfo.InvariantCulture), viName ?? enName ?? expectedId, severe,
            diagnostics.OrderBy(x => x, StringComparer.Ordinal).ToArray(), facts.DistinctBy(f => (f.FieldCode, f.Language, f.ValueJson)).ToArray());
    }

    public static string FactHash(string field, string? language, string value) => KgOntology.Hash(field + "|" + language + "|" + value);
    public static void ValidateFact(KgStagedFact fact)
    {
        if (fact.FieldCode is not ("name" or "alias" or "address" or "coordinate" or "instance_of") || fact.Status is not ("pending" or "quarantined") ||
            fact.ValueJson.Length > 4000 || fact.ValueHash != FactHash(fact.FieldCode, fact.Language, fact.ValueJson) ||
            fact.Language != null && (fact.FieldCode == "address" ? !ValidLanguage(fact.Language) : fact.Language is not ("vi" or "en")))
            throw new ArgumentException("Thông tin staging không đúng hợp đồng KG-2.");
        using var document = JsonDocument.Parse(fact.ValueJson);
        using var diagnostics = JsonDocument.Parse(fact.DiagnosticsJson);
        var value = document.RootElement;
        if (value.ValueKind != JsonValueKind.Object || diagnostics.RootElement.ValueKind != JsonValueKind.Array) throw new ArgumentException("Staging cần object có kiểu và danh sách chẩn đoán.");
        if (fact.FieldCode is "name" or "alias" or "address")
        {
            if (!value.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(text.GetString()) ||
                text.GetString()!.Length > (fact.FieldCode == "address" ? 500 : 255)) throw new ArgumentException("Giá trị văn bản staging không hợp lệ.");
        }
        if (fact.FieldCode == "instance_of" && (!value.TryGetProperty("qid", out var qid) || !WikidataClient.IsQid(qid.GetString()))) throw new ArgumentException("Mã loại Wikidata không hợp lệ.");
        if (fact.FieldCode == "coordinate" && fact.Status == "pending")
        {
            if (!value.TryGetProperty("latitude", out var lat) || !lat.TryGetDouble(out var latitude) || !double.IsFinite(latitude) || Math.Abs(latitude) > 90 ||
                !value.TryGetProperty("longitude", out var lon) || !lon.TryGetDouble(out var longitude) || !double.IsFinite(longitude) || Math.Abs(longitude) > 180 ||
                value.GetProperty("crs").GetString() != "EPSG:4326" || value.GetProperty("role").GetString() != "point") throw new ArgumentException("Tọa độ staging không hợp lệ.");
        }
    }
    private static bool ValidLanguage(string? language) => language is { Length: >= 2 and <= 20 } &&
        Regex.IsMatch(language, @"\A[a-zA-Z]{2,8}(?:-[a-zA-Z0-9]{1,8})*\z", RegexOptions.CultureInvariant);
    private static double DistanceKm(double lat, double lon, double centerLat, double centerLon)
    {
        var dLat = (lat - centerLat) * Math.PI / 180; var dLon = (lon - centerLon) * Math.PI / 180;
        var a = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(lat * Math.PI / 180) * Math.Cos(centerLat * Math.PI / 180) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 6371 * 2 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }
}
