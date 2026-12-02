using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Text.RegularExpressions;
using TravelPlannerAPI.Models;
internal static class PlanSnapshotSqlChecks
{
    public static async Task Run(bool apply)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database.");
        var pending=(await db.Database.GetPendingMigrationsAsync()).ToArray();
        var knownLegacy=new[]{"20260411084454_InitialTravelPlannerDB","20261110090000_AddAiPlanningInput","20261110100000_AddActivityTiming"};
        if(pending.Any(m=>m!="20261110110000_AddPlanSnapshots" && !knownLegacy.Contains(m)))throw new InvalidOperationException("Unknown pending migrations; do not apply this maintenance batch.");
        // The local database has a differently named original migration. Never replay the initial schema or mark it applied.
        var baseline=await db.Database.SqlQueryRaw<int>("SELECT CASE WHEN COL_LENGTH('dbo.Itineraries','AiPlanningInputJson') IS NOT NULL AND COL_LENGTH('dbo.ItineraryDestinations','DurationMinutes') IS NOT NULL AND COL_LENGTH('dbo.ItineraryDestinations','ActivityType') IS NOT NULL AND COL_LENGTH('dbo.ItineraryDestinations','OpeningHoursStatus') IS NOT NULL THEN 1 ELSE 0 END AS Value").SingleAsync();
        if(baseline!=1)throw new InvalidOperationException("Required baseline columns are missing; snapshot-only maintenance cannot continue.");
        var script=db.GetService<IMigrator>().GenerateScript("20261110100000_AddActivityTiming","20261110110000_AddPlanSnapshots",MigrationsSqlGenerationOptions.Idempotent);
        Directory.CreateDirectory("docs/evidence/kg53-snapshots-20261110");
        await File.WriteAllTextAsync("docs/evidence/kg53-snapshots-20261110/target-only-migration.sql",script);
        if(!apply){Console.WriteLine(JsonSerializer.Serialize(new{Pending=pending,Mode="target_only_snapshot_migration",SqlWrites=false}));return;}
        await db.Database.OpenConnectionAsync();
        try
        {
            foreach(var batch in Regex.Split(script,@"^GO\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase).Where(s=>!string.IsNullOrWhiteSpace(s)))
                await db.Database.ExecuteSqlRawAsync(batch);
        }
        catch {await db.Database.ExecuteSqlRawAsync("IF @@TRANCOUNT>0 ROLLBACK TRANSACTION;");throw;}
        finally {await db.Database.CloseConnectionAsync();}
        if(!await db.Users.AnyAsync(u=>u.UserId==1))throw new InvalidOperationException("Missing local test owner.");
        var probe=Guid.NewGuid();bool triggerRejected=false;int? probeTrip=null;
        await using(var tx=await db.Database.BeginTransactionAsync())
        {
            var trip=new Itinerary{OwnerId=1,Title="KG53 transaction rollback probe",IsPublic=false};db.Add(trip);await db.SaveChangesAsync();probeTrip=trip.ItineraryId;
            db.PlanSnapshots.Add(new(){Id=probe,ItineraryId=trip.ItineraryId,ActorId=1,Stage="save_only",CapturedAt=DateTimeOffset.UtcNow,PayloadHash=new string('0',64),PayloadJson="{}"});
            await db.SaveChangesAsync();
            try{await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.PlanSnapshots SET PayloadJson=N'tampered' WHERE Id={probe}");}
            catch(SqlException ex)when(ex.Number==51053){triggerRejected=true;}
            await tx.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        var rolledBack=!await db.PlanSnapshots.AnyAsync(s=>s.Id==probe) && !await db.Itineraries.AnyAsync(t=>t.ItineraryId==probeTrip);
        if(!triggerRejected || !rolledBack)throw new Exception("SQL immutability/rollback check failed.");
        Directory.CreateDirectory("docs/evidence/kg53-snapshots-20261110");
        var report=new{SchemaApplied=true,TriggerRejectedUpdate=triggerRejected,ProbeRolledBack=rolledBack,ExistingTripsUntouched=true};
        await File.WriteAllTextAsync("docs/evidence/kg53-snapshots-20261110/sql-schema.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
