using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.KnowledgeGraph;

internal static class NhaTrangCatalogMaintenance
{
    public sealed record Item(CatalogDraft Draft,bool Approve,string ReviewNote);
    public sealed record Manifest(string EditorUsername,List<Item> Items);
    public static async Task Run(string path,bool commit)
    {
        var manifest=JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??throw new ArgumentException("Missing manifest");
        if(manifest.Items.Count is <1 or >15 || manifest.Items.Select(i=>i.Draft.SeedKey).Distinct().Count()!=manifest.Items.Count)throw new ArgumentException("Invalid bounded manifest");
        foreach(var item in manifest.Items) {
            LocationCatalogService.Validate(item.Draft);
            if(item.Draft.City!="Nha Trang" || item.Draft.SeedKey?.StartsWith("nt-pilot-",StringComparison.Ordinal)!=true ||
                string.IsNullOrWhiteSpace(item.ReviewNote) || item.ReviewNote.Length>1000 || item.Approve && item.Draft.VerificationScope!="name_address")
                throw new ArgumentException("Manifest outside reviewed scope");
        }
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        var editor=await db.Users.SingleAsync(u=>u.Username==manifest.EditorUsername);
        var accessor=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,editor.UserId.ToString())],"ReviewedNhaTrangMaintenance"))}};
        var access=new CatalogAccess(accessor,config);access.RequireEditor();
        var catalog=new LocationCatalogService(db,access);
        var existing=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>e.CityKey=="nhatrang").ToArrayAsync();
        foreach(var item in manifest.Items) {
            var key=LocationCatalogService.Key(item.Draft.Name);
            if(existing.Any(e=>e.NormalizedName==key && e.SeedKey!=item.Draft.SeedKey))throw new InvalidOperationException("Existing identity needs manual comparison: "+item.Draft.Name);
            var entry=existing.SingleOrDefault(e=>e.SeedKey==item.Draft.SeedKey);
            if(entry!=null && (entry.Location.Name!=item.Draft.Name || entry.Location.Address!=item.Draft.Address || entry.SourceUrl!=item.Draft.SourceUrl ||
                !SameCoordinate(entry.Location.Latitude,item.Draft.Latitude) || !SameCoordinate(entry.Location.Longitude,item.Draft.Longitude) || entry.VerificationScope!=item.Draft.VerificationScope || entry.Status is not("pending" or "approved") || !item.Approve && entry.Status=="approved"))
                throw new InvalidOperationException("Seed changed; no overwrite: "+item.Draft.Name);
        }
        var preview=await catalog.Import(new(manifest.Items.Select(i=>i.Draft).ToList()),default);
        using(var parsed=JsonDocument.Parse(JsonSerializer.Serialize(preview)))if(parsed.RootElement.GetProperty("Errors").GetInt32()!=0)throw new InvalidOperationException("Import validation failed");
        Console.WriteLine(JsonSerializer.Serialize(new{Commit=commit,ExistingCityEntries=existing.Length,Preview=preview,Approve=manifest.Items.Count(i=>i.Approve),Hold=manifest.Items.Count(i=>!i.Approve)}));
        if(!commit)return;
        await catalog.Import(new(manifest.Items.Select(i=>i.Draft).ToList(),true),default);
        var results=new List<object>();
        foreach(var item in manifest.Items) {
            var entry=await db.LocationCatalogEntries.SingleAsync(e=>e.SeedKey==item.Draft.SeedKey);
            if(entry.Status=="pending") {
                if(!await db.LocationCatalogAudits.AnyAsync(a=>a.EntryId==entry.Id && a.Action=="nt_pilot_source_review_v1")) {
                    db.LocationCatalogAudits.Add(new(){EntryId=entry.Id,ActorId=editor.UserId,Action="nt_pilot_source_review_v1",CreatedAt=DateTime.UtcNow,
                        After=JsonSerializer.Serialize(new{item.ReviewNote,item.Draft.SourceUrl,item.Draft.SourceReviewedOn,item.Draft.Latitude,item.Draft.Longitude,
                            CoordinateBasis=item.Draft.Latitude.HasValue?"source page metadata; representative only":"unknown",OpeningHours="unknown",Access="unknown",Price="unknown",EligibleForApproval=item.Approve})});
                    await db.SaveChangesAsync();
                }
                if(item.Approve)await catalog.Review(entry.Id,new(entry.Revision,"approve",item.ReviewNote),default);
            }
            results.Add(new{entry.Id,Name=item.Draft.Name,entry.Status,HasCoordinates=item.Draft.Latitude.HasValue});
        }
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection"),s=>s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        var projection=await new KgCatalogSynchronizer(new KnowledgeGraphService(kg,db,access,KgOntology.Default),access,NullLogger<KgCatalogSynchronizer>.Instance).Sync(default);
        Directory.CreateDirectory("tmp/nha-trang-pilot");
        var report=JsonSerializer.Serialize(new{Committed=true,Entries=results,Sync=projection});
        await File.WriteAllTextAsync("tmp/nha-trang-pilot/import-result.json",report);Console.WriteLine(report);
        if(!projection.Succeeded)throw new InvalidOperationException("Catalog saved, KG projection requires retry");
    }
    private static bool SameCoordinate(double? saved,double? source)=>saved.HasValue==source.HasValue && (!saved.HasValue || Math.Abs(saved.Value-source!.Value)<=0.00000001);
}
