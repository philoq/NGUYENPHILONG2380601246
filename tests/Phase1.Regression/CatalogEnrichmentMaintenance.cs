using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class CatalogEnrichmentMaintenance
{
    public sealed record Item(int Id, string Revision, string Name, string Address, double? Latitude, double? Longitude,
        string SourceUrl, DateTime RetrievedAtUtc, string? CoordinateSnippet, bool Approve, string Note);
    public sealed record Manifest(int EditorId, List<Item> Items);
    public static async Task Run(string path, bool commit)
    {
        var input = JsonSerializer.Deserialize<Manifest>(await File.ReadAllTextAsync(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new ArgumentException("Missing enrichment manifest");
        if (input.Items.Count is < 1 or > 30 || input.Items.Select(i => i.Id).Distinct().Count() != input.Items.Count) throw new ArgumentException("Invalid reviewed batch");
        var config = new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json", true).AddEnvironmentVariables().Build();
        await using var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection")).Options);
        await using var kg = new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(config.GetConnectionString("DefaultConnection"), s => s.MigrationsHistoryTable("__KgMigrationsHistory")).Options);
        if (input.EditorId <= 0 || !await db.Users.AnyAsync(u => u.UserId == input.EditorId)) throw new InvalidOperationException("Editor not found");
        var context = new HttpContextAccessor { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, input.EditorId.ToString()) }, "LocalSourceEnrichmentMaintenance")) } };
        var access = new CatalogAccess(context, config); access.RequireEditor();
        var service = new LocationCatalogService(db, access);
        var plans = new List<(Item Item, CatalogDraft Draft)>();
        foreach (var i in input.Items)
        {
            var e = await db.LocationCatalogEntries.Include(e => e.Location).Include(e => e.Aliases).SingleAsync(e => e.Id == i.Id);
            if (e.Status != "pending" || e.Revision != i.Revision || e.Location.Name != i.Name || e.Location.Latitude != null || e.Location.Longitude != null ||
                string.IsNullOrWhiteSpace(i.Address) || i.Address.Contains("Trung tâm Hành chính") ||
                i.Latitude.HasValue != i.Longitude.HasValue || i.Approve && !i.Latitude.HasValue ||
                i.Latitude is < 11.75 or > 12.1 || i.Longitude is < 108.25 or > 108.65 ||
                i.Latitude.HasValue && (string.IsNullOrWhiteSpace(i.CoordinateSnippet) || !i.CoordinateSnippet.Contains(i.Latitude.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))))
                throw new InvalidOperationException($"Entry {i.Id} changed, lacks evidence, or is outside Da Lat; nothing enriched");
            var d = new CatalogDraft { Name = e.Location.Name, Address = i.Address, City = e.City, Kind = e.Kind, Area = e.Area,
                SuggestedMinutes = e.SuggestedMinutes, HouseNumber = e.HouseNumber, Street = e.Street, SeedKey = e.SeedKey,
                Aliases = e.Aliases.Select(a => a.Name).ToArray(), SourceUrl = i.SourceUrl, SourceReviewedOn = DateOnly.FromDateTime(i.RetrievedAtUtc),
                VerificationScope = "name_address", Latitude = i.Latitude, Longitude = i.Longitude,
                AccessLatitude = e.AccessLatitude, AccessLongitude = e.AccessLongitude, AccessSourceUrl = e.AccessSourceUrl,
                AccessReviewedOn = e.AccessReviewedOn, AccessVehicle = e.AccessVehicle };
            LocationCatalogService.Validate(d); plans.Add((i, d));
        }
        if (!commit) { Console.WriteLine(JsonSerializer.Serialize(new { Committed = false, Validated = plans.Count, WillApprove = plans.Count(p => p.Item.Approve) })); return; }
        var results = new List<object>();
        foreach (var (i, draft) in plans)
        {
            await service.Update(i.Id, new(i.Revision, draft), default);
            db.LocationCatalogAudits.Add(new() { EntryId = i.Id, ActorId = input.EditorId, Action = "source_enrichment_v1", CreatedAt = DateTime.UtcNow,
                After = JsonSerializer.Serialize(new { i.SourceUrl, i.RetrievedAtUtc, AddressVerbatim = i.Address,
                    i.Latitude, i.Longitude, i.CoordinateSnippet, CoordinateRole = "point", AccessVerified = false, i.Note }) });
            await db.SaveChangesAsync();
            if (i.Approve)
            {
                var current = await db.LocationCatalogEntries.SingleAsync(e => e.Id == i.Id);
                await service.Review(i.Id, new(current.Revision, "approve", i.Note), default);
            }
            results.Add(new { i.Id, i.Name, Status = i.Approve ? "approved" : "pending" });
        }
        var sync = await new KgCatalogSynchronizer(new KnowledgeGraphService(kg, db, access, KgOntology.Default), access, NullLogger<KgCatalogSynchronizer>.Instance).Sync(default);
        Console.WriteLine(JsonSerializer.Serialize(new { Committed = true, Items = results, Sync = sync }));
        if (!sync.Succeeded) throw new InvalidOperationException("Enrichment saved; KG needs sync retry");
    }
}
