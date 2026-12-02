using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgePricingContractChecks
{
    public static async Task Run(DbContextOptions<KnowledgeGraphDbContext>? options=null)
    {
        var scopeId=Guid.NewGuid();
        var request=new KgPricingRequest(new(2026,11,1),"Asia/Ho_Chi_Minh",new[]{new KgPricingGuest("guest1")},
            new[]{new KgCostRequirement("day1:entry",scopeId,"service:entry","mandatory")});
        KgPricingContract.Validate(request);
        Throws(()=>KgPricingContract.Validate(request with { Guests=new[]{new KgPricingGuest("same"),new KgPricingGuest("same")} }));
        Throws(()=>KgPricingContract.Validate(request with { Rooms=0 }));
        Throws(()=>KgPricingContract.Validate(request with { Budget=-1 }));
        Throws(()=>KgPricingContract.Validate(request with { CheckIn=new(2026,11,1),CheckOut=new(2026,11,1) }));
        Throws(()=>KgPricingContract.Validate(request with { Requirements=new[]{new KgCostRequirement("x",scopeId,"service:entry","mandatory",-1)} }));
        var roundtrip=JsonSerializer.Deserialize<KgPricingRequest>(JsonSerializer.Serialize(request))!;
        Check(roundtrip.Guests[0].AgeAtUse==null && roundtrip.Requirements[0].Quantity==null && roundtrip.RequirementsState=="unknown","missing fields preserved, no assumed quantities or free price");
        Throws(()=>KgPricingContract.Validate(new KgPriceComponent { PriceEntityId=Guid.NewGuid(),ComponentKey="nested",Role="bundle" }));
        Throws(()=>KgPricingContract.Validate(new KgPriceComponent { PriceEntityId=Guid.NewGuid(),ComponentKey="package:nested",Role="included" }));
        Throws(()=>KgPricingContract.Validate(new KgPriceTerms { EntityId=Guid.NewGuid(),ScopeEntityId=scopeId,ItemKey="service:ticket",ServiceScope="visiting",UseFrom=new(2026,11,2),UseUntil=new(2026,11,1) }));
        Throws(()=>KgPricingContract.Validate(new KgPriceTerms { EntityId=Guid.NewGuid(),ScopeEntityId=scopeId,ItemKey="service:ticket",ServiceScope="visiting",BookingFrom=DateTime.SpecifyKind(new(2026,11,1),DateTimeKind.Local) }));
        Check(KgOntology.Default.ContentHash=="32BA3B8DAF78294F1A7B791F21D39A5AD3584CC4DA955CCE653458A98E85305D" &&
            KgOntology.Operations.ContentHash=="964AADA5224AD2186A9DD57C3E3E73079404B1F4550875588C60C03BED2CDEEF","frozen registry hashes unchanged");
        Check(KgOntology.Pricing.ImplementedTypes.SetEquals(new[]{"PriceOffer","EligibilityRule"}),"1.2 only enables implemented pricing payloads");
        options??=new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var kg=new KnowledgeGraphDbContext(options);
        if(kg.Database.IsRelational()) await kg.Database.MigrateAsync();
        await using var legacy=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var http=new HttpContextAccessor { HttpContext=new DefaultHttpContext { User=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"1")},"Test")) } };
        var access=new CatalogAccess(http,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Catalog:EditorUserIds:0"]="1" }).Build());
        var service=new KnowledgeGraphService(kg,legacy,access,KgOntology.Default);
        await service.InitializeContract(default); await service.InitializeOperationalContract(default); await service.InitializePricingContract(default);
        var count=await kg.Contracts.CountAsync(); await service.InitializePricingContract(default); Check(count==await kg.Contracts.CountAsync(),"contract registration idempotent");
        var root=new KgEntity { Id=scopeId,TypeCode="Place",ContractVersion="1.0.0" };
        kg.AddRange(root,new KgPlace { EntityId=root.Id,PlaceKind="attraction" }); await kg.SaveChangesAsync();
        var source=new KgSource { SourceKey="pricing-fixture:"+Guid.NewGuid(),SourceType="manual",Publisher="Synthetic test" };
        var policy=new KgSourcePolicy { SourceId=source.Id,Version="fixture",Status="approved",AllowStoreMetadata=true,RightsBasis="Synthetic" };
        var doc=new KgSourceDocument { SourceId=source.Id,DocumentKey=Guid.NewGuid().ToString("N"),CanonicalUrl="https://example.org/pricing-fixture" };
        var run=new KgImportRun { ContractVersion="1.2.0",ActorKey="test" };
        var version=new KgDocumentVersion { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson="{}",ContentHash=KgOntology.Hash("{}") };
        var evidence=new KgEvidenceFragment { DocumentVersionId=version.Id,Locator="fixture",ContentHash=version.ContentHash };
        kg.AddRange(source,policy,doc,run,version,evidence); await kg.SaveChangesAsync();
        (KgEntity Entity,KgPriceOffer Price,KgPriceTerms Terms) NewPrice()
        {
            var e=new KgEntity { TypeCode="PriceOffer",ContractVersion="1.2.0" };
            var p=new KgPriceOffer { EntityId=e.Id,Item="Synthetic package",Amount=123456.78m,ParticipantCategory="all",Inclusions="Fixture only" };
            var t=new KgPriceTerms { EntityId=e.Id,ScopeEntityId=root.Id,ItemKey="package:fixture",ServiceScope="visiting",QuantityBasis="person" };
            return (e,p,t);
        }
        var missing=NewPrice(); kg.AddRange(missing.Entity,missing.Price);
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"1.2 price must include typed terms"); kg.ChangeTracker.Clear();
        var wrong=NewPrice(); wrong.Terms.QuantityBasis="room_night"; kg.AddRange(wrong.Entity,wrong.Price,wrong.Terms);
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"quantity and charge unit must agree"); kg.ChangeTracker.Clear();
        var self=NewPrice(); kg.AddRange(self.Entity,self.Price,self.Terms,new KgPriceComponent { PriceEntityId=self.Entity.Id,ComponentKey="package:fixture" });
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"package cannot contain itself"); kg.ChangeTracker.Clear();
        var rules=NewPrice(); rules.Terms.EligibilityState="rules"; kg.AddRange(rules.Entity,rules.Price,rules.Terms);
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"rules state requires actual linked rules"); kg.ChangeTracker.Clear();
        var duplicate=NewPrice(); kg.AddRange(duplicate.Entity,duplicate.Price,duplicate.Terms,
            new KgPriceComponent { PriceEntityId=duplicate.Entity.Id,ComponentKey="service:entry" },
            new KgPriceComponent { PriceEntityId=duplicate.Entity.Id,ComponentKey="service:entry",Role="required_extra" });
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"same service cannot be both included and charged extra"); kg.ChangeTracker.Clear();
        var atomic=NewPrice(); atomic.Terms.ItemKey="service:atomic"; kg.AddRange(atomic.Entity,atomic.Price,atomic.Terms,
            new KgPriceComponent { PriceEntityId=atomic.Entity.Id,ComponentKey="service:child" });
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"atomic item cannot hide a nested package"); kg.ChangeTracker.Clear();
        var valid=NewPrice();
        var component=new KgPriceComponent { PriceEntityId=valid.Entity.Id,ComponentKey="service:entry" };
        var context=KgOntology.Context(("serviceScope","visiting"));
        // Derive mandatory context keys from the frozen relation contract for the fixture.
        context=KgOntology.Context(KgOntology.Strings(KgOntology.Pricing.Relations["PRICED_BY"].GetProperty("contextKeys")).Select(k=>(k,"fixture")).ToArray());
        var fact=new KgAssertion { SubjectId=root.Id,ObjectId=valid.Entity.Id,PredicateCode="PRICED_BY",ContractVersion="1.2.0",ContextJson=context,ContextHash=KgOntology.Hash(context) };
        kg.AddRange(valid.Entity,valid.Price,valid.Terms,component,fact,new KgAssertionEvidence { AssertionId=fact.Id,EvidenceId=evidence.Id });
        await kg.SaveChangesAsync(); kg.ChangeTracker.Clear();
        Check((await kg.PriceTerms.FindAsync(valid.Entity.Id))!.ComponentCount==1 && (await kg.PriceOffers.FindAsync(valid.Entity.Id))!.Amount==123456.78m,"typed price/terms/components and decimal roundtrip");
        Check((await kg.Entities.FindAsync(root.Id))!.ContractVersion=="1.0.0","existing identity not rewritten");
        var stored=await kg.PriceTerms.FindAsync(valid.Entity.Id); stored!.FeesState="complete";
        await Reject<InvalidOperationException>(()=>kg.SaveChangesAsync(),"terms immutable"); kg.ChangeTracker.Clear();
        kg.Add(new KgPriceComponent { PriceEntityId=valid.Entity.Id,ComponentKey="service:later" });
        await Reject<ArgumentException>(()=>kg.SaveChangesAsync(),"cannot append to sealed component set"); kg.ChangeTracker.Clear();
        if(kg.Database.IsSqlServer())
        {
            await Reject<SqlException>(()=>kg.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.KgPriceTerms SET FeesState='complete' WHERE EntityId={valid.Entity.Id}"),"SQL protects immutable terms");
            var newId=Guid.NewGuid();
            await Reject<SqlException>(()=>kg.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.KgPriceComponents (Id,PriceEntityId,ComponentKey,Role,Quantity) VALUES ({newId},{valid.Entity.Id},'late','included',1)"),"SQL protects sealed components");
            await Reject<SqlException>(()=>kg.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.KgPriceComponents (Id,PriceEntityId,ComponentKey,Role,Quantity) VALUES ({newId},{valid.Entity.Id},'bad','included',-1)"),"SQL rejects negative quantity");
        }
        Console.WriteLine("PASS: KG-4.3.1 contracts, null semantics, units, scope, sealed terms/components, immutable history, SQL guards and frozen registry compatibility.");
    }
    private static void Check(bool condition,string message) { if(!condition) throw new Exception(message); }
    private static void Throws(Action action) { try {action();} catch(ArgumentException) {return;} throw new Exception("Expected invalid contract rejection"); }
    private static async Task Reject<T>(Func<Task> action,string message) where T:Exception {try {await action();} catch(T) {return;} throw new Exception(message);}
}

