using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class CatalogTransportSampleMaintenance
{
    private sealed record Manifest(int EditorId, List<CatalogDraft> Items, string ReviewNote);
    public static async Task Run(string path, bool commit)
    {
        var manifest=JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        if(manifest.Items.Count!=1 || manifest.EditorId!=1 || string.IsNullOrWhiteSpace(manifest.ReviewNote)) throw new ArgumentException("One reviewed sample and the configured editor are required.");
        var draft=manifest.Items.Single(); LocationCatalogService.Validate(draft);
        if(draft.Kind!="transport" || LocationCatalogService.Key(draft.City)!="dalat" || draft.SeedKey!="osm:node:1152317718:dalat-bus-station" ||
            draft.SourceUrl!="https://www.openstreetmap.org/node/1152317718" || draft.Latitude!=11.9268818 || draft.Longitude!=108.4455138 ||
            draft.AccessLatitude!=null || draft.AccessLongitude!=null) throw new ArgumentException("Sample differs from the reviewed OSM evidence.");
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api"))
            .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB" || !await db.Users.AnyAsync(u=>u.UserId==manifest.EditorId)) throw new InvalidOperationException("Unexpected local database/editor.");
        var http=new HttpContextAccessor{HttpContext=new DefaultHttpContext{User=new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,manifest.EditorId.ToString())],"LocalTransportSampleMaintenance"))}};
        var access=new CatalogAccess(http,config); access.RequireEditor();
        var catalog=new LocationCatalogService(db,access);
        if(!commit) { Console.WriteLine(JsonSerializer.Serialize(await catalog.Import(new([draft],false),default))); return; }
        var imported=JsonSerializer.SerializeToElement(await catalog.Import(new([draft],true),default));
        if(imported.GetProperty("Errors").GetInt32()!=0) throw new InvalidOperationException("Import rejected.");
        var entry=await db.LocationCatalogEntries.Include(e=>e.Location).SingleAsync(e=>e.SeedKey==draft.SeedKey);
        if(entry.Location.Name!=draft.Name || entry.Location.Address!=draft.Address || entry.SourceUrl!=draft.SourceUrl ||
            entry.Location.Latitude!=draft.Latitude || entry.Location.Longitude!=draft.Longitude || entry.Kind!="transport" || !entry.IsActive)
            throw new InvalidOperationException("Existing entry differs; automatic overwrite is forbidden.");
        if(entry.Status=="pending") await catalog.Review(entry.Id,new(entry.Revision,"approve",manifest.ReviewNote),default);
        else if(entry.Status!="approved") throw new InvalidOperationException("Existing review state requires manual resolution.");
        var found=await catalog.Search("01 Tô Hiến Thành","Đà Lạt",10,default);
        if(!found.Any(p=>p.CatalogId==entry.Id)) throw new InvalidOperationException("Approved sample is not searchable.");
        Console.WriteLine(JsonSerializer.Serialize(new{Committed=true,entry.Id,entry.LocationId,entry.Status,entry.CoordinateStatus,
            Name=entry.Location.Name,entry.Location.Address,entry.Location.Latitude,entry.Location.Longitude,entry.SourceUrl,
            Scope="Catalog identity/representative coordinate only; no operational KG facts or trip edits."}));
    }
}
