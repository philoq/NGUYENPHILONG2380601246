using System.Globalization;
using System.Text.Json;
namespace TravelPlannerAPI.KnowledgeGraph;

public static class PhotonParser
{
    public const string Version="photon-geojson-v1";
    public static OsmSupplementParsed Parse(string body)
    {
        if(System.Text.Encoding.UTF8.GetByteCount(body)>PhotonClient.MaxBytes)throw new InvalidDataException("body_limit");
        using var json=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=24});var root=json.RootElement;OsmSupplementParser.Unique(root);
        if(root.GetProperty("type").GetString()!="FeatureCollection" || !root.TryGetProperty("features",out var rows) || rows.ValueKind!=JsonValueKind.Array || rows.GetArrayLength()>11)throw new InvalidDataException("source_schema_or_limit");
        var result=new List<OsmSupplementElement>();var seen=new HashSet<string>();var index=0;
        foreach(var feature in rows.EnumerateArray())
        {
            var locator="$.features["+index++ +"]";if(feature.GetProperty("type").GetString()!="Feature")throw new InvalidDataException("source_feature_invalid");
            var p=feature.GetProperty("properties");var geometry=feature.GetProperty("geometry");
            string? Read(string key){if(!p.TryGetProperty(key,out var v))return null;if(v.ValueKind!=JsonValueKind.String || v.GetString()!.Length>1000)throw new InvalidDataException("source_property_invalid");return string.IsNullOrWhiteSpace(v.GetString())?null:v.GetString()!.Trim();}
            var type=Read("osm_type") switch{"N"=>"node","W"=>"way","R"=>"relation",_=>throw new InvalidDataException("source_osm_type_invalid")};
            var id=p.GetProperty("osm_id").GetInt64();if(id<=0 || !seen.Add(type+"/"+id))throw new InvalidDataException("source_osm_id_invalid_or_duplicate");
            var coordinates=geometry.GetProperty("coordinates");if(geometry.GetProperty("type").GetString()!="Point" || coordinates.ValueKind!=JsonValueKind.Array || coordinates.GetArrayLength()!=2)throw new InvalidDataException("source_geometry_invalid");
            var lon=coordinates[0].GetDouble();var lat=coordinates[1].GetDouble();if(!OsmSupplementClient.InScope(lat,lon))throw new InvalidDataException("source_outside_pilot");
            var name=Read("name")??"";var key=Read("osm_key");var value=Read("osm_value");
            var kind=key switch{"tourism" or "amenity" or "leisure" or "waterway" or "railway"=>value??"unknown","historic"=>"historic",_=>"unknown"};
            var facts=new List<OsmSupplementFact>();foreach(var field in new[]{"name","housenumber","street","city","district","state","country","osm_key","osm_value"}){var text=Read(field);if(text!=null)facts.Add(new("photon."+field,text,locator+".properties."+field));}
            facts.Add(new("photon.latitude",lat.ToString("R",CultureInfo.InvariantCulture),locator+".geometry.coordinates[1]"));facts.Add(new("photon.longitude",lon.ToString("R",CultureInfo.InvariantCulture),locator+".geometry.coordinates[0]"));
            // Photon does not document original OSM revision/edit time here. Never infer them from fetch time/hash.
            result.Add(new(type+"/"+id,null,null,name,name.Length==0?[]:[name],kind,Read("housenumber"),Read("street"),null,lat,lon,
                "photon_representative_point",null,$"https://www.openstreetmap.org/{type}/{id}",facts.ToArray(),"geocoder_properties"));
        }
        return new(null,result.ToArray(),rows.GetArrayLength()==11);
    }
}
