using System.Net;
using System.Text.RegularExpressions;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressSourceFact(string Provider,string Url,string Name,string Address,string? HouseNumber,string Street,string Locator,string DocumentHash,DateTime FetchedAt,
    string Role="unknown",string? PublisherGroup=null,string? RoleBasis=null,DateOnly? PublishedOn=null,string? IdentityScope=null);
public static class AddressSourceParser
{
    public const string Version="address-source-parser-v2";
    static MatchCollection Matches(string text,string pattern)=>Regex.Matches(text,pattern,RegexOptions.IgnoreCase|RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static string WithoutFooter(string html) => Regex.Replace(html,@"<footer\b.*$","",RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromSeconds(1));
    public static string Text(string html)=>Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(html,"<[^>]*>"," ",RegexOptions.Singleline,TimeSpan.FromSeconds(1))),@"\s+"," ").Trim();
    public static string CoreName(string name)=>Regex.Replace(name,@"^Nhà thờ\s+(?:Giáo xứ\s+)?","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant).Trim();
    public static string Slug(string name)
    {
        var value=Regex.Replace(name,@"\s*\(Đà Lạt\)\s*$","",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        var key=LocationCatalogService.Key(value);if(key.Length is <3 or >80)throw new ArgumentException("Tên ngoài giới hạn tìm nguồn.");return key;
    }
    static AddressSourceFact? Fact(string provider,string url,string name,string address,string locator,string html,DateTime fetched)
    {
        address=Text(address).Replace('Ð','Đ');if(address.Length is <4 or >400 || !LocationCatalogService.Key(address).Contains("dalat",StringComparison.Ordinal))return null;
        var parts=address.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length==0)return null;
        var number=Regex.Match(parts[0],@"^\d+[A-Za-z]?(?:/\d+[A-Za-z]?)*(?:-\d+)?(?=\s|$)",RegexOptions.CultureInvariant);
        var house=number.Success?number.Value:null;
        var street=number.Success?parts[0][number.Length..].Trim():parts[0];
        if(street.Length==0 && parts.Length>1)street=parts[1];
        if(street.Length<3 || LocationCatalogService.Key(street) is "dalat" or "lamdong" || Regex.IsMatch(street,@"^(?:Phường|Xã|Tỉnh|Thành phố|TP\.)\b",RegexOptions.IgnoreCase))return null;
        return new(provider,url,name,address,house,street,locator,KgOntology.Hash(html),fetched,"reported_address",provider,
            "Nguồn có trường địa chỉ; chưa phân biệt địa chỉ liên hệ, nơi đón khách hoặc cổng vào.");
    }
    public static AddressSourceFact? Tourism(string html,string url,string target,DateTime fetched)
    {
        var titles=Matches(html,@"<title\b[^>]*>(.*?)</title>").Select(m=>Text(m.Groups[1].Value)).Distinct().ToArray();
        if(titles.Length!=1 || !PlaceNameSearch.Matches(target,titles[0],true))return null;
        var content=WithoutFooter(html);
        var addresses=Matches(content,@"<p\b[^>]*>((?:(?!</p>).)*)</p>").Select(m=>Text(m.Groups[1].Value))
            .Where(s=>s.StartsWith("Địa chỉ:",StringComparison.OrdinalIgnoreCase)).Select(s=>s[8..].Trim()).Distinct().ToArray();
        return addresses.Length==1?Fact("visitlamdong",url,titles[0],addresses[0],"title + p[address-label]",html,fetched):null;
    }
    public static (AddressSourceFact? Fact,string? DetailUrl) DioceseDirectory(string html,string target,DateTime fetched)
    {
        var rows=Matches(html,@"<tr\b[^>]*>(.*?)</tr>").Select(m=>Matches(m.Groups[1].Value,@"<td\b[^>]*>(.*?)</td>").Select(c=>c.Groups[1].Value).ToArray())
            .Where(c=>c.Length>=4 && PlaceNameSearch.Matches(CoreName(target),Text(c[1]),true)).ToArray();
        if(rows.Length!=1)return (null,null);
        var links=Matches(rows[0][1],"href=[\"']([^\"']+)[\"']").Select(m=>WebUtility.HtmlDecode(m.Groups[1].Value)).Distinct().ToArray();
        return (Fact("giaophandalat",AddressSourceClient.DirectoryUrl,target,rows[0][3],"table tr[name-exact] td[4]",html,fetched),links.Length==1?links[0]:null);
    }
    public static AddressSourceFact? DioceseDetail(string html,string url,string target,DateTime fetched)
    {
        var titles=Matches(html,@"<title\b[^>]*>(.*?)</title>").Select(m=>Text(m.Groups[1].Value)).Distinct().ToArray();
        if(titles.Length!=1)return null;
        var title=Regex.Replace(titles[0],@"^Giới thiệu hình ảnh\s+|\s*-\s*Giáo Phận Đà Lạt\s*$","",RegexOptions.IgnoreCase);
        title=Regex.Replace(title,@"\s*-\s*Đà Lạt\s*$","",RegexOptions.IgnoreCase);
        if(!PlaceNameSearch.Matches(target,title,true))return null;
        var decoded=WebUtility.HtmlDecode(WithoutFooter(html));
        var values=Matches(decoded,@"<em\b[^>]*>\s*Địa\s*Chỉ\s*:?\s*</em>\s*<strong\b[^>]*>(.*?)</strong>").Select(m=>Text(m.Groups[1].Value)).Distinct().ToArray();
        return values.Length==1?Fact("giaophandalat",url,title,values[0],"em[address-label] + strong",html,fetched):null;
    }
    public static AddressSourceFact? BuddhistApproach(string html,string url,string target,DateTime fetched)
    {
        // Registry article is a candidate source, not a pre-approved address or route.
        var titles=Matches(html,@"<h1\b[^>]*>(.*?)</h1>").Select(m=>Text(m.Groups[1].Value).Split(':')[0].Trim()).Distinct().ToArray();
        if(titles.Length!=1 || !PlaceNameSearch.Matches(target,titles[0],true))return null;
        var sections=Matches(html,@"<h2\b[^>]*>(?<heading>.*?)</h2>(?<body>.*?)(?=<h2\b|</article>|$)")
            .Where(m=>PlaceNameSearch.Matches(target,Regex.Replace(Text(m.Groups["heading"].Value),@"^Cách di chuyển (?:tới|đến)\s+","",RegexOptions.IgnoreCase),true)).ToArray();
        if(sections.Length!=1)return null;
        var routes=Matches(sections[0].Groups["body"].Value,@"<p\b[^>]*>(.*?)</p>").Select(m=>Text(m.Groups[1].Value)).Where(p=>p.StartsWith("Lộ trình:",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(routes.Length!=1)return null;
        var streets=Matches(routes[0],@"(?:bảng|biển) chỉ dẫn rẽ vào đường\s+([^.,;]+)").Select(m=>m.Groups[1].Value.Trim()).Distinct().ToArray();
        if(streets.Length!=1 || streets[0].Length is <3 or >100)return null;
        return new("phatgiao",url,titles[0],"",null,streets[0],"h1[name] + h2[travel-to-place] + p[route-signpost]",KgOntology.Hash(html),fetched,
            "approach_road_reference","phatgiao","Tên đường nằm trong đoạn mô tả cách tới địa điểm; chưa xác nhận địa chỉ liên hệ, cổng vào hoặc điều kiện đi lại hiện tại.");
    }
    public static AddressSourceFact[] LavietBranches(string html,string target,DateTime fetched)
    {
        var generic=PlaceNameSearch.Matches(target,"La Viet Coffee",true) || PlaceNameSearch.Matches(target,"Là Việt Coffee",true);
        var content=WithoutFooter(html);
        var areas=Matches(content,@"<h3\b[^>]*>(?<area>.*?)</h3>(?<body>.*?)(?=<h3\b|<h2\b|<footer\b|$)")
            .Where(m=>Text(m.Groups["area"].Value).Contains("Đà Lạt",StringComparison.OrdinalIgnoreCase));
        var result=new List<AddressSourceFact>();
        foreach(var area in areas)
        {
            var areaName=Text(area.Groups["area"].Value);
            foreach(Match branch in Matches(area.Groups["body"].Value,@"<h4\b[^>]*>(?<name>.*?)</h4>(?<body>.*?)(?=<h4\b|$)"))
            {
                var name=Text(branch.Groups["name"].Value);
                if(!name.StartsWith("Là Việt ",StringComparison.OrdinalIgnoreCase) || !generic && !PlaceNameSearch.Matches(target,name,true))continue;
                var addresses=Matches(branch.Groups["body"].Value,@"<li\b[^>]*>(.*?)</li>")
                    .Where(m=>Regex.IsMatch(m.Value,@"\bicon-map-pin-fill\b",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))
                    .Select(m=>Text(m.Groups[1].Value)).ToArray();
                if(addresses.Length!=1)continue;
                var fact=Fact("laviet",AddressSourceClient.LavietBranchesUrl,name,addresses[0]+", "+areaName,
                    "laviet-branches-v1: h3[dalat-area] > h4[branch-name] + li[icon-map-pin-fill]",html,fetched);
                if(fact!=null)
                {
                    // A kiosk identifier is a unit label, not a street or a house number.
                    if(addresses[0].StartsWith("Kiosk ",StringComparison.OrdinalIgnoreCase))
                    {
                        var parts=addresses[0].Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
                        if(parts.Length<2 || !parts[1].StartsWith("khu ",StringComparison.OrdinalIgnoreCase))continue;
                        fact=fact with{HouseNumber=null,Street=parts[1]};
                    }
                    result.Add(fact with{IdentityScope=generic?"branch_candidate":"exact_branch_name",RoleBasis="Địa chỉ được ghi dưới tên chi nhánh trong danh sách cửa hàng; chưa liên kết tự động với hồ sơ thương hiệu chung."});
                }
            }
        }
        // Duplicate branch blocks are ambiguous even if the duplicated addresses happen to agree.
        return result.GroupBy(f=>PlaceNameSearch.Key(f.Name)).Where(g=>g.Count()==1).Select(g=>g.Single()).Take(10).ToArray();
    }
    public static AddressSourceFact? MarketArticle(string html,string target,DateTime fetched)
    {
        if(!PlaceNameSearch.Matches(target,"Chợ Đà Lạt",true))return null;
        var content=WithoutFooter(html);
        var sections=Matches(content,@"<h2\b[^>]*>(?<heading>.*?)</h2>(?<body>.*?)(?=<h2\b|$)")
            .Where(m=>Regex.IsMatch(Text(m.Groups["heading"].Value),@"^8\.\s*Chợ Đà Lạt\s*[-–]",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))).ToArray();
        var dates=Matches(content,@"<div\b[^>]*class=[""'][^""']*\bda_ti\b[^""']*[""'][^>]*>(.*?)</div>")
            .Select(m=>Text(m.Groups[1].Value)).ToArray();
        if(sections.Length!=1 || dates.Length!=1 || !DateOnly.TryParseExact(dates[0],"dd/MM/yyyy",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var date) || date>DateOnly.FromDateTime(fetched))return null;
        var addresses=Matches(sections[0].Groups["body"].Value,@"<p\b[^>]*>(.*?)</p>").Select(m=>Text(m.Groups[1].Value))
            .Where(p=>p.StartsWith("Địa chỉ:",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(addresses.Length!=1)return null;
        var found=Regex.Match(addresses[0],@"^Địa chỉ:\s*Bạn có thể ghé chợ Đà Lạt tại địa chỉ (.+?) để thưởng thức\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!found.Success)return null;
        var fact=Fact("visitlamdong-market",AddressSourceClient.MarketArticleUrl,"Chợ Đà Lạt",found.Groups[1].Value,
            "market-article-v1: h2[8. Cho Da Lat] + p[address-sentence]; div.da_ti",html,fetched);
        return fact==null?null:fact with
            {PublishedOn=date,IdentityScope="named_article_section",RoleBasis="Địa chỉ được ghi trong mục Chợ Đà Lạt của bài viết; ngày xuất bản không xác nhận địa chỉ còn hiện hành."};
    }
    public static AddressSourceFact? LavietListing(string html,string target,DateTime fetched)
    {
        if(!PlaceNameSearch.Matches(target,"La Viet Coffee",true))return null;
        var content=WithoutFooter(html);
        var titles=Matches(content,@"<h3\b[^>]*>(.*?)</h3>").Select(m=>Text(m.Groups[1].Value)).Where(t=>PlaceNameSearch.Matches(target,t,true)).ToArray();
        if(titles.Length!=1)return null;
        var parts=Matches(content,@"<div\b[^>]*class=[""'][^""']*\binfor_common_cls\b[^""']*[""'][^>]*>(?<body>.*?)(?=<h[1-4]\b|<footer\b|$)").ToArray();
        if(parts.Length!=1)return null;
        var addresses=Matches(parts[0].Groups["body"].Value,@"<p\b[^>]*>(.*?)</p>")
            .Where(m=>Regex.IsMatch(m.Value,@"\bion-location\b",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))).Select(m=>Text(m.Groups[1].Value)).ToArray();
        if(addresses.Length!=1)return null;
        var fact=Fact("visitlamdong-laviet",AddressSourceClient.LavietListingUrl,titles[0],addresses[0],"laviet-listing-v1: h3[name] + div.infor_common_cls p[ion-location]",html,fetched);
        return fact==null?null:fact with{IdentityScope="named_place_listing",RoleBasis="Trang giới thiệu có đúng tên cơ sở và một địa chỉ; chỉ dùng đối chiếu chi nhánh theo số nhà/đường, chưa xác nhận tọa độ."};
    }
    public static AddressSourceFact? MarketRegister(string html,string target,DateTime fetched)
    {
        if(!PlaceNameSearch.Matches(target,"Chợ Đà Lạt",true))return null;
        var titles=Matches(html,@"<h1\b[^>]*class=[""'][^""']*\btt-news\b[^""']*[""'][^>]*>(.*?)</h1>").Select(m=>Text(m.Groups[1].Value)).ToArray();
        if(titles.Length!=1 || !titles[0].Contains("Quý II/2026",StringComparison.Ordinal) || !titles[0].StartsWith("Danh sách Doanh nghiệp/",StringComparison.OrdinalIgnoreCase))return null;
        var dates=Matches(html,@"<span\b[^>]*title=[""']Thời gian đăng[""'][^>]*>(.*?)</span>").Select(m=>Text(m.Groups[1].Value)).ToArray();
        if(dates.Length!=1 || !DateTime.TryParseExact(dates[0],"dd/MM/yyyy HH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var published) || published.Date>fetched.Date || published.Year!=2026)return null;
        var expected="Chợ Đà Lạt Thuộc UBND Phường Xuân Hương - Đà Lạt";
        var rows=Matches(html,@"<tr\b[^>]*>(.*?)</tr>").Select(m=>Matches(m.Groups[1].Value,@"<td\b[^>]*>(.*?)</td>").Select(c=>Text(c.Groups[1].Value)).ToArray())
            .Where(c=>c.Length>=3 && PlaceNameSearch.Key(c[1])==PlaceNameSearch.Key(expected)).ToArray();
        if(rows.Length!=1 || rows[0][0]!="149")return null;
        var fact=Fact("lamdong-police-market",AddressSourceClient.MarketRegisterUrl,"Chợ Đà Lạt",rows[0][2],"market-register-v1: h1.tt-news + span[publication-time] + table tr[149,exact-entity] td[3]",html,fetched);
        return fact==null?null:fact with{PublishedOn=DateOnly.FromDateTime(published),IdentityScope="named_register_row",RoleBasis="Địa chỉ trong danh sách dự kiến kiểm tra Quý II/2026; không phải kết quả kiểm tra, xác nhận hoạt động ngày đi, cổng vào hay giờ/giá."};
    }
}
