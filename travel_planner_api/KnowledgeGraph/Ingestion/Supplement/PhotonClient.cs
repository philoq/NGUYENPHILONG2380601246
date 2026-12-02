using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class PhotonClient(HttpClient client,IConfiguration config,TimeProvider? clock=null)
{
    public const string Endpoint="https://photon.komoot.io/api/";
    public const int MaxBytes=512*1024;
    static readonly MemoryCache Cache=new(new MemoryCacheOptions{SizeLimit=30});
    static readonly SemaphoreSlim Gate=new(1,1);static DateTimeOffset nextRequest;
    DateTimeOffset Now=>(clock??TimeProvider.System).GetUtcNow();
    public static string QueryUrl(OsmSupplementTarget target)
    {
        if(target.Latitude==null || target.Longitude==null || !OsmSupplementClient.InScope(target.Latitude.Value,target.Longitude.Value))throw new ArgumentException("Cần tọa độ danh mục trong vùng Đà Lạt.");
        var name=OsmSupplementMatcher.QueryName(target).Split('—')[0].Trim();if(name.Length is <2 or >200)throw new ArgumentException("Tên danh mục không đủ điều kiện tìm nguồn.");
        if(!TravelPlannerAPI.Services.PlaceNameSearch.Key(name).Contains("dalat"))name+=" Đà Lạt";
        return Endpoint+"?q="+Uri.EscapeDataString(name)+"&limit=11&bbox=108.25,11.75,108.65,12.1&lat="+target.Latitude.Value.ToString("R",CultureInfo.InvariantCulture)+"&lon="+target.Longitude.Value.ToString("R",CultureInfo.InvariantCulture);
    }
    public static bool IsAllowedSnapshotUrl(string url)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.Host!="photon.komoot.io" || uri.Port!=443 || uri.AbsolutePath!="/api/" || uri.UserInfo!="" || uri.Fragment!="")return false;
        var q=Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        if(q.Count!=5 || q.Values.Any(v=>v.Count!=1) || !q.ContainsKey("q") || q["limit"]!="11" || q["bbox"]!="108.25,11.75,108.65,12.1" ||
            !double.TryParse(q["lat"],NumberStyles.Float,CultureInfo.InvariantCulture,out var lat) || !double.TryParse(q["lon"],NumberStyles.Float,CultureInfo.InvariantCulture,out var lon) || !OsmSupplementClient.InScope(lat,lon))return false;
        var name=q["q"].ToString();return name.Length is >=2 and <=220 && url==Endpoint+"?q="+Uri.EscapeDataString(name)+"&limit=11&bbox=108.25,11.75,108.65,12.1&lat="+lat.ToString("R",CultureInfo.InvariantCulture)+"&lon="+lon.ToString("R",CultureInfo.InvariantCulture);
    }
    public Task<(OsmSupplementFetch Fetch,bool Cached)> Fetch(OsmSupplementTarget target,CancellationToken ct)
        => FetchUrl(QueryUrl(target),ct);

    internal Task<(OsmSupplementFetch Fetch,bool Cached)> Discover(string query, IReadOnlyList<string> tags, CancellationToken ct)
    {
        var url=Endpoint+"?q="+Uri.EscapeDataString(query)+"&limit=35&countrycode=VN"+
            string.Concat(tags.Select(tag=>"&osm_tag="+Uri.EscapeDataString(tag)));
        return FetchUrl(url,ct);
    }

    private async Task<(OsmSupplementFetch Fetch,bool Cached)> FetchUrl(string url,CancellationToken ct)
    {
        var hash=KgOntology.Hash(url);var now=Now;int? status=null;
        OsmSupplementFetch Result(string? body,string? error,int? retry=null)=>new(hash,Now,status,body,error,retry);
        if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))return(Result(null,"source_disabled"),false);
        var agent=config["KnowledgeGraph:SupplementalPhoton:UserAgent"]??config["KnowledgeGraph:Wikidata:UserAgent"];
        if(string.IsNullOrWhiteSpace(agent) || agent.Length>300 || !agent.Contains("https://",StringComparison.Ordinal))return(Result(null,"contact_configuration_missing"),false);
        bool Cached(out OsmSupplementFetch? cached)=>Cache.TryGetValue(hash,out cached) && cached!=null && now>=cached.FetchedAt && now-cached.FetchedAt<TimeSpan.FromMinutes(5);
        if(Cached(out var cached))return(cached!,true);
        if(!await Gate.WaitAsync(0,ct))return(Result(null,"local_backoff",3),false);
        try
        {
            if(Cached(out cached))return(cached!,true);
            if(nextRequest>now)return(Result(null,"local_backoff",Math.Max(1,(int)Math.Ceiling((nextRequest-now).TotalSeconds))),false);
            nextRequest=now.AddSeconds(3);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.Accept.ParseAdd("application/json");
            if(!request.Headers.UserAgent.TryParseAdd(agent))return(Result(null,"contact_configuration_invalid"),false);
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);status=(int)response.StatusCode;
            if(!response.IsSuccessStatusCode)
            {
                var delay=response.Headers.RetryAfter?.Delta?.TotalSeconds ?? (response.Headers.RetryAfter?.Date-now)?.TotalSeconds;
                var wait=(int)Math.Clamp(delay??(status==429 || status>=500?60:10),3,3600);nextRequest=Now.AddSeconds(wait);
                return(Result(null,status==429?"source_rate_limited":status>=500?"source_server_error":"source_http_error",wait),false);
            }
            if(response.Content.Headers.ContentLength>MaxBytes)return(Result(null,"source_body_too_large"),false);
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);using var bytes=new MemoryStream();var buffer=new byte[8192];int read;
            while((read=await stream.ReadAsync(buffer,timeout.Token))>0){if(bytes.Length+read>MaxBytes)return(Result(null,"source_body_too_large"),false);await bytes.WriteAsync(buffer.AsMemory(0,read),timeout.Token);}
            return(Result(new UTF8Encoding(false,true).GetString(bytes.ToArray()),null),false);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){nextRequest=Now.AddSeconds(30);return(Result(null,"source_timeout",30),false);}
        catch(HttpRequestException ex){return(Result(null,ex.HttpRequestError switch{HttpRequestError.NameResolutionError=>"source_dns_error",HttpRequestError.ConnectionError=>"source_connect_error",HttpRequestError.SecureConnectionError=>"source_tls_error",_=>"source_transport_error"}),false);}
        catch(DecoderFallbackException){return(Result(null,"source_encoding_error"),false);}
        finally{Gate.Release();}
    }
    internal void Remember(OsmSupplementFetch fetch){if(fetch.Body!=null && fetch.ErrorCode==null)Cache.Set(fetch.QueryHash,fetch,new MemoryCacheEntryOptions{Size=1,AbsoluteExpirationRelativeToNow=TimeSpan.FromMinutes(5)});}
    public static HttpMessageHandler CreateHandler()=>new SocketsHttpHandler{
        AllowAutoRedirect=false,UseProxy=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
        PooledConnectionLifetime=TimeSpan.FromMinutes(2),ConnectCallback=async(context,ct)=>{
            if(context.DnsEndPoint.Host!="photon.komoot.io" || context.DnsEndPoint.Port!=443)throw new HttpRequestException("Source endpoint blocked.");
            var addresses=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,ct);if(addresses.Length==0 || addresses.Any(a=>!WikidataClient.IsPublicAddress(a)))throw new HttpRequestException("Source address blocked.");
            foreach(var ip in addresses.OrderBy(a=>a.AddressFamily==AddressFamily.InterNetwork?0:1))
            {
                using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);attempt.CancelAfter(TimeSpan.FromSeconds(4));var socket=new Socket(ip.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
                try{await socket.ConnectAsync(new IPEndPoint(ip,443),attempt.Token);return new NetworkStream(socket,true);}
                catch(OperationCanceledException)when(!ct.IsCancellationRequested){socket.Dispose();}catch(SocketException){socket.Dispose();}catch{socket.Dispose();throw;}
            }
            throw new HttpRequestException("Cannot connect to Photon.");
        }};
}
public sealed class PhotonProvider(PhotonClient client,IConfiguration config):IPlaceEvidenceProvider
{
    public string Name=>"photon";
    public PlaceEvidenceSource Describe()=>new(Name,"kg65-photon-preview-v1",PhotonParser.Version,"photon:osm:search:odbl",PhotonClient.Endpoint,
        config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true),"Dữ liệu geocoder Photon, không xác minh thẻ địa chỉ gốc OSM. Revision/thời điểm sửa nguồn chưa biết; tọa độ đại diện chưa phải cổng vào. Cache phản hồi hợp lệ tối đa 5 phút; chưa lưu KG hoặc dùng cho AI.");
    public async Task<PlaceEvidenceResponse> FetchAsync(OsmSupplementTarget target,CancellationToken ct)
    {
        var source=Describe();var (fetch,cached)=await client.Fetch(target,ct);if(fetch.Body==null)return new(source,fetch,null,cached);
        try{var parsed=PhotonParser.Parse(fetch.Body);if(!cached)client.Remember(fetch);return new(source,fetch,parsed,cached);}
        catch(Exception ex)when(ex is InvalidDataException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {return new(source,fetch,null,cached,["invalid_or_incomplete_source_response"]);}
    }
}
