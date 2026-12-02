using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class AiPlaceCandidateChecks
{
    private static int checks;
    private static void Check(bool ok,string message) { if(!ok)throw new Exception(message);checks++; }
    private sealed class Clock:TimeProvider { public DateTimeOffset Now=DateTimeOffset.UtcNow.AddYears(2); public override DateTimeOffset GetUtcNow()=>Now; }
    private sealed class Source:HttpMessageHandler
    {
        public int Calls; public string? Url;
        public Func<CancellationToken,Task<HttpResponseMessage>> Reply=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"features\":[]}")});
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) { Calls++;Url=request.RequestUri!.ToString();return Reply(ct); }
    }
    private static AiItineraryResponse Plan(params string[] names)=>new() {Title="Candidate fixture",Days=[new(){DayNumber=1,Destinations=names.Select(n=>new AiItineraryDestination {
        LocationName=n,Address="",ExpectedArrivalTime="08:00",DurationMinutes=60,Notes="original",Latitude=11.9,Longitude=108.4,
        PlaceValidation=new("unverified",["fixture"])}).ToList()}]};
    private static object Feature(string name="Dinh I",string city="Đà Lạt",long id=1,double lat=11.94,double lon=108.46,string country="VN")=>new {
        properties=new Dictionary<string,object>{{"name",name},{"city",city},{"osm_type","W"},{"osm_id",id},{"countrycode",country},{"housenumber","1"},{"street","Đường mẫu"}},
        geometry=new{type="Point",coordinates=new[]{lon,lat}}};
    private static AiPlaceCandidate[] Parse(string query,string city,params object[] features)
    {
        var method=typeof(AiPlaceCandidates).GetMethod("ReadPhoton",BindingFlags.Static|BindingFlags.NonPublic)!;
        return (AiPlaceCandidate[])method.Invoke(null,[JsonSerializer.Serialize(new{features}),query,city,""])!;
    }
    public static async Task Run()
    {
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("candidate-"+Guid.NewGuid())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var accessor=new HttpContextAccessor {HttpContext=new DefaultHttpContext()};
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
            ["KnowledgeGraph:SupplementalPhoton:Enabled"]="false",["KnowledgeGraph:SupplementalPhoton:UserAgent"]="Fixture/1.0 (+https://example.invalid/contact)"}).Build();
        using var source=new Source();using var client=new HttpClient(source);
        var clock=new Clock();
        var catalog=new LocationCatalogService(db,new CatalogAccess(accessor,config));
        var service=new AiPlaceCandidates(catalog,new PhotonClient(client,config,clock),config,accessor);
        LocationCatalogEntry Entry(int id,string name,string city="Đà Lạt",string status="approved")=>new() {
            Id=id,LocationId=id,Location=new Location {LocationId=id,Name=name,Address=id+" Đường mẫu, "+city},City=city,CityKey=LocationCatalogService.Key(city),
            NormalizedName=LocationCatalogService.Key(name),SearchText=LocationCatalogService.Key(name+" "+city),Status=status,IsActive=true,
            SourceUrl="https://example.invalid/"+id,VerificationScope="name_address"};
        var first=Entry(1,"Dinh I");first.Aliases.Add(new LocationCatalogAlias{Name="Dinh 1",NormalizedName=LocationCatalogService.Key("Dinh 1")});
        db.LocationCatalogEntries.AddRange(first,Entry(2,"Dinh II"),Entry(3,"Dinh I","Đà Nẵng"),Entry(4,"Dinh I",status:"pending"));
        var alias=Entry(10,"Dalat Palace Hotel");alias.Aliases.Add(new LocationCatalogAlias{Name="Hoàng Cung",NormalizedName=LocationCatalogService.Key("Hoàng Cung")});alias.SearchText+=LocationCatalogService.Key("Hoàng Cung");db.LocationCatalogEntries.Add(alias);
        for(int i=20;i<24;i++)db.LocationCatalogEntries.Add(Entry(i,"Vườn Hoa Mẫu "+i));
        db.Users.Add(new User{UserId=1,Username="fixture",Email="candidate@example.invalid",PasswordHash="unused"});await db.SaveChangesAsync();
        var input=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=1};
        var plan=Plan("Dinh 1");plan.Days[0].Destinations[0].Address="1 Đường mẫu, Đà Lạt";
        await service.Apply(input,plan);
        var item=plan.Days[0].Destinations[0];var lookup=item.PlaceCandidates!;
        Check(lookup.Status=="catalog_candidates" && lookup.Items.Length==1 && lookup.Items[0].CatalogId==1,"ordinal/city/status isolation");
        Check(lookup.Items[0].AddressComparison=="same","address match");
        Check(source.Calls==0,"catalog candidates never call external provider");
        Check(item.LocationName=="Dinh 1" && item.Latitude==11.9 && item.Notes=="original" && item.PlaceValidation!.Status=="unverified","suggestions never mutate schedule or quality");
        plan=Plan("Dinh 1");plan.Days[0].Destinations[0].Address="99 Đường khác, Đà Lạt";await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates!.Items.Single().AddressComparison=="different_text","address difference is exposed, not silently rewritten");
        plan=Plan("Hoàng Cung");await service.Apply(input,plan);Check(plan.Days[0].Destinations[0].PlaceCandidates!.Items.Single().CatalogId==10,"catalog alias retrieval");
        plan=Plan("Vườn Hoa Mẫu");await service.Apply(input,plan);Check(plan.Days[0].Destinations[0].PlaceCandidates!.Items.Length==3,"maximum three candidates");
        plan=Plan("Nhà hàng địa phương");await service.Apply(input,plan);Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="requires_specific_name","generic not randomly resolved");
        plan=Plan("Địa điểm chưa có");await service.Apply(input,plan);Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="source_disabled","disabled source explicit");
        plan=Plan("Dinh I","Dinh I");await service.Apply(input,plan);Check(ReferenceEquals(plan.Days[0].Destinations[0].PlaceCandidates,plan.Days[0].Destinations[1].PlaceCandidates),"duplicate lookup reused");
        plan=Plan(Enumerable.Range(0,9).Select(i=>"Địa điểm thiếu "+i).ToArray());await service.Apply(input,plan);
        Check(plan.Days[0].Destinations.Last().PlaceCandidates!.Status=="limit_reached","eight-lookup bound");
        plan=Plan("Dinh I");plan.Days[0].Destinations[0].PlaceValidation=new("catalog_matched",[]);await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates==null,"matched place not looked up");
        Check(Parse("Dinh 1","Đà Lạt",Feature()).Length==1,"Photon ordinal equivalent");
        Check(Parse("Dinh 1","Đà Lạt",Feature(name:"Dinh II")).Length==0,"Photon wrong ordinal rejected");
        Check(Parse("Dinh I","Đà Lạt",Feature(city:"Đà Nẵng")).Length==0,"Photon wrong city rejected");
        Check(Parse("Dinh I","Đà Lạt",Feature(country:"US")).Length==0,"Photon wrong country rejected");
        Check(Parse("Dinh I","Đà Lạt",Feature(lat:50)).Length==0,"Dalat out-of-scope coordinate rejected");
        Check(Parse("Dinh I","Đà Lạt",Feature(id:0)).Length==0,"bad OSM identifier rejected");
        Check(Parse("Bảo tàng cơ sở 2","Đà Lạt",Feature(name:"Bảo tàng cơ sở 1")).Length==0,"wrong branch rejected");
        Check(Parse("Dinh I","Đà Lạt",Feature(),Feature()).Length==1,"Photon object deduplicated");
        Check(Parse("Dinh I","Đà Lạt",Enumerable.Range(1,5).Select(i=>Feature(id:i)).ToArray()).Length==3,"Photon candidate limit");
        config["KnowledgeGraph:SupplementalPhoton:Enabled"]="true";
        string name="Chùa Mẫu "+Guid.NewGuid().ToString("N");
        source.Reply=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{features=new[]{Feature(name:name)}}))});
        plan=Plan(name);await service.Apply(input,plan);lookup=plan.Days[0].Destinations[0].PlaceCandidates!;
        Check(lookup.Status=="provider_candidates" && lookup.Items.Single().Provider=="photon","provider fallback through real PhotonClient with fake transport");
        Check(source.Calls==1 && source.Url!.Contains("countrycode=VN") && !source.Url.Contains("original"),"bounded provider query excludes notes");
        Check(lookup.Items[0].SourceUrl=="https://www.openstreetmap.org/way/1" && lookup.Items[0].VerificationScope=="unverified","provider is not approved evidence");
        plan=Plan(name);await service.Apply(input,plan);Check(source.Calls==1,"Photon cache reused");
        clock.Now=clock.Now.AddMinutes(1);source.Reply=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        plan=Plan("Chùa lỗi A","Chùa lỗi B","Chùa lỗi C");await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="source_unavailable","provider failure nonfatal");
        Check(plan.Days[0].Destinations[2].PlaceCandidates!.Status=="provider_limit_reached","two provider attempts maximum");
        Check(source.Calls<=2,"backoff prevents network retry flood");
        clock.Now=clock.Now.AddMinutes(2);source.Reply=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("bad JSON")});
        plan=Plan("Chùa phản hồi lỗi");await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="invalid_source_response","invalid provider JSON is nonfatal");
        clock.Now=clock.Now.AddMinutes(2);source.Reply=_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(new string('x',PhotonClient.MaxBytes+1))});
        plan=Plan("Chùa phản hồi lớn");await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="source_unavailable","oversized provider response is rejected");
        clock.Now=clock.Now.AddMinutes(2);source.Reply=async ct=>{await Task.Delay(Timeout.Infinite,ct);return new HttpResponseMessage(HttpStatusCode.OK);};
        plan=Plan("Chùa timeout");await service.Apply(input,plan);
        Check(plan.Days[0].Destinations[0].PlaceCandidates!.Status=="source_timeout","five-second provider budget releases request");
        // A save must discard candidate metadata rather than silently applying its identity.
        plan=Plan("Nhà hàng địa phương");plan.PlanningInput=input;
        plan.Days[0].Destinations[0].PlaceCandidates=new("provider_candidates",[new("Do not apply","wrong","wrong",1,2,"photon","fake","https://example.invalid")],"forged",DateTimeOffset.UtcNow);
        await new AiItineraryService(db,new GeminiService(new HttpClient(),config)).SaveGeneratedItineraryAsync(new(){GeneratedData=plan},1);
        Check(plan.Days[0].Destinations[0].PlaceCandidates==null,"client candidate metadata discarded on save");
        Check((await db.ItineraryDestinations.Include(d=>d.Location).SingleAsync()).Location?.Name=="Nhà hàng địa phương","save never applies an unselected candidate");
        Console.WriteLine($"AI place candidates: {checks} assertions passed; InMemory and fake HTTP transport only.");
    }
}
