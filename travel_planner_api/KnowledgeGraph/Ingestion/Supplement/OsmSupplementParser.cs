using System.Text.Json;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record OsmSupplementFact(string Field,string Value,string Locator);
public sealed record OsmSupplementElement(string ExternalId,long? Revision,DateTimeOffset? EditedAt,string Name,string[] Names,string Kind,
    string? HouseNumber,string? Street,string? Address,double Latitude,double Longitude,string PositionRole,string? WikidataId,string SourceUrl,OsmSupplementFact[] Facts,string AddressBasis="osm_tags");
public sealed record OsmSupplementParsed(DateTimeOffset? BaseTimestamp,OsmSupplementElement[] Elements,bool LimitReached=false);
public static class OsmSupplementParser
{
    public const string Version="osm-supplement-v1";
    static readonly string[] Keys=["name","name:vi","name:en","alt_name","addr:full","addr:housenumber","addr:street","addr:city","addr:suburb","tourism","amenity","historic","leisure","waterway","railway","wikidata","opening_hours"];
    public static OsmSupplementParsed Parse(string body,DateTimeOffset fetchedAt)
    {
        if(System.Text.Encoding.UTF8.GetByteCount(body)>OsmSupplementClient.MaxBytes)throw new InvalidDataException("body_limit");
        using var json=JsonDocument.Parse(body,new JsonDocumentOptions{MaxDepth=24});var root=json.RootElement;Unique(root);
        if(root.TryGetProperty("remark",out _))throw new InvalidDataException("partial_source_response");
        if(!root.TryGetProperty("osm3s",out var info) || !info.TryGetProperty("timestamp_osm_base",out var baseTime) || !baseTime.TryGetDateTimeOffset(out var stamp) || stamp>fetchedAt.AddMinutes(5))throw new InvalidDataException("source_base_timestamp_invalid");
        if(!root.TryGetProperty("elements",out var elements) || elements.ValueKind!=JsonValueKind.Array || elements.GetArrayLength()>200)throw new InvalidDataException("source_result_limit_or_schema");
        var rows=new List<OsmSupplementElement>();var seen=new HashSet<string>();var index=0;
        foreach(var e in elements.EnumerateArray())
        {
            var locator="$.elements["+index++ +"]";
            var type=e.GetProperty("type").GetString();var id=e.GetProperty("id").GetInt64();var revision=e.GetProperty("version").GetInt64();
            if(type is not ("node" or "way" or "relation") || id<=0 || revision<=0 || !e.GetProperty("timestamp").TryGetDateTimeOffset(out var edited) || edited>fetchedAt.AddMinutes(5) || !seen.Add(type+"/"+id))throw new InvalidDataException("source_identity_revision_invalid");
            var tags=e.GetProperty("tags");if(tags.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("source_tags_invalid");
            string? Tag(string key){if(!tags.TryGetProperty(key,out var p))return null;if(p.ValueKind!=JsonValueKind.String || p.GetString()!.Length>1000)throw new InvalidDataException("source_tag_invalid");return string.IsNullOrWhiteSpace(p.GetString())?null:p.GetString()!.Trim();}
            var point=type=="node"?e:e.GetProperty("center");var lat=point.GetProperty("lat").GetDouble();var lon=point.GetProperty("lon").GetDouble();
            if(!double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat)>90 || Math.Abs(lon)>180)throw new InvalidDataException("source_coordinate_invalid");
            var names=new[]{Tag("name"),Tag("name:vi"),Tag("name:en")}.Concat((Tag("alt_name")??"").Split(';')).Where(s=>!string.IsNullOrWhiteSpace(s)).Select(s=>s!).Distinct().ToArray();
            var facts=Keys.Select(k=>(Key:k,Value:Tag(k))).Where(p=>p.Value!=null).Select(p=>new OsmSupplementFact(p.Key,p.Value!,locator+".tags['"+p.Key+"']")).ToList();
            var pointLocator=locator+(type=="node"?"":".center");
            facts.Add(new("latitude",lat.ToString("R",System.Globalization.CultureInfo.InvariantCulture),pointLocator+".lat"));
            facts.Add(new("longitude",lon.ToString("R",System.Globalization.CultureInfo.InvariantCulture),pointLocator+".lon"));
            var kind=Tag("tourism") ?? Tag("amenity") ?? (Tag("historic")!=null?"historic":null) ?? Tag("leisure") ?? Tag("waterway") ?? Tag("railway") ?? "unknown";
            var qid=Tag("wikidata");if(qid!=null && !WikidataClient.IsQid(qid))throw new InvalidDataException("source_wikidata_id_invalid");
            rows.Add(new(type+"/"+id,revision,edited,Tag("name:vi")??Tag("name")??Tag("name:en")??"",names,kind,Tag("addr:housenumber"),Tag("addr:street"),Tag("addr:full"),lat,lon,type=="node"?"mapped_point":"bounding_box_center",qid,$"https://www.openstreetmap.org/{type}/{id}",facts.ToArray()));
        }
        return new(stamp,rows.ToArray());
    }
    internal static void Unique(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object){var names=new HashSet<string>();foreach(var p in value.EnumerateObject()){if(!names.Add(p.Name))throw new InvalidDataException("duplicate_json_property");Unique(p.Value);}}
        else if(value.ValueKind==JsonValueKind.Array)foreach(var p in value.EnumerateArray())Unique(p);
    }
}
public sealed record OsmSupplementTarget(int CatalogId,string CatalogRevision,string Name,string[] Aliases,string Kind,string? HouseNumber,string? Street,string? Address,double? Latitude,double? Longitude,string[] WikidataIds);
public sealed record OsmSupplementMatch(OsmSupplementElement Source,double DistanceMeters,bool IdentityCompatible,string[] Issues);
public sealed record OsmSupplementComparison(string State,OsmSupplementMatch[] Matches,string[] Issues,string MatchingRule="osm-supplement-match-v1");
public static class OsmSupplementMatcher
{
    public const string Rule="osm-supplement-match-v2";
    // A catalog display suffix is not part of the business name. Strip it only when it
    // exactly reproduces the structured address; keep branch numbers and house suffixes.
    public static string QueryName(OsmSupplementTarget target)
    {
        var name=target.Name;
        var split=name.LastIndexOf(" - ",StringComparison.Ordinal);
        if(split>0 && !string.IsNullOrWhiteSpace(target.HouseNumber) && !string.IsNullOrWhiteSpace(target.Street) &&
            PlaceNameSearch.Key(name[(split+3)..])==PlaceNameSearch.Key(target.HouseNumber+" "+target.Street))return name[..split].Trim();
        return name;
    }
    public static OsmSupplementComparison Compare(OsmSupplementTarget target,OsmSupplementParsed parsed)
    {
        if(target.Latitude==null || target.Longitude==null)return new("missing_anchor",[],["catalog_coordinate_missing"]);
        if(!OsmSupplementClient.InScope(target.Latitude.Value,target.Longitude.Value))return new("out_of_scope",[],["catalog_outside_pilot"]);
        var rows=new List<OsmSupplementMatch>();
        foreach(var source in parsed.Elements)
        {
            var name=source.Names.Any(n=>PlaceNameSearch.Matches(target.Name,n,true) || PlaceNameSearch.Matches(QueryName(target),n,true) || target.Aliases.Any(a=>PlaceNameSearch.Matches(a,n,true)));
            var linked=source.WikidataId!=null && target.WikidataIds.Contains(source.WikidataId);
            if(!name && !linked)continue;
            var issues=new List<string>();
            if(!name)issues.Add("exact_name_not_confirmed");
            if(!PlaceNameSearch.CompatibleOrdinal(target.Name,source.Name))issues.Add("ordinal_mismatch");
            if(target.WikidataIds.Length>1)issues.Add("catalog_identity_links_ambiguous");
            if(source.WikidataId!=null && target.WikidataIds.Length>0 && !linked)issues.Add("wikidata_identity_conflict");
            if(OsmSupplementKindPolicy.Conflict(target.Kind,source) is string kindConflict)issues.Add(kindConflict);
            var distance=Distance(target.Latitude.Value,target.Longitude.Value,source.Latitude,source.Longitude);
            if(!OsmSupplementClient.InScope(source.Latitude,source.Longitude) || distance>150)issues.Add("representative_position_requires_review");
            if(!string.IsNullOrWhiteSpace(target.HouseNumber) && !string.IsNullOrWhiteSpace(source.HouseNumber) && AddressKey(target.HouseNumber)!=AddressKey(source.HouseNumber))issues.Add("house_number_conflict");
            if(!string.IsNullOrWhiteSpace(target.Street) && !string.IsNullOrWhiteSpace(source.Street) && StreetKey(target.Street)!=StreetKey(source.Street))issues.Add("street_conflict");
            if(source.AddressBasis=="geocoder_properties" && string.IsNullOrWhiteSpace(target.Street) && !string.IsNullOrWhiteSpace(target.Address) &&
                target.Address.Any(char.IsDigit) && !string.IsNullOrWhiteSpace(source.Street) && !StreetKey(target.Address).Contains(StreetKey(source.Street),StringComparison.Ordinal))
                issues.Add("unstructured_address_difference_requires_review");
            var compatible=issues.Count==0;
            if(source.HouseNumber==null || source.Street==null)issues.Add("structured_address_incomplete");
            issues.Add(source.PositionRole=="bounding_box_center"?"area_center_not_entrance":source.PositionRole=="photon_representative_point"?"geocoder_point_not_entrance":"mapped_point_not_verified_entrance");
            if(source.AddressBasis=="geocoder_properties")issues.Add("geocoder_address_not_verified_osm_tags");
            rows.Add(new(source,Math.Round(distance,1),compatible,issues.ToArray()));
        }
        // Same-name nodes/ways/relations are separate candidates, never deduplicated by proximity.
        var compatibleRows=rows.Where(r=>r.IdentityCompatible).ToArray();
        return new(compatibleRows.Length>1?"ambiguous":compatibleRows.Length==1?"review_candidate":rows.Count>0?"identity_conflict":"not_found",rows.ToArray(),compatibleRows.Length>1?["multiple_osm_objects_require_review"]:[],Rule);
    }
    static string AddressKey(string value)=>value.Trim().ToLowerInvariant().Replace(" ",""); // Preserve slash, punctuation and suffixes.
    static string StreetKey(string value)=>string.Concat(value.ToLowerInvariant().Replace('đ','d').Normalize(System.Text.NormalizationForm.FormD)
        .Where(c=>!char.IsWhiteSpace(c) && System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.NonSpacingMark));
    static double Distance(double a,double b,double c,double d){double R(double x)=>x*Math.PI/180;var x=Math.Pow(Math.Sin(R(c-a)/2),2)+Math.Cos(R(a))*Math.Cos(R(c))*Math.Pow(Math.Sin(R(d-b)/2),2);return 6371000*2*Math.Asin(Math.Sqrt(Math.Clamp(x,0,1)));}
}

// Compatibility of coarse catalog categories, not SAME_AS, entrance or operational evidence.
public static class OsmSupplementKindPolicy
{
    public static string? Conflict(string kind,OsmSupplementElement source)
    {
        bool Tag(string key,string value)=>source.AddressBasis=="geocoder_properties"
            ? source.Facts.Any(f=>f.Field=="photon.osm_key" && f.Value==key) && source.Facts.Any(f=>f.Field=="photon.osm_value" && f.Value==value)
            : source.Facts.Any(f=>f.Field==key && f.Value==value);
        if(kind=="attraction")
        {
            if(Tag("landuse","religious"))return "place_scope_requires_review";
            if(source.Kind is "unknown" or "square" && Tag("place","square") || source.Kind=="monastery" && Tag("amenity","monastery"))return null;
        }
        var compatible=kind switch{
            "hotel" or "lodging"=>source.Kind is "hotel" or "guest_house" or "hostel" or "motel" or "apartment",
            "cafe"=>source.Kind=="cafe","restaurant"=>source.Kind is "restaurant" or "fast_food",
            "transport"=>source.Kind is "bus_station" or "station",
            "attraction"=>source.Kind is "attraction" or "museum" or "viewpoint" or "zoo" or "theme_park" or "historic" or "park" or "garden" or "waterfall" or "place_of_worship" or "marketplace",
            _=>false};
        return compatible?null:"place_kind_mismatch";
    }
}
