using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeReadinessMaintenance
{
    private const string Dir="docs/evidence/kg63-readiness-20261111";
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true,PropertyNameCaseInsensitive=true};
    public static async Task Run(string mode)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database for update-index maintenance.");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"LocalMaintenance"))}};
        var access=new CatalogAccess(http,config);access.RequireEditor();
        if(!await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new InvalidOperationException("Local editor identity does not match the authorized account.");
        Directory.CreateDirectory(Dir);
        if(mode is not ("before" or "preview" or "apply" or "after"))throw new ArgumentException("Unknown readiness maintenance mode.");
        var ids=new[]{3,38,40};
        async Task<string> ProtectedFingerprint()
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.Revision,c.Location.Name,c.Location.Address,c.Location.Latitude,c.Location.Longitude}).ToArrayAsync();
            var facts=await kg.StagedFacts.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.ValueHash,c.Status}).ToArrayAsync();
            var policies=await kg.Policies.AsNoTracking().OrderBy(c=>c.Id).ToArrayAsync();
            var documents=await kg.DocumentVersions.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.ContentHash}).ToArrayAsync();
            var trips=await db.Itineraries.AsNoTracking().OrderBy(c=>c.ItineraryId).Select(c=>new{c.ItineraryId,c.Title,c.StartDate,c.EndDate,c.AiPlanningInputJson}).ToArrayAsync();
            var snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(c=>c.Id).Select(c=>new{c.Id,c.PayloadHash}).ToArrayAsync();
            return KgOntology.Hash(JsonSerializer.Serialize(new{catalog,facts,policies,documents,trips,snapshots}));
        }
        var before=await ProtectedFingerprint();
        if(mode=="apply")
        {
            var projector=new KgIdentityProjection(kg,db,access);var row=(await projector.Preview()).Single(p=>p.CatalogId==3);
            if(row.Status=="ready")await projector.Apply([new(3,row.Token)]);
            else if(row.Status!="already_projected")throw new InvalidOperationException("Linh Son source identity is not ready; no forced approval.");
        }
        var selection=await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2});
        var projection=await new KgIdentityProjection(kg,db,access).Preview();
        var details=new List<object>();
        foreach(var id in ids)
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).SingleAsync(c=>c.Id==id);
            var links=await kg.SourceLinks.AsNoTracking().Where(l=>l.CatalogId==id).ToArrayAsync();
            var sourceFacts=new List<object>();
            foreach(var link in links)
            {
                var snapshot=await new KgUpdateSnapshotReader(kg).Read(link.BaselineCandidateId,default);
                sourceFacts.Add(new{link.ExternalId,snapshot.Issues,Names=snapshot.Values.Where(v=>v.Field is "name" or "alias").Select(v=>new{v.Field,v.Value.ValueJson,v.Value.FactId,v.Value.EvidenceId})});
            }
            details.Add(new{CatalogId=id,catalog.Location.Name,catalog.Location.Latitude,catalog.Location.Longitude,
                Candidate=selection.Candidates.Single(c=>c.CatalogId==id),Projection=projection.Single(p=>p.CatalogId==id),Sources=sourceFacts});
        }
        var unchanged=before==await ProtectedFingerprint();if(!unchanged)throw new Exception("Protected catalog/source/trip data changed.");
        var report=new{Mode=mode,ProtectedDataUnchanged=unchanged,AllThreeModelEligible=selection.Candidates.Where(c=>ids.Contains(c.CatalogId)).All(c=>c.ModelEligible),Items=details};
        await File.WriteAllTextAsync(Dir+"/"+mode+".json",JsonSerializer.Serialize(report,Json));
        Console.WriteLine(JsonSerializer.Serialize(report));
    }
}
