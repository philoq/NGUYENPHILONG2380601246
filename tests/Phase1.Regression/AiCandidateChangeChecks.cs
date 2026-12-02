using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class AiCandidateChangeChecks
{
    private sealed class Clock:TimeProvider { public DateTimeOffset Now=DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow()=>Now; }
    private sealed class NoNetwork:HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken c)=>throw new Exception("Unexpected network"); }
    private sealed class PhotonSource:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken c)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"features\":[{\"properties\":{\"name\":\"Chùa Photon Mẫu\",\"city\":\"Nha Trang\",\"countrycode\":\"VN\",\"osm_type\":\"W\",\"osm_id\":123,\"street\":\"Đường mẫu\"},\"geometry\":{\"type\":\"Point\",\"coordinates\":[109.18,12.25]}}]}")});
    }
    public static async Task Run()
    {
        int checks=0;
        void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
        async Task Reject(Func<Task> action,string message){try{await action();}catch(CandidateChangeConflictException){checks++;return;}throw new Exception(message);}
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("choice-"+Guid.NewGuid()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["KnowledgeGraph:SupplementalPhoton:Enabled"]="false"}).Build();
        var accessor=new HttpContextAccessor{HttpContext=new DefaultHttpContext()};
        using var http=new HttpClient(new NoNetwork());
        var catalog=new LocationCatalogService(db,new CatalogAccess(accessor,config));
        var candidates=new AiPlaceCandidates(catalog,new PhotonClient(http,config),config,accessor);
        var entry=new LocationCatalogEntry{Id=1,LocationId=1,Location=new Location{LocationId=1,Name="Chùa Mẫu",Address="1 Đường mẫu, Nha Trang",Latitude=12.25,Longitude=109.18},City="Nha Trang",CityKey=LocationCatalogService.Key("Nha Trang"),NormalizedName=LocationCatalogService.Key("Chùa Mẫu"),SearchText=LocationCatalogService.Key("Chùa Mẫu Nha Trang"),Status="approved",IsActive=true,VerificationScope="name_address",SourceUrl="https://example.invalid/place"};
        db.LocationCatalogEntries.Add(entry);await db.SaveChangesAsync();
        using var cache=new CandidateChangeCache();var clock=new Clock();
        var service=new AiCandidateChangeService(db,candidates,cache,new EphemeralDataProtectionProvider(),clock:clock);
        AiItineraryResponse Plan()=>new(){Title="Choice fixture",PlanningInput=new(){Destination="Nha Trang",NumberOfDays=1},Days=[new(){DayNumber=1,Destinations=[new(){LocationName="Chùa Mẫu",Address="Địa chỉ cũ",ExpectedArrivalTime="09:00",DurationMinutes=60},new(){LocationName="Ăn trưa",ExpectedArrivalTime="12:00",DurationMinutes=60,ActivityType="meal",Notes="keep"}]}]};
        AiCandidateChangeRequest Request(AiItineraryResponse p)=>new(p,1,0,"catalog",1);
        var plan=Plan();var before=JsonSerializer.Serialize(plan);var preview=await service.Preview(Request(plan),1);
        Check(JsonSerializer.Serialize(plan)==before,"preview mutated draft");
        Check(preview.CanApply && preview.Candidate.CatalogId==1,"approved candidate should preview");
        Check(preview.Warnings.Any(w=>w.Contains("chưa tính")),"missing costs in regional estimate must be explicit");
        Check(await db.Locations.CountAsync()==1,"preview wrote location");
        var applied=await service.Apply(new(preview.PreviewId,plan),1);
        Check(applied.Estimation?.ProfileVersion=="nha-trang-assumptions-v1" && applied.Estimation.Missing.Count>0,"candidate change lost regional incomplete estimate");
        Check(applied.Days[0].Destinations[0].Address==entry.Location.Address,"canonical address missing");
        Check(applied.Days[0].Destinations[0].ExpectedArrivalTime=="09:00" && applied.Days[0].Destinations[1].Notes=="keep","other activity or time changed");
        Check(JsonSerializer.Serialize(plan)==before,"apply mutated input");
        service.ValidateForSave(applied.Days[0].Destinations[0],1);checks++;
        await Reject(()=>Task.Run(()=>service.ValidateForSave(applied.Days[0].Destinations[0],2)),"receipt crossed accounts");
        applied.Days[0].Destinations[0].Latitude=0;
        await Reject(()=>Task.Run(()=>service.ValidateForSave(applied.Days[0].Destinations[0],1)),"tampered coordinates accepted");
        await Reject(()=>service.Apply(new(preview.PreviewId,plan),2),"preview crossed accounts");
        plan.Title="changed";await Reject(()=>service.Apply(new(preview.PreviewId,plan),1),"changed draft accepted");
        plan=Plan();var overlap=Plan();overlap.Days[0].Destinations[1].ExpectedArrivalTime="09:30";
        var blocked=await service.Preview(Request(overlap),1);Check(!blocked.CanApply && blocked.Issues.Any(x=>x.Contains("chồng giờ")),"overlap accepted");
        await Reject(()=>service.Apply(new(blocked.PreviewId,overlap),1),"blocked preview applied");
        var duplicate=Plan();duplicate.Days[0].Destinations[1].LocationName="Chùa Mẫu";duplicate.Days[0].Destinations[1].Address=entry.Location.Address;duplicate.Days[0].Destinations[1].PlaceId="catalog:1";
        Check(!(await service.Preview(Request(duplicate),1)).CanApply,"duplicate accepted");
        await Reject(()=>service.Preview(new(plan,1,0,"catalog",999),1),"arbitrary candidate accepted");
        var current=await service.Preview(Request(plan),1);entry.Location.Address="2 Đường mẫu, Nha Trang";await db.SaveChangesAsync();
        await Reject(()=>service.Apply(new(current.PreviewId,plan),1),"changed source accepted");
        current=await service.Preview(Request(plan),1);entry.IsActive=false;await db.SaveChangesAsync();
        await Reject(()=>service.Apply(new(current.PreviewId,plan),1),"inactive source accepted");
        entry.IsActive=true;await db.SaveChangesAsync();current=await service.Preview(Request(plan),1);clock.Now=clock.Now.AddMinutes(6);
        await Reject(()=>service.Apply(new(current.PreviewId,plan),1),"expired preview accepted");
        Check(await db.Locations.CountAsync()==1 && await db.Itineraries.CountAsync()==0,"flow persisted a trip or catalog location");
        entry.City="Đà Lạt";entry.CityKey=LocationCatalogService.Key(entry.City);entry.SearchText=LocationCatalogService.Key("Chùa Mẫu Đà Lạt");
        entry.Location.Address="1 Đường mẫu, Đà Lạt";entry.Location.Latitude=11.94;entry.Location.Longitude=108.44;await db.SaveChangesAsync();
        var dalat=Plan();dalat.PlanningInput!.Destination="Đà Lạt";
        var dalatPreview=await service.Preview(Request(dalat),1);
        Check(dalatPreview.CanApply && dalatPreview.AfterTotal!=null,"Dalat estimates missing or unnecessarily blocked: "+string.Join("; ",dalatPreview.Issues));
        clock.Now=clock.Now.AddSeconds(2);var dalatApplied=await service.Apply(new(dalatPreview.PreviewId,dalat),1);
        Check(dalatApplied.Estimation?.Days.SelectMany(d=>d.Costs).Any()==true,"updated cost breakdown missing");
        Check(dalatPreview.ScheduleChanges?.Length>0 && dalatApplied.Days[0].Destinations.Single(d=>d.LocationName=="Ăn trưa").ExpectedArrivalTime=="12:00","generated slots not disclosed or fixed activity changed");
        config["KnowledgeGraph:SupplementalPhoton:Enabled"]="true";
        config["KnowledgeGraph:SupplementalPhoton:UserAgent"]="Fixture/1.0 (+https://example.invalid/contact)";
        using var photonHttp=new HttpClient(new PhotonSource());
        var photonCandidates=new AiPlaceCandidates(catalog,new PhotonClient(photonHttp,config,clock),config,accessor);
        var photonService=new AiCandidateChangeService(db,photonCandidates,cache,new EphemeralDataProtectionProvider(),clock:clock);
        plan=Plan();plan.Days[0].Destinations[0].LocationName="Chùa Photon Mẫu";
        preview=await photonService.Preview(new(plan,1,0,"photon",SourceUrl:"https://www.openstreetmap.org/way/123"),1);
        Check(preview.CanApply && preview.Candidate.VerificationScope=="unverified","Photon was treated as approved");
        applied=await photonService.Apply(new(preview.PreviewId,plan),1);
        db.Users.Add(new User{UserId=1,Username="fixture",Email="choice@example.invalid",PasswordHash="unused"});await db.SaveChangesAsync();
        await new AiItineraryService(db,new GeminiService(new HttpClient(),config),candidateChanges:photonService).SaveGeneratedItineraryAsync(new(){GeneratedData=applied},1);
        var saved=await db.ItineraryDestinations.Include(d=>d.Location).SingleAsync(d=>d.Location!.Name=="Chùa Photon Mẫu");
        Check(saved.Location!.Latitude==12.25 && saved.Location.Longitude==109.18,"signed representative coordinates lost on save");
        Check(saved.Notes!.Contains("ODbL") && await db.LocationCatalogEntries.CountAsync()==1,"source attribution lost or catalog published");
        Console.WriteLine($"Candidate change: {checks} checks passed (isolated database, no network).");
    }
}
