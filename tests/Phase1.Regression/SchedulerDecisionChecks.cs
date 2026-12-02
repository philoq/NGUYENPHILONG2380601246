using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SchedulerDecisionChecks
{
    public static async Task Run()
    {
        var input=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=3,NumberOfPeople=2,
            ArrivalTime="09:00",DepartureTime="14:00",CheckInTime="14:00",CheckOutTime="11:00",CanStoreLuggage=true};
        var traced=CuratedDalatPlanner.Plan(input);var plain=CuratedDalatPlanner.Plan(input,recordDecisions:false);
        Check(JsonSerializer.Serialize(traced)==JsonSerializer.Serialize(plain),"recording decisions does not change any serialized activity, time, cost or warning");
        Check(traced.SchedulerObservations.Any(o=>o.Step.Code=="selected_initially") && traced.SchedulerObservations.Any(o=>o.Step.Code=="window_insufficient"),"selection and actual failed windows are recorded at evaluation");
        var capacityPlan=CuratedDalatPlanner.Plan(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2,Pace="relaxed",ArrivalTime="06:00",DepartureTime="22:00"});
        var capacity=capacityPlan.SchedulerObservations.Where(o=>o.Step.Code=="not_considered_capacity").ToArray();
        Check(capacity.Length>0 && capacity.All(o=>!capacityPlan.SchedulerObservations.Any(e=>e.PlaceKey==o.PlaceKey && e.Step.DayNumber==o.Step.DayNumber && e.Step.Stage=="selection")),
            "capacity explanation applies only to candidates never examined that day");
        var blocked=CuratedDalatPlanner.Plan(input,operationRiskNames:["Thác Datanla"]);
        Check(blocked.SchedulerObservations.Any(o=>o.Name=="Thác Datanla" && o.Step.Code=="held_operation"),"operation rejection comes from actual filter");
        var forged=JsonSerializer.Deserialize<AiItineraryResponse>("{\"SchedulerObservations\":[{\"PlaceKey\":\"catalog:1\",\"Name\":\"forged\"}]}")!;
        Check(forged.SchedulerObservations.Count==0,"client JSON cannot supply runtime scheduling observations");
        await SnapshotNames();
        Console.WriteLine("PASS: scheduler decision provenance, unchanged schedule, capacity semantics, ignored client trace and current public history labels.");
    }
    private static async Task SnapshotNames()
    {
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new(){UserId=1,Username="decision-fixture",Email="test@example.org",PasswordHash="unused"});
        db.Itineraries.Add(new(){ItineraryId=1,OwnerId=1,Title="Decision history",StartDate=new(2026,12,1),EndDate=new(2026,12,1)});
        db.Locations.AddRange(new Location{LocationId=1,Name="Tên công khai hiện tại"},new Location{LocationId=2,Name="PRIVATE_DRAFT_LABEL"});
        db.LocationCatalogEntries.AddRange(new LocationCatalogEntry{Id=1,LocationId=1,Status="approved",IsActive=true},new LocationCatalogEntry{Id=2,LocationId=2,Status="pending",IsActive=true});await db.SaveChangesAsync();
        var steps=new[]{new PlannerDecisionStep(1,"selection","selected_initially","Được chọn ban đầu."),new PlannerDecisionStep(1,"estimate","dropped_timing","Không đủ thời gian di chuyển.")};
        var candidate=new PlannerKnowledgeCandidate(1,1,null,"HISTORICAL_LABEL", "attraction","center",true,false,true,1,"v1",[],[],false,1,2,"dropped_timing","Không đủ thời gian.",steps);
        var plan=new AiItineraryResponse{PlanningInput=new(){Destination="Đà Lạt",NumberOfDays=1},KnowledgeSelection=new("v","available","ollama_bounded_rerank",DateTimeOffset.UtcNow,"hash",2,
            [candidate,candidate with{CatalogId=2,LocationId=2,Name="HISTORICAL_PRIVATE_LABEL"}],[],[])};
        var service=new PlanSnapshotService(db,new EphemeralDataProtectionProvider(),new HttpContextAccessor());
        var payload=service.Capture(plan,"generation",null);var json=JsonSerializer.Serialize(payload);
        db.PlanSnapshots.Add(new(){Id=payload.Id,ItineraryId=1,ActorId=1,Stage="generation",PayloadJson=json,PayloadHash=PlanSnapshotService.Hash(json),CapturedAt=DateTimeOffset.UtcNow});await db.SaveChangesAsync();
        var history=JsonSerializer.SerializeToElement(await service.Read(1,1));var items=history[0].GetProperty("CandidateDecisions");
        Check(items[0].GetProperty("CurrentName").GetString()=="Tên công khai hiện tại" && items[1].GetProperty("CurrentName").ValueKind==JsonValueKind.Null &&
            !history.GetRawText().Contains("HISTORICAL_LABEL") && !history.GetRawText().Contains("PRIVATE_DRAFT_LABEL"),"history resolves only current approved catalog names, never retained or draft labels");
        Check(items[0].GetProperty("SchedulerSteps").GetArrayLength()==2 && items[0].GetProperty("ModelRank").GetInt32()==2,"history preserves initial choice, later rejection and independent model rank");
        (await db.LocationCatalogEntries.SingleAsync(c=>c.Id==1)).Status="archived";await db.SaveChangesAsync();
        var archived=JsonSerializer.SerializeToElement(await service.Read(1,1));
        Check(archived[0].GetProperty("CandidateDecisions")[0].GetProperty("CurrentName").ValueKind==JsonValueKind.Null && (await db.PlanSnapshots.SingleAsync()).PayloadJson==json,
            "archived label falls back to ID without rewriting history");
    }
    private static void Check(bool valid,string name){if(!valid)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
}
