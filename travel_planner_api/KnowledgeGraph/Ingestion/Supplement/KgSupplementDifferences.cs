using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgSupplementDifferenceSummary(string Rule,string Category,string[] Reasons,int CandidateCount);
// Explanation and suppression of redundant field reviews; never an identity or approval decision.
public static class KgSupplementDifferences
{
    public const string Rule="kg6511-field-comparison-v3";
    static string Fold(string s)=>new(s.Trim().ToLowerInvariant().Replace('đ','d').Normalize(NormalizationForm.FormD)
        .Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray());
    static string Street(string s)=>string.Concat(Fold(s).Where(c=>!char.IsWhiteSpace(c)));
    public static string Kind(string field,string? before,string? proposed)
    {
        if(string.IsNullOrWhiteSpace(proposed))return "missing_in_source";
        if(string.IsNullOrWhiteSpace(before))return "missing_in_catalog";
        bool equal;
        if(field is "photon.latitude" or "photon.longitude")
            equal=double.TryParse(before,NumberStyles.Float,CultureInfo.InvariantCulture,out var a) &&
                double.TryParse(proposed,NumberStyles.Float,CultureInfo.InvariantCulture,out var b) && double.IsFinite(a) && double.IsFinite(b) && a==b;
        else equal=field switch{
            "photon.street"=>Street(before)==Street(proposed),
            "photon.housenumber"=>before.Trim().ToLowerInvariant().Replace(" ","")==proposed.Trim().ToLowerInvariant().Replace(" ",""),
            "photon.name"=>Regex.Replace(Fold(before),@"\s+"," ")==Regex.Replace(Fold(proposed),@"\s+"," "),
            _=>string.Equals(before.Trim(),proposed.Trim(),StringComparison.OrdinalIgnoreCase)};
        return equal?(before==proposed?"same":"format_only"):"different";
    }
    public static bool Equal(string field,string? a,string? b)=>Kind(field,a,b) is "same" or "format_only";
    public static KgSupplementDifferenceSummary Explain(OsmSupplementTarget t,OsmSupplementComparison c)
    {
        var reasons=c.Issues.Concat(c.Matches.SelectMany(m=>m.Issues)).Distinct().ToArray();string category;
        if(c.State=="response_requires_review" || reasons.Contains("search_result_limit_reached"))category="incomplete_response";
        else if(c.Matches.Length==0)category="no_match";
        else if(c.Matches.Length>1 || c.State=="ambiguous")category="multiple_candidates";
        else if(reasons.Any(r=>r is "ordinal_mismatch" or "catalog_identity_links_ambiguous" or "wikidata_identity_conflict" or "exact_name_not_confirmed"))category="identity_conflict";
        else if(reasons.Any(r=>r is "house_number_conflict" or "street_conflict" or "unstructured_address_difference_requires_review"))category="address_conflict";
        else if(reasons.Contains("place_scope_requires_review"))category="entity_scope_difference";
        else if(reasons.Contains("place_kind_mismatch"))category="kind_mismatch";
        else if(reasons.Contains("representative_position_requires_review"))category="position_difference";
        else
        {
            var s=c.Matches.Single().Source;
            var kinds=new[]{Kind("photon.name",t.Name,s.Name),Kind("photon.housenumber",t.HouseNumber,s.HouseNumber),Kind("photon.street",t.Street,s.Street),
                Kind("photon.latitude",t.Latitude?.ToString("R",CultureInfo.InvariantCulture),s.Latitude.ToString("R",CultureInfo.InvariantCulture)),
                Kind("photon.longitude",t.Longitude?.ToString("R",CultureInfo.InvariantCulture),s.Longitude.ToString("R",CultureInfo.InvariantCulture))};
            category=!c.Matches.Single().IdentityCompatible?"identity_conflict":
                kinds[0]=="different" && kinds.Skip(1).All(k=>k is "same" or "format_only")?"name_display_difference":
                kinds.Any(k=>k is "different" or "missing_in_catalog")?"new_values":
                kinds.Contains("format_only")?"format_only":"no_new_values";
        }
        return new(Rule,category,reasons,c.Matches.Length);
    }
}
