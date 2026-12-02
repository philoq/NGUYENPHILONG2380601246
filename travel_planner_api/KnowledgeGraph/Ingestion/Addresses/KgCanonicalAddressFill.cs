using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace TravelPlannerAPI.KnowledgeGraph;

// Extracts a missing component from an already approved full address, with source corroboration.
// This is not authority to invent an address, change identity or replace representative coordinates.
public static class KgCanonicalAddressFill
{
    public const string Policy="kg659-canonical-address-fill-v1";
    public static string[] CatalogReasons(string scope,string sourceUrl,DateOnly? reviewed,DateTime now)
    {
        var reasons=new List<string>();
        if(scope!="name_address")reasons.Add("catalog_address_not_reviewed");
        if(!Uri.TryCreate(sourceUrl,UriKind.Absolute,out var uri) || uri.Scheme!="https")reasons.Add("catalog_address_source_missing");
        var today=DateOnly.FromDateTime(now);
        if(reviewed==null || reviewed>today || reviewed<today.AddDays(-30))reasons.Add("catalog_address_review_requires_refresh");
        return reasons.ToArray();
    }
    static string Fold(string text)=>Regex.Replace(new string(text.Trim().ToLowerInvariant().Replace('đ','d').Normalize(NormalizationForm.FormD)
        .Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray()),@"\s+"," ");
    static string Street(string text)=>Regex.Replace(Fold(text),@"^duong\s+","");
    static readonly Regex House=new(@"^(?:so\s+)?(?<house>\d+(?:[/-]\d+)*[a-z]?)(?:\s+|$)(?<street>.*)$",RegexOptions.CultureInvariant);
    public static bool Corroborates(string? address,string field,string? proposed,string? sourceStreet)
    {
        if(string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(proposed))return false;
        var parts=address.Split([',',';'],StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Select(Fold).ToArray();
        for(int i=0;i<parts.Length;i++)
        {
            if(Regex.IsMatch(parts[i],@"^(phuong|xa|quan|huyen|tinh|thanh pho|thi tran)\b") || parts[i] is "da lat" or "lam dong" or "viet nam")continue;
            var match=House.Match(parts[i]);var street=match.Success && match.Groups["street"].Length>0?match.Groups["street"].Value:parts[i];
            if(field=="photon.street" && Street(street)==Street(proposed))return true;
            if(field=="photon.housenumber" && match.Success && match.Groups["house"].Value==Fold(proposed) && !string.IsNullOrWhiteSpace(sourceStreet))
            {
                var adjacent=match.Groups["street"].Length>0?match.Groups["street"].Value:i+1<parts.Length?parts[i+1]:"";
                if(Street(adjacent)==Street(sourceStreet))return true;
            }
        }
        return false;
    }
    public static string[] Reasons(OsmSupplementTarget target,string field,string? before,string? proposed,string? sourceStreet,bool canAccept,bool previouslyDecided)
    {
        var reasons=new List<string>();
        if(field is not ("photon.street" or "photon.housenumber"))reasons.Add("identity_and_coordinates_not_automatic");
        if(!canAccept)reasons.Add("field_not_review_eligible");
        if(previouslyDecided)reasons.Add("prior_field_decision_requires_manual_review");
        if(!string.IsNullOrWhiteSpace(before) || field=="photon.street" && !string.IsNullOrWhiteSpace(target.Street) || field=="photon.housenumber" && !string.IsNullOrWhiteSpace(target.HouseNumber))reasons.Add("existing_value_never_overwritten");
        if(!Corroborates(target.Address,field,proposed,sourceStreet))reasons.Add("approved_address_does_not_corroborate");
        return reasons.ToArray();
    }
}
