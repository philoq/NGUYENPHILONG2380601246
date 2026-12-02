using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeSourceUpdateChecks
{
    private static JsonElement J(object value)=>JsonSerializer.SerializeToElement(value);
    public static async Task Run()
    {
        SemanticCases();
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext()};
        void Actor(int id)=>http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,id.ToString())],"Test"));
        Actor(1);var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var source=new KgSource{SourceKey=WikidataClient.SourceKey};var now=DateTime.UtcNow;
        var policy=new KgSourcePolicy{SourceId=source.Id,Version="fixture-v1",Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,
            AllowModelInference=true,RecordedAt=now.AddMinutes(-1)};
        kg.AddRange(source,policy);
        var docs=new Dictionary<string,KgSourceDocument>();
        async Task<KgStagedEntity> Seed(string qid,long revision,string name="Dinh I",string? address="2c Đường 3/4",double latitude=11.94,string[]? aliases=null)
        {
            if(!docs.TryGetValue(qid,out var doc)){doc=new(){SourceId=source.Id,DocumentKey=qid,CanonicalUrl=WikidataClient.EntityUrl(qid)};docs[qid]=doc;kg.Add(doc);}
            var claims=new Dictionary<string,object>{["P625"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{latitude,longitude=108.44,globe="http://www.wikidata.org/entity/Q2",precision=0.0001}}}}}};
            if(address!=null)claims["P969"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=address}}}};
            var body=JsonSerializer.Serialize(new{entities=new Dictionary<string,object>{{qid,new{id=qid,lastrevid=revision,labels=new{vi=new{language="vi",value=name}},
                aliases=new{vi=(aliases??["Dinh 1","Dinh I"]).Select(a=>new{language="vi",value=a})},claims,description="RAW_SOURCE_UNPARSED_NEVER_DISPLAY"}}}});
            var parsed=WikidataParser.Parse(body,qid);var run=new KgImportRun{Kind="wikidata_collection",ContractVersion="1.0.0",ActorKey="user:1",Status="completed",StartedAt=now};
            var v=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,CaptureKind="wikidata_json",ContentJson=body,ContentHash=KgOntology.Hash(body),FetchedAt=now,RecordedAt=now};
            var extraction=new KgExtractionRun{DocumentVersionId=v.Id,ExternalId=qid,SourceRevision=parsed.Revision,ParserVersion=WikidataParser.Version,ExtractedAt=now};
            var candidate=new KgStagedEntity{SourceId=source.Id,DocumentVersionId=v.Id,ExtractionRunId=extraction.Id,ExternalId=qid,SourceRevision=parsed.Revision,
                ParserVersion=WikidataParser.Version,Label=parsed.Label,Status=parsed.Quarantined?"quarantined":"pending",CreatedAt=DateTime.UtcNow};
            kg.AddRange(run,v,extraction,candidate);
            foreach(var f in parsed.Facts)
            {
                var e=new KgEvidenceFragment{DocumentVersionId=v.Id,Locator=f.Locator,ContentHash=v.ContentHash,Basis="structured_source"};
                kg.AddRange(e,new KgStagedFact{CandidateId=candidate.Id,EvidenceId=e.Id,FieldCode=f.FieldCode,Language=f.Language,ValueJson=f.ValueJson,
                    ValueHash=WikidataParser.FactHash(f.FieldCode,f.Language,f.ValueJson),Status=f.Quarantined?"quarantined":"pending"});
            }
            await kg.SaveChangesAsync();return candidate;
        }
        var baseline=await Seed("Q100",10);var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public",Lifecycle="active"};
        kg.AddRange(root,new KgPlace{EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding{EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=1});await kg.SaveChangesAsync();
        db.Users.Add(new(){UserId=1,Username="fixture",Email="fixture@example.org",PasswordHash="unused"});
        db.Locations.Add(new(){LocationId=1,Name="Dinh I",Address="2c Đường 3/4",Latitude=11.94,Longitude=108.44});
        var catalog=new LocationCatalogEntry{Id=1,LocationId=1,City="Đà Lạt",CityKey="dalat",Kind="attraction",Status="approved",IsActive=true,Revision="catalog-v1"};db.Add(catalog);
        var facts=await kg.StagedFacts.Where(f=>f.CandidateId==baseline.Id).ToArrayAsync();
        var audit=new LocationCatalogAudit{EntryId=1,ActorId=1,Action="kg_publish_v1",After=JsonSerializer.Serialize(new{CandidateId=baseline.Id,SourceId=source.Id,
            ExternalId="Q100",DocumentVersionId=baseline.DocumentVersionId,SourceRevision="10",ParserVersion=WikidataParser.Version,
            FactIds=facts.Select(f=>f.Id),EvidenceIds=facts.Select(f=>f.EvidenceId).Distinct(),Revision=catalog.Revision,Note="PRIVATE_REVIEW_NOTE"}),CreatedAt=now};
        db.Add(audit);await db.SaveChangesAsync();var updates=new KgSourceUpdates(kg,db,access);
        var preview=await updates.IndexPreview();
        Check(preview.Ready==1 && preview.Token==(await updates.IndexPreview()).Token && await kg.SourceLinks.CountAsync()==0,"index dry-run is stable and writes no links");
        Check(!JsonSerializer.Serialize(preview).Contains("PRIVATE_REVIEW_NOTE"),"index preview does not expose original reviewer notes");
        Check(J(await updates.Preview()).GetProperty("Items")[0].GetProperty("Status").GetString()=="held","existing publication without an index is held, never mislabeled a new identity");
        catalog.Revision="changed";await db.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>updates.BuildIndex(new(preview.Token)),"stale index token writes nothing");
        Check(await kg.SourceLinks.CountAsync()==0,"stale index leaves link table empty");catalog.Revision="catalog-v1";await db.SaveChangesAsync();
        var catalogBefore=JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().ToArrayAsync());
        var graphCounts=new{Entities=await kg.Entities.CountAsync(),Facts=await kg.StagedFacts.CountAsync(),Assertions=await kg.Assertions.CountAsync(),Policies=await kg.Policies.CountAsync()};
        await updates.BuildIndex(new((await updates.IndexPreview()).Token));
        var indexed=await updates.IndexPreview();await updates.BuildIndex(new(indexed.Token));
        Check(await kg.SourceLinks.CountAsync()==1 && indexed.AlreadyIndexed==1 && indexed.Ready==0,"verified receipt bootstraps exactly one source link and retries are idempotent");
        Check(catalogBefore==JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().ToArrayAsync()) &&
            JsonSerializer.Serialize(graphCounts)==JsonSerializer.Serialize(new{Entities=await kg.Entities.CountAsync(),Facts=await kg.StagedFacts.CountAsync(),Assertions=await kg.Assertions.CountAsync(),Policies=await kg.Policies.CountAsync()}),
            "technical indexing does not modify catalog, assertions, extraction facts or source policies");
        JsonElement Items(object page)=>J(page).GetProperty("Items");
        var unchanged=Items(await updates.Preview())[0];Check(unchanged.GetProperty("Status").GetString()=="unchanged","linked original revision has no new review work");
        await Seed("Q100",9,"Dinh II");
        Check(Items(await updates.Preview())[0].GetProperty("LatestRevision").GetString()=="10","late arrival of an older source revision never overrides numeric revision order");
        await Seed("Q100",11,"Dinh 1",aliases:["Dinh I","Dinh 1"]);
        Check(Items(await updates.Preview())[0].GetProperty("Status").GetString()=="unchanged","new revision with reordered aliases and Roman-number equivalence is semantically unchanged");
        await Seed("Q100",12,latitude:11.94001);
        var moved=Items(await updates.Preview())[0];Check(moved.GetProperty("Status").GetString()=="review_changes" && moved.GetProperty("Priority").GetInt32()==2,
            "coordinate change is an exception, not an automatic location update");
        var latest=await Seed("Q100",13,address:null);
        var missing=Items(await updates.Preview())[0];Check(missing.GetProperty("Fields").EnumerateArray().Single(f=>f.GetProperty("Field").GetString()=="address").GetProperty("Status").GetString()=="missing_in_latest_revision" &&
            (await db.Locations.SingleAsync()).Address=="2c Đường 3/4","missing latest address does not delete the catalog address");
        await Seed("Q200",1,"Other fixture");await Seed("Q300",1,"Third fixture");
        var page1=J(await updates.Preview(limit:2));var page2=J(await updates.Preview(page1.GetProperty("NextCursor").GetString(),2));
        Check(page1.GetProperty("HasNext").GetBoolean() && page1.GetProperty("Items").EnumerateArray().Concat(page2.GetProperty("Items").EnumerateArray())
            .Select(r=>r.GetProperty("ExternalId").GetString()).Distinct().Count()==3,"keyset pagination covers source groups without duplicate or missing keys");
        var version=await kg.DocumentVersions.SingleAsync(v=>v.Id==latest.DocumentVersionId);var raw=version.ContentJson;version.ContentJson+=" ";
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"stored snapshots reject attempts to rewrite source content");
        version.ContentJson=raw;kg.Entry(version).State=EntityState.Unchanged;
        var job=new KgIngestionJob{SourceId=source.Id,PolicyId=policy.Id,ImportRunId=version.ImportRunId,RequestedBy=1};
        kg.AddRange(job,new KgIngestionItem{JobId=job.Id,ExternalId="Q100",CandidateId=latest.Id,Status="quarantined",ErrorCode="revision_content_conflict"});await kg.SaveChangesAsync();
        Check(Items(await updates.Preview())[0].GetProperty("Reasons").EnumerateArray().Any(r=>r.GetString()=="revision_content_conflict"),"conflicting content under an unchanged revision remains held");
        var duplicate=new LocationCatalogAudit{EntryId=1,ActorId=1,Action=audit.Action,After=audit.After,CreatedAt=now};db.Add(duplicate);await db.SaveChangesAsync();
        Check((await updates.IndexPreview()).Held==2,"ambiguous publication receipts are not silently merged into the source index");
        kg.Policies.Add(new(){SourceId=source.Id,Version="withdrawn-v2",Status="approved",RecordedAt=DateTime.UtcNow,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=false});await kg.SaveChangesAsync();
        var hidden=Items(await updates.Preview())[0];
        Check(hidden.GetProperty("Status").GetString()=="held" && hidden.GetProperty("Fields").GetArrayLength()==0 && hidden.GetProperty("Label").ValueKind==JsonValueKind.Null,
            "withdrawn display permission suppresses source values and labels");
        Actor(2);await Reject<UnauthorizedAccessException>(()=>updates.IndexPreview(),"ordinary user cannot inspect source index bootstrap");
        await Reject<UnauthorizedAccessException>(()=>updates.Preview(),"ordinary user cannot inspect source update candidates");
        Check(!JsonSerializer.Serialize(missing).Contains("RAW_SOURCE_UNPARSED_NEVER_DISPLAY"),"update preview contains only parsed fields and evidence locators, not raw source content");
        Console.WriteLine("PASS: KG-6.1/6.2 indexed receipt bootstrap, semantic revisions, exceptions, pagination, policy and immutable source history.");
    }
    private static void SemanticCases()
    {
        var count=0;
        KgUpdateValue V(string json,string? lang="vi")=>new(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),"hash",lang,json,"$.fixture");
        string T(string text)=>JsonSerializer.Serialize(new{text});
        void Case(string field,string[] before,string[] after,string status,string? lang="vi")
        {
            var delta=KgSemanticDiff.Compare(before.Select(v=>(field,V(v,lang))).ToArray(),after.Select(v=>(field,V(v,lang))).ToArray()).Single(d=>d.Field==field);
            if(delta.Status!=status)throw new Exception($"Semantic case {field}: expected {status}, actual {delta.Status}");count++;
        }
        foreach(var (a,b,status) in new[]{("Dinh I","Dinh 1","unchanged"),("Dinh II","Dinh 2","unchanged"),("Dinh III","Dinh 3","unchanged"),
            ("Dinh I","Dinh II","changed"),("Dinh 1","Dinh 2","changed"),("Dinh II","Dinh III","changed"),(" Đà  Lạt ","đà lạt","unchanged"),
            ("Đà Lạt".Normalize(System.Text.NormalizationForm.FormD),"Đà Lạt","unchanged"),("Đà Lạt","Da Lat","changed"),
            ("Cơ sở 1","Cơ sở 2","changed"),("A-B","AB","changed")})Case("name",[T(a)],[T(b)],status);
        foreach(var (a,b,status) in new[]{("2c Đường 3/4","2C  Đường 3/4","unchanged"),("2c Đường 3/4","2 Đường 3/4","changed"),
            ("3/9","39","changed"),("14/2","14/3","changed"),("01 Tô Hiến Thành","1 Tô Hiến Thành","changed"),
            ("12-A","12A","changed"),("Đường 3/4","Đường 3/2","changed"),("Cơ sở A","Cơ sở B","changed")})Case("address",[T(a)],[T(b)],status);
        Case("alias",[T("A"),T("B")],[T("B"),T("A")],"unchanged");Case("alias",[T("A")],[T("A"),T(" A ")],"unchanged");
        Case("alias",[T("A"),T("B")],[T("A")],"changed");Case("alias",[],[T("A")],"added");Case("alias",[T("A")],[],"missing_in_latest_revision");
        Case("address",[],[],"unchanged");Case("address",[],[T("New")],"added");Case("address",[T("Old")],[],"missing_in_latest_revision");
        Case("coordinate",["{\"latitude\":11.94,\"longitude\":108.44,\"precision\":0.0001}"],["{\"precision\":1e-4,\"longitude\":108.440,\"latitude\":11.940}"],"unchanged",null);
        Case("coordinate",["{\"latitude\":11.94}"],["{\"latitude\":11.94001}"],"changed",null);
        Case("coordinate",["{\"precision\":0.1}"],["{\"precision\":0.01}"],"changed",null);
        Case("coordinate",["{\"globe\":\"Earth\"}"],["{\"globe\":\"Moon\"}"],"changed",null);
        Case("coordinate",[],["{\"latitude\":1}","{\"latitude\":2}"],"conflicted",null);
        Case("instance_of",["{\"qid\":\"Q1\"}"],["{\"qid\":\"Q11\"}"],"changed",null);
        Check(count>=30,$"{count} labelled semantic cases preserve ordinals, house numbers, precision, missing values and unordered sets");
    }
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);}
    private static async Task Reject<T>(Func<Task> action,string text)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS: "+text);return;}throw new Exception(text);}
}
