using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgOpeningHoursDiscovery(TravelPlannerDbContext db, HttpClient http, IConfiguration config)
{
    public const string Prefix = "KnowledgeGraph:OpeningHoursDiscovery";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Regex TimeRange = new(@"(?<!\d)([01]\d|2[0-3]):([0-5]\d)\s*(?:–|—|-|đến)\s*([01]\d|2[0-3]):([0-5]\d)(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private static readonly Regex Domain = new(@"(?<![\w@-])(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    public sealed record Evidence(string Start, string End, string Summary, string SourceUrl, string SourceTitle,
        string[]? MentionedSources = null, string? CitationStatus = null);

    private static Evidence CheckCitation(Evidence evidence)
    {
        var mentioned = Domain.Matches(evidence.Summary).Select(match => match.Value).ToList();
        if (Regex.IsMatch(evidence.Summary, @"cổng (?:thông tin )?du lịch Lâm Đồng", RegexOptions.IgnoreCase))
            mentioned.Add("visitlamdong.vn");
        var domains = mentioned.Select(NormalizeDomain).Distinct(StringComparer.Ordinal).ToArray();
        var source = new Uri(evidence.SourceUrl).Host;
        if (source.Equals("vertexaisearch.cloud.google.com", StringComparison.OrdinalIgnoreCase))
            source = Domain.Match(evidence.SourceTitle.Trim()).Value;
        source = NormalizeDomain(source);
        var status = domains.Length == 0 ? "not_compared"
            : string.IsNullOrEmpty(source) ? "unknown_host"
            : domains.Any(host => source == host || source.EndsWith("." + host, StringComparison.Ordinal))
                ? "host_matches" : "different_source";
        return evidence with { MentionedSources = domains, CitationStatus = status };
    }

    private static string NormalizeDomain(string domain)
    {
        domain = domain.ToLowerInvariant();
        return domain.StartsWith("www.", StringComparison.Ordinal) ? domain[4..] : domain;
    }
    public sealed class Row
    {
        public int CatalogId { get; set; }
        public string Status { get; set; } = "";
        public DateTimeOffset? CheckedAt { get; set; }
        public DateTimeOffset NextAttemptAt { get; set; }
        public string? EvidenceJson { get; set; }
    }

    private int[] PilotIds() => (config.GetSection(Prefix + ":CatalogIds").Get<int[]>() ?? [8, 57])
        .Where(id => id > 0).Distinct().Take(10).ToArray();

    public async Task<int> RunDue(CancellationToken ct)
    {
        var key = config["Gemini:ApiKey"]?.Trim();
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Worker chưa có khóa Gemini.");
        var model = config[Prefix+":Model"] ?? "gemini-2.5-flash";
        var ids = PilotIds();
        var places = await db.LocationCatalogEntries.AsNoTracking()
            .Where(e => ids.Contains(e.Id) && e.IsActive && e.Status == "approved" &&
                (e.AttractionType == "religious_site" || e.AttractionType == "museum_palace" || e.AttractionType == "managed_attraction"))
            .OrderBy(e => e.Id).Select(e => new { e.Id, e.Location.Name, e.City, e.AttractionType }).ToListAsync(ct);
        var processed = 0;
        foreach (var place in places)
        {
            var now = DateTimeOffset.UtcNow;
            var claimed = await db.Database.ExecuteSqlInterpolatedAsync($"""
                SET NOCOUNT OFF;
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                IF NOT EXISTS (SELECT 1 FROM dbo.KgOpeningHoursDiscovery WITH (UPDLOCK,HOLDLOCK) WHERE CatalogId={place.Id})
                BEGIN
                    SET NOCOUNT ON;
                    INSERT dbo.KgOpeningHoursDiscovery (CatalogId,Status,NextAttemptAt) VALUES ({place.Id},'queued',{now});
                    SET NOCOUNT OFF;
                END;
                UPDATE dbo.KgOpeningHoursDiscovery
                SET Status='running', NextAttemptAt={now.AddMinutes(10)}
                WHERE CatalogId={place.Id} AND NextAttemptAt<={now};
                COMMIT;
                """,ct);
            if (claimed != 1) continue;
            string status;
            Evidence[] evidence = [];
            try
            {
                evidence = await Search(place.Name, place.City, place.AttractionType!, model, key, ct);
                status = evidence.Length == 0 ? "no_grounded_hours"
                    : evidence.Select(e => (e.Start, e.End)).Distinct().Count() > 1 ? "conflicting_hours" : "reference_only";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { status = "timeout"; }
            catch (HttpRequestException ex) { status = ex.StatusCode is {} code ? $"http_{(int)code}" : "request_failed"; }
            catch (JsonException) { status = "invalid_response"; }

            var finished = DateTimeOffset.UtcNow;
            var next = status is "reference_only" or "conflicting_hours" or "no_grounded_hours" ? finished.AddDays(1) : finished.AddHours(1);
            var evidenceJson = JsonSerializer.Serialize(evidence,Json);
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.KgOpeningHoursDiscovery SET Status={status}, CheckedAt={finished}, NextAttemptAt={next},
                    EvidenceJson=CASE WHEN {evidence.Length} > 0 OR {status}='no_grounded_hours' THEN {evidenceJson} ELSE EvidenceJson END
                WHERE CatalogId={place.Id} AND Status='running' AND NextAttemptAt={now.AddMinutes(10)}
                """,ct);
            processed++;
        }
        return processed;
    }

    private async Task<Evidence[]> Search(string name, string city, string type, string model, string key, CancellationToken ct)
    {
        var scope = type == "religious_site" ? "giờ đón khách tại khu tham quan của cơ sở tôn giáo"
            : type == "museum_palace" ? "giờ tham quan, ngày nghỉ và giờ nhận khách cuối nếu nguồn nêu"
            : "giờ vào khu tham quan chính, tách khỏi giờ dịch vụ bên trong";
        var prompt = $"Dùng Google Search để tìm {scope}. Đối tượng: {JsonSerializer.Serialize(new { name, city })}. " +
            "Tìm trang của cơ sở hoặc cổng du lịch chính thức. Chỉ ghi khung giờ có nguồn, mỗi nguồn một câu có dạng HH:mm–HH:mm, " +
            "ghi ngày áp dụng nếu nguồn nói rõ. Gắn trích dẫn vào chính câu có giờ. Nếu không có nguồn thì trả lời không rõ. Không chép nguyên văn trang.";
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");
        request.Headers.Add("x-goog-api-key",key);
        var body = new { contents = new[] { new { parts = new[] { new { text = prompt } } } },
            tools = new[] { new { googleSearch = new Dictionary<string,string>() } } };
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(35));
        using var response = await http.SendAsync(request,timeout.Token);
        response.EnsureSuccessStatusCode();
        using var parsed = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return ParseEvidence(parsed.RootElement);
    }

    public static Evidence[] ParseEvidence(JsonElement result)
    {
        static IEnumerable<JsonElement> ArrayOf(JsonElement e,string name) =>
            e.ValueKind==JsonValueKind.Object && e.TryGetProperty(name,out var arr) && arr.ValueKind==JsonValueKind.Array ? arr.EnumerateArray().ToArray() : [];
        static string Text(JsonElement e,string name) =>
            e.ValueKind==JsonValueKind.Object && e.TryGetProperty(name,out var value) && value.ValueKind==JsonValueKind.String ? value.GetString() ?? "" : "";
        var candidate = ArrayOf(result,"candidates").FirstOrDefault();
        if (candidate.ValueKind!=JsonValueKind.Object || !candidate.TryGetProperty("groundingMetadata",out var metadata) ||
            metadata.ValueKind!=JsonValueKind.Object) return [];
        var chunks = ArrayOf(metadata,"groundingChunks").ToArray();
        var evidence = new List<Evidence>();
        foreach (var support in ArrayOf(metadata,"groundingSupports").Take(40))
        {
            if (support.ValueKind!=JsonValueKind.Object || !support.TryGetProperty("segment",out var segment) || segment.ValueKind!=JsonValueKind.Object) continue;
            var summary = Text(segment,"text").Trim();
            if (summary.Length is 0 or >350) continue;
            var ranges = TimeRange.Matches(summary);
            if (ranges.Count!=1) continue;
            var start= $"{ranges[0].Groups[1].Value}:{ranges[0].Groups[2].Value}";
            var end= $"{ranges[0].Groups[3].Value}:{ranges[0].Groups[4].Value}";
            if (string.CompareOrdinal(start,end)>=0) continue;
            foreach (var index in ArrayOf(support,"groundingChunkIndices"))
            {
                if (index.ValueKind!=JsonValueKind.Number || !index.TryGetInt32(out var i) || i<0 || i>=chunks.Length ||
                    chunks[i].ValueKind!=JsonValueKind.Object || !chunks[i].TryGetProperty("web",out var web)) continue;
                var url = Text(web,"uri");
                if (url.Length>2000 || !Uri.TryCreate(url,UriKind.Absolute,out var link) || link.Scheme!="https" || link.UserInfo!="") continue;
                var title = Text(web,"title");
                evidence.Add(new(start,end,summary,link.AbsoluteUri,title[..Math.Min(title.Length,160)]));
            }
        }
        return evidence.DistinctBy(e=>(e.Start,e.End,e.SourceUrl)).Take(8).Select(CheckCitation).ToArray();
    }

    public async Task<object> Read(CancellationToken ct)
    {
        var ids=PilotIds();
        var places=await db.LocationCatalogEntries.AsNoTracking().Where(e=>ids.Contains(e.Id))
            .Select(e=>new { e.Id,e.Location.Name }).ToListAsync(ct);
        var rows=await db.Database.SqlQuery<Row>($"SELECT CatalogId,Status,CheckedAt,NextAttemptAt,EvidenceJson FROM dbo.KgOpeningHoursDiscovery")
            .Where(r=>ids.Contains(r.CatalogId)).ToListAsync(ct);
        return new { Enabled=config.GetValue<bool>(Prefix+":Enabled"), Items=places.OrderBy(p=>p.Id).Select(p=>{
            var row=rows.SingleOrDefault(r=>r.CatalogId==p.Id);
            return new { p.Id,p.Name,Status=row?.Status??"not_started", row?.CheckedAt,row?.NextAttemptAt,
                Evidence=row?.EvidenceJson is string text ? JsonSerializer.Deserialize<Evidence[]>(text,Json)?.Select(CheckCitation).ToArray() : null };
        })};
    }
}
