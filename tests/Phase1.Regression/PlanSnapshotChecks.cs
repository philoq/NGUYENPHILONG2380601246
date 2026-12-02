using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class PlanSnapshotChecks
{
    private sealed class Clock:TimeProvider {public DateTimeOffset Time=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Time;}
    public static async Task Run()
    {
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.Users.AddRange(new User{UserId=1,Username="snapshot-owner",Email="owner@example.test",PasswordHash="unused"},
            new User{UserId=2,Username="snapshot-outsider",Email="outsider@example.test",PasswordHash="unused"});await db.SaveChangesAsync();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext()};
        void Actor(int id)=>http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,id.ToString())],"Test"));
        Actor(1);var clock=new Clock();var snapshots=new PlanSnapshotService(db,new EphemeralDataProtectionProvider(),http,clock);
        using var client=new HttpClient();var config=new ConfigurationBuilder().Build();
        var service=new AiItineraryService(db,new GeminiService(client,config),snapshots:snapshots);
        var input=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2,StartDate=new(2026,12,1)};
        var plan=(await service.GenerateItineraryAsync(input))!;var receipt=plan.GenerationReceipt!;
        Check(plan.PlanSnapshot?.Stage=="generation" && receipt.Length>100,"generation issues an authenticated receipt and a separate public preview");
        var original=snapshots.Verify(receipt,1)!;var originalJson=JsonSerializer.Serialize(original);
        await Reject<ArgumentException>(()=>Task.FromResult(snapshots.Verify(receipt+"x",1)),"tampered generation receipt rejected");
        await Reject<ArgumentException>(()=>Task.FromResult(snapshots.Verify(receipt,2)),"receipt cannot be reused by a different user");
        clock.Time=clock.Time.AddHours(25);await Reject<ArgumentException>(()=>Task.FromResult(snapshots.Verify(receipt,1)),"expired receipt rejected");clock.Time=clock.Time.AddHours(-25);
        plan.PlanSnapshot=new(Guid.NewGuid(),"FORGED",clock.Time,"generation","FORGED","FORGED");
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=plan,StartDate=new(2026,12,1)},1);
        var tripId=await db.Itineraries.Select(t=>t.ItineraryId).SingleAsync();
        var rows=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Stage).ToArrayAsync();
        Check(rows.Length==2 && rows.Single(s=>s.Stage=="generation").PayloadJson==originalJson && rows.Single(s=>s.Stage=="save_revalidation").ParentId==original.Id,
            "save stores the original signed generation plus independent server revalidation, ignoring forged preview metadata");
        Check(rows.All(s=>s.PayloadHash==PlanSnapshotService.Hash(s.PayloadJson)),"both immutable payloads have matching SHA-256 digests");
        await Reject<ArgumentException>(()=>service.SaveGeneratedItineraryAsync(new(){GeneratedData=plan,StartDate=new(2026,12,1)},1),"replayed receipt cannot create a second trip");
        var history=JsonSerializer.SerializeToElement(await snapshots.Read(tripId,1));
        Check(history.GetArrayLength()==2 && history.EnumerateArray().All(s=>s.GetProperty("TimelineStatus").GetString()=="current") &&
            !history.GetRawText().Contains("PayloadJson") && !history.GetRawText().Contains("EvidenceId"),"member summary exposes historical status without raw payload or source identifiers");
        var row=await db.PlanSnapshots.FirstAsync();row.PayloadJson="tampered";
        await Reject<InvalidOperationException>(()=>db.SaveChangesAsync(),"EF rejects attempts to rewrite snapshot history");db.ChangeTracker.Clear();
        var activity=await db.ItineraryDestinations.FirstAsync();activity.DurationMinutes++;
        await db.SaveChangesAsync();
        var changed=JsonSerializer.SerializeToElement(await snapshots.Read(tripId,1));
        Check(changed.EnumerateArray().All(s=>s.GetProperty("TimelineStatus").GetString()=="changed") &&
            await db.PlanSnapshots.AsNoTracking().AnyAsync(s=>s.PayloadJson==originalJson),"manual timeline edits mark history different without rewriting the original snapshot");
        var trip=await db.Itineraries.SingleAsync();trip.IsPublic=true;await db.SaveChangesAsync();
        await Reject<UnauthorizedAccessException>(()=>snapshots.Read(tripId,2),"public visibility does not expose private planning history");
        Actor(2);await Reject<UnauthorizedAccessException>(()=>service.GenerateItineraryAsync(new(){Destination="Đà Lạt",NumberOfDays=1,ReplanFromTripId=tripId}),"outsider cannot attach a replan to another trip");
        Actor(1);var replacement=(await service.GenerateItineraryAsync(new(){Destination="Đà Lạt",NumberOfDays=1,StartDate=new(2026,12,2),ReplanFromTripId=tripId}))!;
        var retainedInput=await snapshots.ReplanInput(tripId,1);
        Check(retainedInput.ReplanFromTripId==tripId && retainedInput.StartDate==new DateOnly(2026,12,1),"replan input is cloned from the saved stage and retains its original trip date");
        var newGeneration=snapshots.Verify(replacement.GenerationReceipt,1)!;
        Check(newGeneration.ParentId==rows.Single(s=>s.Stage=="save_revalidation").Id,"replanning links the new generation to the original saved snapshot");
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=replacement,StartDate=new(2026,12,2)},1);
        Check(await db.Itineraries.CountAsync()==2 && await db.PlanSnapshots.CountAsync()==4 && await db.PlanSnapshots.AnyAsync(s=>s.PayloadJson==originalJson),
            "saving a replacement creates a new trip and snapshot pair without altering the old trip history");
        var legacy=(await service.GenerateItineraryAsync(new(){Destination="Đà Lạt",NumberOfDays=1,StartDate=new(2026,12,3)}))!;legacy.GenerationReceipt=null;
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=legacy,StartDate=new(2026,12,3)},1);
        Check(await db.PlanSnapshots.CountAsync(s=>s.Stage=="save_only")==1,"legacy/unsigned save is explicitly save-only rather than fabricated generation history");
        db.ItineraryMembers.Add(new(){ItineraryId=tripId,UserId=2,Status="Pending",Role="Member"});await db.SaveChangesAsync();
        await Reject<UnauthorizedAccessException>(()=>snapshots.Read(tripId,2),"pending invitation does not grant access to snapshot history");
        var member=await db.ItineraryMembers.SingleAsync(m=>m.ItineraryId==tripId && m.UserId==2);member.Status="Accepted";await db.SaveChangesAsync();
        Check(JsonSerializer.SerializeToElement(await snapshots.Read(tripId,2)).GetArrayLength()==2,"accepted member can read the shared trip history");
        Actor(2);var revokedPlan=(await service.GenerateItineraryAsync(new(){Destination="Đà Lạt",NumberOfDays=1,StartDate=new(2026,12,4),ReplanFromTripId=tripId}))!;
        member.Status="Removed";await db.SaveChangesAsync();
        await Reject<UnauthorizedAccessException>(()=>service.SaveGeneratedItineraryAsync(new(){GeneratedData=revokedPlan,StartDate=new(2026,12,4)},2),
            "replan source membership is checked again at save after access is revoked");
        Actor(1);
        var oldClient=new AiItineraryResponse{Title="Legacy without planning input",Days=[new(){DayNumber=1,Destinations=[new(){
            LocationName="Legacy stop",ActivityType="visit",ExpectedArrivalTime="09:00",DurationMinutes=60,Notes="Synthetic"}]}]};
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=oldClient,StartDate=new(2026,12,5)},1);
        var oldTripId=await db.Itineraries.Where(t=>t.Title=="Legacy without planning input").Select(t=>t.ItineraryId).SingleAsync();
        var oldHistory=JsonSerializer.SerializeToElement(await snapshots.Read(oldTripId,1));
        Check(oldHistory.GetArrayLength()==1 && oldHistory[0].GetProperty("Stage").GetString()=="save_only" && oldHistory[0].GetProperty("TimelineStatus").GetString()=="current",
            "legacy save without input compares against authoritative stored timeline, not a missing request date");
        Console.WriteLine("PASS: KG-5.3 signed preview, immutable generation/save history, replay/expiry/owner gates, current timeline and replan lineage.");
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    private static async Task Reject<T>(Func<Task> action,string text)where T:Exception
    {try{await action();}catch(T){Console.WriteLine("PASS: "+text);return;}throw new Exception(text);}
}
