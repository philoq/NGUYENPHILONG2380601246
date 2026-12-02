using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class PlaceQualityChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> action,string text) where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Provider(Clock clock):IPlaceEvidenceProvider
    {
        public int Calls;int responseChanges;public string Name=>"photon";
        public PlaceEvidenceSource Describe()=>new(Name,"kg65-photon-preview-v1",PhotonParser.Version,KgPhotonPolicy.SourceKey,PhotonClient.Endpoint,true,"Synthetic test");
        public Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget t,CancellationToken ct)
        {
            Calls++;var hash=KgOntology.Hash(PhotonClient.QueryUrl(t));
            if(t.CatalogId==4)return Task.FromResult(new PlaceEvidenceResponse(Describe(),new(hash,clock.Now,429,null,"source_rate_limited",120),null));
            var body=SupplementStagingChecks.Fixture(count:t.CatalogId==5?2:1);
            // Separate source document after the policy-revocation scenario above; never reuse its old-policy hash.
            if(t.CatalogId==11)body=body.Replace("990000001","990000011");
            if(t.CatalogId==1)body=body.Replace("11.9268818","11.9269818");
            if(t.CatalogId==9 && ++responseChanges%2==0)body=body.Replace("11.9268818","11.9269818");
            return Task.FromResult(new PlaceEvidenceResponse(Describe(),new(hash,clock.Now,200,body,null,null),PhotonParser.Parse(body)));
        }
    }
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    public static async Task Run()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();var clock=new Clock();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"))}};var access=new CatalogAccess(http,config);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        for(int i=1;i<=8;i++)db.LocationCatalogEntries.Add(new(){Id=i,LocationId=i,Location=new(){LocationId=i,Name="Bến Xe Liên Tỉnh",Address="01 Tô Hiến Thành",Latitude=i==3?null:11.9268818,Longitude=i==3?null:108.4455138},CityKey="dalat",Kind="transport",Status=i==6?"pending":i==7?"archived":"approved",IsActive=i!=7,HouseNumber=i==2?"02":"01",Street="Tô Hiến Thành"});await db.SaveChangesAsync();
        var source=new KgSource{SourceKey=KgPhotonPolicy.SourceKey};kg.AddRange(source,new KgSourcePolicy{SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.AddDays(-1).UtcDateTime});await kg.SaveChangesAsync();
        var provider=new Provider(clock);var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(new HttpClient(),config),config,[provider]);
        var staging=new KgSupplementStaging(kg,db,access,previews,config,clock);var review=new KgSupplementReview(kg,db,access,previews,config,clock);
        var service=new KgPlaceQualityService(kg,db,access,previews,staging,config,clock,review);
        var before=KgOntology.Hash(JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync()));
        Check(Json(await service.Scan(new())).GetProperty("Created").GetInt32()==6,"scan creates tasks only for active approved in-scope catalog places");
        Check(Json(await service.Scan(new())).GetProperty("Created").GetInt32()==0,"repeated scan does not duplicate the same revision and findings");
        Check(provider.Calls==0,"classification scans do not fetch external sources");
        var result=Json(await service.Run(new(3)));Check(result.GetProperty("Processed").GetInt32()==3,"one run automatically processes a bounded batch without manual address entry");
        var attempts=await kg.PlaceQualityAttempts.AsNoTracking().OrderBy(a=>a.CreatedAt).ToArrayAsync();
        var one=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==1);var two=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==2);var three=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==3);
        Check(attempts.Single(a=>a.TaskId==one.Id).State=="needs_review","unique compatible source produces a review proposal instead of automatic acceptance");
        Check(attempts.Single(a=>a.TaskId==two.Id).State=="held","house-number conflict remains held instead of selecting the nearest candidate");
        Check(attempts.Single(a=>a.TaskId==three.Id).State=="blocked","missing coordinates create a clear provider limitation rather than invented coordinates");
        Check(!await kg.SupplementFieldDecisions.AnyAsync() && !await kg.Entities.AnyAsync(),"discovery never approves fields, publishes KG entities or changes planner inputs");
        Check(Json(await service.Scan(new())).GetProperty("Created").GetInt32()==0,"findings from a prior run do not create duplicate work on the next scan");
        var firstRunId=attempts.Single(a=>a.TaskId==one.Id).StagingRunId;
        var proposal=await kg.SupplementProposals.SingleAsync(p=>p.RunId==firstRunId);
        var approval=await review.Preview(proposal.Id);await review.Decide(new(proposal.Id,approval.Token,[new("photon.latitude","accept"),new("photon.longitude","accept")],"Synthetic acceptance for current-view regression only."));
        var oldAttempt=attempts.Single(a=>a.TaskId==one.Id);
        var assessed=Json(await service.Queue()).GetProperty("Items").EnumerateArray().Single(t=>t.GetProperty("CatalogId").GetInt32()==1);
        Check(assessed.GetProperty("State").GetString()=="unchanged" && assessed.GetProperty("RecordedState").GetString()=="needs_review","already accepted fields are not presented for duplicate approval");
        Check((await kg.PlaceQualityAttempts.AsNoTracking().SingleAsync(a=>a.Id==oldAttempt.Id)).PayloadHash==oldAttempt.PayloadHash,"queue reassessment does not rewrite immutable attempt history");
        await service.Run(new(3));var four=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==4);var five=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==5);
        Check((await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==four.Id)).RetryAt==clock.Now.AddSeconds(120).UtcDateTime,"429 preserves source Retry-After and records retry state");
        Check((await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==five.Id)).State=="held","multiple compatible source objects are held without proximity deduplication");
        var eight=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==8);
        Check((await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==eight.Id)).State=="unchanged","same values create a terminal unchanged result without a redundant review");
        Check(Json(await service.Run(new(3))).GetProperty("Processed").GetInt32()==0,"retry does not run before its due time and completed tasks do not repeat");
        clock.Now=clock.Now.AddSeconds(121);await service.Run(new(1));clock.Now=clock.Now.AddSeconds(121);await service.Run(new(1));
        Check((await kg.PlaceQualityAttempts.Where(a=>a.TaskId==four.Id).OrderByDescending(a=>a.Number).FirstAsync()).State=="blocked" && await kg.PlaceQualityAttempts.CountAsync(a=>a.TaskId==four.Id)==3,"transient failures stop after three attempts");
        var text=Json(await service.Queue()).GetRawText();Check(!text.Contains("\"properties\":") && !text.Contains("\"geometry\":") && !text.Contains("\"Proposed\":"),"quality history stores codes and staging references without copying raw provider content");
        Check(before==KgOntology.Hash(JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync())),"scan and discovery preserve all catalog/location values");
        kg.ChangeTracker.Clear();var saved=await kg.PlaceQualityAttempts.FirstAsync();saved.State="blocked";kg.Entry(saved).Property(x=>x.State).IsModified=true;
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"attempt history is immutable");kg.ChangeTracker.Clear();
        var old=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==1);old.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();
        // Create a new task, then change revision again before execution.
        clock.Now=clock.Now.AddSeconds(1);await service.Scan(new(CatalogIds:[1]));old.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();
        var calls=provider.Calls;await service.Run(new(1));Check(provider.Calls==calls && (await kg.PlaceQualityAttempts.OrderByDescending(a=>a.CreatedAt).FirstAsync()).State=="obsolete","stale revision is caught before network fetch");
        clock.Now=clock.Now.AddSeconds(1);kg.Policies.Add(new(){SourceId=source.Id,Version="revoked-test",Status="revoked",RecordedAt=clock.Now.UtcDateTime});await kg.SaveChangesAsync();
        await service.Scan(new(CatalogIds:[1]));calls=provider.Calls;await service.Run(new(1));
        Check(provider.Calls==calls && (await kg.PlaceQualityAttempts.OrderByDescending(a=>a.CreatedAt).FirstAsync()).State=="blocked","changed source policy creates a fresh task but revocation blocks network discovery");
        var currentQueue=Json(await service.Queue());
        Check(currentQueue.GetProperty("CurrentPlaces").GetInt32()==6 && currentQueue.GetProperty("HistoryTasks").GetInt32()>6 && currentQueue.GetProperty("Items").GetArrayLength()==6,"current place count is distinct from historical task count");
        Check(Json(await service.Queue(history:true)).GetProperty("Items").EnumerateArray().Any(t=>t.GetProperty("State").GetString()=="superseded"),"old tasks are available only in the historical view");
        var target=new OsmSupplementTarget(32,"r","Leuleu Hostel 2 - 153 Phan Đình Phùng",[],"hotel","153","Phan Đình Phùng","",11.94,108.44,[]);
        Check(OsmSupplementMatcher.QueryName(target)=="Leuleu Hostel 2","query normalization removes only a verified display-address suffix and retains branch number");
        Check(OsmSupplementMatcher.QueryName(target with{Name="Leuleu Hostel - 153A Phan Đình Phùng"})=="Leuleu Hostel - 153A Phan Đình Phùng","unconfirmed address suffix is not silently normalized away");
        var signals=KgPlaceQualityService.Classify(target with{Latitude=null,HouseNumber=null,Street=null},null,clock.Now.UtcDateTime,true,true,true);
        Check(new[]{"missing_coordinate_pair","house_number_not_reported","missing_street","source_identity_conflict","source_candidates_ambiguous","source_evidence_expired"}.All(signals.Contains),"classifier preserves separate missing-data, ambiguity, conflict and expiry categories");
        var lake=KgPlaceQualityService.Classify(target with{Kind="attraction",Name="Hồ Tuyền Lâm",HouseNumber=null,Street=null,Address="Khu vực Tuyền Lâm"},null,clock.Now.UtcDateTime);
        Check(!lake.Contains("house_number_not_reported") && !lake.Contains("missing_street"),"lakes and public attractions do not require a numbered street address");
        // A changed provider response between preview and staging must not be called a catalog change.
        clock.Now=clock.Now.AddSeconds(1);kg.Policies.Add(new(){SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.UtcDateTime});await kg.SaveChangesAsync();
        db.LocationCatalogEntries.Add(new(){Id=9,LocationId=9,Location=new(){LocationId=9,Name="Bến Xe Liên Tỉnh",Address="01 Tô Hiến Thành",Latitude=11.9268818,Longitude=108.4455138},CityKey="dalat",Kind="transport",Status="approved",IsActive=true,HouseNumber="01",Street="Tô Hiến Thành"});await db.SaveChangesAsync();
        await service.Scan(new(CatalogIds:[9]));var changing=Json(await service.Run(new(1)));
        var task9=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==9);var attempt9=await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==task9.Id);
        Check(attempt9.State=="retry" && attempt9.PayloadJson.Contains("evidence_changed_retry_required") && !attempt9.PayloadJson.Contains("catalog_changed_rescan_required"),"changed preview response is retried as evidence change without blaming the catalog");
        Check(changing.GetProperty("RemainingDue").GetInt32()==0 && changing.GetProperty("WaitingRetry").GetInt32()==1,"run reports no remaining due work separately from future retries");
        for(int i=10;i<=11;i++)db.LocationCatalogEntries.Add(new(){Id=i,LocationId=i,Location=new(){LocationId=i,Name="Bến Xe Liên Tỉnh",Address="01 Tô Hiến Thành",Latitude=11.9268818,Longitude=108.4455138},CityKey="dalat",Kind="transport",Status="approved",IsActive=true,HouseNumber="01",Street="Tô Hiến Thành"});
        await db.SaveChangesAsync();await service.Scan(new(CatalogIds:[10,11]));
        var scoped=Json(await service.Run(new(1,[11])));
        var task10=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==10);
        Check(scoped.GetProperty("Results").EnumerateArray().Single().GetProperty("CatalogId").GetInt32()==11 && !await kg.PlaceQualityAttempts.AnyAsync(a=>a.TaskId==task10.Id),"scoped run skips earlier due work outside selected catalog IDs");
        calls=provider.Calls;
        await Reject<ArgumentException>(()=>service.Run(new(1,[])),"empty run scope cannot silently process the whole queue");
        await Reject<ArgumentException>(()=>service.Run(new(1,[0])),"invalid run scope is rejected");
        Check(provider.Calls==calls,"invalid scopes do not fetch sources");
        Check(Json(await service.Run(new(1,[11]))).GetProperty("Processed").GetInt32()==0,"completed scoped task does not repeat or drain other work");
        var spelling=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==11);spelling.Street=" TO HIEN THANH ";spelling.Revision=Guid.NewGuid().ToString("N");clock.Now=clock.Now.AddSeconds(1);await db.SaveChangesAsync();
        await service.Scan(new(CatalogIds:[11]));var spellingRun=Json(await service.Run(new(1,[11])));
        var spellingResult=spellingRun.GetProperty("Results").EnumerateArray().Single();
        if(spellingResult.GetProperty("State").GetString()!="unchanged")
            Console.WriteLine("Spelling attempt: "+JsonSerializer.Serialize(await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>a.TaskId==spellingResult.GetProperty("Id").GetGuid()).ToArrayAsync()));
        Check(spellingResult.GetProperty("State").GetString()=="unchanged","case/diacritic-only street differences do not require duplicate field approval");
        var spellingQueue=Json(await service.Queue()).GetProperty("Items").EnumerateArray().Single(e=>e.GetProperty("CatalogId").GetInt32()==11);
        Check(spellingQueue.GetProperty("Difference").GetProperty("Category").GetString()=="format_only","current queue explains formatting without rewriting source or catalog");
        config["KnowledgeGraph:PlaceQuality:Enabled"]="false";await Reject<InvalidOperationException>(()=>service.Run(new()),"disabled pipeline cannot fetch or write attempts");config["KnowledgeGraph:PlaceQuality:Enabled"]="true";
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Tests"));
        await Reject<UnauthorizedAccessException>(()=>service.Scan(new()),"ordinary users cannot create quality tasks");await Reject<UnauthorizedAccessException>(()=>service.Queue(),"ordinary users cannot read internal quality findings");await Reject<UnauthorizedAccessException>(()=>service.Run(new()),"ordinary users cannot trigger source discovery");
    }
}
