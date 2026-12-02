using System.Text.RegularExpressions;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressReviewEvidence(KgAddressDiscoveryBody Body,string[] Notes,bool BranchConfirmationRequired=false);
public static class AddressReviewCorroboration
{
    static bool SameStreet(string a,string b)=>KgSupplementDifferences.Equal("photon.street",Regex.Replace(a,@"^Đường\s+","",RegexOptions.IgnoreCase),Regex.Replace(b,@"^Đường\s+","",RegexOptions.IgnoreCase));
    public static AddressReviewEvidence Resolve(KgAddressDiscoveryBody body)
    {
        var facts=body.Sources;var reasons=body.Reasons;var notes=new List<string>();var branchRequired=false;
        var branches=facts.Where(s=>s.Provider=="laviet" && s.Url==AddressSourceClient.LavietBranchesUrl && s.IdentityScope=="branch_candidate" && s.Role=="reported_address").ToArray();
        if(branches.Length>0)
        {
            var listings=facts.Where(s=>s.Provider=="visitlamdong-laviet" && s.Url==AddressSourceClient.LavietListingUrl && s.IdentityScope=="named_place_listing" && s.Role=="reported_address" && PlaceNameSearch.Matches(body.Name,s.Name,true)).ToArray();
            if(listings.Length==1)
            {
                var listing=listings[0];
                var matches=branches.Where(b=>!string.IsNullOrWhiteSpace(b.HouseNumber) && !string.IsNullOrWhiteSpace(listing.HouseNumber) &&
                    KgSupplementDifferences.Equal("photon.housenumber",b.HouseNumber,listing.HouseNumber) && SameStreet(b.Street,listing.Street)).ToArray();
                if(matches.Length==1)
                {
                    facts=facts.Where(s=>!branches.Contains(s) || s==matches[0]).Select(s=>s==matches[0]?s with{IdentityScope="branch_matched_listing"}:s).ToArray();
                    reasons=reasons.Where(r=>r!="branch_identity_requires_review").ToArray();branchRequired=true;notes.Add("branch_listing_corroborated");
                }
            }
        }
        var historical=facts.Where(s=>s.Provider=="visitlamdong-market" && s.Url==AddressSourceClient.MarketArticleUrl && s.PublishedOn!=null).ToArray();
        var registers=facts.Where(s=>s.Provider=="lamdong-police-market" && s.Url==AddressSourceClient.MarketRegisterUrl && s.IdentityScope=="named_register_row" && s.Role=="reported_address" &&
            s.PublishedOn is {} date && date>=DateOnly.FromDateTime(s.FetchedAt).AddYears(-1) && date<=DateOnly.FromDateTime(s.FetchedAt) && PlaceNameSearch.Matches(body.Name,s.Name,true)).ToArray();
        if(historical.Length>0 && registers.Length==1 && historical.All(h=>SameStreet(h.Street,registers[0].Street) && (h.HouseNumber==null && registers[0].HouseNumber==null || KgSupplementDifferences.Equal("photon.housenumber",h.HouseNumber,registers[0].HouseNumber))))
        {
            facts=facts.Where(s=>!historical.Contains(s)).ToArray();reasons=reasons.Where(r=>r!="historical_address_requires_current_source").ToArray();notes.Add("market_register_corroborated");
        }
        return new(body with{Sources=facts,Reasons=reasons},notes.ToArray(),branchRequired);
    }
}
