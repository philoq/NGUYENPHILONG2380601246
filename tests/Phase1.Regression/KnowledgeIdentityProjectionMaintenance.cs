using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeIdentityProjectionMaintenance
{
    public static async Task VerifyExistingWrite()
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database.");
        var dir="docs/evidence/kg52-identity-20261110";
        var baseline=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(dir+"/before-write.json"))!;
        var oldIdentity=baseline["identities"]!;var oldPolicy=baseline["policies"]!.AsArray();
        var ids=oldIdentity.AsArray().Select(n=>n!["Id"]!.GetValue<int>()).ToArray();
        var currentIdentity=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Where(c=>ids.Contains(c.Id))
            .OrderBy(c=>c.Id).Select(c=>new{c.Id,c.LocationId,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).ToArrayAsync()));
        var policies=await kg.Policies.AsNoTracking().ToArrayAsync();
        var existingUnchanged=oldPolicy.All(old=>{
            var p=policies.SingleOrDefault(p=>p.Id==old!["Id"]!.GetValue<Guid>());if(p==null)return false;
            var current=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(new{p.Id,p.Version,p.Status,p.AllowDisplay,p.AllowModelInference,p.AllowStoreMetadata,p.AllowStoreContent,p.ExpiresAt}));
            return System.Text.Json.Nodes.JsonNode.DeepEquals(old,current);
        });
        var oldPolicyIds=oldPolicy.Select(p=>p!["Id"]!.GetValue<Guid>()).ToArray();var added=policies.Where(p=>!oldPolicyIds.Contains(p.Id)).ToArray();
        var oldAssertions=JsonSerializer.Deserialize<OldAssertion[]>(baseline["assertions"]!.ToJsonString(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        var oldIds=oldAssertions.Select(a=>a.Id).ToArray();var currentAssertions=await kg.Assertions.AsNoTracking().Where(a=>oldIds.Contains(a.Id)).Select(a=>new{a.Id,a.EvidenceStatus}).ToArrayAsync();
        var checks=new{IdentitiesUnchanged=System.Text.Json.Nodes.JsonNode.DeepEquals(oldIdentity,currentIdentity),ExistingPoliciesUnchanged=existingUnchanged,
            AddedPolicies=added.Select(p=>new{p.Id,p.Version,p.Status,p.AllowFetch,p.AllowDisplay,p.AllowModelInference,p.AllowStoreContent,p.AllowEmbedding,p.AllowTraining}),
            AddedPoliciesGrantNoUse=added.All(p=>!p.AllowFetch&&!p.AllowDisplay&&!p.AllowModelInference&&!p.AllowStoreContent&&!p.AllowEmbedding&&!p.AllowTraining),
            OldEvidenceStatesUnchanged=oldAssertions.All(a=>currentAssertions.Any(b=>b.Id==a.Id&&b.EvidenceStatus==a.EvidenceStatus)),
            ProjectedAssertions=await kg.Assertions.CountAsync(a=>a.OriginKey.StartsWith("kg52:identity:")&&a.RecordedTo==null)};
        await File.WriteAllTextAsync(dir+"/write-verification.json",JsonSerializer.Serialize(checks,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(checks));
        if(!checks.IdentitiesUnchanged||!checks.ExistingPoliciesUnchanged||!checks.AddedPoliciesGrantNoUse||!checks.OldEvidenceStatesUnchanged)
            throw new InvalidOperationException("Read-only verification failed; no additional writes made.");
    }
    private sealed record OldAssertion(Guid Id,string EvidenceStatus);
    public static async Task Run(bool commit)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))
            throw new InvalidOperationException("Unexpected local database/editor.");
        var accessor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalKg52Maintenance"))}};
        var service=new KgIdentityProjection(kg,db,new CatalogAccess(accessor,config));
        var preview=await service.Preview();var dir="docs/evidence/kg52-identity-20261110";Directory.CreateDirectory(dir);
        var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true};
        if(!commit)
        {
            await File.WriteAllTextAsync(dir+"/preview.json",JsonSerializer.Serialize(preview,options));
            Console.WriteLine(JsonSerializer.Serialize(new{Committed=false,Rows=preview.GroupBy(p=>p.Status).Select(g=>new{Status=g.Key,Count=g.Count()}),
                Ready=preview.Where(p=>p.Status is "ready" or "needs_publication").Select(p=>new{p.CatalogId,p.Name,p.ExternalId,p.Status,p.DistanceMeters})}));return;
        }
        var reviewed=JsonSerializer.Deserialize<KgIdentityProjectionRow[]>(await File.ReadAllTextAsync(dir+"/preview.json"),options)!;
        var selected=reviewed.Where(p=>p.Status is "ready" or "needs_publication").ToArray();
        if(selected.Length is <1 or >30)throw new InvalidOperationException("No reviewed exact-match projection set.");
        foreach(var row in selected)if(!preview.Any(p=>p.CatalogId==row.CatalogId && p.Token==row.Token && p.Status==row.Status))
            throw new InvalidOperationException("Preview changed; no write performed.");
        var catalogIds=selected.Select(p=>p.CatalogId).ToArray();
        async Task<string> Identities()=>JsonSerializer.Serialize(await db.LocationCatalogEntries.AsNoTracking().Where(c=>catalogIds.Contains(c.Id))
            .OrderBy(c=>c.Id).Select(c=>new{c.Id,c.LocationId,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).ToArrayAsync());
        async Task<string> Policies()=>JsonSerializer.Serialize(await kg.Policies.AsNoTracking().OrderBy(p=>p.Id)
            .Select(p=>new{p.Id,p.Version,p.Status,p.AllowDisplay,p.AllowModelInference,p.AllowStoreMetadata,p.AllowStoreContent,p.ExpiresAt}).ToArrayAsync());
        var oldIdentities=await Identities();var oldPolicies=await Policies();
        var oldAssertions=await kg.Assertions.AsNoTracking().Select(a=>new{a.Id,a.EvidenceStatus}).Take(5001).ToArrayAsync();
        if(oldAssertions.Length>5000)throw new InvalidOperationException("Assertion audit scope too broad.");
        await File.WriteAllTextAsync(dir+"/before-write.json",JsonSerializer.Serialize(new{Identities=JsonSerializer.Deserialize<JsonElement>(oldIdentities),
            Policies=JsonSerializer.Deserialize<JsonElement>(oldPolicies),Assertions=oldAssertions},options));
        var applied=await service.Apply(selected.Select(p=>new KgIdentityProjectionChoice(p.CatalogId,p.Token)).ToArray());
        var oldIds=oldAssertions.Select(a=>a.Id).ToArray();
        var unchangedStates=await kg.Assertions.AsNoTracking().Where(a=>oldIds.Contains(a.Id)).Select(a=>new{a.Id,a.EvidenceStatus}).ToArrayAsync();
        var currentPolicies=await kg.Policies.AsNoTracking().ToArrayAsync();
        using var oldPolicyDocument=JsonDocument.Parse(oldPolicies);var originalPolicyIds=oldPolicyDocument.RootElement.EnumerateArray().Select(p=>p.GetProperty("Id").GetGuid()).ToArray();
        var originalPolicyJson=JsonSerializer.Serialize(originalPolicyIds.Select(id=>currentPolicies.Single(p=>p.Id==id))
            .Select(p=>new{p.Id,p.Version,p.Status,p.AllowDisplay,p.AllowModelInference,p.AllowStoreMetadata,p.AllowStoreContent,p.ExpiresAt}));
        var verified=new{IdentitiesUnchanged=await Identities()==oldIdentities,
            PoliciesUnchanged=System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(oldPolicies),System.Text.Json.Nodes.JsonNode.Parse(originalPolicyJson)),
            AddedPoliciesGrantNoUse=currentPolicies.Where(p=>!originalPolicyIds.Contains(p.Id)).All(p=>!p.AllowFetch&&!p.AllowDisplay&&!p.AllowModelInference&&!p.AllowStoreContent&&!p.AllowEmbedding&&!p.AllowTraining),
            OldEvidenceStatesUnchanged=oldAssertions.All(a=>unchangedStates.Any(b=>b.Id==a.Id&&b.EvidenceStatus==a.EvidenceStatus))};
        await File.WriteAllTextAsync(dir+"/write-verification.json",JsonSerializer.Serialize(verified,options));
        if(!verified.IdentitiesUnchanged || !verified.PoliciesUnchanged || !verified.AddedPoliciesGrantNoUse || !verified.OldEvidenceStatesUnchanged)throw new InvalidOperationException("Post-write verification differs; inspect evidence before continuing.");
        await File.WriteAllTextAsync(dir+"/applied.json",JsonSerializer.Serialize(applied,options));
        Console.WriteLine(JsonSerializer.Serialize(new{Committed=true,Items=applied.Select(p=>new{p.CatalogId,p.Name,p.Status})}));
    }
}
