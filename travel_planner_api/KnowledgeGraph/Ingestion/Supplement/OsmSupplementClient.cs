using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record OsmSupplementFetch(string QueryHash,DateTimeOffset FetchedAt,int? HttpStatus,string? Body,string? ErrorCode,int? RetryAfterSeconds);
// One fixed public endpoint, numeric catalog anchors only, no redirects or arbitrary queries/URLs.
public sealed class OsmSupplementClient(HttpClient client,IConfiguration config,TimeProvider? clock=null)
{
    public const string Endpoint="https://overpass-api.de/api/interpreter";
    public const string AlternateEndpoint="https://overpass.private.coffee/api/interpreter";
    public static string SelectedEndpoint(IConfiguration config)
    {
        var endpoint=config["KnowledgeGraph:SupplementalOsm:Endpoint"]??Endpoint;
        if(endpoint!=Endpoint && endpoint!=AlternateEndpoint)throw new ArgumentException("Endpoint OSM phải thuộc danh sách máy chủ đã được kiểm tra.");
        return endpoint;
    }
    public const int MaxBytes=1024*1024;
    static readonly SemaphoreSlim Gate=new(1,1);
    static DateTimeOffset nextRequest;
    public static bool InScope(double lat,double lon)=>double.IsFinite(lat) && double.IsFinite(lon) && lat is >=11.75 and <=12.1 && lon is >=108.25 and <=108.65;
    public static string Query(double lat,double lon)
    {
        if(!InScope(lat,lon))throw new ArgumentException("Tọa độ ngoài phạm vi thí điểm Đà Lạt.");
        var around=$"(around:500,{lat.ToString("F7",CultureInfo.InvariantCulture)},{lon.ToString("F7",CultureInfo.InvariantCulture)})";
        return "[out:json][timeout:20][maxsize:16777216];("+
            $"nwr{around}[tourism~\"^(attraction|museum|viewpoint|hotel|guest_house|hostel|motel|apartment|zoo|theme_park)$\"];"+
            $"nwr{around}[amenity~\"^(cafe|restaurant|fast_food|bus_station|place_of_worship|marketplace)$\"];"+
            $"nwr{around}[historic];nwr{around}[leisure~\"^(park|garden)$\"];nwr{around}[waterway=waterfall];nwr{around}[railway=station];);out meta center 201;";
    }
    public async Task<OsmSupplementFetch> Fetch(double lat,double lon,CancellationToken ct)
    {
        var endpoint=SelectedEndpoint(config);var query=Query(lat,lon);var hash=KgOntology.Hash(query);var at=(clock??TimeProvider.System).GetUtcNow();
        if(!config.GetValue("KnowledgeGraph:SupplementalOsm:Enabled",true))return new(hash,at,null,null,"source_disabled",null);
        var agent=config["KnowledgeGraph:SupplementalOsm:UserAgent"]??config["KnowledgeGraph:Wikidata:UserAgent"];
        if(string.IsNullOrWhiteSpace(agent) || agent.Length>300 || !agent.Contains("https://",StringComparison.Ordinal))return new(hash,at,null,null,"contact_configuration_missing",null);
        if(!await Gate.WaitAsync(0,ct))return new(hash,at,null,null,"local_backoff",3);
        try
        {
            if(nextRequest>at)return new(hash,at,null,null,"local_backoff",Math.Max(1,(int)Math.Ceiling((nextRequest-at).TotalSeconds)));
            nextRequest=at.AddSeconds(3);
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var request=new HttpRequestMessage(HttpMethod.Post,endpoint){Content=new FormUrlEncodedContent(new Dictionary<string,string>{{"data",query}})};
            if(!request.Headers.UserAgent.TryParseAdd(agent))return new(hash,at,null,null,"contact_configuration_invalid",null);
            request.Headers.Accept.ParseAdd("application/json");
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            var status=(int)response.StatusCode;
            if(!response.IsSuccessStatusCode)
            {
                var retry=response.Headers.RetryAfter?.Delta?.TotalSeconds ?? (response.Headers.RetryAfter?.Date-at)?.TotalSeconds;
                var wait=(int)Math.Clamp(retry??(status is 429 or 503 or 504?60:10),3,3600);nextRequest=at.AddSeconds(wait);
                return new(hash,at,status,null,status==429?"source_rate_limited":status>=500?"source_server_error":"source_http_error",wait);
            }
            if(response.Content.Headers.ContentLength>MaxBytes)return new(hash,at,status,null,"source_body_too_large",null);
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);using var buffer=new MemoryStream();var chunk=new byte[8192];int read;
            while((read=await stream.ReadAsync(chunk,timeout.Token))>0){if(buffer.Length+read>MaxBytes)return new(hash,at,status,null,"source_body_too_large",null);await buffer.WriteAsync(chunk.AsMemory(0,read),timeout.Token);}
            return new(hash,(clock??TimeProvider.System).GetUtcNow(),status,new UTF8Encoding(false,true).GetString(buffer.ToArray()),null,null);
        }
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){nextRequest=(clock??TimeProvider.System).GetUtcNow().AddSeconds(30);return new(hash,at,null,null,"source_timeout",30);}
        catch(HttpRequestException ex){return new(hash,at,null,null,ex.HttpRequestError switch{HttpRequestError.NameResolutionError=>"source_dns_error",HttpRequestError.ConnectionError=>"source_connect_error",HttpRequestError.SecureConnectionError=>"source_tls_error",_=>"source_transport_error"},null);}
        catch(DecoderFallbackException){return new(hash,at,null,null,"source_encoding_error",null);}
        finally{Gate.Release();}
    }
    public static HttpMessageHandler CreateHandler()=>new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,UseProxy=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate,
        PooledConnectionLifetime=TimeSpan.FromMinutes(2),ConnectCallback=async(context,ct)=>{
            if(context.DnsEndPoint.Host is not ("overpass-api.de" or "overpass.private.coffee") || context.DnsEndPoint.Port!=443)throw new HttpRequestException("Source endpoint blocked.");
            var addresses=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,ct);if(addresses.Length==0 || addresses.Any(a=>!WikidataClient.IsPublicAddress(a)))throw new HttpRequestException("Non-public source address blocked.");
            foreach(var ip in addresses.OrderBy(a=>a.AddressFamily==AddressFamily.InterNetwork?0:1))
            {
                using var attempt=CancellationTokenSource.CreateLinkedTokenSource(ct);attempt.CancelAfter(TimeSpan.FromSeconds(4));
                var socket=new Socket(ip.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
                try{await socket.ConnectAsync(new IPEndPoint(ip,443),attempt.Token);return new NetworkStream(socket,true);}
                catch(OperationCanceledException)when(!ct.IsCancellationRequested){socket.Dispose();}
                catch(SocketException){socket.Dispose();}catch{socket.Dispose();throw;}
            }
            throw new HttpRequestException("Source connection failed.");
        }};
}
