using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

public sealed class AiSaveConflictException(string message) : Exception(message);
public sealed class AiSavedTripDeletedException(string message) : Exception(message);

internal static class AiSaveIdempotency
{
    // Bounded local locks reduce duplicate work. The database PK and transaction remain
    // authoritative across API processes and restarts.
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    public static SemaphoreSlim Gate(int userId, Guid id) => Gates[(HashCode.Combine(userId, id) & int.MaxValue) % Gates.Length];

    public static string Hash(AiSaveRequest request) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
        StartDate = request.StartDate?.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), request.GeneratedData
    })));

    public static async Task<object?> Replay(TravelPlannerDbContext db, int userId, Guid id, string hash)
    {
        var op = await db.AiSaveOperations.AsNoTracking().SingleOrDefaultAsync(o => o.UserId == userId && o.RequestId == id);
        if (op == null) return null;
        if (op.RequestHash != hash) throw new AiSaveConflictException("Mã lưu đã dùng cho nội dung khác. Hãy tạo phương án mới trước khi lưu.");
        if (!op.ItineraryId.HasValue || !await db.Itineraries.AnyAsync(i => i.ItineraryId == op.ItineraryId))
            throw new AiSavedTripDeletedException("Chuyến của yêu cầu này đã bị xóa; yêu cầu cũ không được tạo lại chuyến.");
        if (!await db.Itineraries.AnyAsync(i => i.ItineraryId == op.ItineraryId && i.OwnerId == userId))
            throw new UnauthorizedAccessException("Bạn không còn quyền mở chuyến đã lưu.");
        return new { ItineraryId = op.ItineraryId.Value, Replayed = true, Message = "Opened previously saved trip" };
    }
}
