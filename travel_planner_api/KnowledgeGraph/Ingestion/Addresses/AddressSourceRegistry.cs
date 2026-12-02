using System.Text.Json;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressSourceDefinition
{
    public string Id{get;init;}="";
    public string PublisherGroup{get;init;}="";
    public bool Enabled{get;init;}=true;
    public string Adapter{get;init;}="";
    public string CityKey{get;init;}="dalat";
    public string[] Kinds{get;init;}=[];
    public string? NamePrefix{get;init;}
    public string[] Names{get;init;}=[];
    public string Url{get;init;}="";
}
public sealed record AddressSourceProfile(string Hash,int RefreshMinutes,int MaxAttempts,AddressSourceDefinition[] Sources);
public sealed class AddressSourceRegistry(IConfiguration config)
{
    public AddressSourceProfile Read()
    {
        var sources=config.GetSection("KnowledgeGraph:AddressDiscovery:Sources").Get<AddressSourceDefinition[]>()??[];
        var refresh=config.GetValue("KnowledgeGraph:AddressDiscovery:RefreshMinutes",1440);
        var attempts=config.GetValue("KnowledgeGraph:AddressDiscovery:MaxAttempts",3);
        if(sources.Length is <1 or >10 || sources.Select(s=>s.Id).Distinct().Count()!=sources.Length || refresh is <5 or >10080 || attempts is <1 or >3)
            throw new InvalidOperationException("Cấu hình danh sách nguồn, chu kỳ hoặc số lượt thử không hợp lệ.");
        foreach(var s in sources)
        {
            if(s.Id.Length is <3 or >40 || s.PublisherGroup.Length is <3 or >80 || s.CityKey!="dalat" || s.Kinds.Length is <1 or >5 ||
                s.Kinds.Any(k=>k is not ("attraction" or "cafe" or "restaurant" or "hotel" or "transport")) || s.Names.Length>20 || s.Names.Any(n=>n.Length is <2 or >255) || s.NamePrefix?.Length>100)
                throw new InvalidOperationException("Phạm vi nguồn chưa được hỗ trợ.");
            var valid=s.Adapter switch{
                "tourism_slug"=>s.Url=="https://visitlamdong.vn/vi/{slug}",
                "diocese_directory"=>s.Url==AddressSourceClient.DirectoryUrl && !string.IsNullOrWhiteSpace(s.NamePrefix),
                "buddhist_approach"=>s.Names.Length>0 && AddressSourceClient.Allowed(s.Url) && new Uri(s.Url).Host=="phatgiao.org.vn",
                "laviet_branches"=>s.Url==AddressSourceClient.LavietBranchesUrl && s.Names.Length>0 && s.Kinds.SequenceEqual(["cafe"]),
                "market_article"=>s.Url==AddressSourceClient.MarketArticleUrl && s.Names.SequenceEqual(["Chợ Đà Lạt"]) && s.Kinds.SequenceEqual(["attraction"]),
                "market_register"=>s.Url==AddressSourceClient.MarketRegisterUrl && s.Names.SequenceEqual(["Chợ Đà Lạt"]) && s.Kinds.SequenceEqual(["attraction"]),
                "laviet_listing"=>s.Url==AddressSourceClient.LavietListingUrl && s.Names.SequenceEqual(["La Viet Coffee"]) && s.Kinds.SequenceEqual(["cafe"]),
                _=>false};
            if(!valid)throw new InvalidOperationException("Adapter hoặc URL chưa thuộc phạm vi mạng đã kiểm tra.");
        }
        sources=sources.OrderBy(s=>s.Id,StringComparer.Ordinal).ToArray();
        return new(KgOntology.Hash(JsonSerializer.Serialize(new{Sources=sources,RefreshMinutes=refresh,MaxAttempts=attempts,BoundedAdapters="kg6521-corroboration-v1.1"})),refresh,attempts,sources);
    }
    public static bool Matches(AddressSourceDefinition s,string name,string kind,string cityKey)=>s.Enabled && s.CityKey==cityKey && s.Kinds.Contains(kind) &&
        (s.NamePrefix==null || name.StartsWith(s.NamePrefix,StringComparison.OrdinalIgnoreCase)) &&
        (s.Names.Length==0 || s.Names.Any(n=>PlaceNameSearch.Matches(name,n,true)));
    public static bool Owns(AddressSourceDefinition s,string url)
    {
        if(!s.Enabled || !AddressSourceClient.Allowed(url))return false;
        var uri=new Uri(url);
        return s.Adapter switch{
            "tourism_slug"=>uri.Host=="visitlamdong.vn" && uri.Query=="" && uri.AbsolutePath.StartsWith("/vi/",StringComparison.Ordinal),
            "diocese_directory"=>uri.Host=="giaophandalat.com" && (url==s.Url || uri.AbsolutePath.StartsWith("/gioi-thieu-hinh-anh-nha-tho-",StringComparison.Ordinal)),
            "buddhist_approach" or "laviet_branches" or "market_article" or "market_register" or "laviet_listing"=>url==s.Url,_=>false};
    }
}
