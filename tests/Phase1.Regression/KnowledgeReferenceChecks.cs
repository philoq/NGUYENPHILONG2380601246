using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeReferenceChecks
{
    private static DbContextOptions<KnowledgeGraphDbContext> Memory()=>new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        options??=Memory(); await using var kg=new KnowledgeGraphDbContext(options); if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build());
        var graph=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default);
        var root=new KgEntity {TypeCode="Place",ContractVersion="1.0.0",Visibility="public"};
        kg.AddRange(root,new KgPlace {EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding {EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=970001}); await kg.SaveChangesAsync();
        legacy.Locations.Add(new(){LocationId=970001,Name="Reference fixture",Address="Synthetic",Latitude=11.94,Longitude=108.44});
        legacy.LocationCatalogEntries.Add(new(){Id=970001,LocationId=970001,City="Đà Lạt",CityKey="dalat",Kind="attraction",Status="approved",IsActive=true,Revision="fixture"}); await legacy.SaveChangesAsync();
        var review=new KgOperatingReview(kg,legacy,access); var reader=new KgPublicReferences(kg); var now=DateTimeOffset.UtcNow;
        var old=new KgOperatingDraft(root.Id,"https://example.org/reference","Synthetic",now.AddMinutes(-1),"INTERNAL_NOTE_DO_NOT_EXPOSE",Hours:new("unknown","Asia/Ho_Chi_Minh",Array.Empty<KgWindowDraft>()));
        Check(!JsonSerializer.Serialize(old,KgOperatingReview.Json).Contains("referenceFacts"),"null extension preserves old content hashes");
        var draft=old with {ReportedHours=new(420,1020,"Chưa xác minh ngày đi."),ReferenceFacts=new[]{new KgPublicReferenceFact("price","Source observation only; not a group quote."),new KgPublicReferenceFact("identity","Unresolved branch 198 / 200."),new KgPublicReferenceFact("operation","Synthetic reopening uncertainty; confirm before choosing.")}};
        var row=await review.Submit(draft,default);
        Check((await reader.Read(root.Id,default)).Length==0,"pending reference not public");
        Check((await reader.IdentityRisks(new[]{970001},default)).Count==0,"pending branch warning cannot affect public candidate ranking");
        Check((await reader.OperationRisks(new[]{970001},default)).Count==0,"pending operation warning cannot affect candidate selection");
        await review.Review(new(row.VersionId,row.Revision,"approve","Confirm observed reference only",row.Fields.Select(f=>f.AssertionId).ToArray()),default);
        var hints=await reader.Read(root.Id,default);
        Check(hints.Length==4 && hints.All(h=>h.Status=="reference_only") && !JsonSerializer.Serialize(hints).Contains("INTERNAL_NOTE"),"public observations do not expose editor notes or claim verified operation");
        Check((await reader.OperationRisks(new[]{970001},default)).Contains(970001),"approved operation caution restricts selection without claiming verified closure");
        var candidates=await new KgPlannerCandidates(legacy,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=1});
        Check(candidates.Candidates.Single().OperationRisk && !candidates.Candidates.Single().ModelEligible &&
            candidates.Candidates.Single().Reasons.Any(r=>r.Contains("chưa tự xếp")),"candidate explanation preserves operation risk and excludes the name from model reranking");
        Check((await reader.IdentityRisks(new[]{970001},default)).SetEquals(new[]{970001}),"published branch warning is used for conservative ranking");
        var aged=new KgPublicReferences(kg,new FixedClock(now.AddDays(31)));
        Check((await aged.Read(root.Id,default)).Length==0 && (await aged.IdentityRisks(new[]{970001},default)).Contains(970001),"reference expiry does not silently resolve a published identity conflict");
        Check((await aged.OperationRisks(new[]{970001},default)).Contains(970001),"aging does not silently resolve an operation caution");
        var visit=await new KgVisitValidation(kg,legacy,access).Inspect(root.Id,new(now.AddDays(1),60),default);
        Check(visit.Result.HoursStatus=="unknown","source reference never becomes a verified calendar");
        var current=await kg.Assertions.SingleAsync(a=>a.SubjectId==root.Id && a.PredicateCode=="HAS_OPENING_SCHEDULE" && a.RecordedTo==null && a.ReviewState=="validated");
        var verified=await review.Submit(old with {SourceUrl="https://example.org/verified-calendar",ValidFrom=now.AddDays(-1),ValidTo=now.AddDays(4),
            Hours=new("weekly","Asia/Ho_Chi_Minh",Enumerable.Range(0,7).Select(i=>new KgWindowDraft(i,0,1440)).ToArray(),NoSeparateLastAdmission:true)},default);
        await review.Review(new(verified.VersionId,verified.Revision,"approve","Synthetic verified calendar",verified.Fields.Select(f=>f.AssertionId).ToArray()),default);
        Check((await new KgVisitValidation(kg,legacy,access).Inspect(root.Id,new(now.AddDays(1),60),default)).Result.HoursStatus=="valid","reference metadata cannot poison an independently verified calendar");
        var target=await kg.Entities.SingleAsync(e=>e.Id==current.ObjectId); target.Visibility="control"; await kg.SaveChangesAsync();
        Check((await reader.Read(root.Id,default)).Length==0,"control payload cannot leak through reference projection");
        Check((await reader.IdentityRisks(new[]{970001},default)).Count==0,"control payload cannot affect public candidate ranking");
        Check((await reader.OperationRisks(new[]{970001},default)).Count==0,"control operation payload cannot affect candidate selection");
        target.Visibility="public"; await kg.SaveChangesAsync();
        var originalProof=await (from l in kg.AssertionEvidence join e in kg.Evidence on l.EvidenceId equals e.Id where l.AssertionId==current.Id select e).SingleAsync();
        var refutation=new KgEvidenceFragment {DocumentVersionId=originalProof.DocumentVersionId,ContentHash=originalProof.ContentHash,Locator="Synthetic refutation",Basis="manual_source_review"};
        kg.AddRange(refutation,new KgAssertionEvidence {AssertionId=current.Id,EvidenceId=refutation.Id,Relation="refutes"}); await kg.SaveChangesAsync();
        Check((await reader.Read(root.Id,default)).Length==0,"refuted observation is withheld");
        Check((await reader.IdentityRisks(new[]{970001},default)).Count==0,"refuted branch warning cannot affect ranking");
        Check((await reader.OperationRisks(new[]{970001},default)).Count==0,"refuted operation caution cannot affect candidate selection");
        var frozen=KgDataQualityPilot.Load();
        Check(frozen.Length==7 && frozen.Select(r=>r.CatalogId).Distinct().Count()==6 && frozen.All(r=>r.Draft.Hours?.Pattern=="unknown" && r.Draft.ValidFrom==null && r.Draft.ValidTo==null),"six researched places do not invent effective dates");
        Check(frozen.Single(r=>r.CatalogId==6).Draft.ReportedHours==null && frozen.Single(r=>r.CatalogId==6).Draft.ReferenceFacts!.Any(r=>r.Text.Contains("198") && r.Text.Contains("200")),"branch-address conflict prevents assigning a schedule");
        Check(frozen.Single(r=>r.CatalogId==1).Draft.ReportedHours==null,"near-24-hour placeholder does not become an always-open hint");
        foreach(var item in frozen) KgOperatingReview.Validate(item.Draft with {EntityId=root.Id});
        var refreshed=KgDataQualityPilot.Load(true);
        Check(refreshed.Length==8 && refreshed.Select(r=>r.CatalogId).Distinct().Count()==6 && refreshed.All(r=>r.Draft.ValidFrom==null && r.Draft.ValidTo==null && r.Draft.Hours?.Pattern=="unknown"),"refreshed evidence remains reference-only with immutable earlier manifest");
        var identitySample=KgDataQualityPilot.Load(identitySample:true);
        Check(identitySample.Length==5 && identitySample.Select(r=>r.CatalogId).ToHashSet().SetEquals(new[]{10,11,31}) && identitySample.All(r=>r.Draft.Hours?.Pattern=="unknown" && r.Draft.ValidFrom==null && r.Draft.ValidTo==null),"identity sample does not invent operational validity");
        Check(identitySample.Where(r=>r.CatalogId==31).All(r=>r.Draft.ReportedHours==null) && identitySample.Any(r=>r.Draft.ReferenceFacts!.Any(f=>f.Kind=="operation")),"Dinh I reopening uncertainty is explicit and old hours are withheld");
        var southernReferences=KgDataQualityPilot.Load(referenceBatch:KgReferenceBatch.Southern);
        Check(southernReferences.Select(r=>r.CatalogId).ToHashSet().SetEquals([8,9,39]) &&
            southernReferences.All(r=>r.Draft.Hours?.Pattern=="unknown" && r.Draft.ValidFrom==null && r.Draft.ValidTo==null &&
                r.Draft.Admission==null && r.Draft.OperationalStatus==null) &&
            southernReferences.Single(r=>r.Draft.ReferenceFacts!.Any(f=>f.Kind=="price")).CatalogId==39,
            "southern references preserve unknown day-specific access, hours and prices");
        var cityReferences = KgDataQualityPilot.Load(referenceBatch:KgReferenceBatch.City);
        Check(cityReferences.Length==5 && cityReferences.Select(r=>r.CatalogId).ToHashSet().SetEquals([4,18,19,37,38]) &&
            cityReferences.All(r=>r.Draft.Hours?.Pattern=="unknown" && r.Draft.ValidFrom==null && r.Draft.ValidTo==null &&
                r.Draft.Admission==null && r.Draft.OperationalStatus==null) &&
            cityReferences.Single(r=>r.Draft.ReferenceFacts!.Any(f=>f.Kind=="price")).CatalogId==18,
            "city references preserve unknown operational facts and keep the garden price reference-only");
        if(!kg.Database.IsRelational())
        {
            await ImportChecks(frozen,http,access);
            await ImportChecks(refreshed,http,access,true);
            await ImportChecks(identitySample,http,access,identitySample:true);
            await ImportChecks(southernReferences,http,access,referenceBatch:KgReferenceBatch.Southern);
            await ImportChecks(cityReferences,http,access,referenceBatch:KgReferenceBatch.City);
        }
        Console.WriteLine("PASS: sourced reference publication, pending/control/refutation gates, private-note isolation, preserved unknown calendars, branch conflicts, frozen data and idempotent import.");
    }
    private static async Task ImportChecks(KgOperatingPilotRow[] data,HttpContextAccessor http,CatalogAccess access,bool refresh=false,bool identitySample=false,KgReferenceBatch referenceBatch=KgReferenceBatch.None)
    {
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test"));
        await using var kg=new KnowledgeGraphDbContext(Memory());
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var graph=new KnowledgeGraphService(kg,db,access,KgOntology.Default); await graph.InitializeContract(default); await graph.InitializeOperationalContract(default);
        foreach(var item in data.DistinctBy(r=>r.CatalogId))
        {
            var root=new KgEntity {TypeCode="Place",ContractVersion="1.0.0",Visibility=identitySample || (referenceBatch,item.CatalogId) is (KgReferenceBatch.Southern,8) or (KgReferenceBatch.City,4 or 18)?"control":"public"};
            kg.AddRange(root,new KgPlace {EntityId=root.Id,PlaceKind="attraction"},new KgLegacyBinding {EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=item.CatalogId});
            db.Locations.Add(new(){LocationId=item.CatalogId,Name=item.Name,Address="Synthetic identity"});
            db.LocationCatalogEntries.Add(new(){Id=item.CatalogId,LocationId=item.CatalogId,Status="approved",IsActive=true,Revision="fixture",CityKey="dalat",Kind="attraction"});
        }
        await kg.SaveChangesAsync(); await db.SaveChangesAsync();
        var service=new KgDataQualityPilot(kg,db,new KgOperatingReview(kg,db,access),access); var preview=await service.Run(false,default,refresh:refresh,identitySample:identitySample,referenceBatch:referenceBatch);
        Check(await kg.Assertions.CountAsync()==0,"preview has no writes");
        await Reject<DbUpdateConcurrencyException>(()=>service.Run(true,default,"wrong",refresh,identitySample,referenceBatch),"stale hash rejected");
        var committed=await service.Run(true,default,preview.PreviewHash,refresh,identitySample,referenceBatch); var count=await kg.Assertions.CountAsync();
        Check(!await kg.Entities.AnyAsync(e=>e.TypeCode=="Place" && e.Visibility!="public"),"publishing reviewed references makes only eligible sample roots readable");
        Check(committed.Items.All(i=>i.State=="reference_published") && committed.OperationallyVerified==0,"reference-only scope remains explicit after publication");
        foreach(var item in committed.Items.DistinctBy(i=>i.CatalogId)) Check((await new KgPublicReferences(kg).Read(item.Draft.EntityId,default)).Length>0,"published sources are visible as reference hints");
        var repeatPreview=await service.Run(false,default,refresh:refresh,identitySample:identitySample,referenceBatch:referenceBatch);
        var repeated=await service.Run(true,default,repeatPreview.PreviewHash,refresh,identitySample,referenceBatch);
        Check(repeated.Items.Select(i=>i.VersionId).SequenceEqual(committed.Items.Select(i=>i.VersionId)) && count==await kg.Assertions.CountAsync(),"import repeated without duplicate versions or decisions");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"2")},"Test"));
        await Reject<UnauthorizedAccessException>(()=>service.Run(false,default,refresh:refresh,identitySample:identitySample,referenceBatch:referenceBatch),"non-editor cannot publish references");
    }
    private sealed class FixedClock(DateTimeOffset now):TimeProvider { public override DateTimeOffset GetUtcNow()=>now; }
    private static void Check(bool ok,string text){if(!ok)throw new Exception("Reference quality: "+text);}
    private static async Task Reject<T>(Func<Task> action,string text) where T:Exception {try{await action();}catch(T){return;}throw new Exception("Expected rejection: "+text);}
}
