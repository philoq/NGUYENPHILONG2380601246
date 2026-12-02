using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class AiGeneratedScheduleChecks
{
    private sealed class Model(params AiItineraryResponse[] outputs):HttpMessageHandler {
        public int Calls;public string LastRequest="";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) {
            LastRequest=await request.Content!.ReadAsStringAsync(ct);
            var output=outputs[Math.Min(Calls++,outputs.Length-1)];
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{response=JsonSerializer.Serialize(output)}))};
        }
    }
    private static AiItineraryResponse Plan()=>new(){Title="Fixture Nha Trang",Days=[new(){DayNumber=1,Destinations=[
        Item("Chùa Mẫu","1 Đường mẫu, Nha Trang","09:00","visit"),Item("Ăn trưa","","11:00","meal"),
        Item("Nhà thầu Núi","Đường Trần Phú, Nha Trang","13:00","visit"),Item("Nghỉ ngơi","","15:00","rest")]}]};
    private static AiItineraryDestination Item(string name,string address,string time,string type)=>new(){LocationName=name,Address=address,ExpectedArrivalTime=time,DurationMinutes=60,ActivityType=type,Notes=new string('x',100)};
    public static async Task Run()
    {
        int checks=0;void Check(bool ok,string m){if(!ok)throw new Exception(m);checks++;}
        var manifest=JsonSerializer.Deserialize<NhaTrangCatalogMaintenance.Manifest>(await File.ReadAllTextAsync("docs/data/nha-trang-reviewed-20261124.json"),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        foreach(var row in manifest.Items.Where(i=>i.Approve)) {
            var d=row.Draft;var content=ApprovedActivityContent.Resolve(d.SeedKey,d.Name,d.Address,d.SourceUrl);
            Check(content!=null && content.Contains("Thời gian di chuyển: Chưa xác định") && content.Contains(d.SourceUrl),"missing grounded profile/source");
        }
        var first=manifest.Items[0].Draft;
        var balancedChoices=manifest.Items.Where(i=>i.Approve).Select((r,i)=>new ModelCatalogChoice("catalog:"+(i+100),r.Draft.Name,r.Draft.Address,ApprovedActivityContent.Resolve(r.Draft.SeedKey,r.Draft.Name,r.Draft.Address,r.Draft.SourceUrl),r.Draft.Kind)).ToArray();
        var balanced=Plan();balanced.Days.Add(new(){DayNumber=2});
        NhaTrangBalancedSchedule.Apply(new(){Destination="Nha Trang",NumberOfDays=2},balanced,balancedChoices);
        Check(balanced.Days.All(d=>d.Destinations.Count(p=>p.ActivityType=="meal")==3),"missing daily meals");
        Check(balanced.Days.All(d=>d.Destinations.Count(p=>balancedChoices.Any(c=>c.PlaceId==p.PlaceId && c.Kind=="cafe"))<=1),"too many cafes");
        Check(balanced.Days.SelectMany(d=>d.Destinations).Where(p=>balancedChoices.Any(c=>c.PlaceId==p.PlaceId && c.Kind=="cafe")).All(p=>p.DurationMinutes==45),"long coffee duration retained");
        var balancedVisits=balanced.Days.SelectMany(d=>d.Destinations).Where(p=>balancedChoices.Any(c=>c.PlaceId==p.PlaceId && c.Kind=="attraction")).ToArray();
        Check(balancedVisits.Length==4 && balancedVisits.Select(p=>p.PlaceId).Distinct().Count()==4,"repeated/missing attractions");
        Check(balancedVisits.All(p=>p.DurationMinutes==90),"unbounded attraction duration");
        Check(balanced.Days.SelectMany(d=>d.Destinations).All(p=>p.CostEstimation==null),"stale guessed prices retained");
        var partial=Plan();
        NhaTrangBalancedSchedule.Apply(new(){Destination="Nha Trang",NumberOfDays=1,ArrivalTime="12:00"},partial,balancedChoices);
        Check(partial.Days[0].Destinations.Where(d=>d.ActivityType!="logistics").All(d=>ItineraryTimePolicy.Minute(d.ExpectedArrivalTime)>=780) && partial.Days[0].Destinations.Any(d=>d.ActivityType=="meal"),"partial day missing arrival buffer or meal");
        var insufficient=Plan();var insufficientBefore=JsonSerializer.Serialize(insufficient.Days);
        NhaTrangBalancedSchedule.Apply(new(){Destination="Nha Trang",NumberOfDays=1},insufficient,balancedChoices.Where(c=>c.Kind!="attraction").ToArray());
        Check(JsonSerializer.Serialize(insufficient.Days)==insufficientBefore,"cafes substituted for missing attractions");
        Check(ApprovedActivityContent.Resolve(first.SeedKey,first.Name,first.Address+" changed",first.SourceUrl)==null,"stale address accepted");
        Check(ApprovedActivityContent.Resolve(first.SeedKey,first.Name,first.Address,"https://example.invalid/changed")==null,"changed source accepted");
        void Invalid(AiItineraryResponse plan,string message){try{AiGeneratedScheduleQuality.Validate(plan);}catch(ArgumentException){checks++;return;}throw new Exception(message);}
        var valid=Plan();AiGeneratedScheduleQuality.Validate(valid);checks++;
        var missing=Plan();missing.Days[0].Destinations[0].DurationMinutes=null;Invalid(missing,"missing duration accepted without repair");
        AiGeneratedScheduleQuality.Validate(missing,true);Check(missing.Warnings.Any(w=>w.Contains("giờ kết thúc chưa xác định")),"missing duration not disclosed");
        var overlap=Plan();overlap.Days[0].Destinations[1].ExpectedArrivalTime="09:30";Invalid(overlap,"overlap accepted");
        var midnight=Plan();midnight.Days[0].Destinations.Last().DurationMinutes=600;Invalid(midnight,"cross-midnight accepted");
        var duplicate=Plan();duplicate.Days[0].Destinations[2].LocationName="Chùa Mẫu";Invalid(duplicate,"duplicate accepted");
        var meals=Plan();meals.Days[0].Destinations[0].LocationName="Quán mẫu";meals.Days[0].Destinations[0].ActivityType="meal";
        meals.Days[0].Destinations[2].LocationName="Quán mẫu";meals.Days[0].Destinations[2].ActivityType="meal";
        AiGeneratedScheduleQuality.Validate(meals);Check(meals.Days[0].Destinations.Count==4,"repeat meals incorrectly rejected");
        var invalidType=Plan();invalidType.Days[0].Destinations[0].ActivityType="unknown";Invalid(invalidType,"unknown type accepted");
        using var model=new Model(missing,Plan());using var http=new HttpClient(model);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["AI:Provider"]="Ollama",["Ollama:BaseUrl"]="http://fixture.invalid"}).Build();
        var gemini=new GeminiService(http,config);
        var input=new AiItineraryRequest{Destination="Nha Trang",NumberOfDays=1};
        var generated=await gemini.GenerateItineraryAsync(input);
        Check(model.Calls==2 && generated!.Days[0].Destinations.All(d=>d.DurationMinutes==60),"model not repaired once");
        using(var body=JsonDocument.Parse(model.LastRequest)) {
            var schema=body.RootElement.GetProperty("format").GetProperty("properties").GetProperty("days").GetProperty("items").GetProperty("properties").GetProperty("destinations").GetProperty("items");
            Check(schema.GetProperty("required").EnumerateArray().Any(v=>v.GetString()=="durationMinutes"),"schema duration not required");
            var prompt=body.RootElement.GetProperty("prompt").GetString()!;
            Check(prompt.Contains("Kết quả trước chưa hợp lệ") && prompt.Contains("PreviousOutput") && prompt.Contains("durationMinutes"),"repair output and reason not sent");
        }
        using var missingModel=new Model(missing);using var missingHttp=new HttpClient(missingModel);
        var unknown=await new GeminiService(missingHttp,config).GenerateItineraryAsync(input);
        Check(missingModel.Calls==2 && unknown!.Days[0].Destinations[0].DurationMinutes==null,"unknown duration invented or retry unbounded");
        using var badModel=new Model(overlap);using var badHttp=new HttpClient(badModel);
        try{await new GeminiService(badHttp,config).GenerateItineraryAsync(input);throw new Exception("overlap survived repair");}catch(HttpRequestException){Check(badModel.Calls==2,"too many model retries");}
        var idPlan=Plan();idPlan.Days[0].Destinations[0].PlaceId="catalog:1";idPlan.Days[0].Destinations[0].LocationName="Model viết sai tên";idPlan.Days[0].Destinations[0].Address="Model viết sai địa chỉ";
        using var idModel=new Model(idPlan);using var idHttp=new HttpClient(idModel);
        var normalized=await new GeminiService(idHttp,config).GenerateItineraryAsync(input,catalogChoices:[new("catalog:1","Chùa Mẫu","1 Đường mẫu, Nha Trang")]);
        Check(normalized!.Days[0].Destinations[0].LocationName=="Chùa Mẫu" && normalized.Days[0].Destinations[0].Address=="1 Đường mẫu, Nha Trang","allowed ID did not preserve canonical identity");
        using(var body=JsonDocument.Parse(idModel.LastRequest)) {
            var values=body.RootElement.GetProperty("format").GetProperty("properties").GetProperty("days").GetProperty("items").GetProperty("properties").GetProperty("destinations").GetProperty("items").GetProperty("properties").GetProperty("placeId").GetProperty("enum");
            Check(values.GetArrayLength()==2 && values[1].GetString()=="catalog:1","schema allow-list not bounded");
        }
        idPlan.Days[0].Destinations[0].PlaceId="catalog:999";
        using var forgedModel=new Model(idPlan);using var forgedHttp=new HttpClient(forgedModel);
        try{await new GeminiService(forgedHttp,config).GenerateItineraryAsync(input,catalogChoices:[new("catalog:1","Chùa Mẫu","1 Đường mẫu, Nha Trang")]);throw new Exception("unknown model ID accepted");}
        catch(HttpRequestException ex){Check(forgedModel.Calls==2 && ex.Message.Contains("ID ngoài"),"unknown ID not rejected with diagnostic");}
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase("generated-"+Guid.NewGuid()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.LocationCatalogEntries.Add(new(){Id=1,LocationId=1,Location=new(){LocationId=1,Name="Chùa Mẫu",Address="1 Đường mẫu, Nha Trang",Latitude=12.24,Longitude=109.19},City="Nha Trang",CityKey=LocationCatalogService.Key("Nha Trang"),NormalizedName=LocationCatalogService.Key("Chùa Mẫu"),IsActive=true,Status="approved",VerificationScope="name_address",SourceUrl="https://example.invalid/place"});
        db.Users.Add(new(){UserId=1,Username="fixture",Email="schedule@example.invalid",PasswordHash="unused"});await db.SaveChangesAsync();
        using var integrationModel=new Model(Plan());using var integrationHttp=new HttpClient(integrationModel);
        var service=new AiItineraryService(db,new GeminiService(integrationHttp,config));
        var result=(await service.GenerateItineraryAsync(input))!;
        Check(result.Days[0].Destinations.Count==3 && result.UnscheduledSuggestions.Single().Place.LocationName=="Nhà thầu Núi","unverified place leaked into schedule");
        Check(result.PlaceValidation!.Matched==1 && result.PlaceValidation.Unverified==0,"summary includes excluded places");
        Check(result.Days[0].Destinations[0].PlaceId=="catalog:1" && result.Days[0].Destinations[0].LocationId==1,"exact catalog match not bound to canonical ID");
        Check(result.Days[0].Destinations[0].Notes==ApprovedActivityContent.Fallback,"unreviewed model prose retained for approved identity without content profile");
        Check(result.UnscheduledSuggestions[0].Reason.Contains("không kết luận"),"missing source misrepresented as nonexistent");
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=result},1);
        var saved=await db.ItineraryDestinations.Include(d=>d.Location).ToArrayAsync();
        Check(saved.Length==3 && saved.All(d=>d.DurationMinutes==60),"duration lost on save");
        Check(saved.All(d=>d.Location!.Name!="Nhà thầu Núi"),"excluded suggestion saved as event");
        Directory.CreateDirectory("tmp");
        await File.WriteAllTextAsync("tmp/generated-schedule-calendar-fixture.json",JsonSerializer.Serialize(new{title=result.Title,days=new[]{new{date="2026-11-24",destinations=saved.Select(d=>new{destinationId=d.DestinationId,expectedArrivalTime=d.ExpectedArrivalTime,durationMinutes=d.DurationMinutes,notes=d.Notes,activityType=d.ActivityType,location=new{name=d.Location!.Name,address=d.Location.Address}})}}}));
        db.LocationCatalogEntries.Add(new(){Id=2,LocationId=200,Location=new(){LocationId=200,Name=first.Name,Address=first.Address,Latitude=first.Latitude,Longitude=first.Longitude},City="Nha Trang",CityKey="nhatrang",NormalizedName=LocationCatalogService.Key(first.Name),SeedKey=first.SeedKey,SourceUrl=first.SourceUrl,VerificationScope="name_address",Status="approved",IsActive=true});await db.SaveChangesAsync();
        var groundedPlan=Plan();groundedPlan.Days[0].Destinations[0].PlaceId="catalog:2";
        groundedPlan.Days[0].Destinations[0].Notes="Chụp ảnh bên hồ nước. Di chuyển 15 phút. "+new string('x',100);
        using var groundedModel=new Model(groundedPlan);using var groundedHttp=new HttpClient(groundedModel);
        var groundedService=new AiItineraryService(db,new GeminiService(groundedHttp,config));var grounded=(await groundedService.GenerateItineraryAsync(input))!;
        var groundedPoint=grounded.Days[0].Destinations.Single(d=>d.PlaceId=="catalog:2");
        Check(groundedPoint.Notes.Contains("Mandapa") && !groundedPoint.Notes.Contains("hồ nước") && !groundedPoint.Notes.Contains("15 phút"),"model hallucination survived grounded binding");
        await groundedService.SaveGeneratedItineraryAsync(new(){GeneratedData=grounded},1);
        var groundedSaved=await db.ItineraryDestinations.SingleAsync(d=>d.LocationId==200);
        Check(groundedSaved.Notes!.Contains("Nguồn mô tả"),"grounded source lost on save");
        await File.WriteAllTextAsync("tmp/grounded-calendar-fixture.json",JsonSerializer.Serialize(new{title="Grounded source fixture",days=new[]{new{date="2026-11-24",destinations=new[]{new{destinationId=groundedSaved.DestinationId,expectedArrivalTime=groundedSaved.ExpectedArrivalTime,durationMinutes=groundedSaved.DurationMinutes,notes=groundedSaved.Notes,location=new{name=first.Name,address=first.Address}}}}}}));
        var all=Plan();foreach(var d in all.Days[0].Destinations)d.LocationName="Địa điểm "+d.ExpectedArrivalTime;
        AiGeneratedScheduleQuality.SeparateUnverified(all);
        Check(all.Days[0].Destinations.Count==0 && all.UnscheduledSuggestions.Count==4,"empty day silently filled");
        var restOnly=Plan();foreach(var d in restOnly.Days[0].Destinations.Where(d=>d.ActivityType=="visit"))d.PlaceValidation=new("unverified",[]);
        AiGeneratedScheduleQuality.SeparateUnverified(restOnly);
        Check(restOnly.RequiresPlaceReview && restOnly.Days[0].Destinations.Count==2,"rest/meal-only day marked complete");
        restOnly.RequiresPlaceReview=false;
        try{await service.SaveGeneratedItineraryAsync(new(){GeneratedData=restOnly},1);throw new Exception("incomplete schedule saved");}
        catch(ArgumentException){checks++;}
        Console.WriteLine($"Generated schedule: {checks} checks passed; fake Ollama and isolated database only.");
    }
}


