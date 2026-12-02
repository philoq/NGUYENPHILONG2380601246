using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
internal static class AddressProposalFormChecks
{
    sealed class Clock:TimeProvider { public TimeSpan Offset;public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UtcNow+Offset; }
    sealed class NoNetwork:HttpMessageHandler { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct)=>throw new Exception("Prefill must not fetch sources"); }
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static async Task Reject<T>(Func<Task> call,string text)where T:Exception {try{await call();}catch(T){Console.WriteLine("PASS "+text);return;}throw new Exception(text);}
    public static async Task Run()
    {
        var config=new ConfigurationBuilder().AddJsonFile(Path.GetFullPath("travel_planner_api/appsettings.json")).AddInMemoryCollection(new Dictionary<string,string?>{{"Catalog:EditorUserIds:0","1"},{"KnowledgeGraph:AddressDiscovery:Enabled","true"}}).Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ctx=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"Tests"))}};
        var access=new CatalogAccess(ctx,config);using var http=new HttpClient(new NoNetwork());var clock=new Clock();
        var previews=new KgOsmSupplement(db,kg,access,new OsmSupplementClient(http,config),config);
        var service=new KgAddressDiscovery(db,kg,access,new AddressSourceClient(http,config),previews,new KgSupplementStaging(kg,db,access,previews,config),config,clock);
        var entry=new LocationCatalogEntry{Id=1,LocationId=1,Location=new(){LocationId=1,Name="Dinh I",Address="1 Trần Quang Diệu, Phường 10, Đà Lạt",Latitude=11.94,Longitude=108.44},
            City="Đà Lạt",CityKey="dalat",Status="approved",IsActive=true,VerificationScope="name_only",SourceUrl="https://visitlamdong.vn/vi/dinhi",SourceReviewedOn=DateOnly.FromDateTime(DateTime.UtcNow),
            Area="Phía đông",SuggestedMinutes=90,SeedKey="fixture:dinh",Aliases=[new(){Name="Dinh 1",NormalizedName="dinh1"}],
            AccessLatitude=11.9401,AccessLongitude=108.4401,AccessSourceUrl="https://example.org/access",AccessReviewedOn=DateOnly.FromDateTime(DateTime.UtcNow),AccessVehicle="foot"};
        db.LocationCatalogEntries.Add(entry);await db.SaveChangesAsync();
        var fact=new AddressSourceFact("visitlamdong","https://visitlamdong.vn/vi/dinhi","Dinh I","1, Trần Quang Diệu, Phường Xuân Hương - Đà Lạt, Lâm Đồng","1","Trần Quang Diệu","title + address",new string('A',64),DateTime.UtcNow.AddSeconds(-1),"reported_address","visitlamdong");
        var target=new OsmSupplementTarget(1,entry.Revision,entry.Location.Name,["Dinh 1"],entry.Kind,null,null,entry.Location.Address,entry.Location.Latitude,entry.Location.Longitude,[]);
        var body=new KgAddressDiscoveryBody(KgAddressDiscovery.Policy,AddressSourceParser.Version,entry.Location.Name,KgOntology.Hash(JsonSerializer.Serialize(target)),null,null,[fact],[],new AddressSourceRegistry(config).Read().Hash);
        var json=JsonSerializer.Serialize(body);
        var receipt=new KgAddressDiscoveryRun{CatalogId=1,CatalogRevision=entry.Revision,ActorId=1,CreatedAt=DateTime.UtcNow,ExpiresAt=DateTime.UtcNow.AddDays(7),State="missing_photon_proposal",PayloadJson=json,PayloadHash=KgOntology.Hash(json)};
        kg.AddressDiscoveryRuns.Add(receipt);await kg.SaveChangesAsync();
        var original=JsonSerializer.Serialize(entry);var form=await service.ProposalForm(receipt.Id);
        Check(form.AddressPreserved && form.Draft.Address==entry.Location.Address && form.Draft.HouseNumber=="1" && form.Draft.Street=="Trần Quang Diệu","Dinh I prefill preserves full existing address and fills missing components");
        Check(form.Draft.Name==entry.Location.Name && form.Draft.Latitude==entry.Location.Latitude && form.Draft.AccessLatitude==entry.AccessLatitude && form.Draft.Aliases.SequenceEqual(["Dinh 1"]) && form.Draft.SeedKey==entry.SeedKey,"prefill preserves identity, coordinates, access evidence, aliases and seed key");
        Check(form.ReviewNote.Contains(receipt.Id.ToString()) && form.Source.DocumentHash==fact.DocumentHash && form.Draft.SourceUrl==fact.Url,"prefill carries source URL, receipt, locator/hash and review note");
        Check(original==JsonSerializer.Serialize(entry) && !await db.LocationCatalogAudits.AnyAsync() && await kg.AddressDiscoveryRuns.CountAsync()==1,"loading proposal form does not write or fetch");
        var coarse=new LocationCatalogEntry{Location=new(){Name="Thác",Address="Phía nam Đà Lạt"},Aliases=[]};
        var coarseDraft=KgAddressDiscovery.PrefillAddress(coarse,fact with{HouseNumber=null,Street="Đèo Prenn",Address="Đèo Prenn, Đà Lạt"},DateOnly.FromDateTime(DateTime.UtcNow),out var preserved);
        Check(!preserved && coarseDraft.Address=="Đèo Prenn, Đà Lạt" && coarseDraft.HouseNumber==null,"coarse address can be proposed without inventing a house number");
        coarse.Location.Address="120 Trần Quang Diệu, Đà Lạt";
        KgAddressDiscovery.PrefillAddress(coarse,fact,DateOnly.FromDateTime(DateTime.UtcNow),out preserved);
        Check(!preserved,"house 1 is not found inside house 120 when preserving an address");
        var catalog=new LocationCatalogService(db,access,addressProposals:service);
        await Reject<ArgumentException>(()=>catalog.Update(1,new(form.Revision,form.Draft,form.RunId),default),"source acknowledgement is required before staging");
        var modified=JsonSerializer.Deserialize<CatalogDraft>(JsonSerializer.Serialize(form.Draft))!;modified.Latitude=12;
        await Reject<DbUpdateConcurrencyException>(()=>catalog.Update(1,new(form.Revision,modified,form.RunId,true),default),"proposal path cannot change unrelated coordinates or edited values");
        clock.Offset=TimeSpan.FromDays(8);
        await Reject<InvalidOperationException>(()=>service.ProposalForm(receipt.Id),"expired receipt cannot load a form");
        await Reject<InvalidOperationException>(()=>catalog.Update(1,new(form.Revision,form.Draft,form.RunId,true),default),"source validity is checked again when staging");
        clock.Offset=TimeSpan.Zero;config["KnowledgeGraph:AddressDiscovery:Sources:0:Enabled"]="false";
        await Reject<InvalidOperationException>(()=>service.ProposalForm(receipt.Id),"disabled source cannot load a form");
        config["KnowledgeGraph:AddressDiscovery:Sources:0:Enabled"]="true";
        await Reject<InvalidOperationException>(()=>service.ProposalForm(Guid.NewGuid()),"unknown or superseded receipt cannot load a form");
        await catalog.Update(1,new(form.Revision,form.Draft,form.RunId,true),default);
        Check(entry.Status=="pending" && entry.Location.Address==form.Before.Address && entry.HouseNumber=="1" && entry.Street=="Trần Quang Diệu","explicit save stages components pending rather than approving automatically");
        var audit=await db.LocationCatalogAudits.SingleAsync(a=>a.Action=="address_source_prefill");
        Check(audit.ActorId==1 && audit.Before!.Contains(receipt.Id.ToString()) && audit.Before.Contains(fact.DocumentHash),"staging records actor, receipt, source hash and policy in the catalog audit");
        var pendingPreview=(await service.ProposalPreview()).Items.Single();
        Check(pendingPreview.Group=="applied" && pendingPreview.Reasons.Contains("applied_pending_review") && pendingPreview.Proposed==null && pendingPreview.Sources.Length==0,"staged proposal has an applied/pending label without exposing old facts or permitting reapplication");
        await catalog.Review(1,new(entry.Revision,"approve",form.ReviewNote),default);
        var approvedPreview=(await service.ProposalPreview()).Items.Single();
        Check(approvedPreview.Group=="applied" && approvedPreview.Reasons.Contains("applied_approved"),"approval revision does not turn an applied proposal into a generic refresh warning");
        await Reject<InvalidOperationException>(()=>service.ProposalForm(receipt.Id),"applied approved receipt cannot be loaded again");
        clock.Offset=TimeSpan.FromDays(8);
        var expiredPreview=(await service.ProposalPreview()).Items.Single();
        Check(expiredPreview.Group=="applied" && expiredPreview.Reasons.Contains("source_read_expired") && expiredPreview.Sources.Length==0,"application history remains while source expiration is still explicitly reported and facts stay hidden");
        clock.Offset=TimeSpan.Zero;config["KnowledgeGraph:AddressDiscovery:Sources:0:Enabled"]="false";
        var disabledPreview=(await service.ProposalPreview()).Items.Single();
        Check(disabledPreview.Group=="applied" && disabledPreview.Reasons.Contains("source_permission_changed") && disabledPreview.Sources.Length==0,"applied history does not override a disabled source or hide its permission warning");
        config["KnowledgeGraph:AddressDiscovery:Sources:0:Enabled"]="true";
        Check(!KgAddressDiscovery.MatchesAppliedProposal(entry,receipt,body,audit,audit.CreatedAt.AddSeconds(1)),"later edits invalidate attribution even if values happen to match");
        var invalidAudit=new LocationCatalogAudit{EntryId=1,ActorId=1,Action=audit.Action,CreatedAt=audit.CreatedAt,Before="{broken",After=audit.After};
        Check(!KgAddressDiscovery.MatchesAppliedProposal(entry,receipt,body,invalidAudit,null),"malformed legacy provenance cannot manufacture applied status");
        invalidAudit.Before=audit.Before!.Replace(receipt.Id.ToString(),Guid.NewGuid().ToString());
        Check(!KgAddressDiscovery.MatchesAppliedProposal(entry,receipt,body,invalidAudit,null),"matching draft alone is insufficient without the exact source receipt");
        var currentRevision=entry.Revision;entry.Street="Đường khác";await db.SaveChangesAsync();
        Check((await service.ProposalPreview()).Items.Single().Group=="unavailable","a changed current draft does not retain the applied label merely because an old application audit exists");
        entry.Street="Trần Quang Diệu";await db.SaveChangesAsync();
        var revised=JsonSerializer.Deserialize<CatalogDraft>(JsonSerializer.Serialize(form.Draft))!;
        await catalog.Update(1,new(currentRevision,revised),default);
        Check((await service.ProposalPreview()).Items.Single().Group=="unavailable","a subsequent manual edit with identical values cannot reuse old application provenance");
        await Reject<DbUpdateConcurrencyException>(()=>catalog.Update(1,new(form.Revision,form.Draft,form.RunId,true),default),"double submission cannot stage the same stale revision again");
        ctx.HttpContext!.User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"2")],"Tests"));
        await Reject<UnauthorizedAccessException>(()=>service.ProposalForm(receipt.Id),"ordinary account cannot load a proposal form");
    }
}
