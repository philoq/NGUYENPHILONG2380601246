using System.Text.Json;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Compatibility entry point; time rules live in the shared engine, regional values in data.
public static class NhaTrangBalancedSchedule
{
    private static readonly Lazy<RegionalScheduleProfile> Profile = new(() => {
        using var stream = typeof(NhaTrangBalancedSchedule).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.nha-trang-schedule-profile.json")!;
        return JsonSerializer.Deserialize<RegionalScheduleProfile>(stream,new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
    });
    public static void Apply(AiItineraryRequest input,AiItineraryResponse plan,IReadOnlyList<ModelCatalogChoice> choices) =>
        RegionalItineraryScheduler.Apply(input,plan,choices,Profile.Value);
    public static bool CanBuildWithoutModel(AiItineraryRequest input,IReadOnlyList<ModelCatalogChoice> choices) =>
        LocationCatalogService.Key(input.Destination)==Profile.Value.Key && input.NumberOfDays>=1 && input.NumberOfDays<=Profile.Value.MaxDays &&
        choices.Count(c=>c.Kind=="attraction" && PlannerPlaceSelection.HoldReason(c,Profile.Value.Key,input.Preferences)==null)>=input.NumberOfDays*Profile.Value.VisitsPerDay;
}
