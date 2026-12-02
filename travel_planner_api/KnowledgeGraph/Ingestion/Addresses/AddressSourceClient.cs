using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressSourceFetch(string Url,int? Status,string? Html,string? Error,DateTime FetchedAt,DateTime? RetryAt=null,bool FromCache=false);
public sealed class AddressSourceClient(HttpClient client,IConfiguration config)
{
    public const string DirectoryUrl="https://giaophandalat.com/gioi-thieu/giao-hat-va-giao-xu/giao-hat-da-lat";
    public const string BuddhistApproachUrl="https://phatgiao.org.vn/thien-vien-truc-lam-da-lat-chon-bong-lai-thanh-tinh-ben-ho-tuyen-lam-htdp105340.html";
    public const string LavietBranchesUrl="https://laviet.coffee/tu-chung-toi/";
    public const string LavietListingUrl="https://visitlamdong.vn/vi/lavietcoffeedl";
    public const string MarketRegisterUrl="https://congan.lamdong.gov.vn/danh-sach-doanh-nghiepho-kinh-doanhca-nhan-kinh-doanh-du-kien-kiem-tra-trong-quy-ii2026-tren-dia-ban-tinh-lam-dong-N5458.aspx";
    public const string MarketArticleUrl="https://visitlamdong.vn/vi/detailnews/?id=news_40222&t=top-8-dia-diem-du-lich-da-lat-duoc-tim-kiem-nhieu-nhat-2019";
    const int MaxBytes=2*1024*1024;
    static readonly SemaphoreSlim Gate=new(1,1);
    static readonly Dictionary<string,DateTime> Next=new();
    static readonly Dictionary<string,AddressSourceFetch> Cache=new();
    readonly Dictionary<string,string?> robots=new();
    public static bool Allowed(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var u) || u.Scheme!="https" || u.Port!=443 || u.UserInfo!="" || u.Fragment!="" || u.AbsoluteUri!=url)return false;
        if(url==MarketArticleUrl)return true;
        if(u.Query!="")return false;
        return u.Host switch{
            "visitlamdong.vn"=>u.AbsolutePath=="/robots.txt" || Regex.IsMatch(u.AbsolutePath,@"^/vi/[a-z0-9]{3,80}$",RegexOptions.CultureInvariant),
            "giaophandalat.com"=>url==DirectoryUrl || u.AbsolutePath=="/robots.txt" || Regex.IsMatch(u.AbsolutePath,@"^/gioi-thieu-hinh-anh-nha-tho-[a-z0-9-]{2,100}\.html$",RegexOptions.CultureInvariant),
            "phatgiao.org.vn"=>u.AbsolutePath=="/robots.txt" || Regex.IsMatch(u.AbsolutePath,@"^/[a-z0-9-]{3,180}-(?:htdp|d)[0-9]{3,12}\.html$",RegexOptions.CultureInvariant),
            "laviet.coffee"=>url==LavietBranchesUrl || u.AbsolutePath=="/robots.txt",
            "congan.lamdong.gov.vn"=>url==MarketRegisterUrl || u.AbsolutePath=="/robots.txt",
            "dalattourist.com.vn"=>DatanlaEvidenceParser.Urls.Contains(url) || u.AbsolutePath=="/robots.txt",_=>false};
    }
    public static bool RobotsAllows(string body,string path,string agent="TravelPlannerKGBot")
    {
        var groups=new List<(List<string> Agents,List<(bool Allow,string Path)> Rules)>();
        var agents=new List<string>();var rules=new List<(bool,string)>();
        foreach(var raw in body.Split('\n'))
        {
            var line=raw.Split('#')[0].Trim();var split=line.IndexOf(':');if(split<0)continue;
            var key=line[..split].Trim().ToLowerInvariant();var value=line[(split+1)..].Trim();
            if(key=="user-agent")
            {
                if(rules.Count>0){groups.Add((agents,rules));agents=new();rules=new();}agents.Add(value.ToLowerInvariant());
            }
            else if(key is "allow" or "disallow" && agents.Count>0 && value.Length>0)rules.Add((key=="allow",value));
        }
        if(agents.Count>0)groups.Add((agents,rules));
        var matching=groups.Select(g=>new{g.Rules,Score=g.Agents.Select(a=>a=="*"?0:agent.StartsWith(a,StringComparison.OrdinalIgnoreCase)?a.Length:-1).DefaultIfEmpty(-1).Max()}).Where(g=>g.Score>=0).ToArray();
        if(matching.Length==0)return true;
        var score=matching.Max(g=>g.Score);
        var hits=matching.Where(g=>g.Score==score).SelectMany(g=>g.Rules).Where(r=>Regex.IsMatch(path,"^"+Regex.Escape(r.Path).Replace("\\*",".*").Replace("\\$","$"),RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100))).OrderByDescending(r=>r.Path.Replace("*","").TrimEnd('$').Length).ThenByDescending(r=>r.Allow).ToArray();
        return hits.Length==0 || hits[0].Allow;
    }
    public async Task<AddressSourceFetch> Fetch(string url,CancellationToken ct)
    {
        if(!Allowed(url) || url.EndsWith("/robots.txt",StringComparison.Ordinal))throw new ArgumentException("URL nguồn nằm ngoài adapter thí điểm.");
        if(!config.GetValue("KnowledgeGraph:AddressDiscovery:Enabled",false))return new(url,null,null,"discovery_disabled",DateTime.UtcNow);
        if(!new AddressSourceRegistry(config).Read().Sources.Any(s=>AddressSourceRegistry.Owns(s,url)))return new(url,null,null,"source_not_enabled_in_registry",DateTime.UtcNow);
        return await FetchApproved(url,ct);
    }
    internal Task<AddressSourceFetch> FetchDatanla(string url,CancellationToken ct)
    {
        if(!DatanlaEvidenceParser.Urls.Contains(url))throw new ArgumentException("URL ngoài phạm vi Datanla.");
        if(!config.GetValue("KnowledgeGraph:DatanlaEvidence:Enabled",true))
            return Task.FromResult(new AddressSourceFetch(url,null,null,"discovery_disabled",DateTime.UtcNow));
        return FetchApproved(url,ct);
    }
    async Task<AddressSourceFetch> FetchApproved(string url,CancellationToken ct)
    {
        var u=new Uri(url);
        if(!robots.TryGetValue(u.Host,out var rules))
        {
            var fetched=await Get($"https://{u.Host}/robots.txt",ct);
            if(fetched.Status==404)rules="";
            else if(fetched.Status==200 && fetched.Html!=null)rules=fetched.Html;
            else return fetched with{Url=url,Html=null,Error="robots_unavailable_or_denied"};
            robots[u.Host]=rules;
        }
        if(rules==null || !RobotsAllows(rules,u.PathAndQuery))return new(url,null,null,"robots_disallowed",DateTime.UtcNow);
        return await Get(url,ct);
    }
    async Task<AddressSourceFetch> Get(string url,CancellationToken ct)
    {
        if(!Allowed(url))throw new ArgumentException("Nguồn không được phép.");
        var maxBytes=url==MarketRegisterUrl?3*1024*1024:MaxBytes;
        var at=DateTime.UtcNow;var host=new Uri(url).Host;
        var agent=config["KnowledgeGraph:Wikidata:UserAgent"];
        if(string.IsNullOrWhiteSpace(agent) || !agent.StartsWith("TravelPlannerKGBot/",StringComparison.Ordinal) || !agent.Contains("https://"))return new(url,null,null,"contact_configuration_missing",at);
        await Gate.WaitAsync(ct);
        try
        {
            at=DateTime.UtcNow;
            foreach(var expired in Cache.Where(p=>DateTime.UtcNow-p.Value.FetchedAt>TimeSpan.FromMinutes(5)).Select(p=>p.Key).ToArray())Cache.Remove(expired);
            if(Cache.TryGetValue(url,out var cached))return cached with{FromCache=true};
            if(Next.TryGetValue(host,out var due) && due>at)
            {
                var wait=due-at;if(wait>TimeSpan.FromSeconds(2))return new(url,null,null,"source_backoff",at,due);
                await Task.Delay(wait,ct);
            }
            Next[host]=DateTime.UtcNow.AddSeconds(1);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.UserAgent.ParseAdd(agent);request.Headers.Accept.ParseAdd("text/html");
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);var status=(int)response.StatusCode;
            if(status is 429 or >=500)
            {
                var seconds=response.Headers.RetryAfter?.Delta?.TotalSeconds ?? (response.Headers.RetryAfter?.Date-DateTimeOffset.UtcNow)?.TotalSeconds ?? 60;
                Next[host]=DateTime.UtcNow.AddSeconds(Math.Clamp(seconds,3,3600));
            }
            if(!response.IsSuccessStatusCode)return new(url,status,null,status==429?"source_rate_limited":status>=500?"source_server_error":"source_http_error",DateTime.UtcNow,status==429 || status>=500?Next[host]:null);
            if(response.Content.Headers.ContentLength>maxBytes)return new(url,status,null,"source_body_too_large",DateTime.UtcNow);
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);using var buffer=new MemoryStream();var chunk=new byte[8192];int read;
            while((read=await stream.ReadAsync(chunk,timeout.Token))>0){if(buffer.Length+read>maxBytes)return new(url,status,null,"source_body_too_large",DateTime.UtcNow);await buffer.WriteAsync(chunk.AsMemory(0,read),timeout.Token);}
            var html=new UTF8Encoding(false,true).GetString(buffer.ToArray());
            var fetched=new AddressSourceFetch(url,status,html,null,DateTime.UtcNow);
            if(Cache.Count>=32)Cache.Remove(Cache.MinBy(p=>p.Value.FetchedAt).Key);
            if(!url.EndsWith("/robots.txt",StringComparison.Ordinal))Cache[url]=fetched;
            return fetched;
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){Next[host]=DateTime.UtcNow.AddSeconds(30);return new(url,null,null,"source_timeout",DateTime.UtcNow,Next[host]);}
        catch(HttpRequestException){Next[host]=DateTime.UtcNow.AddSeconds(30);return new(url,null,null,"source_connection_error",DateTime.UtcNow,Next[host]);}
        catch(DecoderFallbackException){return new(url,null,null,"source_encoding_error",DateTime.UtcNow);}
        finally{Gate.Release();}
    }
    public static HttpMessageHandler CreateHandler()=>new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,UseProxy=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
        ConnectCallback=async(context,ct)=>{
            if(context.DnsEndPoint.Host is not ("visitlamdong.vn" or "giaophandalat.com" or "phatgiao.org.vn" or "laviet.coffee" or "congan.lamdong.gov.vn" or "dalattourist.com.vn") || context.DnsEndPoint.Port!=443)throw new HttpRequestException("Source host blocked");
            var ips=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,ct);if(ips.Length==0 || ips.Any(ip=>!WikidataClient.IsPublicAddress(ip)))throw new HttpRequestException("Private address blocked");
            foreach(var ip in ips.OrderBy(ip=>ip.AddressFamily==AddressFamily.InterNetwork?0:1))
            {
                var socket=new Socket(ip.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(4));
                try{await socket.ConnectAsync(new IPEndPoint(ip,443),timeout.Token);return new NetworkStream(socket,true);}
                catch(OperationCanceledException)when(!ct.IsCancellationRequested){socket.Dispose();}catch(SocketException){socket.Dispose();}catch{socket.Dispose();throw;}
            }
            throw new HttpRequestException("Source connection failed");
        }};
}
