using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class SupplementReviewChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> action,string text)where T:Exception{try{await action();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    internal sealed class FixtureProvider(string body,TimeProvider clock):IPlaceEvidenceProvider
    {
        public string Name=>"photon";
        public PlaceEvidenceSource Describe()=>new(Name,"kg65-photon-preview-v1",PhotonParser.Version,KgPhotonPolicy.SourceKey,PhotonClient.Endpoint,true,"Synthetic test only");
        public Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget target,CancellationToken ct)=>Task.FromResult(new PlaceEvidenceResponse(Describe(),new(KgOntology.Hash(PhotonClient.QueryUrl(target)),clock.GetUtcNow(),200,body,null,null),PhotonParser.Parse(body)));
    }
    public static async Task Run()
    {
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"}}).Build();var clock=new Clock();
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"))}};var access=new CatalogAccess(http,config);
        for(var i=1;i<=3;i++)db.LocationCatalogEntries.Add(new(){Id=i,LocationId=i,Location=new(){LocationId=i,Name="Bến Xe Liên Tỉnh",Address="01 Tô Hiến Thành",Latitude=11.9268818,Longitude=108.4455138},Kind="transport",CityKey="dalat",Status="approved",IsActive=true,HouseNumber="01",Street=i==3?"Đường khác":"Tô Hiến Thành"});
        db.Itineraries.Add(new(){ItineraryId=80,Title="Preserved trip"});await db.SaveChangesAsync();
        var source=new KgSource{SourceKey=KgPhotonPolicy.SourceKey};kg.AddRange(source,new KgSourcePolicy{SourceId=source.Id,Version=KgPhotonPolicy.Version,RightsBasis=KgPhotonPolicy.Basis,Status="approved",AllowFetch=true,AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=clock.Now.AddDays(-1).UtcDateTime});await kg.SaveChangesAsync();
        var old=new OsmSupplementClient(new HttpClient(new SupplementStagingChecks.Handler("{}")),config);
        // A small, synthetic coordinate change proves consumers use accepted values rather than the base.
        KgOsmSupplement Previews(int count)=>new(db,kg,access,old,config,[new FixtureProvider(SupplementStagingChecks.Fixture(count:count).Replace("11.9268818","11.9269818"),clock)]);
        var previews=Previews(1);var stage=new KgSupplementStaging(kg,db,access,previews,config,clock);
        var initial=await previews.Preview(1,provider:"photon");var staged=JsonSerializer.SerializeToElement(await stage.Stage(new(1,initial.Token)));var proposal=staged.GetProperty("Proposals")[0].GetProperty("Id").GetGuid();
        var review=new KgSupplementReview(kg,db,access,previews,config,clock);var before=await Fingerprint(db,kg);var preview=await review.Preview(proposal);
        Check(preview.Fields.Count(f=>f.CanAccept)==4 && !preview.Fields.Single(f=>f.Field=="photon.name").CanAccept,"only address and representative coordinates can be accepted; identity rename stays protected");
        await Reject<ArgumentException>(()=>review.Decide(new(proposal,preview.Token,[new("photon.latitude","accept")],"single coordinate")),"latitude/longitude acceptance is atomic as a pair");
        await Reject<InvalidOperationException>(()=>review.Decide(new(proposal,preview.Token,[new("photon.name","accept")],"identity")),"name acceptance cannot bypass identity workflow");
        await Reject<ArgumentException>(()=>review.Decide(new(proposal,preview.Token,[new("photon.street","accept"),new("photon.street","reject")],"duplicate")),"duplicate field choices are rejected");
        var request=new KgSupplementReviewRequest(proposal,preview.Token,[new("photon.housenumber","accept"),new("photon.street","reject"),new("photon.latitude","accept"),new("photon.longitude","accept")],"Synthetic review: verify field decisions and preserve base inputs.");
        var first=JsonSerializer.SerializeToElement(await review.Decide(request));var repeated=JsonSerializer.SerializeToElement(await review.Decide(request));var batchId=first.GetProperty("Id").GetGuid();
        Check(batchId==repeated.GetProperty("Id").GetGuid() && await kg.SupplementReviewBatches.CountAsync()==1 && await kg.SupplementFieldDecisions.CountAsync()==4,"repeat request returns one receipt and exactly four immutable field decisions");
        var projection=JsonSerializer.SerializeToElement(await review.CatalogFields(1));Check(projection.GetProperty("Fields").GetArrayLength()==3 && !projection.GetProperty("BaseCatalogChanged").GetBoolean() && !projection.GetProperty("AiInputsChanged").GetBoolean(),"only accepted fields project into internal catalog layer; rejection never clears base data");
        Check(before==await Fingerprint(db,kg),"catalog, source staging, trips, public KG and planner inputs remain unchanged");
        var consumer=new KgApprovedPlaceFields(kg,previews,review,config,clock);
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).ToArrayAsync();
        Check((await consumer.Resolve(entries)).Count==0,"approved fields stay unused without the separate consumption contract");
        config["KnowledgeGraph:SupplementalPhoton:ApprovedFieldUsePolicy"]=KgApprovedPlaceFields.UsePolicy;
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([],"Anonymous"));
        var effective=await consumer.Resolve(entries);
        Check(effective.Count==1 && effective[1].Latitude==11.9269818 && effective[1].Street=="Tô Hiến Thành","ordinary consumer uses accepted coordinate pair and preserves rejected/base street");
        Check(effective[1].Proofs.Length==3 && effective[1].Proofs.All(p=>p.BatchId==batchId && p.UsePolicy==KgApprovedPlaceFields.UsePolicy && p.Attribution==KgOsmSupplement.Attribution),"consumption carries decision, contract, deadline and attribution without review notes or editor identity");
        var search=new LocationCatalogService(db,access,supplements:consumer);
        var found=await search.Search("01 Tô Hiến Thành","Đà Lạt",10,default);
        Check(found.Count==1 && found[0].Name==entries[0].Location.Name && found[0].Latitude==11.9269818 && found[0].SupplementalProofs?.Length==3,"public search includes supplemental fields outside the original search index and keeps canonical name");
        Check((await search.Search("02 Tô Hiến Thành","Đà Lạt",10,default)).Count==0,"supplemental search does not relax exact house-number matching");
        var binding=new PlannerPlaceBinding(db,consumer);var input=new TravelPlannerAPI.DTOs.AiItineraryRequest{Destination="Đà Lạt",ArrivalCatalogId=1};
        var selected=await binding.ResolveInput(input);
        Check(selected.Single().CoordinateBasis=="reviewed_photon_representative" && selected.Single().Latitude==11.9269818,"new itinerary anchors use reviewed representative coordinates without claiming access rights");
        var plan=new TravelPlannerAPI.DTOs.AiItineraryResponse{PlanningInput=input,SelectedPlaces=selected};
        var activity=new TravelPlannerAPI.DTOs.AiItineraryDestination{PlaceId="catalog:1",LocationName=entries[0].Location.Name,ActivityType="visit",Latitude=0,Longitude=0,SupplementalProofs=[]};
        plan.Days.Add(new(){DayNumber=1,Destinations=[activity]});await binding.Apply(input,plan);
        Check(activity.Latitude==11.9269818 && activity.SupplementalProofs?.Length==3,"save-time binding derives activity coordinates and proof from server decisions rather than client data");
        var snapshots=new PlanSnapshotService(db,new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider(),http,clock);
        var snapshot=snapshots.Capture(plan,"generation",null);var snapshotText=JsonSerializer.Serialize(snapshot);
        Check(snapshot.ApprovedFieldUse!.Value.GetProperty("Places").GetArrayLength()==1 && !snapshot.ApprovedFieldUse.Value.GetRawText().Contains("SourceUrl") && !snapshot.ApprovedFieldUse.Value.GetRawText().Contains("ActorId"),"new snapshot retains approved-field identifiers without source excerpts or private review details");
        Check(before==await Fingerprint(db,kg),"search, deterministic binding and snapshot capture leave existing catalog, trips and evidence unchanged");
        config["KnowledgeGraph:SupplementalPhoton:Enabled"]="false";
        Check((await consumer.Resolve(entries)).Count==0 && (await binding.ResolveInput(input)).Single().Latitude==11.9268818,"disabled Photon removes active overlays and safely restores base coordinates");
        await binding.Apply(input,plan);Check(activity.Latitude==11.9268818 && activity.SupplementalProofs==null && plan.SelectedPlaces.Single().SupplementalProofs==null,"save-time recheck clears stale client proofs when source consumption is disabled");
        config["KnowledgeGraph:SupplementalPhoton:Enabled"]="true";
        http.HttpContext.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Test"));
        var body=first.GetProperty("Body");Check(body.GetProperty("Fields").GetArrayLength()==4 && body.GetProperty("DocumentHash").GetString()!=null && body.GetProperty("SourceUrl").GetString()!.StartsWith("https://www.openstreetmap.org/"),"receipt retains before/after values, source hash and attribution provenance");
        var fresh=await review.Preview(proposal);Check(fresh.CatalogSequence==1 && fresh.Fields.Count(f=>f.Decision!=null)==4,"next preview shows recorded per-field decisions and supplemental sequence");
        await Reject<DbUpdateConcurrencyException>(()=>review.Decide(new(proposal,preview.Token,[new("photon.name","reject")],"stale")),"old preview cannot overwrite decisions after another catalog-layer event");
        await Reject<InvalidOperationException>(()=>review.Decide(new(proposal,fresh.Token,[new("photon.housenumber","reject")],"rewrite")),"recorded field decision cannot be silently rewritten");
        kg.ChangeTracker.Clear();var decision=await kg.SupplementFieldDecisions.FirstAsync();decision.Action="reject";kg.Entry(decision).Property(d=>d.Action).IsModified=true;
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"EF protects immutable field-decision ledger");kg.ChangeTracker.Clear();
        var ambiguousPreviews=Previews(2);var ambiguousStage=new KgSupplementStaging(kg,db,access,ambiguousPreviews,config,clock);var ap=await ambiguousPreviews.Preview(2,provider:"photon");var ar=JsonSerializer.SerializeToElement(await ambiguousStage.Stage(new(2,ap.Token)));var aid=ar.GetProperty("Proposals")[0].GetProperty("Id").GetGuid();var held=await review.Preview(aid);
        Check(held.Fields.All(f=>!f.CanAccept),"ambiguous source proposal cannot accept any field");
        await Reject<InvalidOperationException>(()=>review.Decide(new(aid,held.Token,[new("photon.housenumber","accept")],"held")),"held proposal stays blocked at write time");
        await review.Decide(new(aid,held.Token,[new("photon.street","reject")],"Do not select between duplicate source objects."));Check((JsonSerializer.SerializeToElement(await review.CatalogFields(2))).GetProperty("Fields").GetArrayLength()==0,"rejecting held source records history without applying a catalog value");
        var cp=await previews.Preview(3,provider:"photon");var cr=JsonSerializer.SerializeToElement(await stage.Stage(new(3,cp.Token)));var cid=cr.GetProperty("Proposals")[0].GetProperty("Id").GetGuid();Check((await review.Preview(cid)).Fields.All(f=>!f.CanAccept),"address conflict blocks acceptance independently of source-name equality");
        var entry=await db.LocationCatalogEntries.SingleAsync(e=>e.Id==1);entry.Revision=Guid.NewGuid().ToString("N");await db.SaveChangesAsync();
        await Reject<DbUpdateConcurrencyException>(()=>review.Preview(proposal),"base catalog change requires a new staging snapshot");var hidden=JsonSerializer.SerializeToElement(await review.CatalogFields(1));Check(hidden.GetProperty("Fields").EnumerateArray().All(f=>!f.GetProperty("Readable").GetBoolean() && f.GetProperty("Value").ValueKind==JsonValueKind.Null),"base change hides current supplemental values rather than reusing stale approvals");
        Check((await consumer.Resolve(await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).ToArrayAsync())).Count==0,"consumer rejects an accepted overlay after base revision changes");
        // Restore only this synthetic base revision to isolate expiry and policy guards.
        entry.Revision=entries[0].Revision;await db.SaveChangesAsync();
        clock.Now=clock.Now.AddDays(8);Check(!(JsonSerializer.SerializeToElement(await review.Receipt(batchId))).GetProperty("Readable").GetBoolean(),"source deadline independently hides accepted receipt content");
        Check((await consumer.Resolve(entries)).Count==0 && JsonSerializer.Serialize(snapshot)==snapshotText,"expiry removes live consumption while leaving the historical snapshot untouched");
        await Reject<InvalidOperationException>(()=>review.Preview(cid),"source deadline blocks new field reviews even with unchanged policy");clock.Now=clock.Now.AddDays(-8);
        kg.Policies.Add(new(){SourceId=source.Id,Version="revoke",Status="revoked",RecordedAt=clock.Now.UtcDateTime});await kg.SaveChangesAsync();
        await Reject<InvalidOperationException>(()=>review.Preview(cid),"source-policy revocation blocks further review");Check(!(JsonSerializer.SerializeToElement(await review.Receipt(batchId))).GetProperty("Readable").GetBoolean(),"revoked source hides historical receipt payload");
        Check((await consumer.Resolve(entries)).Count==0,"source revocation disables consumers even when application use contract remains enabled");
        clock.Now=clock.Now.AddDays(8);Check((JsonSerializer.SerializeToElement(await review.CatalogFields(2))).GetProperty("Fields").GetArrayLength()==0,"expiry does not resurrect rejected or older source values");
        http.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Test"));await Reject<UnauthorizedAccessException>(()=>review.Decide(request),"ordinary user cannot submit or replay review decisions");await Reject<UnauthorizedAccessException>(()=>review.CatalogFields(1),"internal catalog supplement is editor-only");
    }
    static async Task<string> Fingerprint(TravelPlannerDbContext db,KnowledgeGraphDbContext kg)=>KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(e=>e.ItineraryId).ToArrayAsync(),Entities=await kg.Entities.AsNoTracking().ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().ToArrayAsync(),Runs=await kg.SupplementRuns.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync(),Proposals=await kg.SupplementProposals.AsNoTracking().OrderBy(e=>e.Id).ToArrayAsync()}));
    sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.UtcNow;public override DateTimeOffset GetUtcNow()=>Now;}
}
