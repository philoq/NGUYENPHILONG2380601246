using System.Text.Json;
using TravelPlannerAPI.KnowledgeGraph;
internal static class KindPolicyChecks
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    public static void Run()
    {
        var t=new OsmSupplementTarget(19,"r","Quảng trường Lâm Viên",[],"attraction",null,null,null,11.94,108.44,[]);
        OsmSupplementElement Source(string key,string value,string name="Quảng trường Lâm Viên")
        {
            var feature=new{type="Feature",properties=new{osm_type="W",osm_id=1,name,osm_key=key,osm_value=value},geometry=new{type="Point",coordinates=new[]{108.44,11.94}}};
            return PhotonParser.Parse(JsonSerializer.Serialize(new{type="FeatureCollection",features=new[]{feature}})).Elements.Single();
        }
        OsmSupplementComparison Compare(OsmSupplementElement s,OsmSupplementTarget? target=null)=>OsmSupplementMatcher.Compare(target??t,new(null,[s]));
        var square=Source("place","square");var monastery=Source("amenity","monastery");var land=Source("landuse","religious");
        Check(square.Kind=="unknown" && Compare(square).State=="review_candidate","place=square uses preserved source key/value without rewriting parser output");
        Check(Compare(monastery).State=="review_candidate","amenity=monastery is compatible with coarse attraction category");
        Check(Compare(land).State=="identity_conflict" && Compare(land).Matches.Single().Issues.Contains("place_scope_requires_review"),"religious land remains held as scope difference");
        Check(KgSupplementDifferences.Explain(t,Compare(land)).Category=="entity_scope_difference","religious land is not mislabeled as ordinary category mismatch");
        foreach(var pair in new[]{("tourism","hotel"),("amenity","school"),("place","village"),("building","monastery"),("landuse","commercial")})
            Check(Compare(Source(pair.Item1,pair.Item2)).Matches.Single().Issues.Contains("place_kind_mismatch"),$"{pair} does not become an attraction just by sharing a name");
        Check(Compare(square,t with{Kind="hotel"}).State=="identity_conflict","square cannot match a hotel catalog entry");
        Check(Compare(square with{Latitude=11.95}).State=="identity_conflict","new category mapping preserves coordinate displacement guard");
        Check(Compare(monastery,t with{Name="Dinh I",Aliases=[monastery.Name]}).Matches.Single().Issues.Contains("ordinal_mismatch"),"new category mapping preserves ordinal guard even with alias");
        var multi=OsmSupplementMatcher.Compare(t,new(null,[square,square with{ExternalId="node/2"}]));
        Check(multi.State=="ambiguous","multiple square objects remain ambiguous");
        Check(Compare(square).MatchingRule==OsmSupplementMatcher.Rule,"fresh comparisons carry matching-rule version");
        var legacy=JsonSerializer.Deserialize<OsmSupplementComparison>("{\"State\":\"identity_conflict\",\"Matches\":[],\"Issues\":[]}")!;
        Check(legacy.MatchingRule=="osm-supplement-match-v1","historical comparisons retain legacy rule when version absent");
        Check(OsmSupplementKindPolicy.Conflict("attraction",square with{Facts=[]})=="place_kind_mismatch","unknown kind without explicit source tags remains blocked");
    }
}
