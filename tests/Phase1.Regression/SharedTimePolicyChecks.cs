using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SharedTimePolicyChecks
{
    private sealed class Model(AiItineraryResponse output):HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{response=JsonSerializer.Serialize(output)}))});
    }
    public static async Task Run()
    {
        var checks=0;void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        var manifest=JsonSerializer.Deserialize<NhaTrangCatalogMaintenance.Manifest>(await File.ReadAllTextAsync("docs/data/nha-trang-reviewed-20261124.json"),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        var rows=manifest.Items.Where(i=>i.Approve).ToArray();
        var pool=rows.Select((r,i)=>new ModelCatalogChoice("catalog:"+(i+1),r.Draft.Name,r.Draft.Address,ApprovedActivityContent.Resolve(r.Draft.SeedKey,r.Draft.Name,r.Draft.Address,r.Draft.SourceUrl),r.Draft.Kind)).ToArray();
        AiItineraryResponse Plan(int days)=>new(){Title="Shared time fixture",Days=Enumerable.Range(1,days).Select(n=>new AiItineraryDay{DayNumber=n}).ToList()};
        void Valid(AiItineraryRequest input,AiItineraryResponse result) {
            AiGeneratedScheduleQuality.Validate(result);ItineraryTimePolicy.ValidateWindow(input,result);
            foreach(var day in result.Days)foreach(var visit in day.Destinations.Where(d=>d.ActivityType=="visit")) {
                var index=day.Destinations.IndexOf(visit);var start=ItineraryTimePolicy.Minute(visit.ExpectedArrivalTime);var end=start+visit.DurationMinutes!.Value;
                if(index>0)Check(start-(ItineraryTimePolicy.Minute(day.Destinations[index-1].ExpectedArrivalTime)+day.Destinations[index-1].DurationMinutes)>=30,"missing transfer before visit");
                if(index+1<day.Destinations.Count)Check(ItineraryTimePolicy.Minute(day.Destinations[index+1].ExpectedArrivalTime)-end>=30,"missing return transfer before appointment");
            }
            checks++;
        }
        var partialInput=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=1,NumberOfPeople=2,ArrivalTime="12:00",DepartureTime="21:00",StartDate=new(2026,11,24)};
        var partial=Plan(1);NhaTrangBalancedSchedule.Apply(partialInput,partial,pool);Valid(partialInput,partial);
        Check(partial.Title=="Nha Trang 1 ngày · 2 người","model title/nights retained instead of confirmed input");
        Check(partial.Days[0].Destinations.Any(d=>d.LocationName=="Ăn trưa") && partial.Days[0].Destinations.Any(d=>d.ActivityType=="meal" && d.ExpectedArrivalTime=="18:00"),"partial day missing meals");
        Check(partial.Days[0].Destinations.Count(d=>pool.Any(p=>p.PlaceId==d.PlaceId && p.Kind=="attraction"))==1,"partial day crammed with attractions");
        var roomInput=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=2,ArrivalTime="12:00",DepartureTime="11:00",CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=false,StartDate=new(2026,11,24)};
        var rooms=Plan(2);NhaTrangBalancedSchedule.Apply(roomInput,rooms,pool);Valid(roomInput,rooms);
        Check(rooms.Days[0].Destinations.Single(d=>d.LocationName=="Nhận phòng").ExpectedArrivalTime=="14:00","checkin changed");
        Check(rooms.Days[0].Destinations.Where(d=>d.ActivityType=="visit").All(d=>ItineraryTimePolicy.Minute(d.ExpectedArrivalTime)>=870),"visit before checkin without luggage storage");
        Check(!rooms.Days[1].Destinations.Any(d=>d.ActivityType=="visit") && rooms.Days[1].Destinations.Any(d=>d.LocationName=="Ăn sáng"),"early departure forced visits or lost breakfast");
        Check(rooms.Days[1].Destinations.Single(d=>d.LocationName=="Trả phòng").ExpectedArrivalTime=="09:00","checkout not scheduled before departure buffer");
        Check(rooms.Days[1].Destinations.Single(d=>d.LocationName=="Di chuyển ra điểm khởi hành").ExpectedArrivalTime=="09:30","departure buffer lost");
        var missingRoom=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(rooms))!;
        missingRoom.Days[1].Destinations.RemoveAll(d=>d.LocationName=="Trả phòng");
        try{ItineraryTimePolicy.ValidateWindow(roomInput,missingRoom);throw new Exception("removed checkout accepted");}catch(ArgumentException){checks++;}
        var luggageInput=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=2,ArrivalTime="06:00",DepartureTime="21:00",CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=true};
        var luggage=Plan(2);NhaTrangBalancedSchedule.Apply(luggageInput,luggage,pool);Valid(luggageInput,luggage);
        Check(luggage.Days[0].Destinations.Any(d=>d.ActivityType=="visit" && ItineraryTimePolicy.Minute(d.ExpectedArrivalTime)<840),"confirmed luggage storage never unlocks morning");
        Check(luggage.Days[1].Destinations.Any(d=>d.ActivityType=="visit" && ItineraryTimePolicy.Minute(d.ExpectedArrivalTime)>=720),"confirmed luggage storage never unlocks checkout afternoon");
        var shortInput=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=1,ArrivalTime="18:00",DepartureTime="20:00"};
        try{NhaTrangBalancedSchedule.Apply(shortInput,Plan(1),pool);throw new Exception("impossible day accepted");}catch(ArgumentException){checks++;}
        var empty=Plan(1);empty.Days[0].Destinations.Add(new(){LocationName="Fake hotel",Address="unknown",ActivityType="logistics",ExpectedArrivalTime="10:00",DurationMinutes=30});
        AiGeneratedScheduleQuality.SeparateUnverified(empty);Check(empty.RequiresPlaceReview,"arbitrary logistics name bypasses place review");
        // The generic engine accepts another regional profile without a new provincial scheduler.
        var other=new AiItineraryRequest{Destination="Đà Nẵng",NumberOfDays=1};var otherPlan=Plan(1);
        var profile=new RegionalScheduleProfile("danang","Đà Nẵng",2,60,30,45,60,20,2,1,1,420,690,1080,540,810,960,1050);
        Check(RegionalItineraryScheduler.Apply(other,otherPlan,pool,profile) && otherPlan.Days[0].Destinations.Where(d=>d.ActivityType=="visit").All(d=>d.DurationMinutes is 30 or 60),"regional configuration not honored");
        // Pipeline: generic logistics survive quality binding; save revalidates and keeps time/cost snapshots.
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("shared-time-"+Guid.NewGuid()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        for(var i=0;i<rows.Length;i++) {var d=rows[i].Draft;db.LocationCatalogEntries.Add(new(){Id=i+1,LocationId=i+1,Location=new(){LocationId=i+1,Name=d.Name,Address=d.Address,Latitude=d.Latitude,Longitude=d.Longitude},Kind=d.Kind,City="Nha Trang",CityKey="nhatrang",NormalizedName=LocationCatalogService.Key(d.Name),Status="approved",IsActive=true,VerificationScope="name_address",SeedKey=d.SeedKey,SourceUrl=d.SourceUrl});}
        db.Users.Add(new(){UserId=1,Username="fixture",Email="time@example.invalid",PasswordHash="unused"});await db.SaveChangesAsync();
        var modelPlan=Plan(2);foreach(var day in modelPlan.Days) {
            for(var j=0;j<2;j++) {var p=pool[(day.DayNumber-1)*2+j];day.Destinations.Add(new(){PlaceId=p.PlaceId,LocationName=p.Name,Address=p.Address,ActivityType="visit",ExpectedArrivalTime=j==0?"09:00":"13:00",DurationMinutes=60,Notes=new string('x',100)});}
            day.Destinations.Add(new(){LocationName="Ăn trưa",Address="",ActivityType="meal",ExpectedArrivalTime="11:00",DurationMinutes=60,Notes=new string('x',100)});
            day.Destinations.Add(new(){LocationName="Ăn tối",Address="",ActivityType="meal",ExpectedArrivalTime="18:00",DurationMinutes=60,Notes=new string('x',100)});
            day.Destinations=day.Destinations.OrderBy(d=>d.ExpectedArrivalTime).ToList();
        }
        using var http=new HttpClient(new Model(modelPlan));var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["AI:Provider"]="Ollama",["Ollama:BaseUrl"]="http://fixture.invalid"}).Build();
        var service=new AiItineraryService(db,new GeminiService(http,config));
        var generated=(await service.GenerateItineraryAsync(roomInput))!;
        Check(!generated.RequiresPlaceReview && generated.UnscheduledSuggestions.Count==0,"shared logistics incorrectly removed");
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=generated,StartDate=new(2026,11,24)},1);
        var saved=await db.Itineraries.Include(i=>i.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location).SingleAsync();
        Check(saved.ItineraryDays.Count==2 && TripEstimateService.ReadSavedContext(saved)?.Estimation?.ScheduleStatus=="current","shared plan snapshot not preserved on save");
        var context=TripEstimateService.ReadSavedContext(saved);
        var broken=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(modelPlan))!;
        foreach(var day in broken.Days)foreach(var item in day.Destinations.Where(p=>p.ActivityType=="visit")) {
            item.PlaceId=pool[0].PlaceId;item.LocationName=pool[0].Name;item.Address=pool[0].Address;
        }
        using(var brokenHttp=new HttpClient(new Model(broken))) {
            var fallback=(await new AiItineraryService(db,new GeminiService(brokenHttp,config)).GenerateItineraryAsync(new(){Destination="Nha Trang",NumberOfDays=2}))!;
            Check(fallback.Warnings.Any(w=>w.Contains("Chưa có thứ tự địa điểm từ AI đủ điều kiện")) && fallback.Days.SelectMany(d=>d.Destinations).Count(p=>p.ActivityType=="visit" && p.PlaceValidation?.Status=="catalog_matched")>=4,"invalid model did not yield disclosed deterministic selection");
        }
        Directory.CreateDirectory("tmp");await File.WriteAllTextAsync("tmp/shared-time-saved.json",JsonSerializer.Serialize(new{title=saved.Title,aiPlanningContext=context,days=saved.ItineraryDays.OrderBy(d=>d.DayNumber).Select(d=>new{date=d.Date,dayNumber=d.DayNumber,destinations=d.ItineraryDestinations.OrderBy(p=>p.VisitOrder).Select(p=>new{destinationId=p.DestinationId,expectedArrivalTime=p.ExpectedArrivalTime,durationMinutes=p.DurationMinutes,notes=p.Notes,activityType=p.ActivityType,location=new{name=p.Location!.Name,address=p.Location.Address}})})},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
        var moved=JsonSerializer.Deserialize<AiItineraryResponse>(JsonSerializer.Serialize(generated))!;moved.Days[0].Destinations.First(d=>d.ActivityType=="visit").ExpectedArrivalTime="08:00";
        try{await service.SaveGeneratedItineraryAsync(new(){GeneratedData=moved,StartDate=new(2026,11,24)},1);throw new Exception("outside-window edit saved");}catch(ArgumentException){checks++;}
        var selectedLocation=generated.Days.SelectMany(day=>day.Destinations).First(p=>p.ActivityType=="visit").LocationId;
        var selectedRow=await db.Locations.SingleAsync(p=>p.LocationId==selectedLocation);selectedRow.Latitude=null;selectedRow.Longitude=null;await db.SaveChangesAsync();
        try{await service.SaveGeneratedItineraryAsync(new(){GeneratedData=generated,StartDate=new(2026,11,24)},1);throw new Exception("coordinates removed after generation but save accepted");}catch(ArgumentException){checks++;}
        Console.WriteLine($"Shared time policy: {checks} checks passed; isolated DB and fake model only.");
    }
}

