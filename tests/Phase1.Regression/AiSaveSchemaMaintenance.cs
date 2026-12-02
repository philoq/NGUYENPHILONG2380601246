using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Models;

internal static class AiSaveSchemaMaintenance
{
    public static async Task Run(bool apply)
    {
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        var connection = new SqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
        var host = connection.DataSource.Split('\\')[0];
        if (connection.InitialCatalog != "TravelPlannerDB" || !new[] { ".", "localhost", "(local)", "(localdb)", Environment.MachineName }.Contains(host, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Maintenance is restricted to the named local development database.");
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection.ConnectionString).Options);
        const string migration = "20261123090000_AddAiSaveOperations";
        var sql = db.GetService<IMigrator>().GenerateScript("20261110110000_AddPlanSnapshots", migration, MigrationsSqlGenerationOptions.Idempotent);
        const string directory = "docs/evidence/ai-draft-save-20261123";
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(directory + "/target-only-migration.sql", sql);
        if (!apply) { Console.WriteLine("Generated target-only additive migration; no database writes."); return; }
        var baseline = await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN OBJECT_ID('dbo.Users') IS NOT NULL AND OBJECT_ID('dbo.Itineraries') IS NOT NULL AND OBJECT_ID('dbo.__EFMigrationsHistory') IS NOT NULL THEN 1 ELSE 0 END AS Value").SingleAsync();
        if (baseline != 1) throw new InvalidOperationException("Required baseline tables are absent; no schema changes applied.");
        await db.Database.OpenConnectionAsync();
        try {
            foreach (var batch in Regex.Split(sql, @"^GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase).Where(s => !string.IsNullOrWhiteSpace(s)))
                await db.Database.ExecuteSqlRawAsync(batch);
        }
        catch { try { await db.Database.ExecuteSqlRawAsync("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;"); } catch {} throw; }
        finally { await db.Database.CloseConnectionAsync(); }
        Console.WriteLine("Target-only AiSaveOperations schema applied; existing trips were not changed.");
        await VerifySql(db);
    }

    private static async Task VerifySql(TravelPlannerDbContext db)
    {
        var userId = await db.Users.OrderBy(u => u.UserId).Select(u => u.UserId).FirstOrDefaultAsync();
        if (userId <= 0) throw new InvalidOperationException("No local owner exists for the rollback-only SQL probe.");
        var requestId = Guid.NewGuid();
        int tripId;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            try {
                var trip = new Itinerary { Title = "REL02 rollback-only schema probe", OwnerId = userId, IsPublic = false };
                db.Itineraries.Add(trip);
                await db.SaveChangesAsync();
                tripId = trip.ItineraryId;
                db.AiSaveOperations.Add(new AiSaveOperation { UserId = userId, RequestId = requestId, RequestHash = new string('A', 64),
                    ItineraryId = tripId, CreatedAt = DateTimeOffset.UtcNow });
                await db.SaveChangesAsync();
                db.ChangeTracker.Clear();
                await db.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM dbo.Itineraries WHERE ItineraryId={tripId}");
                if ((await db.AiSaveOperations.AsNoTracking().SingleAsync(o => o.UserId == userId && o.RequestId == requestId)).ItineraryId != null)
                    throw new Exception("Deleted trip did not leave an operation tombstone.");
                var duplicateRejected = false;
                try {
                    var hash = new string('A', 64);
                    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.AiSaveOperations (UserId,RequestId,RequestHash,CreatedAt) VALUES ({userId},{requestId},{hash},SYSUTCDATETIME())");
                }
                catch (SqlException ex) when (ex.Number is 2601 or 2627) { duplicateRejected = true; }
                if (!duplicateRejected) throw new Exception("SQL did not enforce operation uniqueness.");
            }
            finally { await transaction.RollbackAsync(); db.ChangeTracker.Clear(); }
        }
        if (await db.AiSaveOperations.AnyAsync(o => o.UserId == userId && o.RequestId == requestId) || await db.Itineraries.AnyAsync(i => i.ItineraryId == tripId))
            throw new Exception("Rollback probe left persisted data.");
        Console.WriteLine("PASS SQL: composite key rejects duplicates; trip deletion retains tombstone; rollback leaves no probe trip or operation.");
    }
}
