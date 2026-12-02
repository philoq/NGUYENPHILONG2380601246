using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.Services;

// Search equivalence only. Never use these keys to merge identities, rewrite source labels or house numbers.
public static class PlaceNameSearch
{
    private static readonly Regex NumberedDinh = new(@"\bdinh[\s-]*(?:so\s+)?(?<ordinal>[0-9]{1,4}|[ivxlcdm]+)(?=$|[\s,;:.()\-])", RegexOptions.CultureInvariant);
    private static readonly Regex NumberedBranch = new(@"\b(?:co\s+so|chi\s+nhanh|branch)[\s-]+(?<ordinal>[0-9]{1,4})\b", RegexOptions.CultureInvariant);
    private static string Plain(string text)
    {
        var normalized = text.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        return new string(normalized.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }
    private static int? Ordinal(Match match)
    {
        var token = match.Groups["ordinal"].Value;
        if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var number)) return number is >= 1 and <= 3999 ? number : null;
        var total = 0; var previous = 0;
        foreach (var c in token.Reverse())
        {
            var value = c switch { 'i' => 1, 'v' => 5, 'x' => 10, 'l' => 50, 'c' => 100, 'd' => 500, 'm' => 1000, _ => 0 };
            if (value == 0) return null;
            total += value < previous ? -value : value; previous = Math.Max(previous, value);
        }
        return total is >= 1 and <= 3999 && Roman(total) == token ? total : null;
    }
    private static string Roman(int number)
    {
        var result = new StringBuilder();
        foreach (var (value, token) in new[] { (1000,"m"),(900,"cm"),(500,"d"),(400,"cd"),(100,"c"),(90,"xc"),(50,"l"),(40,"xl"),(10,"x"),(9,"ix"),(5,"v"),(4,"iv"),(1,"i") })
            while (number >= value) { result.Append(token); number -= value; }
        return result.ToString();
    }
    public static int? DinhOrdinal(string name)
    {
        var match = NumberedDinh.Match(Plain(name)); return match.Success ? Ordinal(match) : null;
    }
    private static string Canonical(string text) => NumberedDinh.Replace(Plain(text), match => Ordinal(match) is int n ? "dinh " + n : match.Value);
    public static string Key(string text) => LocationCatalogService.Key(Canonical(text));
    private static string NameKey(string text)
    {
        var key = Key(text.Split(',')[0]); return key.EndsWith("dalat", StringComparison.Ordinal) ? key[..^5] : key;
    }
    public static string[] LookupKeys(string query)
    {
        var plain = Plain(query);
        var arabic = NumberedDinh.Replace(plain, match => Ordinal(match) is int n ? "dinh " + n : match.Value);
        var roman = NumberedDinh.Replace(plain, match => Ordinal(match) is int n ? "dinh " + Roman(n) : match.Value);
        return new[] { LocationCatalogService.Key(arabic), LocationCatalogService.Key(roman) }.Where(k => k.Length > 1).Distinct().ToArray();
    }
    public static IEnumerable<string> Spellings(string query)
    {
        yield return query.Trim();
        if (DinhOrdinal(query) == null) yield break;
        var plain = Plain(query);
        var arabic = NumberedDinh.Replace(plain, match => Ordinal(match) is int n ? "dinh " + n : match.Value);
        var roman = NumberedDinh.Replace(plain, match => Ordinal(match) is int n ? "dinh " + Roman(n) : match.Value);
        foreach (var variant in new[] { arabic, roman }.Distinct(StringComparer.OrdinalIgnoreCase))
            if (!string.Equals(variant, query.Trim(), StringComparison.OrdinalIgnoreCase)) yield return variant;
    }
    public static string[] CandidateWords(string query)
    {
        var plain = NumberedDinh.Replace(Plain(query), match => Ordinal(match) != null ? "dinh" : match.Value);
        return Regex.Split(plain, @"[\s,]+", RegexOptions.CultureInvariant).Select(LocationCatalogService.Key).Where(w => w.Length > 0).Distinct().ToArray();
    }
    public static bool CompatibleOrdinal(string query, string name)
    {
        var expected = DinhOrdinal(query);
        return expected == null || DinhOrdinal(name) == expected;
    }
    public static bool CompatibleBranch(string query, string primaryName, IEnumerable<string> aliases)
    {
        var expected = BranchOrdinal(query);
        if (!expected.HasValue) return true;
        var primary = BranchOrdinal(primaryName);
        return primary.HasValue ? primary == expected : aliases.Any(alias => BranchOrdinal(alias) == expected);
    }

    internal static bool MatchesBranchBaseName(string query, string primaryName)
    {
        var plain = Plain(primaryName);
        var branch = NumberedBranch.Match(plain);
        return branch.Success && branch.Index + branch.Length == plain.Length &&
            LocationCatalogService.Key(query) == LocationCatalogService.Key(plain[..branch.Index]);
    }

    private static int? BranchOrdinal(string name)
    {
        var match = NumberedBranch.Match(Plain(name));
        return match.Success ? Ordinal(match) : null;
    }
    public static bool Matches(string query, string name, bool exact = false)
    {
        if (!CompatibleOrdinal(query, name)) return false;
        var expected = NameKey(query); var actual = NameKey(name);
        return expected.Length >= 2 && (exact ? actual == expected : actual.Contains(expected, StringComparison.Ordinal));
    }
    public static int? Rank(string query, string primaryName, IEnumerable<string> aliases)
    {
        var expected = DinhOrdinal(query); var primary = DinhOrdinal(primaryName);
        if (expected.HasValue && primary.HasValue && expected != primary) return null;
        var variants = aliases.ToArray();
        if (Matches(query, primaryName, exact: true)) return 0;
        if (variants.Any(n => Matches(query, n, exact: true))) return 1;
        if (Matches(query, primaryName) || variants.Any(n => Matches(query, n))) return 2;
        return null;
    }
}
