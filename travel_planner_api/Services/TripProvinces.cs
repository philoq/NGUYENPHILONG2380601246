using System.Text.Json;

namespace TravelPlannerAPI.Services;

internal static class TripProvinces
{
    private static readonly Dictionary<string, string> Provinces = Load();

    public static bool IsValid(string? code) => code != null && Provinces.ContainsKey(code);

    private static Dictionary<string, string> Load()
    {
        using var stream = typeof(TripProvinces).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.provinces.json")
            ?? throw new InvalidOperationException("Missing province list.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException("Invalid province list.");
    }
}
