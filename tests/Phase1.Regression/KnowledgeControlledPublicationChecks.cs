using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeControlledPublicationChecks
{
    private static JsonElement J(object value)=>JsonSerializer.SerializeToElement(value);
    public static async Task Run()
    {
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext()};
        void Actor(int id)=>http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,id.ToString())],"Test"));
        Actor(1);var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var source=new KgSource{SourceKey=WikidataClient.SourceKey};var now=DateTime.UtcNow;
        var policy=new KgSourcePolicy{SourceId=source.Id,Version="fixture-v1",Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,
            AllowModelInference=true,RecordedAt=now.AddMinutes(-1)};
        kg.AddRange(source,policy);
        var docs=new Dictionary<string,KgSourceDocument>();
        async Task<KgStagedEntity> Seed(string qid,long revision,string name="Dinh I",string? address="2c Đường 3/4",double latitude=11.94,string[]? aliases=null,double? precision=0.0001,bool coordinate=true,string type="Q22698")
        {
            if(!docs.TryGetValue(qid,out var doc)){doc=new(){SourceId=source.Id,DocumentKey=qid,CanonicalUrl=WikidataClient.EntityUrl(qid)};docs[qid]=doc;kg.Add(doc);}
            var claims=new Dictionary<string,object>{["P625"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{latitude,longitude=108.44,globe="http://www.wikidata.org/entity/Q2",precision}}}}}};
            if(!coordinate)claims.Remove("P625");
            claims["P31"]=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{id=type}}}}};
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
        await Seed("Q100",1,"Thác mẫu",aliases:[]);
        await Seed("Q200",1,"Chùa mẫu",latitude:11.98,aliases:[]);
        await Seed("Q300",1,"Hồ tọa độ thô",latitude:11.96,aliases:[],precision:0.09);
        db.Users.Add(new(){UserId=1,Username="fixture",Email="fixture@example.org",PasswordHash="unused"});
        db.Locations.Add(new(){LocationId=1,Name="Chùa mẫu",Address="Giữ địa chỉ này",Latitude=11.98,Longitude=108.44});
        db.Add(new LocationCatalogEntry{Id=1,LocationId=1,City="Đà Lạt",CityKey="dalat",Kind="attraction",Status="approved",IsActive=true,Revision="original",
            SourceUrl="https://example.org/source",SourceReviewedOn=DateOnly.FromDateTime(DateTime.UtcNow)});await db.SaveChangesAsync();
        var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="control",Lifecycle="active"};
        kg.AddRange(root,new KgPlace{EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding{EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=1});await kg.SaveChangesAsync();
        var updates=new KgSourceUpdates(kg,db,access);var identity=new KgIdentityProjection(kg,db,access);
        var sync=new KgCatalogSynchronizer(new KnowledgeGraphService(kg,db,access,KgOntology.Default),access,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<KgCatalogSynchronizer>.Instance,identity);
        var publisher=new KgPublicationService(kg,db,access,sync);
        var decisionPolicy=new KgDecisionPolicy(kg,updates,publisher);
        var service=new KgControlledPublication(decisionPolicy,publisher,updates,db,access,sync);
        var preview=await service.Preview();
        Check(preview.Items.Length==2 && preview.Excluded==1 && preview.Items.Single(i=>i.ExternalId=="Q200").TargetId==1,"batch contains only eligible new/link proposals");
        Check(await db.LocationCatalogAudits.CountAsync()==0 && await kg.SourceLinks.CountAsync()==0,"publication preview writes nothing");
        Actor(2);await Reject<UnauthorizedAccessException>(()=>service.Apply(new(preview.Token,"test")),"ordinary user cannot apply batch");Actor(1);
        await Reject<DbUpdateConcurrencyException>(()=>service.Apply(new(new string('A',64),"test")),"forged/stale batch token is rejected");
        Check(await db.LocationCatalogAudits.CountAsync()==0 && await db.LocationCatalogEntries.CountAsync()==1,"rejected batch leaves catalog and audit untouched");
        var result=await service.Apply(new(preview.Token,"Kiểm thử công bố có kiểm soát"));
        Check(!result.AlreadyApplied && result.Items.GetArrayLength()==2 && result.Sync.Succeeded,"controlled batch publishes new identity and evidence link, then projects KG");
        Check(await db.LocationCatalogEntries.CountAsync()==2 && await db.LocationCatalogAudits.CountAsync(a=>a.Action=="kg63_batch_v1")==1,"one new place and one atomic batch receipt");
        Check((await db.Locations.SingleAsync(l=>l.LocationId==1)).Address=="Giữ địa chỉ này","link preserves reviewed catalog fields");
        Check(await kg.SourceLinks.CountAsync()==2 && (await service.Preview()).Items.Length==0,"published source receipts indexed and removed from eligible queue");
        var retried=await service.Apply(new(preview.Token,"Retry"));
        Check(retried.AlreadyApplied && retried.AuditId==result.AuditId && await db.LocationCatalogEntries.CountAsync()==2 && await db.LocationCatalogAudits.CountAsync(a=>a.Action=="kg63_batch_v1")==1,"retries return the same receipt without duplicate publications");
        var failedSync=new FailingSync();var repair=new KgControlledPublication(decisionPolicy,publisher,updates,db,access,failedSync);
        Check(!(await repair.Apply(new(preview.Token,"Retry sync"))).Sync.Succeeded && await db.LocationCatalogEntries.CountAsync()==2,"post-commit sync failure is visible and does not repeat publication");
        var receipt=await db.LocationCatalogAudits.AsNoTracking().SingleAsync(a=>a.Action=="kg63_batch_v1");
        Check(receipt.After!.Contains("kg63-editor-controlled-v1") && receipt.After.Contains(KgDecisionPolicy.RuleHash),"receipt records rule hash, service identity and source proof references");
        Console.WriteLine("PASS: KG-6.3 controlled publication preview, authorization, stale rejection, new/link writes, source indexing and idempotent repair.");
    }
    private sealed class FailingSync:IKgCatalogSynchronizer
    {public Task<KgCatalogSyncResult> Sync(CancellationToken ct)=>Task.FromResult(new KgCatalogSyncResult(false,"simulated projection failure"));}
    private static void Check(bool valid,string name){if(!valid)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
    private static async Task Reject<T>(Func<Task> action,string name) where T:Exception
    {try{await action();}catch(T){Console.WriteLine("PASS: "+name);return;}throw new Exception("FAIL: "+name);}
}
