using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.DTOs;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;

internal static class OllamaChecks
{
    public static async Task RunAsync()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI:Provider"] = "Ollama", ["Ollama:Model"] = "test-model"
        }).Build();
        var handler = new Handler();
        using var client = new HttpClient(handler);
        var service = new GeminiService(client, config);
        handler.Output = JsonSerializer.Serialize(new {
            title = "Đà Nẵng",
            days = new[] { new { dayNumber = 1, destinations = Enumerable.Range(0, 4).Select(i => new {
                locationName = "Điểm " + i, expectedArrivalTime = $"{8 + i * 3:00}:00",
                notes = "Dành khoảng 60 phút khám phá khu vực, thử món ăn địa phương. Di chuyển bằng taxi khoảng 15 phút từ điểm trước, thời gian chỉ là ước tính. Kiểm tra giá trước khi sử dụng dịch vụ."
            }).ToArray() } }
        });
        var result = await service.GenerateItineraryAsync(new AiItineraryRequest { Destination = "Đà Nẵng", NumberOfDays = 1 });
        if (result?.Title != "Đà Nẵng" || handler.Format != "schema") throw new Exception("Ollama itinerary failed");
        var valid = handler.Output;
        await using (var db = new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options))
        {
            var verifiedReference = new Location { Name = "Reference Beach", Address = "Đà Nẵng", Description = "PRIVATE_UNVERIFIED_DESCRIPTION" };
            db.Locations.Add(verifiedReference);
            db.LocationCatalogEntries.Add(new LocationCatalogEntry { Location = verifiedReference, Status = "approved", IsActive = true, CityKey = "danang" });
            db.Locations.Add(new Location { Name = "Unreviewed Beach", Address = "Đà Nẵng" });
            db.Locations.Add(new Location { Name = "Unrelated Place", Address = "Hà Nội" });
            await db.SaveChangesAsync();
            var groundedService = new AiItineraryService(db, service);
            await groundedService.GenerateItineraryAsync(new AiItineraryRequest { Destination = "Đà Nẵng", NumberOfDays = 1 });
            if (!handler.Prompt.Contains("Reference Beach") || handler.Prompt.Contains("Unrelated Place") || handler.Prompt.Contains("Unreviewed Beach") || handler.Prompt.Contains("PRIVATE_UNVERIFIED_DESCRIPTION"))
                throw new Exception("Location retrieval must be relevant and exclude unverified descriptions");
            Console.WriteLine("PASS: AI retrieves matching location names/addresses without unrelated places or descriptions.");
        }
        using (var cache = new AiGenerationCache())
        {
            var cachedService = new GeminiService(client, config, cache);
            var cacheRequest = new AiItineraryRequest { Destination = "Đà Nẵng", NumberOfDays = 1 };
            var count = handler.Calls;
            var first = await cachedService.GenerateItineraryAsync(cacheRequest, "reference A");
            first!.Title = "Changed by caller";
            var second = await cachedService.GenerateItineraryAsync(cacheRequest, "reference A");
            if (handler.Calls != count + 1 || second!.Title == first.Title) throw new Exception("Cache must avoid inference and return independent objects");
            await cachedService.GenerateItineraryAsync(cacheRequest, "reference B");
            if (handler.Calls != count + 2) throw new Exception("Changed location context must invalidate cache");
            Console.WriteLine("PASS: AI cache avoids repeated inference, isolates objects and refreshes changed location references.");
        }
        handler.Outputs.Enqueue("{\"days\":[]}");
        handler.Outputs.Enqueue(valid);
        var before = handler.Calls;
        var repaired = await service.GenerateItineraryAsync(new AiItineraryRequest { NumberOfDays = 1 });
        if (repaired?.Days.Count != 1 || handler.Calls != before + 2) throw new Exception("Invalid day count was not retried");
        handler.Output = valid.Replace("\"dayNumber\":1", "\"dayNumber\":2");
        before = handler.Calls;
        try { await service.GenerateItineraryAsync(new AiItineraryRequest { NumberOfDays = 1 }); throw new Exception("Invalid day order accepted"); }
        catch (HttpRequestException) { }
        if (handler.Calls != before + 2) throw new Exception("Retry must be bounded");
        // Use the serializer so Unicode escaping cannot hide the short-note fixture.
        var sparse = System.Text.Json.Nodes.JsonNode.Parse(valid)!;
        sparse["days"]![0]!["destinations"]![0]!["notes"] = "Tham quan";
        handler.Outputs.Enqueue(sparse.ToJsonString());
        handler.Outputs.Enqueue(valid);
        before = handler.Calls;
        await service.GenerateItineraryAsync(new AiItineraryRequest { NumberOfDays = 1 });
        if (handler.Calls != before + 2) throw new Exception("Sparse content must be regenerated");
        handler.Output = "Xin chào";
        var ollama = new OllamaService(client, config);
        if (await ollama.GenerateAsync("Chào", json: false) != "Xin chào" || handler.Format != "") throw new Exception("Ollama chat failed");
        handler.Output = "{\"days\":[]}";
        if (await service.OptimizeItineraryAsync("{}", "{}") != handler.Output) throw new Exception("Ollama optimize failed");
        handler.Output = "invalid json";
        try { await service.GenerateItineraryAsync(new AiItineraryRequest()); throw new Exception("Invalid JSON accepted"); }
        catch (HttpRequestException) { }
        handler.Status = HttpStatusCode.NotFound;
        try { await ollama.GenerateAsync("Chào", json: false); throw new Exception("Missing model accepted"); }
        catch (HttpRequestException ex) when (ex.Message.Contains("model")) { }
        Console.WriteLine("PASS: Ollama itinerary, chat, optimization, malformed JSON and missing model checks.");
    }

    private sealed class Handler : HttpMessageHandler
    {
        public string Output = "";
        public Queue<string> Outputs = new();
        public int Calls;
        public string? Format;
        public string Prompt = "";
        public HttpStatusCode Status = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri != "http://127.0.0.1:11434/api/generate") throw new Exception("Unexpected provider URL");
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Prompt = body.RootElement.GetProperty("prompt").GetString()!;
            if (body.RootElement.GetProperty("model").GetString() != "test-model" || body.RootElement.GetProperty("stream").GetBoolean())
                throw new Exception("Incorrect Ollama payload");
            if (body.RootElement.GetProperty("keep_alive").GetString() != "30m") throw new Exception("Model retention not configured");
                        var format = body.RootElement.GetProperty("format");
            Format = format.ValueKind == JsonValueKind.Object ? "schema" : format.GetString();
            if (Format == "schema")
            {
                var days = format.GetProperty("properties").GetProperty("days");
                if (days.GetProperty("minItems").GetInt32() != days.GetProperty("maxItems").GetInt32())
                    throw new Exception("Day count is not constrained");
            }
            Calls++;
            var output = Outputs.Count > 0 ? Outputs.Dequeue() : Output;
            return new HttpResponseMessage(Status) { Content = new StringContent(JsonSerializer.Serialize(new { response = output, done = true }), Encoding.UTF8, "application/json") };
        }
    }
}
