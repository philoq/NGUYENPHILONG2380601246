using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeQualifiedIdentityChecks
{
    public static async Task Run()
    {
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();
        var actor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Fixture"))}};
        var access=new CatalogAccess(actor,config);var graph=new KnowledgeGraphService(kg,db,access,KgOntology.Default);
        await graph.InitializeContract(default);
        var now=DateTime.UtcNow;
        db.Users.Add(new(){UserId=1,Username="fixture",Email="fixture@example.org",PasswordHash="unused"});
        db.Locations.Add(new(){LocationId=2,Name="Chùa Linh Sơn",Address="Synthetic address",Latitude=11.94,Longitude=108.44});
        db.LocationCatalogEntries.Add(new(){Id=2,LocationId=2,City="Đà Lạt",CityKey="dalat",Kind="attraction",Status="approved",IsActive=true,
            SourceUrl="https://example.org/local",SourceReviewedOn=DateOnly.FromDateTime(now),VerificationScope="name_only",ApprovedBy=1,ApprovedAt=now,Revision="fixture-revision"});
        await db.SaveChangesAsync();var bridge=await graph.Import(new(),default);await graph.Import(new(true,bridge.Preview.PreviewHash),default);
        var old=await kg.Assertions.AsNoTracking().Select(a=>new{a.Id,a.EvidenceStatus}).ToArrayAsync();
        var source=new KgSource{SourceKey=WikidataClient.SourceKey,SourceType="structured",Publisher="Wikidata",CreatedAt=now};
        var policy=new KgSourcePolicy{SourceId=source.Id,Version="fixture-v1",Status="approved",AllowFetch=true,AllowStoreMetadata=true,
            AllowStoreContent=true,AllowDisplay=true,AllowModelInference=true,RecordedAt=now.AddMinutes(-1)};
        var body=JsonSerializer.Serialize(new{entities=new Dictionary<string,object>{{"Q100",new{id="Q100",lastrevid=123,
            labels=new{vi=new{language="vi",value="Chùa Linh Sơn (Đà Lạt)"}},claims=new{P625=new[]{new{rank="normal",mainsnak=new{snaktype="value",datavalue=new{value=new{
                latitude=11.94,longitude=108.44,globe="http://www.wikidata.org/entity/Q2",precision=0.0001}}}}}}}}}});
        var doc=new KgSourceDocument{SourceId=source.Id,DocumentKey="Q100",CanonicalUrl=WikidataClient.EntityUrl("Q100"),CreatedAt=now};
        var run=new KgImportRun{Kind="wikidata_collection",ContractVersion="1.0.0",ActorKey="user:1",Status="completed",StartedAt=now,CompletedAt=now};
        var version=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,CaptureKind="wikidata_json",ContentJson=body,ContentHash=KgOntology.Hash(body),FetchedAt=now,RecordedAt=now};
        var parsed=WikidataParser.Parse(body,"Q100");
        var extraction=new KgExtractionRun{DocumentVersionId=version.Id,ExternalId="Q100",SourceRevision=parsed.Revision,ParserVersion=WikidataParser.Version,ExtractedAt=now};
        var candidate=new KgStagedEntity{SourceId=source.Id,DocumentVersionId=version.Id,ExtractionRunId=extraction.Id,ExternalId="Q100",SourceRevision=parsed.Revision,
            ParserVersion=WikidataParser.Version,Label=parsed.Label,Status="pending",CreatedAt=now};
        kg.AddRange(source,policy,doc,run,version,extraction,candidate);
        foreach(var f in parsed.Facts)
        {
            var evidence=new KgEvidenceFragment{DocumentVersionId=version.Id,Locator=f.Locator,Basis="structured_source",ContentHash=version.ContentHash};
            kg.AddRange(evidence,new KgStagedFact{CandidateId=candidate.Id,EvidenceId=evidence.Id,FieldCode=f.FieldCode,Language=f.Language,
                ValueJson=f.ValueJson,ValueHash=WikidataParser.FactHash(f.FieldCode,f.Language,f.ValueJson),Status=f.Quarantined?"quarantined":"pending",DiagnosticsJson=JsonSerializer.Serialize(f.Diagnostics)});
        }
        await kg.SaveChangesAsync();
        var policiesBefore=await kg.Policies.CountAsync();
        var projector=new KgIdentityProjection(kg,db,access);var row=(await projector.Preview()).Single();
        Check(row.Status=="needs_publication" && row.DistanceMeters==0,"preview accepts one Dalat-qualified name and coordinate backed by original authorized snapshot: "+JsonSerializer.Serialize(row));
        var rejected=false;try{await projector.Apply([new(2,"stale")]);}catch(DbUpdateConcurrencyException){rejected=true;}
        Check(rejected && !await db.LocationCatalogAudits.AnyAsync(a=>a.Action=="kg_publish_v1"),"stale preview causes no publication or projection writes");
        var output=await projector.Apply([new(2,row.Token)]);
        Check(output.Single().Status=="already_projected","apply reuses KG-3 publication receipt and creates public identity assertions");
        var actual=await kg.Assertions.Where(a=>a.OriginKey=="kg52:identity:2").ToArrayAsync();
        Check(actual.Length==2 && actual.All(a=>a.EvidenceStatus=="supported" && a.ReviewState=="validated"),"new sourced name/representative-position facts are separate from legacy assertions");
        var proofIds=actual.Select(a=>a.Id).ToArray();
        Check(await (from a in kg.AssertionEvidence join e in kg.Evidence on a.EvidenceId equals e.Id where proofIds.Contains(a.AssertionId) && e.DocumentVersionId==version.Id select a).CountAsync()==2,
            "every new fact points to the original Wikidata evidence and document version");
        Check(old.All(a=>kg.Assertions.Single(b=>b.Id==a.Id).EvidenceStatus==a.EvidenceStatus) && await kg.Policies.CountAsync()==policiesBefore,
            "legacy insufficient states and source permissions remain unchanged");
        var ready=await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=1});
        Check(ready.Candidates.Single().ModelEligible && ready.Candidates.Single().Evidence.Length==2,"KG-5.1 now reads the newly projected original evidence");
        var count=await kg.Assertions.CountAsync();Check(await projector.ProjectPublished()==0 && await kg.Assertions.CountAsync()==count,"repeated sync does not duplicate identity facts");
        kg.Policies.Add(new(){SourceId=source.Id,Version="revoked-v2",Status="approved",AllowStoreMetadata=true,AllowDisplay=true,AllowModelInference=false,RecordedAt=now.AddSeconds(1)});
        await kg.SaveChangesAsync();
        Check(!(await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=1})).Candidates.Single().ModelEligible,
            "source policy withdrawal disables model use without rewriting history");
        Check((await projector.Preview()).Single().Status=="held","withdrawn source is held instead of silently re-approved");
        actor.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"99")],"Fixture"));
        var denied=false;try{await projector.Preview();}catch(UnauthorizedAccessException){denied=true;}Check(denied,"ordinary user cannot preview or publish control evidence");
        Console.WriteLine("PASS: KG-5.2 original-source projection, receipt linkage, immutable history, idempotency and policy withdrawal.");
    }
    private static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
