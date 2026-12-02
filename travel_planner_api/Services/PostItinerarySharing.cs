using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

public sealed class PostItinerarySharing(TravelPlannerDbContext db)
{
    public sealed record CopyRequest(string? Title, DateOnly? StartDate);

    public async Task<object> Preview(int postId, CancellationToken ct)
    {
        var trip = await GetSharedTrip(postId, ct);
        return new
        {
            ItineraryDays = trip.ItineraryDays.OrderBy(d => d.DayNumber).Select(d => new
            {
                d.DayId, d.DayNumber, d.Date,
                ItineraryDestinations = d.ItineraryDestinations.OrderBy(a => a.VisitOrder).Select(a => new
                {
                    a.DestinationId, a.ExpectedArrivalTime,
                    Location = new { a.Location!.Name, Address = a.IsCancelled ? null : a.Location.Address }
                })
            })
        };
    }

    public async Task<object> Copy(int postId, CopyRequest request, int userId, CancellationToken ct)
    {
        if (request.StartDate is not DateOnly startDate)
            throw new ArgumentException("Vui lòng chọn ngày bắt đầu.");
        var title = request.Title?.Trim();
        if (title?.Length > 255) throw new ArgumentException("Tên chuyến đi tối đa 255 ký tự.");

        var original = await GetSharedTrip(postId, ct);
        var days = original.ItineraryDays.OrderBy(d => d.DayNumber).ToArray();
        var lastOffset = days.Length == 0 ? 0 : days[^1].DayNumber - days[0].DayNumber;
        if (startDate.DayNumber > DateOnly.MaxValue.DayNumber - lastOffset)
            throw new ArgumentException("Ngày bắt đầu không phù hợp với số ngày của chuyến.");

        const string suffix = " (Bản sao)";
        var copy = new Itinerary
        {
            Title = string.IsNullOrWhiteSpace(title) ? original.Title[..Math.Min(original.Title.Length, 255 - suffix.Length)] + suffix : title,
            OwnerId = userId, ProvinceCode = original.ProvinceCode, IsPublic = false,
            StartDate = startDate, EndDate = startDate.AddDays(lastOffset)
        };
        copy.ItineraryMembers.Add(new ItineraryMember
        {
            UserId = userId, Role = "Owner", Status = "Accepted", JoinedAt = DateTime.UtcNow
        });

        foreach (var day in days)
        {
            var newDay = new ItineraryDay
            {
                DayNumber = day.DayNumber, Date = startDate.AddDays(day.DayNumber - days[0].DayNumber)
            };
            foreach (var item in day.ItineraryDestinations.OrderBy(a => a.VisitOrder))
            {
                var activity = new ItineraryDestination
                {
                    VisitOrder = item.VisitOrder, ExpectedArrivalTime = item.ExpectedArrivalTime,
                    ActivityType = item.ActivityType
                };
                if (item.IsCancelled)
                    activity.Location = new Location { Name = item.Location!.Name };
                else
                {
                    activity.LocationId = item.LocationId;
                    activity.Latitude = item.Latitude;
                    activity.Longitude = item.Longitude;
                    activity.DurationMinutes = item.DurationMinutes;
                }
                newDay.ItineraryDestinations.Add(activity);
            }
            copy.ItineraryDays.Add(newDay);
        }
        db.Itineraries.Add(copy);
        await db.SaveChangesAsync(ct);
        return new { NewItineraryId = copy.ItineraryId };
    }

    private async Task<Itinerary> GetSharedTrip(int postId, CancellationToken ct)
    {
        var trip = await db.Itineraries.AsNoTracking()
            .Where(t => t.Posts.Any(p => p.PostId == postId && !p.IsItineraryDeleted &&
                (t.OwnerId == p.UserId || t.IsPublic == true)))
            .Include(t => t.ItineraryDays).ThenInclude(d => d.ItineraryDestinations).ThenInclude(a => a.Location)
            .SingleOrDefaultAsync(ct);
        return trip ?? throw new KeyNotFoundException("Bài viết không có lịch trình được chia sẻ.");
    }
}
