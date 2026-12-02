using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class TravelExperienceChecks
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    public static async Task Run()
    {
        var profiles=KgTravelProfiles.Load();KgTravelProfiles.Validate(profiles);
        Check(profiles.Length==12 && profiles.All(p=>p.SourceFact!=p.Activity),"twelve profiles separate source observations from application suggestions");
        Check(KgTravelProfiles.RequestsLightWalk("Thích đi bộ nhẹ và ngắm cảnh") && KgTravelProfiles.RequestsLightWalk("Đi dạo ven hồ") &&
            !KgTravelProfiles.RequestsLightWalk("Leo núi") && profiles.Where(KgTravelProfiles.SupportsLightWalk)
                .Select(p=>p.CatalogId).ToHashSet().SetEquals([1,9,18,19,35]),"light walking matches only the reviewed activity profiles for that preference");
        Check(KgTravelProfiles.MatchesPreferences(["photography"],"chụp ảnh") && !KgTravelProfiles.MatchesPreferences(["nature"],"kiến trúc"),"Vietnamese experience preferences match explicit tags");
        var p=profiles.Single(x=>x.CatalogId==36);
        Check(KgTravelProfiles.ProfileHash(p)!=KgTravelProfiles.ProfileHash(p with{DefaultMinutes=75}),"review digest binds suggested duration, not only source observation");
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();var access=new CatalogAccess(http,config);
        var graph=new KnowledgeGraphService(kg,db,access,KgOntology.Default);await graph.InitializeContract(default);await graph.InitializeOperationalContract(default);
        var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public"};
        kg.AddRange(root,new KgPlace{EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding{EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=36});await kg.SaveChangesAsync();
        db.Locations.Add(new(){LocationId=36,Name=p.Name,Latitude=11.94,Longitude=108.42});
        db.LocationCatalogEntries.Add(new(){Id=36,LocationId=36,City="Đà Lạt",CityKey="dalat",Kind="attraction",Status="approved",IsActive=true,Revision="test"});await db.SaveChangesAsync();
        var reader=new KgTravelProfiles(kg,db);Check((await reader.ForPlanning([36])).Count==0,"manifest alone cannot enable unreviewed content");
        var review=new KgOperatingReview(kg,db,access);
        var draft=new KgOperatingDraft(root.Id,p.SourceUrl,p.Locator,p.CheckedAt,"Synthetic review",ServiceScope:KgTravelProfiles.Scope,
            Hours:new("unknown","Asia/Ho_Chi_Minh",[]),ReferenceFacts:[new("scope",p.SourceFact)],AppProfileHash:KgTravelProfiles.ProfileHash(p));
        var row=await review.Submit(draft,default);Check((await reader.ForPlanning([36])).Count==0,"pending evidence cannot enrich public planner");
        await review.Review(new(row.VersionId,row.Revision,"approve","Synthetic approved profile",row.Fields.Select(f=>f.AssertionId).ToArray()),default);
        Check((await reader.ForPlanning([36])).Count==1,"approved matching source and profile digest enable enrichment");
        Check((await new KgPublicReferences(kg).Read(root.Id,default)).Length==0,"experience observations do not pollute operational references");
        var aged=new KgPublicReferences(kg,new FutureClock(p.CheckedAt.AddDays(31)));
        Check((await aged.Read(root.Id,default,serviceScope:KgTravelProfiles.Scope)).Length==0,"stale experience source is withheld");
        var before=await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",Preferences="chụp ảnh"});
        var after=await new KgPlannerCandidates(db,kg,reader).Retrieve(new(){Destination="Đà Lạt",Preferences="chụp ảnh"});
        Check(after.Candidates.Single().Score==before.Candidates.Single().Score+20 && !after.Candidates.Single().ModelEligible,"experience tags improve ranking without granting model source rights");
        root=await kg.Entities.SingleAsync(e=>e.Id==root.Id);root.Visibility="control";await kg.SaveChangesAsync();Check((await reader.ForPlanning([36])).Count==0,"private root disables profile");root.Visibility="public";await kg.SaveChangesAsync();
        var entry=await db.LocationCatalogEntries.Include(c=>c.Location).SingleAsync();entry.Location.Name="Nhà thờ Du Sinh";await db.SaveChangesAsync();
        Check((await reader.ForPlanning([36])).Count==0,"catalog ID cannot reuse another place profile");entry.Location.Name=p.Name;await db.SaveChangesAsync();
        var other=await review.Submit(draft with{AppProfileHash=KgTravelProfiles.ProfileHash(p with{DefaultMinutes=75})},default);
        await review.Review(new(other.VersionId,other.Revision,"approve","Different digest",other.Fields.Select(f=>f.AssertionId).ToArray()),default);
        Check((await reader.ForPlanning([36])).Count==0,"changed profile requires review matching deployed manifest");
        var policy=await kg.Policies.SingleAsync();var revoked=JsonSerializer.Deserialize<KgSourcePolicy>(JsonSerializer.Serialize(policy))!;
        revoked.Id=Guid.NewGuid();revoked.Version="test-revoked";revoked.RecordedAt=DateTime.UtcNow;revoked.AllowDisplay=false;kg.Policies.Add(revoked);
        await kg.SaveChangesAsync();Check((await reader.ForPlanning([36])).Count==0,"revoked display rights disable enrichment");
        var published=profiles.Select(x=>new CuratedDalatPlanner.PublishedPlace(x.CatalogId,x.Name,"Đà Lạt","attraction",11.94,108.44,x.SourceUrl,"2026-11-11",60)).ToArray();
        var request=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2,Preferences="chụp ảnh",ArrivalTime="06:00",DepartureTime="21:00"};
        var plan=CuratedDalatPlanner.Plan(request,published:published,experienceProfiles:profiles.ToDictionary(x=>x.CatalogId));
        var visits=plan.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit").ToArray();
        Check(visits.Any(v=>v.Notes.Contains("Thời lượng gợi ý:")) && visits.Where(v=>profiles.Any(x=>DalatPlanningIdentity.SameName(x.Name,v.LocationName))).All(v=>v.Notes.Contains(KgTravelProfiles.Assumption)),"planned content retains duration assumptions and source link");
        Check(visits.Select(v=>v.LocationName).Distinct().Count()==visits.Length,"enrichment preserves nonduplicate visits");
        foreach(var day in plan.Days){var events=day.Destinations.OrderBy(d=>d.ExpectedArrivalTime).ToArray();for(var i=1;i<events.Length;i++)Check(TimeOnly.Parse(events[i-1].ExpectedArrivalTime).ToTimeSpan().TotalMinutes+(events[i-1].DurationMinutes??0)<=TimeOnly.Parse(events[i].ExpectedArrivalTime).ToTimeSpan().TotalMinutes,"enriched activities do not overlap");}
        var fallback=CuratedDalatPlanner.Plan(request,published:published);
        Check(!fallback.Days.SelectMany(d=>d.Destinations).Any(d=>d.Notes.Contains("Thời lượng gợi ý:")),"missing approved profiles retain original planner fallback");
        Check(!JsonSerializer.Serialize(new KgOperatingDraft(root.Id,p.SourceUrl,p.Locator,p.CheckedAt,"x",Hours:new("unknown","Asia/Ho_Chi_Minh",[])),KgOperatingReview.Json).Contains("appProfileHash"),"null profile metadata preserves historic draft hashes");
    }
    sealed class FutureClock(DateTimeOffset now):TimeProvider{public override DateTimeOffset GetUtcNow()=>now;}
}
