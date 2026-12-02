namespace TravelPlannerAPI.Services;

public sealed record ActivityConflict(string Code, int? DestinationId, string Message);
public sealed class ScheduleConflictException(IReadOnlyList<ActivityConflict> conflicts)
    : Exception("Không thể lưu lịch: " + string.Join(" ", conflicts.Take(3).Select(c => c.Message)))
{
    public IReadOnlyList<ActivityConflict> Conflicts { get; } = conflicts;
}
