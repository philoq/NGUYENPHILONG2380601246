using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.Services;

internal static class TripScheduleWrite
{
    private static readonly SemaphoreSlim[] Gates = Enumerable.Range(0, 128).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    public static async Task<T> Run<T>(TravelPlannerDbContext db, int tripId, Func<Task<T>> action)
    {
        var gate = Gates[(tripId & int.MaxValue) % Gates.Length];
        await gate.WaitAsync();
        try {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
                await using var tx = db.Database.IsRelational() && db.Database.CurrentTransaction == null
                    ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable) : null;
                try {
                    if (db.Database.IsSqlServer())
                        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT ItineraryId FROM dbo.Itineraries WITH (UPDLOCK,HOLDLOCK) WHERE ItineraryId={tripId}");
                    var result = await action();
                    if (tx != null) await tx.CommitAsync();
                    return result;
                }
                catch {
                    if (tx != null) { try { await tx.RollbackAsync(); } catch {} }
                    db.ChangeTracker.Clear();
                    throw;
                }
            });
        }
        finally { gate.Release(); }
    }
}
