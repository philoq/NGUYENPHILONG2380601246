using System.Globalization;
using CsvHelper;
using CsvHelper.Configuration;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

public static class CatalogCsvReader
{
    public static List<CatalogDraft> Parse(string content)
    {
        if (string.IsNullOrWhiteSpace(content) || content.Length > 250000) throw new ArgumentException("CSV trống hoặc vượt 250 KB.");
        try
        {
            using var reader = new StringReader(content.TrimStart('\uFEFF'));
            using var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture) { PrepareHeaderForMatch = x => x.Header.Trim().ToLowerInvariant() });
            if (!csv.Read()) throw new ArgumentException("CSV trống.");
            csv.ReadHeader();
            var headers = csv.HeaderRecord!.Select(h => h.Trim().ToLowerInvariant()).ToHashSet();
            foreach (var required in new[] { "name", "city", "kind", "sourceurl", "sourcereviewedon" })
                if (!headers.Contains(required)) throw new ArgumentException($"CSV thiếu cột {required}.");
            string Read(string name) => headers.Contains(name) ? csv.GetField(name)?.Trim() ?? "" : "";
            double? Number(string name) => Read(name) == "" ? null : double.Parse(Read(name), CultureInfo.InvariantCulture);
            var items = new List<CatalogDraft>();
            while (csv.Read())
            {
                if (items.Count >= 100) throw new ArgumentException("Mỗi lần nhập tối đa 100 dòng.");
                items.Add(new() { Name = Read("name"), Address = Read("address"), City = Read("city"), Kind = Read("kind"),
                    Area = Read("area"), HouseNumber = Read("housenumber"), Street = Read("street"),
                    AttractionType = Read("attractiontype") is { Length: > 0 } type ? type : null,
                    Aliases = Read("aliases").Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                    SourceUrl = Read("sourceurl"), SourceReviewedOn = DateOnly.ParseExact(Read("sourcereviewedon"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Latitude = Number("latitude"), Longitude = Number("longitude"),
                    VerificationScope = Read("verificationscope") == "" ? "name_only" : Read("verificationscope"),
                    SeedKey = Read("seedkey") == "" ? null : Read("seedkey") });
            }
            return items;
        }
        catch (Exception e) when (e is CsvHelperException or FormatException or OverflowException)
        { throw new ArgumentException("CSV không hợp lệ. Kiểm tra dấu phẩy, dấu ngoặc kép, số và ngày yyyy-MM-dd."); }
    }
}
