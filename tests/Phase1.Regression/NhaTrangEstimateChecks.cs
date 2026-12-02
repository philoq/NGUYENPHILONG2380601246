using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class NhaTrangEstimateChecks
{
    public static async Task Run()
    {
        int checks=0; void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("nha-estimate-"+Guid.NewGuid()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        void Entry(int id,string name,string kind,double? lat,double? lon) => db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,Location=new(){LocationId=id,Name=name,Address="Địa chỉ "+id,Latitude=lat,Longitude=lon},Kind=kind,City="Nha Trang",CityKey="nhatrang",NormalizedName=LocationCatalogService.Key(name),Status="approved",IsActive=true,VerificationScope="name_address",SourceUrl="https://example.invalid/"+id});
        Entry(1,"Tháp Bà Pô Nagar","attraction",12.265,109.196); Entry(2,"Hòn Chồng","attraction",12.273,109.207);
        Entry(3,"Cà phê mẫu","cafe",null,null);Entry(4,"Nhà hàng mẫu","restaurant",null,null);
        db.Users.Add(new(){UserId=1,Username="fixture",Email="estimate@example.invalid",PasswordHash="unused"});await db.SaveChangesAsync();
        AiItineraryDestination Place(int id,string name,string time,string type="visit")=>new(){LocationId=id,PlaceId="catalog:"+id,LocationName=name,Address="Địa chỉ "+id,ExpectedArrivalTime=time,DurationMinutes=60,ActivityType=type,Latitude=0,Longitude=0,CostEstimation=999999};
        AiItineraryDestination Meal(string name,string time)=>new(){LocationName=name,Address="",ExpectedArrivalTime=time,DurationMinutes=45,ActivityType="meal"};
        var input = new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=1,NumberOfPeople=2,StartDate=new(2026,11,24),Budget=2000000};
        var plan = new AiItineraryResponse{Title="Nha Trang dự trù fixture",PlanningInput=input,Days=[new(){DayNumber=1,Destinations=[Meal("Ăn sáng","07:00"),Place(1,"Tháp Bà Pô Nagar","09:00"),Place(2,"Hòn Chồng","11:00"),Meal("Ăn trưa","12:30"),Place(3,"Cà phê mẫu","16:00"),Place(4,"Nhà hàng mẫu","18:00","meal")]}]};
        var service=new NhaTrangEstimateService(db);
        var times=string.Join("|",plan.Days[0].Destinations.Select(d=>d.ExpectedArrivalTime));
        await service.Apply(input,plan);var estimate=plan.Estimation!;
        Check(estimate.Days[0].Costs.Count==6,"activities missing costs");
        Check(estimate.Days[0].Costs.Single(c=>c.Name=="Ăn sáng").Amount==new AiMoneyRange(80000,160000),"meal not multiplied by guests");
        Check(estimate.Days[0].Costs.Single(c=>c.Name=="Nhà hàng mẫu").Category=="dinner","restaurant counted as attraction");
        Check(estimate.Days[0].Costs.All(c=>c.Basis=="estimated"),"assumptions promoted to verified prices");
        Check(estimate.Days[0].Legs.Count(l=>l.Status=="estimated")==1,"invented coords or skipped unknown middle activity");
        var leg=estimate.Days[0].Legs.Single(l=>l.Status=="estimated");
        Check(leg.StraightKm>1 && leg.Cost!.Lower>0,"client zero coordinates used instead of canonical coordinates");
        Check(estimate.Missing.Any(m=>m.Contains("di chuyển chưa tính")) && estimate.Missing.Any(m=>m.Contains("lưu trú")),"incomplete scope hidden");
        Check(estimate.CoreTotal!.Lower==660000+leg.Cost!.Lower && estimate.CoreTotal.Upper==1680000+leg.Cost.Upper,"total double counted or incorrect");
        Check(plan.Days[0].Destinations.All(d=>d.CostEstimation==null) && plan.EstimatedActivityTotal==null,"model scalar retained");
        Check(times==string.Join("|",plan.Days[0].Destinations.Select(d=>d.ExpectedArrivalTime)),"cost estimate rescheduled activities");
        await service.Apply(input,plan);Check(plan.Estimation!.Total==estimate.Total,"repeat changed total/double counted");
        var reduced=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(plan))!;
        reduced.Days[0].Destinations.RemoveAt(4);await service.Apply(input,reduced);
        Check(reduced.Estimation!.Days[0].Costs.Count==5 && reduced.Estimation.CoreTotal!.Lower==580000+leg.Cost!.Lower,"removed activity still counted");
        var twoDays=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(plan))!;
        var secondDay=JsonSerializer.Deserialize<AiItineraryDay>(JsonSerializer.Serialize(plan.Days[0]))!;secondDay.DayNumber=2;twoDays.Days.Add(secondDay);
        var twoDayInput=JsonSerializer.Deserialize<AiItineraryRequest>(JsonSerializer.Serialize(input))!;twoDayInput.NumberOfDays=2;
        await service.Apply(twoDayInput,twoDays);
        Check(twoDays.Estimation!.Total==new AiMoneyRange(estimate.Total.Lower*2,estimate.Total.Upper*2),"multi-day total not summed exactly once");
        input.NumberOfPeople=5;await service.Apply(input,plan);
        var large=plan.Estimation!;
        Check(large.Days[0].Costs.Single(c=>c.Name=="Ăn sáng").Amount.Lower==200000,"guest change not recomputed");
        Check(large.Days[0].Legs.Single(l=>l.Status=="estimated").Cost!.Lower==leg.Cost!.Lower*2,"taxi capacity not rounded to 2 vehicles");
        input.Transport="motorbike";await service.Apply(input,plan);
        Check(plan.Estimation!.Days[0].Costs.Single(c=>c.Category=="transport_rental").Quantity==3,"rental capacity incorrect");
        input.Transport="unknown";await service.Apply(input,plan);
        Check(plan.Estimation!.Days[0].Legs.All(l=>l.Cost==null),"unsupported transport silently priced");
        input.Transport="taxi";input.NumberOfPeople=2;
        db.LocationCatalogEntries.Single(e=>e.Id==2).Status="pending";await db.SaveChangesAsync();await service.Apply(input,plan);
        Check(plan.Estimation!.Days[0].Legs.All(l=>l.Status=="unknown"),"unapproved coordinates used");
        db.LocationCatalogEntries.Single(e=>e.Id==2).Status="approved";await db.SaveChangesAsync();
        // A forged client estimate is discarded by the actual save pipeline.
        plan.Estimation!.Total=new(1,1);
        using var http = new HttpClient();
        var config=new Microsoft.Extensions.Configuration.ConfigurationBuilder().AddInMemoryCollection().Build();
        await new AiItineraryService(db,new GeminiService(http,config)).SaveGeneratedItineraryAsync(new(){GeneratedData=plan,StartDate=new(2026,11,24)},1);
        var saved=await db.Itineraries.Include(i=>i.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location).SingleAsync();
        var context=TripEstimateService.ReadSavedContext(saved)!;
        Check(context.Estimation?.Total==estimate.Total && context.Estimation.ScheduleStatus=="current","saved estimate lost, trusted client, or mismatched schedule key");
        Directory.CreateDirectory("tmp");
        await File.WriteAllTextAsync("tmp/nha-trang-estimate-saved.json",JsonSerializer.Serialize(new{title=saved.Title,aiPlanningContext=context,days=saved.ItineraryDays.OrderBy(d=>d.DayNumber).Select(d=>new{date=d.Date,dayNumber=d.DayNumber,destinations=d.ItineraryDestinations.OrderBy(p=>p.VisitOrder).Select(p=>new{destinationId=p.DestinationId,expectedArrivalTime=p.ExpectedArrivalTime,durationMinutes=p.DurationMinutes,activityType=p.ActivityType,notes=p.Notes,location=new{name=p.Location!.Name,address=p.Location.Address}})})},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
        Console.WriteLine($"Nha Trang estimate: {checks} checks passed, including real save pipeline with isolated database.");
    }
}
