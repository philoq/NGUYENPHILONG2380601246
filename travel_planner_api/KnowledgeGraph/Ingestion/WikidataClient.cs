using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record WikidataFetch(string Url, DateTime StartedAt, DateTime CompletedAt, int? HttpStatus,
    string? Body, int BytesReceived, string? ErrorCode, bool Retryable, DateTime? RetryAfter);

public sealed class WikidataClient(HttpClient client, IConfiguration config)
{
    public const string SourceKey = "wikidata:structured:cc0";
    public const string PolicyVersion = "wikidata-cc0-structured-20261025-v1";
    public const string Scope = "dalat-tourism-v1";
    public const int MaxBytes = 2 * 1024 * 1024;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime lastRequestAt = DateTime.MinValue;
    public static bool IsQid(string? id) => id != null && Regex.IsMatch(id, @"\AQ[1-9][0-9]{0,17}\z", RegexOptions.CultureInvariant);

    public static string DiscoveryUrl(int limit)
    {
        if (limit is < 1 or > 30) throw new ArgumentException("Mỗi đợt lấy tối đa 30 ứng viên.");
        var query = "PREFIX wd: <http://www.wikidata.org/entity/> PREFIX wdt: <http://www.wikidata.org/prop/direct/> " +
            "SELECT DISTINCT ?item WHERE { ?item wdt:P131* wd:Q25281; wdt:P31/wdt:P279* ?kind. " +
            "VALUES ?kind { wd:Q570116 wd:Q33506 wd:Q23397 wd:Q22698 wd:Q24398318 wd:Q37654 wd:Q55488 wd:Q34038 wd:Q8502 wd:Q174782 wd:Q330284 wd:Q1802963 wd:Q5393308 } " +
            "FILTER(?item != wd:Q25281) } ORDER BY ?item LIMIT " + limit;
        return "https://query.wikidata.org/sparql?format=json&query=" + Uri.EscapeDataString(query);
    }
    public static string EntityUrl(string id)
    {
        if (!IsQid(id)) throw new ArgumentException("Wikidata ID không hợp lệ.");
        return "https://www.wikidata.org/w/api.php?action=wbgetentities&format=json&formatversion=2&props=info%7Clabels%7Caliases%7Cclaims&languages=vi%7Cen&maxlag=5&ids=" + id;
    }
    public static bool IsAllowedDocumentUrl(string url, string kind)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || u.Port != 443 || u.UserInfo != "" || u.Fragment != "") return false;
        if (kind == "wikidata_discovery") return Enumerable.Range(1, 30).Any(n => url == DiscoveryUrl(n));
        if (kind != "wikidata_json" || !url.Contains("&ids=", StringComparison.Ordinal)) return false;
        var id = url[(url.LastIndexOf("&ids=", StringComparison.Ordinal) + 5)..];
        return IsQid(id) && url == EntityUrl(id);
    }

    public async Task<WikidataFetch> Fetch(string url, string kind, CancellationToken ct)
    {
        if (!IsAllowedDocumentUrl(url, kind)) throw new ArgumentException("KG-2 chỉ truy cập hai endpoint Wikidata cố định, không nhận URL/SPARQL tùy ý.");
        var userAgent = config["KnowledgeGraph:Wikidata:UserAgent"];
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent.Length > 300 || !userAgent.Contains("https://", StringComparison.Ordinal))
            throw new InvalidOperationException("Cấu hình User-Agent Wikidata cần tên ứng dụng và URL liên hệ thực.");
        await Gate.WaitAsync(ct);
        var started = DateTime.UtcNow;
        int? responseStatus = null;
        try
        {
            var delay = lastRequestAt.AddMilliseconds(1100) - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, ct);
            started = DateTime.UtcNow; lastRequestAt = started;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(25));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!request.Headers.UserAgent.TryParseAdd(userAgent)) throw new InvalidOperationException("User-Agent Wikidata không đúng định dạng.");
            request.Headers.Accept.ParseAdd(kind == "wikidata_discovery" ? "application/sparql-results+json" : "application/json");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            var code = (int)response.StatusCode;
            responseStatus = code;
            DateTime? retryAt = response.Headers.RetryAfter?.Date?.UtcDateTime ?? (response.Headers.RetryAfter?.Delta is TimeSpan delta ? DateTime.UtcNow.Add(delta) : null);
            if (!response.IsSuccessStatusCode)
                return new(url, started, DateTime.UtcNow, code, null, 0, code == 429 ? "rate_limited" : "http_" + code,
                    code is 429 or 408 || code >= 500, retryAt);
            var media = response.Content.Headers.ContentType?.MediaType;
            if (media is not ("application/json" or "application/sparql-results+json"))
                return new(url, started, DateTime.UtcNow, code, null, 0, "unexpected_content_type", false, null);
            if (response.Content.Headers.ContentLength > MaxBytes)
                return new(url, started, DateTime.UtcNow, code, null, 0, "response_too_large", false, null);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var body = new MemoryStream(); var buffer = new byte[8192]; int read;
            while ((read = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (body.Length + read > MaxBytes) return new(url, started, DateTime.UtcNow, code, null, (int)body.Length, "response_too_large", false, null);
                body.Write(buffer, 0, read);
            }
            var text = new UTF8Encoding(false, true).GetString(body.ToArray());
            using var json = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64 });
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                return new(url, started, DateTime.UtcNow, code, null, (int)body.Length, "invalid_json_shape", false, null);
            if (json.RootElement.TryGetProperty("error", out var error))
            {
                var maxlag = error.TryGetProperty("code", out var errorCode) && errorCode.GetString() == "maxlag";
                return new(url, started, DateTime.UtcNow, code, null, (int)body.Length, maxlag ? "maxlag" : "wikidata_api_error", maxlag,
                    maxlag ? retryAt ?? DateTime.UtcNow.AddSeconds(30) : null);
            }
            return new(url, started, DateTime.UtcNow, code, text, (int)body.Length, null, false, null);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(url, started, DateTime.UtcNow, null, null, 0, "fetch_timeout", true, null); }
        catch (HttpRequestException) { return new(url, started, DateTime.UtcNow, null, null, 0, "network_error", true, null); }
        catch (JsonException) { return new(url, started, DateTime.UtcNow, responseStatus, null, 0, "invalid_json", false, null); }
        catch (DecoderFallbackException) { return new(url, started, DateTime.UtcNow, responseStatus, null, 0, "invalid_utf8", false, null); }
        finally { Gate.Release(); }
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
            return b[0] is not (0 or 10 or 127) && b[0] < 224 && !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
                !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
                !(b[0] == 192 && (b[1] is 0 or 168 || b[1] == 2)) && !(b[0] == 198 && (b[1] is 18 or 19 || b[1] == 51 && b[2] == 100)) &&
                !(b[0] == 203 && b[1] == 0 && b[2] == 113);
        return address.AddressFamily == AddressFamily.InterNetworkV6 && (b[0] & 0xe0) == 0x20 &&
            !(b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8);
    }

    public static HttpMessageHandler CreateHandler() => new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectCallback = async (context, ct) => {
            if (context.DnsEndPoint.Port != 443 || context.DnsEndPoint.Host is not ("www.wikidata.org" or "query.wikidata.org"))
                throw new HttpRequestException("Endpoint is not allowed.");
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || addresses.Any(a => !IsPublicAddress(a))) throw new HttpRequestException("Non-public source address is blocked.");
            foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(new IPEndPoint(address, 443), ct); return new NetworkStream(socket, ownsSocket: true); }
                catch (SocketException) { socket.Dispose(); }
                catch { socket.Dispose(); throw; }
            }
            throw new HttpRequestException("Cannot connect to source.");
        }
    };
}
