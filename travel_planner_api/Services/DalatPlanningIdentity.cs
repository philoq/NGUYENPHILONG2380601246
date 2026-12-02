using System.Text;
using System.Text.RegularExpressions;
namespace TravelPlannerAPI.Services;

// Application planning rules, not administrative boundaries, source aliases or verified access routes.
public static class DalatPlanningIdentity
{
    public static string Cluster(double latitude,double longitude)
    {
        if(!double.IsFinite(latitude) || !double.IsFinite(longitude) || latitude is <11.86 or >11.98 || longitude is <108.38 or >108.55)return "outlying";
        if(latitude<11.92)return "south";
        if(longitude>108.46)return "east";
        if(latitude>=11.93 && longitude>=108.42)return latitude>11.965?"north":"center";
        if(latitude>=11.93 && latitude<=11.965 && longitude<108.42)return "west";
        return "outlying";
    }
    // Only a terminal Dalat qualifier is equivalent within the already linked Dalat identity.
    // Never remove branch numbers, ordinals, internal words or another city's name.
    public static string NameKey(string text)=>PlaceNameSearch.Key(Regex.Replace(text.Normalize(NormalizationForm.FormC).Trim(),
        @"(?:\s*,\s*Đà Lạt|\s*\(Đà Lạt\))$","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim());
    public static bool SameName(string left,string right)=>NameKey(left).Length>=2 && PlaceNameSearch.CompatibleOrdinal(left,right) && NameKey(left)==NameKey(right);
}
