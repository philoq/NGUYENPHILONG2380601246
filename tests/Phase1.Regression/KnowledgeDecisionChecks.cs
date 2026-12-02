using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeDecisionChecks
{
    private static JsonElement J(object value)=>JsonSerializer.SerializeToElement(value);
    public static async Task Run()
    {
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
        await Seed("Q200",1,"Hồ tọa độ thô",aliases:[],precision:0.09180213745208);
        await Seed("Q300",1,"Thiếu tọa độ",aliases:[],coordinate:false);
        await Seed("Q400",1,"Chưa rõ precision",aliases:[],precision:null);
        await Seed("Q500",1,"Loại chưa hỗ trợ",aliases:[],type:"Q24398318");
        await Seed("Q600",1,"Ngưỡng biên",aliases:[],precision:0.001);
        var updates=new KgSourceUpdates(kg,db,access);
        var evaluator=new KgDecisionPolicy(kg,updates,new KgPublicationService(kg,db,access));
        var runs=new KgDecisionRuns(kg,evaluator,access);
        var preview=await runs.Preview(limit:20);
        KgDecisionItem Item(string qid)=>preview.Items.Single(i=>i.ExternalId==qid);
        Check(Item("Q100").Decision=="eligible_new_proposal" && Item("Q600").Decision=="eligible_new_proposal","structured POIs and boundary precision only produce proposals");
        Check(Item("Q200").Reasons.Contains("coordinate_precision_too_coarse"),"coarse lake coordinates require manual review");
        Check(Item("Q300").Decision!="eligible_new_proposal" && Item("Q300").Reasons.Any(r=>r.Contains("coordinate")),"missing coordinate cannot qualify");
        Check(Item("Q400").Reasons.Contains("coordinate_precision_unknown"),"null declared precision does not throw or qualify");
        Check(Item("Q500").Reasons.Contains("source_type_requires_manual_mapping"),"unknown source type is never inferred as an attraction");
        Check(!preview.PublicationEnabled && preview.Token==(await runs.Preview()).Token && await kg.DecisionRuns.CountAsync()==0,"preview stable, read only and publication disabled");
        var saved=await runs.Create(new(preview.Token));var raw=(await kg.DecisionRuns.AsNoTracking().SingleAsync()).PayloadJson;
        Check(saved.IsCurrentPreview && saved.Status=="recorded_dry_run" && saved.Report.Items.Single(i=>i.ExternalId=="Q100").Label=="Thác mẫu","recorded report rehydrates permitted source labels");
        Check(!raw.Contains("Thác mẫu") && !raw.Contains("RAW_SOURCE_UNPARSED") && !raw.Contains("0.09180213745208") && saved.Report.Items.All(i=>i.Proofs.All(p=>p.DocumentHash.Length==64)),"audit archives references and hashes, not raw source text or coordinate values");
        Check((await runs.Create(new(preview.Token))).Id==saved.Id && await kg.DecisionRuns.CountAsync()==1,"retries reuse one immutable audit");
        var payloadHash=saved.PayloadHash;
        await Seed("Q100",2,"Thác mẫu mới",aliases:[]);
        await Reject<DbUpdateConcurrencyException>(()=>runs.Create(new(preview.Token)),"stale proposal token cannot record another run");
        Check(!(await runs.Read(saved.Id)).IsCurrentPreview && (await runs.Read(saved.Id)).PayloadHash==payloadHash,"new source revision marks old run stale without rewriting history");
        var revoked=await runs.Retract(saved.Id,new("Thử thu hồi đánh giá"));
        await runs.Retract(saved.Id,new("Lặp lại"));
        Check(revoked.Status=="retracted" && await kg.DecisionRetractions.CountAsync()==1 && revoked.PayloadHash==payloadHash,"retraction appends once and preserves original report");
        var tracked=await kg.DecisionRuns.SingleAsync();tracked.ServiceIdentity="tampered";
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"EF blocks rewriting decision audit");kg.ChangeTracker.Clear();
        Check(await db.LocationCatalogEntries.CountAsync()==0 && await db.LocationCatalogAudits.CountAsync()==0 && await kg.SourceLinks.CountAsync()==0 && await kg.Assertions.CountAsync()==0,"all dry-run and withdrawal operations leave canonical data untouched");
        db.Locations.Add(new(){LocationId=1,Name="Thác mẫu mới",Address="Đà Lạt",Latitude=11.94,Longitude=108.44});
        db.Add(new LocationCatalogEntry{Id=1,LocationId=1,City="Đà Lạt",CityKey="dalat",Kind="attraction",SourceUrl="https://example.org/source",SourceReviewedOn=DateOnly.FromDateTime(DateTime.UtcNow),Status="approved",IsActive=true,Revision="v1"});await db.SaveChangesAsync();
        Check((await runs.Preview()).Items.Single(i=>i.ExternalId=="Q100").Decision=="manual_review","catalog match without a canonical identity is held");
        var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility="public",Lifecycle="active"};
        kg.AddRange(root,new KgPlace{EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding{EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=1});await kg.SaveChangesAsync();
        Check((await runs.Preview()).Items.Single(i=>i.ExternalId=="Q100").Decision=="eligible_link_proposal","unique approved name and coordinate match proposes a link only");
        db.Locations.Add(new(){LocationId=2,Name="Thác mẫu mới",Address="Đà Lạt",Latitude=11.94,Longitude=108.44});
        db.Add(new LocationCatalogEntry{Id=2,LocationId=2,City="Đà Lạt",CityKey="dalat",Kind="attraction",SourceUrl="https://example.org/source",SourceReviewedOn=DateOnly.FromDateTime(DateTime.UtcNow),Status="approved",IsActive=true,Revision="v2"});await db.SaveChangesAsync();
        Check((await runs.Preview()).Items.Single(i=>i.ExternalId=="Q100").Reasons.Contains("identity_match_ambiguous_or_incompatible"),"multiple catalog candidates cannot be linked automatically");
        Actor(2);await Reject<UnauthorizedAccessException>(()=>runs.Preview(),"ordinary user denied decision preview");
        await Reject<UnauthorizedAccessException>(()=>runs.Read(saved.Id),"ordinary user denied decision history");Actor(1);
        kg.Add(new KgSourcePolicy{SourceId=source.Id,Version="revoked",Status="rejected",RecordedAt=now.AddMinutes(1)});await kg.SaveChangesAsync();
        var redacted=await runs.Read(saved.Id);
        Check(!redacted.IsCurrentPreview && redacted.Report.Items.All(i=>i.Label==null && i.Proofs.Length==0),"revoked source rights redact historical labels and evidence references");
        Console.WriteLine("PASS: KG-6.3 decision rules, stale tokens, idempotent audit, immutable history, withdrawal, rights revocation and no publication.");
    }
    private static void Check(bool valid,string name){if(!valid)throw new Exception("FAIL: "+name);Console.WriteLine("PASS: "+name);}
    private static async Task Reject<T>(Func<Task> action,string name) where T:Exception
    {try{await action();}catch(T){Console.WriteLine("PASS: "+name);return;}throw new Exception("FAIL: "+name);}
}
