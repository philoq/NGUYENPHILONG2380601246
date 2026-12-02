using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeOperationsTriage
{
    public static async Task Run(string mode)
    {
        if(mode is not ("inspect" or "project-ready"))throw new ArgumentException("Use inspect or project-ready.");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection,o=>o.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==1 && u.Username=="longnqq"))throw new InvalidOperationException("Unexpected database/editor.");
        var access=new CatalogAccess(new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,"1")],"AuthorizedTriage"))}},config);access.RequireEditor();
        var json=new JsonSerializerOptions{WriteIndented=true,PropertyNameCaseInsensitive=true};var dir="docs/evidence/kg64-triage-20261111";Directory.CreateDirectory(dir);
        async Task<string> Protected()
        {
            return KgOntology.Hash(JsonSerializer.Serialize(new{
                Catalog=await db.LocationCatalogEntries.AsNoTracking().OrderBy(x=>x.Id).Select(x=>new{x.Id,x.Revision,x.Status,x.IsActive,x.Location.Name,x.Location.Address,x.Location.Latitude,x.Location.Longitude}).ToArrayAsync(),
                Facts=await kg.StagedFacts.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),Candidates=await kg.StagedEntities.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),Policies=await kg.Policies.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),
                Documents=await kg.DocumentVersions.AsNoTracking().OrderBy(x=>x.Id).ToArrayAsync(),Trips=await db.Itineraries.AsNoTracking().OrderBy(x=>x.ItineraryId).ToArrayAsync(),
                Destinations=await db.ItineraryDestinations.AsNoTracking().OrderBy(x=>x.DestinationId).ToArrayAsync(),Snapshots=await db.PlanSnapshots.AsNoTracking().OrderBy(x=>x.Id).Select(x=>new{x.Id,x.PayloadHash}).ToArrayAsync()}));
        }
        var before=await Protected();var reader=new KgUpdateSnapshotReader(kg);var items=new List<object>();
        foreach(var id in new[]{Guid.Parse("49e5b4ee-e603-4f59-8ae1-1678037b78c4"),Guid.Parse("fd8863ee-9565-407b-97c0-21a4815abebe")})
        {
            var snapshot=await reader.Read(id,default);
            if(snapshot.Issues.Any(i=>i!="source_quarantined"))throw new InvalidOperationException("Source snapshot is not currently readable: "+string.Join(",",snapshot.Issues));
            var candidate=snapshot.Candidate;
            var facts=await kg.StagedFacts.AsNoTracking().Where(x=>x.CandidateId==id).OrderBy(x=>x.FieldCode).ThenBy(x=>x.Id).Select(x=>new{x.Id,x.FieldCode,x.Status,x.ValueJson,x.DiagnosticsJson}).ToArrayAsync();
            items.Add(new{candidate.Id,candidate.ExternalId,candidate.Label,candidate.Status,candidate.SourceRevision,candidate.ParserVersion,candidate.DiagnosticsJson,snapshot.Issues,Facts=facts});
        }
        var projection=new KgIdentityProjection(kg,db,access);var row=(await projection.Preview()).Single(x=>x.CatalogId==8);
        var links=await kg.SourceLinks.AsNoTracking().Where(x=>x.CatalogId==8).ToArrayAsync();
        var roots=await(from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==8 select e).ToArrayAsync();
        var rootsIds=roots.Select(x=>x.Id).ToArray();
        var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(x=>x.Location).SingleAsync(x=>x.Id==8);
        var assertions=await kg.Assertions.AsNoTracking().Where(x=>rootsIds.Contains(x.SubjectId) && x.RecordedTo==null).Select(x=>new{x.Id,x.PredicateCode,x.ReviewState,x.EvidenceStatus,x.KnowledgeClass,x.OriginKey,x.OriginRevision}).ToArrayAsync();
        var baseline=new List<object>();foreach(var l in links)
        {
            var s=await reader.Read(l.BaselineCandidateId,default);
            var names=s.Values.Where(v=>v.Field is "name" or "alias").Select(v=>JsonSerializer.Deserialize<JsonElement>(v.Value.ValueJson).GetProperty("text").GetString()!).ToArray();
            var coordinates=s.Values.Where(v=>v.Field=="coordinate").Select(v=>JsonSerializer.Deserialize<JsonElement>(v.Value.ValueJson)).ToArray();
            baseline.Add(new{l.ExternalId,s.Issues,s.Candidate.DiagnosticsJson,NameMatchesCurrentRule=names.Any(n=>DalatPlanningIdentity.SameName(n,catalog.Location.Name)),
                CoordinateComparison=coordinates.Select(p=>new{Latitude=p.GetProperty("latitude").GetDouble(),Longitude=p.GetProperty("longitude").GetDouble(),PrecisionDegrees=p.GetProperty("precisionDegrees").GetDouble(),
                    DistanceMeters=catalog.Location.Latitude.HasValue && catalog.Location.Longitude.HasValue?(double?)Math.Round(TripEstimateService.StraightKm(catalog.Location.Latitude.Value,catalog.Location.Longitude.Value,p.GetProperty("latitude").GetDouble(),p.GetProperty("longitude").GetDouble())*1000,2):null}),
                Values=s.Values.Select(v=>new{v.Field,v.Value.ValueJson})});
        }
        var inspect=new{Mode=mode,CheckedAt=DateTimeOffset.UtcNow,Quarantined=items,Catalog=new{catalog.Id,catalog.Revision,catalog.Status,catalog.IsActive,catalog.Location.Name,catalog.Location.Address,catalog.Location.Latitude,catalog.Location.Longitude},Projection=row,Links=links,Roots=roots,Assertions=assertions,Baseline=baseline};
        await File.WriteAllTextAsync(dir+"/inspection.json",JsonSerializer.Serialize(inspect,json));
        if(mode=="project-ready")
        {
            var saved=JsonSerializer.Deserialize<JsonElement>(await File.ReadAllTextAsync(dir+"/reviewed-preview.json"));
            if(row.Token!=saved.GetProperty("Token").GetString() || row.Status!="ready")throw new InvalidOperationException("Reviewed projection token changed or is not ready. Keep current state.");
            await projection.Apply([new(8,row.Token)]);
        }
        if(mode=="inspect")await File.WriteAllTextAsync(dir+"/reviewed-preview.json",JsonSerializer.Serialize(row,json));
        var after=await Protected();if(before!=after)throw new Exception("Protected source/catalog/trip data changed.");
        var overview=await new KgOperations(kg,db,access,config).Read();
        await File.WriteAllTextAsync(dir+"/"+mode+"-result.json",JsonSerializer.Serialize(new{ProtectedDataUnchanged=true,Before=before,After=after,ProjectionAfter=(await projection.Preview()).Single(x=>x.CatalogId==8),Overview=overview},json));
        Console.WriteLine(JsonSerializer.Serialize(new{Mode=mode,Projection=row,Roots=roots.Select(x=>new{x.Id,x.Visibility,x.Lifecycle}),ProtectedDataUnchanged=true}));
    }
}
