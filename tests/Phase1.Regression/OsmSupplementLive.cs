using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class OsmSupplementLive
{
    public static async Task Run(int id,bool alternate=false,bool photon=false)
    {
        if(id<=0)throw new ArgumentException("A public catalog ID is required");
        var builder=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables();
        if(alternate)builder.AddInMemoryCollection(new Dictionary<string,string?>{{"KnowledgeGraph:SupplementalOsm:Endpoint",OsmSupplementClient.AlternateEndpoint}});
        var config=builder.Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection,s=>s.EnableRetryOnFailure()).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,s=>s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new Exception("Unexpected database/editor");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"SourcePreview"))}},config);access.RequireEditor();
        async Task<string> Protected()=>KgOntology.Hash(JsonSerializer.Serialize(new{Catalog=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).OrderBy(e=>e.Id).ToArrayAsync(),
            Trips=await db.Itineraries.AsNoTracking().OrderBy(t=>t.ItineraryId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(s=>s.Id).Select(s=>new{s.Id,s.PayloadHash}).ToArrayAsync(),
            Versions=await kg.DocumentVersions.AsNoTracking().OrderBy(v=>v.Id).Select(v=>new{v.Id,v.ContentHash,v.RetentionDeadline}).ToArrayAsync(),Assertions=await kg.Assertions.AsNoTracking().OrderBy(a=>a.Id).ToArrayAsync()}));
        var before=await Protected();using var handler=OsmSupplementClient.CreateHandler();using var http=new HttpClient(handler);
        using var photonHandler=PhotonClient.CreateHandler();using var photonHttp=new HttpClient(photonHandler);
        var oldClient=new OsmSupplementClient(http,config);var providers=new IPlaceEvidenceProvider[]{new OverpassProvider(oldClient,config),new PhotonProvider(new PhotonClient(photonHttp,config),config)};
        var service=new KgOsmSupplement(db,kg,access,oldClient,config,providers);
        var result=await service.Preview(id,provider:photon?"photon":"overpass");var after=await Protected();if(before!=after)throw new Exception("Read-only preview changed protected data");
        var summary=new{result.Rule,result.Parser,result.SourceKey,result.Attribution,result.LicenseUrl,result.PolicyScope,result.Endpoint,result.Provider,result.FromCache,result.Target,result.QueryHash,result.DocumentHash,result.CheckedAt,result.BaseTimestamp,result.HttpStatus,result.RetryAfterSeconds,
            State=result.Comparison.State,Issues=result.Comparison.Issues,Matches=result.Comparison.Matches.Select(m=>new{m.Source.ExternalId,m.Source.Name,m.Source.HouseNumber,m.Source.Street,m.Source.Address,m.Source.PositionRole,m.Source.Revision,m.Source.EditedAt,m.Source.SourceUrl,m.DistanceMeters,m.IdentityCompatible,m.Issues,Fields=m.Source.Facts.Select(f=>new{f.Field,f.Locator})}),ProtectedDataUnchanged=true,Before=before,After=after,result.Persisted,result.Published};
        var dir=photon?"docs/evidence/kg65-photon-provider-20261112":"docs/evidence/kg65-osm-20261112";Directory.CreateDirectory(dir);var stamp=result.CheckedAt.UtcDateTime.ToString("yyyyMMddTHHmmssZ");await File.WriteAllTextAsync($"{dir}/catalog-{id}-{(alternate?"alternate":"primary")}-{stamp}.json",JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(new{CatalogId=id,result.Endpoint,result.HttpStatus,State=result.Comparison.State,Issues=result.Comparison.Issues,Matches=result.Comparison.Matches.Length,ProtectedDataUnchanged=true,result.Persisted,result.Published}));
    }
}
