using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Services;

internal static class GooglePlacesChecks
{
    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        public string Body = "{}";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Sent = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (request.RequestUri!.Host != "places.googleapis.com" || request.Method != HttpMethod.Post ||
                request.RequestUri.Query.Contains("key") || !request.Headers.Contains("X-Goog-Api-Key")) throw new Exception("Google credentials/request transport incorrect");
            var fields = string.Join(",", request.Headers.GetValues("X-Goog-FieldMask"));
            if (fields.Contains("*") || fields.Contains("rating") || fields.Contains("openingHours")) throw new Exception("Unexpected expensive Google fields");
            Sent = await request.Content!.ReadAsStringAsync(ct);
            return new(Status) { Content = new StringContent(Body) };
        }
    }
    private sealed class Factory(Handler handler) : IHttpClientFactory
    { public HttpClient CreateClient(string name) => new(handler, false); }
    public static async Task RunAsync()
    {
        var handler = new Handler();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleMaps:ApiKey"] = "test-only-secret", ["GoogleMaps:SearchDailyLimit"] = "3" }).Build();
        var service = new GooglePlacesService(new Factory(handler), config);
        handler.Body = """{"places":[{"id":"ChIJ_TestHotel","displayName":{"text":"Khách sạn thử"},"formattedAddress":"2c Đường 3/4, Đà Lạt","location":{"latitude":11.94,"longitude":108.43},"attributions":[{"provider":"Example","providerUri":"https://example.org"}]},{"id":"ChIJ_OtherCity","displayName":{"text":"Other city"},"location":{"latitude":10,"longitude":106}}]}""";
        var results = await service.Search("2c Đường 3/4, Đà Lạt", true, default);
        if (results.Count != 1 || results[0].Id != "ChIJ_TestHotel" || results[0].Attributions.Count != 1 ||
            !results[0].MapsUrl.Contains("query_place_id=ChIJ_TestHotel")) throw new Exception("Google mapping, bounds, attribution or identity lost");
        using var payload = JsonDocument.Parse(handler.Sent);
        if (payload.RootElement.GetProperty("languageCode").GetString() != "vi" || payload.RootElement.GetProperty("pageSize").GetInt32() != 5)
            throw new Exception("Google search must be bounded and localized");
        await service.Search("2c Đường 3/4, Đà Lạt", true, default);
        if (handler.Calls != 2) throw new Exception("Google Places content must not use the OSM cache");
        handler.Status = HttpStatusCode.Forbidden; handler.Body = "provider-secret-error";
        try { await service.Search("test query", false, default); throw new Exception("Forbidden accepted"); }
        catch (HttpRequestException e) { if (e.Message.Contains("secret")) throw new Exception("Provider error exposed"); }
        try { await service.Search("test query", false, default); throw new Exception("Daily cap ignored"); }
        catch (InvalidOperationException) { }
        if (handler.Calls != 3) throw new Exception("Over-budget request sent");
        var missing = new GooglePlacesService(new Factory(handler), new ConfigurationBuilder().Build());
        try { await missing.Search("test query", false, default); throw new Exception("Missing key accepted"); }
        catch (InvalidOperationException) { }
        if (handler.Calls != 3 || missing.Configured || GooglePlacesService.ValidId("javascript:alert(1)")) throw new Exception("Missing key / ID validation failed");
        if (!Attribute.IsDefined(typeof(TravelPlannerAPI.Controllers.PlacesController), typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)))
            throw new Exception("Google searches must require authentication");
        Console.WriteLine("PASS: Google Places localization, bounds, field mask, IDs, attribution, no content cache, missing key, sanitized errors and request cap.");
    }
}
