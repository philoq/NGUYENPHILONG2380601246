using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AutoFillChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> call,string text)where T:Exception{try{await call();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
    sealed class Provider(Clock clock):IPlaceEvidenceProvider
    {
        public string Name=>"photon";
        public PlaceEvidenceSource Describe()=>new(Name,"kg65-photon-preview-v1",PhotonParser.Version,KgPhotonPolicy.SourceKey,PhotonClient.Endpoint,true,"Synthetic test");
        public Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget t,CancellationToken ct)=>new SupplementReviewChecks.FixtureProvider(SupplementStagingChecks.Fixture(count:t.CatalogId==5?2:1),clock).FetchAsync(t,ct);
    }
    public static async Task Run()
    {
        Check(KgCanonicalAddressFill.Corroborates("Đường Hoa Hồng, Đà Lạt","photon.street","Hoa Hồng",null),"street component is corroborated by the approved full address");
        Check(!KgCanonicalAddressFill.Corroborates("Đà Lạt, Lâm Đồng","photon.street","Đà Lạt",null),"city placeholders are not converted to street names");
        Check(!KgCanonicalAddressFill.Corroborates("38/7 Ba Tháng Hai","photon.housenumber","38/7A","Ba Tháng Hai"),"house suffix differences are never erased");
        Check(!KgCanonicalAddressFill.Corroborates("38/7 Ba Tháng Hai","photon.housenumber","387","Ba Tháng Hai"),"house-number slash is preserved");
        Check(!KgCanonicalAddressFill.Corroborates("01 Đường 3/4","photon.street","Đường 34",null),"street slash is preserved");
        Check(KgCanonicalAddressFill.Corroborates("Số 7, Mai Anh Đào, Phường Lâm Viên","photon.housenumber","7","Mai Anh Đào"),"house and adjacent street components can corroborate a missing structured house field");
        Check(KgCanonicalAddressFill.CatalogReasons("name_only","https://example.org",DateOnly.FromDateTime(DateTime.UtcNow),DateTime.UtcNow).Contains("catalog_address_not_reviewed"),"name-only catalog approval cannot authorize automatic address fill");
        Check(KgCanonicalAddressFill.CatalogReasons("name_address","https://example.org",DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-31)),DateTime.UtcNow).Contains("catalog_address_review_requires_refresh"),"stale canonical address review blocks automatic fill");
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();var clock=new Clock();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};var access=new CatalogAccess(http,config);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        foreach(var id in new[]{1,2,3,4,5,6,8})db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,Location=new(){LocationId=id,Name="Bến Xe Liên Tỉnh",Address=id==2?"Đà Lạt":id==8?"01, Tô Hiến Thành":"01 Tô Hiến Thành",Latitude=id==4?11.9267818:11.9268818,Longitude=108.4455138},Kind="transport",CityKey="dalat",Status="approved",IsActive=true,VerificationScope="name_address",SourceUrl="https://example.org/approved-address",SourceReviewedOn=DateOnly.FromDateTime(clock.Now.UtcDateTime),HouseNumber=id==8?null:"01",Street=id==3?"Đường khác":id is 4 or 8?"Tô Hiến Thành":null});
        db.Itineraries.Add(new(){ItineraryId=70,Title="Preserved test trip"});await db.SaveChangesAsync();
        var source=new KgSource{SourceKey=KgPhotonPolicy.SourceKey};kg.AddRange(source,new KgSourcePolicy{SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.AddDays(-1).UtcDateTime});await kg.SaveChangesAsync();
        var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(new HttpClient(),config),config,[new Provider(clock)]);
        var stage=new KgSupplementStaging(kg,db,access,previews,config,clock);var review=new KgSupplementReview(kg,db,access,previews,config,clock);
        var quality=new KgPlaceQualityService(kg,db,access,previews,stage,config,clock,review);var auto=new KgQualityAutoFill(kg,access,quality,previews,stage,review,config,db,clock);
        async Task<string> MainHash()=>KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).OrderBy(e=>e.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().ToArrayAsync()}));
        var before=await MainHash();await quality.Scan(new());await quality.Run(new(3));await quality.Run(new(3));await quality.Run(new(1));
        var task6=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==6);var attempt6=await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==task6.Id);var proposal6=await kg.SupplementProposals.SingleAsync(p=>p.RunId==attempt6.StagingRunId);
        var reject=await review.Preview(proposal6.Id);await review.Decide(new(proposal6.Id,reject.Token,[new("photon.street","reject")],"Synthetic prior rejection; auto must not reverse it."));
        Check((await auto.Preview()).EligibleRows==0,"automatic writes require the explicit application policy");
        config["KnowledgeGraph:PlaceQuality:AutomaticFillPolicy"]=KgCanonicalAddressFill.Policy;
        var p=await auto.Preview();Check(p.EligibleRows==2,"only canonically corroborated missing street and house fields are eligible");
        Check(p.Rows.All(r=>r.CatalogId is not (3 or 5)),"held conflicts and ambiguous candidates never enter automatic candidates");
        Check(p.Rows.Single(r=>r.CatalogId==2).Fields.All(f=>!f.Eligible),"source-only new address information is not automatically trusted");
        Check(p.Rows.Single(r=>r.CatalogId==4).Fields.All(f=>!f.Eligible),"existing coordinate changes remain manual");
        Check(p.Rows.Single(r=>r.CatalogId==6).Fields.All(f=>!f.Eligible),"earlier field decisions are not automatically reversed");
        var task4=await kg.PlaceQualityTasks.SingleAsync(t=>t.CatalogId==4);var attempt4=await kg.PlaceQualityAttempts.SingleAsync(a=>a.TaskId==task4.Id);var proposal4=await kg.SupplementProposals.SingleAsync(p=>p.RunId==attempt4.StagingRunId);var coordinate=await review.Preview(proposal4.Id);
        var automaticMethod=typeof(KgSupplementReview).GetMethod("DecideAutomatic",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
        await Reject<InvalidOperationException>(()=>(Task)automaticMethod.Invoke(review,[new KgSupplementReviewRequest(proposal4.Id,coordinate.Token,[new("photon.latitude","accept"),new("photon.longitude","accept")],"Forged auto coordinate attempt"),new string('A',64),1,CancellationToken.None])!,"transactional automatic guard rejects coordinate writes even if invoked directly");
        var entry2=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==2);var oldRevision=entry2.Revision;entry2.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>auto.Apply(new(p.Token)),"changed catalog invalidates the full automatic preview before any write");entry2.Revision=oldRevision;await db.SaveChangesAsync();
        p=await auto.Preview();var result=await auto.Apply(new(p.Token));var replay=await auto.Apply(new(p.Token));
        Check(result.Receipts.Length==2 && result.SkippedCatalogIds.Length==0,"automatic fill writes a separate receipt for each eligible catalog place");
        Check(replay.Replay && replay.Receipts.Select(r=>r.Id).SequenceEqual(result.Receipts.Select(r=>r.Id)),"repeating an automatic batch returns the original receipts without duplicate decisions");
        var batches=await kg.SupplementReviewBatches.AsNoTracking().Where(b=>b.CatalogId==1 || b.CatalogId==8).ToArrayAsync();
        Check(batches.All(b=>{var body=JsonSerializer.Deserialize<KgSupplementReviewBody>(b.PayloadJson)!;return body.DecisionMethod=="automatic" && body.AutomationPolicy==KgCanonicalAddressFill.Policy && body.AutomationKey==p.Token && body.AutomationExpectedRows==2;}),"receipts record automatic method, policy version and original batch key");
        Check(before==await MainHash(),"automatic fill preserves base catalog, location coordinates, trips and saved snapshots");
        Check((await auto.Preview()).EligibleRows==0,"accepted components disappear from the automatic work list");
        config["KnowledgeGraph:PlaceQuality:UseAutomaticFills"]="false";
        var hidden=JsonSerializer.SerializeToElement(await review.CatalogFields(1));
        Check(hidden.GetProperty("Fields").EnumerateArray().All(f=>!f.GetProperty("Readable").GetBoolean() && f.GetProperty("Value").ValueKind==JsonValueKind.Null),"automatic-use kill switch withholds automatic fields without deleting receipts");
        var manualCoordinate=await review.Preview(proposal4.Id);await review.Decide(new(proposal4.Id,manualCoordinate.Token,[new("photon.latitude","accept"),new("photon.longitude","accept")],"Synthetic manual coordinate approval to test separate suppression scope."));
        var manualFields=JsonSerializer.SerializeToElement(await review.CatalogFields(4));
        Check(manualFields.GetProperty("Fields").EnumerateArray().All(f=>f.GetProperty("Readable").GetBoolean()),"automatic-use kill switch preserves separately approved manual fields");
        config["KnowledgeGraph:PlaceQuality:UseAutomaticFills"]="true";
        config["KnowledgeGraph:PlaceQuality:SuppressedAutomaticBatches:0"]=result.Receipts.Single(r=>r.CatalogId==1).Id.ToString();
        Check(JsonSerializer.SerializeToElement(await review.CatalogFields(1)).GetProperty("Fields").EnumerateArray().All(f=>!f.GetProperty("Readable").GetBoolean()),"specific automatic receipt can be suppressed while keeping its history");
        config["KnowledgeGraph:PlaceQuality:SuppressedAutomaticBatches:0"]=null;
        Check(JsonSerializer.SerializeToElement(await review.CatalogFields(1)).GetProperty("Fields").EnumerateArray().All(f=>f.GetProperty("Readable").GetBoolean()),"removing suppression restores only still-valid automatic fields");
        clock.Now=clock.Now.AddDays(8);Check((await auto.Preview()).EligibleRows==0,"expired source evidence cannot produce automatic writes");
        config["KnowledgeGraph:PlaceQuality:AutomaticFillPolicy"]="off";Check((await auto.Apply(new(p.Token))).Replay,"disabled automation still permits metadata-only replay of an already applied batch");
        var history=JsonSerializer.SerializeToElement(await auto.History());
        Check(history.GetProperty("Total").GetInt32()==2 && !history.GetRawText().Contains("Proposed") && !history.GetRawText().Contains("SourceUrl"),"automatic history exposes receipt metadata without expired source values");
        await Reject<InvalidOperationException>(()=>auto.Apply(new(new string('B',64))),"disabled automation blocks new batches");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));
        await Reject<UnauthorizedAccessException>(()=>auto.Preview(),"ordinary account cannot preview automatic writes");await Reject<UnauthorizedAccessException>(()=>auto.Apply(new(p.Token)),"ordinary account cannot replay or apply automatic writes");
        await Reject<UnauthorizedAccessException>(()=>auto.History(),"ordinary account cannot inspect automatic receipt metadata");
    }
}
