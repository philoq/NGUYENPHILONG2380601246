using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.Services;

// Photon ranks fuzzy candidates; it does not guarantee the requested house/street.
public static class PlaceSearchPolicy
{
    public static string Normalize(string value) => new(value.ToLowerInvariant().Replace('đ', 'd')
        .Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(c)).ToArray());

    private static Match? Address(string query) => query.Split(',').Select(s =>
        Regex.Match(s.Trim(), @"^(\d+(?:/\d+)*[a-zA-Z]?)\s+(.+)$")).FirstOrDefault(m => m.Success);

    private static string StreetKey(string value) => Normalize(Regex.Replace(value, @"\b3\s*/\s*4\b", "3 thang 4"))
        .Replace("duong", "").Replace("bathangtu", "3thang4");

    private static string NameKey(string value)
    {
        var key = Normalize(value);
        return key.EndsWith("dalat") ? key[..^5] : key;
    }

    public static bool Matches(string query, MapPlace place, bool exactName = false)
    {
        var address = Address(query);
        if (address != null && (string.IsNullOrWhiteSpace(place.HouseNumber) || string.IsNullOrWhiteSpace(place.Street) ||
            !place.HouseNumber.Trim().Equals(address.Groups[1].Value, StringComparison.OrdinalIgnoreCase) ||
            StreetKey(place.Street) != StreetKey(address.Groups[2].Value))) return false;
        var first = query.Split(',')[0].Trim();
        if (Regex.IsMatch(first, @"^\d")) return address != null;
        if (!PlaceNameSearch.CompatibleOrdinal(first, place.Name)) return false;
        var expected = NameKey(PlaceNameSearch.Key(first));
        var actual = NameKey(PlaceNameSearch.Key(place.Name));
        if (expected.Length < 2 || actual.Length == 0) return false;
        return exactName ? actual == expected : actual.Contains(expected);
    }

    public static IEnumerable<string> Queries(string query, bool dalatOnly)
    {
        foreach (var spelling in PlaceNameSearch.Spellings(query)) yield return spelling;
        if (!dalatOnly) yield break;
        var address = Address(query);
        // Remove long administrative suffixes, retaining the exact house and street.
        var core = address == null ? query.Split(',')[0].Trim()
            : address.Groups[1].Value + " " + Regex.Replace(address.Groups[2].Value, @"\b3\s*/\s*4\b", "3 Tháng 4");
        var compact = core + ", Đà Lạt";
        if (!string.Equals(compact, query.Trim(), StringComparison.OrdinalIgnoreCase)) yield return compact;
    }
}
