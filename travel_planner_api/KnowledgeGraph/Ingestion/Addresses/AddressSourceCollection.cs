using System.Text.RegularExpressions;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressSourceObservation(string SourceId,string Url,int? Status,string? Error,DateTime FetchedAt,DateTime? RetryAt,bool FromCache);
public sealed record AddressSourceCollection(AddressSourceFact[] Sources,string[] Reasons,AddressSourceObservation[] Fetches);
public static class AddressSourceCollectionRunner
{
    public static async Task<AddressSourceCollection> Collect(OsmSupplementTarget target,string? catalogSource,AddressSourceProfile profile,
        AddressSourceRegistry registry,AddressSourceClient client,CancellationToken ct)
    {
        var facts=new List<AddressSourceFact>();var reasons=new List<string>();var fetches=new List<AddressSourceObservation>();
        async Task<AddressSourceFetch> Fetch(AddressSourceDefinition source,string url)
        {
            if(profile.Hash!=registry.Read().Hash)return new(url,null,null,"registry_changed",DateTime.UtcNow);
            if(fetches.Count>=24)return new(url,null,null,"source_budget_reached",DateTime.UtcNow);
            var value=await client.Fetch(url,ct);
            fetches.Add(new(source.Id,url,value.Status,value.Error,value.FetchedAt,value.RetryAt,value.FromCache));
            if(value.Error!=null)reasons.Add(source.Id+"_"+value.Error);
            return value;
        }
        void Add(AddressSourceDefinition definition,AddressSourceFact? fact)
        {
            if(fact==null){reasons.Add(definition.Id+"_identity_or_address_not_unique");return;}
            if(!PlaceNameSearch.CompatibleOrdinal(target.Name,fact.Name)){reasons.Add("source_ordinal_conflict");return;}
            if(facts.Any(f=>f.Url==fact.Url && f.Role==fact.Role && f.Street==fact.Street))return;
            if(facts.Count>=12){reasons.Add("source_fact_limit_reached");return;}
            facts.Add(fact with{Provider=definition.Id,PublisherGroup=definition.PublisherGroup});
        }
        foreach(var source in profile.Sources.Where(s=>AddressSourceRegistry.Matches(s,target.Name,target.Kind,"dalat")))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if(source.Adapter=="tourism_slug")
                {
                    var candidates=new List<string>();
                    if(catalogSource!=null && AddressSourceRegistry.Owns(source,catalogSource))candidates.Add(catalogSource);
                    foreach(var spelling in PlaceNameSearch.Spellings(target.Name))
                        candidates.Add(source.Url.Replace("{slug}",AddressSourceParser.Slug(spelling),StringComparison.Ordinal));
                    foreach(var url in candidates.Distinct().Take(2))
                    {
                        var fetched=await Fetch(source,url);if(fetched.Html==null)continue;
                        var fact=AddressSourceParser.Tourism(fetched.Html,url,target.Name,fetched.FetchedAt);
                        Add(source,fact);if(fact!=null)break;
                    }
                }
                else if(source.Adapter=="diocese_directory")
                {
                    var fetched=await Fetch(source,source.Url);if(fetched.Html==null)continue;
                    var found=AddressSourceParser.DioceseDirectory(fetched.Html,target.Name,fetched.FetchedAt);Add(source,found.Fact);
                    if(found.DetailUrl!=null && AddressSourceRegistry.Owns(source,found.DetailUrl))
                    {
                        var detail=await Fetch(source,found.DetailUrl);
                        if(detail.Html!=null)Add(source,AddressSourceParser.DioceseDetail(detail.Html,found.DetailUrl,target.Name,detail.FetchedAt));
                    }
                }
                else if(source.Adapter=="buddhist_approach")
                {
                    var fetched=await Fetch(source,source.Url);
                    if(fetched.Html!=null)Add(source,AddressSourceParser.BuddhistApproach(fetched.Html,source.Url,target.Name,fetched.FetchedAt));
                }
                else if(source.Adapter=="laviet_branches")
                {
                    var fetched=await Fetch(source,source.Url);if(fetched.Html==null)continue;
                    var branches=AddressSourceParser.LavietBranches(fetched.Html,target.Name,fetched.FetchedAt);
                    if(branches.Length==0)reasons.Add("laviet_branch_structure_or_identity_not_confirmed");
                    foreach(var branch in branches)Add(source,branch);
                    if(branches.Any(b=>b.IdentityScope=="branch_candidate"))reasons.Add("branch_identity_requires_review");
                }
                else if(source.Adapter=="market_article")
                {
                    var fetched=await Fetch(source,source.Url);if(fetched.Html==null)continue;
                    var fact=AddressSourceParser.MarketArticle(fetched.Html,target.Name,fetched.FetchedAt);Add(source,fact);
                    if(fact?.PublishedOn is {} published && published<DateOnly.FromDateTime(fetched.FetchedAt).AddYears(-1))reasons.Add("historical_address_requires_current_source");
                }
                else if(source.Adapter is "market_register" or "laviet_listing")
                {
                    var fetched=await Fetch(source,source.Url);if(fetched.Html==null)continue;
                    Add(source,source.Adapter=="market_register"?AddressSourceParser.MarketRegister(fetched.Html,target.Name,fetched.FetchedAt):AddressSourceParser.LavietListing(fetched.Html,target.Name,fetched.FetchedAt));
                }
            }
            catch(RegexMatchTimeoutException){reasons.Add(source.Id+"_parser_timeout");}
            catch(ArgumentException){reasons.Add(source.Id+"_parser_input_not_supported");}
        }
        return new(facts.ToArray(),reasons.Distinct().ToArray(),fetches.ToArray());
    }
}
