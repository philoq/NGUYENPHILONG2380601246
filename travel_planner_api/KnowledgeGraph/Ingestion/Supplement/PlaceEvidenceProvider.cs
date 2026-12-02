namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record PlaceEvidenceSource(string Provider,string Rule,string Parser,string SourceKey,string Endpoint,bool Enabled,string Note,
    string Attribution=KgOsmSupplement.Attribution,string LicenseUrl=KgOsmSupplement.LicenseUrl,bool PersistsSourceContent=false,bool AllowsModelInference=false,bool AutoPublication=false);
public sealed record PlaceEvidenceResponse(PlaceEvidenceSource Source,OsmSupplementFetch Fetch,OsmSupplementParsed? Parsed,bool FromCache=false,string[]? Issues=null);
public interface IPlaceEvidenceProvider
{
    string Name {get;}
    PlaceEvidenceSource Describe();
    Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget target,CancellationToken ct);
}
public sealed class OverpassProvider(OsmSupplementClient client,IConfiguration config):IPlaceEvidenceProvider
{
    public string Name=>"overpass";
    public PlaceEvidenceSource Describe()=>new(Name,KgOsmSupplement.Rule,OsmSupplementParser.Version,KgOsmSupplement.SourceKey,
        OsmSupplementClient.SelectedEndpoint(config),config.GetValue("KnowledgeGraph:SupplementalOsm:Enabled",true),
        "Nguồn OSM qua Overpass. Tọa độ mapped point/center chưa xác nhận cổng vào; thời điểm tải không xác nhận hoạt động, giờ hoặc giá.");
    public async Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget target,CancellationToken ct)
    {
        var source=Describe();var fetched=await client.Fetch(target.Latitude!.Value,target.Longitude!.Value,ct);
        if(fetched.Body==null)return new(source,fetched,null);
        try{return new(source,fetched,OsmSupplementParser.Parse(fetched.Body,fetched.FetchedAt));}
        catch(Exception ex)when(ex is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {return new(source,fetched,null,Issues:["invalid_or_incomplete_source_response"]);}
    }
}
