using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record OsmSupplementPreview(string Rule,string Parser,string SourceKey,string Attribution,string LicenseUrl,string PolicyScope,
    OsmSupplementTarget Target,string QueryHash,string? DocumentHash,DateTimeOffset CheckedAt,DateTimeOffset? BaseTimestamp,int? HttpStatus,int? RetryAfterSeconds,
    OsmSupplementComparison Comparison,string Token,bool Persisted=false,bool Published=false,string Endpoint=OsmSupplementClient.Endpoint,string Provider="overpass",bool FromCache=false);
internal sealed record SupplementCapture(OsmSupplementPreview Preview,PlaceEvidenceResponse Evidence);
public sealed class KgOsmSupplement(TravelPlannerDbContext db,KnowledgeGraphDbContext kg,CatalogAccess access,OsmSupplementClient client,IConfiguration config,IEnumerable<IPlaceEvidenceProvider>? providers=null)
{
    public const string Rule="kg65-osm-preview-v1";
    public const string SourceKey="osm:overpass:odbl";
    public const string LicenseUrl="https://www.openstreetmap.org/copyright";
    public const string Attribution="© OpenStreetMap contributors · ODbL";
    IPlaceEvidenceProvider Resolve(string provider)=>(providers??[new OverpassProvider(client,config)]).SingleOrDefault(p=>p.Name==provider)??throw new ArgumentException("Chọn provider photon hoặc overpass đã đăng ký.");
    public object Source(string provider="overpass"){access.RequireEditor();return Resolve(provider).Describe();}
    public async Task<object> Targets(int after=0,CancellationToken ct=default)
    {
        access.RequireEditor();if(after<0)throw new ArgumentException("Cursor danh mục không hợp lệ.");
        var rows=await Eligible().Where(e=>e.Id>after).OrderBy(e=>e.Id).Take(21).Select(e=>new{CatalogId=e.Id,Name=e.Location.Name,e.Kind,Address=e.Location.Address,
            NeedsStructuredAddress=e.HouseNumber==null || e.Street==null,HasCoordinate=e.Location.Latitude!=null && e.Location.Longitude!=null}).ToArrayAsync(ct);
        return new{Items=rows.Take(20).ToArray(),HasNext=rows.Length>20,NextCursor=rows.Length>20?(int?)rows[19].CatalogId:null};
    }
    IQueryable<LocationCatalogEntry> Eligible()=>db.LocationCatalogEntries.AsNoTracking().Where(e=>e.Status=="approved" && e.IsActive && e.CityKey=="dalat");
    internal async Task<OsmSupplementTarget> Target(int catalogId,CancellationToken ct,TravelPlannerDbContext? main=null)
    {
        access.RequireEditor();if(catalogId<=0)throw new ArgumentException("Cần ID danh mục hợp lệ.");
        return await ReadTarget(catalogId,ct,main);
    }
    // Internal read boundary for the separately authorized approved-field consumer. Never exposes raw source data.
    internal async Task<OsmSupplementTarget> ReadTarget(int catalogId,CancellationToken ct,TravelPlannerDbContext? main=null)
    {
        var entry=await (main??db).LocationCatalogEntries.AsNoTracking().Where(e=>e.Status=="approved" && e.IsActive && e.CityKey=="dalat").Include(e=>e.Location).Include(e=>e.Aliases).SingleOrDefaultAsync(e=>e.Id==catalogId,ct)??throw new KeyNotFoundException("Chỉ đối chiếu địa điểm Đà Lạt đã công khai trong danh mục.");
        var ids=await (from l in kg.SourceLinks.AsNoTracking() join s in kg.Sources.AsNoTracking() on l.SourceId equals s.Id
            where l.CatalogId==catalogId && l.State=="active" && l.ScopeCode==WikidataClient.Scope && s.SourceKey==WikidataClient.SourceKey select l.ExternalId).Distinct().OrderBy(x=>x).ToArrayAsync(ct);
        return new OsmSupplementTarget(entry.Id,entry.Revision,entry.Location.Name,entry.Aliases.Select(a=>a.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray(),entry.Kind,entry.HouseNumber,entry.Street,
            entry.Location.Address,entry.Location.Latitude,entry.Location.Longitude,ids);
    }
    public async Task<OsmSupplementPreview> Preview(int catalogId,CancellationToken ct=default,string provider="overpass")=>(await Capture(catalogId,ct,provider)).Preview;
    internal async Task<SupplementCapture> Capture(int catalogId,CancellationToken ct,string provider="photon")
    {
        access.RequireEditor();var selected=Resolve(provider);var descriptor=selected.Describe();var target=await Target(catalogId,ct);
        SupplementCapture Report(PlaceEvidenceResponse response,OsmSupplementComparison comparison)
        {
            var fetch=response.Fetch;var source=response.Source;
            var hash=fetch.Body==null?null:KgOntology.Hash(fetch.Body);var token=KgOntology.Hash(JsonSerializer.Serialize(new{source.Rule,source.Parser,source.SourceKey,source.Provider,source.Endpoint,Target=target,fetch.QueryHash,Hash=hash,Comparison=comparison}));
            return new(new(source.Rule,source.Parser,source.SourceKey,source.Attribution,source.LicenseUrl,"transient_editor_preview_no_import_no_inference",target,fetch.QueryHash,hash,fetch.FetchedAt,response.Parsed?.BaseTimestamp,fetch.HttpStatus,fetch.RetryAfterSeconds,comparison,token,Endpoint:source.Endpoint,Provider:source.Provider,FromCache:response.FromCache),response);
        }
        var empty=new PlaceEvidenceResponse(descriptor,new("",DateTimeOffset.UtcNow,null,null,null,null),null);
        if(target.Latitude==null || target.Longitude==null)return Report(empty,new("missing_anchor",[],["catalog_coordinate_missing_no_geocoding_guess"]));
        if(!OsmSupplementClient.InScope(target.Latitude.Value,target.Longitude.Value))return Report(empty,new("out_of_scope",[],["catalog_outside_pilot"]));
        var response=await selected.FetchAsync(target,ct);
        if(response.Fetch.Body==null)return Report(response,new("source_unavailable",[],[response.Fetch.ErrorCode??"source_body_unavailable"]));
        if(response.Parsed==null)return Report(response,new("response_requires_review",[],response.Issues??["invalid_or_incomplete_source_response"]));
        var comparison=OsmSupplementMatcher.Compare(target,response.Parsed);
        if(response.Parsed.LimitReached)comparison=comparison with{State=comparison.State=="ambiguous"?"ambiguous":"response_requires_review",Issues=comparison.Issues.Append("search_result_limit_reached").ToArray()};
        if(provider=="photon")comparison=comparison with{Issues=comparison.Issues.Concat(["source_revision_unknown","geocoder_properties_not_original_osm_tags"]).ToArray()};
        return Report(response,comparison);
    }
}
