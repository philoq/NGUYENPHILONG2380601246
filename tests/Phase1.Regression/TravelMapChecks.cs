using System.Net;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.Services;

internal static class TravelMapChecks
{
    private sealed class Handler : HttpMessageHandler
    {
        public int Calls;
        public string Body = "";
        public string Url = "";
        public Queue<string> Responses = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++; Url = request.RequestUri!.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Responses.Count > 0 ? Responses.Dequeue() : Body) });
        }
    }
    private sealed class Factory(Handler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
    public static async Task RunAsync()
    {
        var handler = new Handler();
        using var maps = new TravelMapService(new Factory(handler), new ConfigurationBuilder().Build());
        handler.Body = """{"features":[{"properties":{"name":"Test hotel","street":"Test street","city":"Đà Lạt","osm_type":"N","osm_id":123},"geometry":{"coordinates":[108.4,11.9]}}]}""";
        var found = await maps.Search("Test hotel Đà Lạt", default);
        if (found.Count != 1 || found[0].Latitude != 11.9 || found[0].Longitude != 108.4 || found[0].OsmType != "node")
            throw new Exception("Geocoder coordinate/order mapping incorrect");
        await maps.Search("Test hotel Đà Lạt", default);
        if (handler.Calls != 1) throw new Exception("Map lookup cache missing");
        handler.Body = """{"code":"Ok","data_version":"2026-10-18T00:00:00Z","waypoints":[{"distance":5},{"distance":8}],"routes":[{"duration":601,"distance":5300}]}""";
        var request = new MapRouteRequest(11.9, 108.4, 11.95, 108.45, 20);
        var route = await maps.Route(request, default);
        if (route.Kilometers != 5.3 || route.DrivingMinutes != 11 || route.RecommendedMinutes != 24 || route.Fits)
            throw new Exception("Route budget must ceil duration and include disclosed buffer");
        if (!handler.Url.Contains("108.4,11.9;108.45,11.95")) throw new Exception("OSRM coordinates reversed");
        var enough = await maps.Route(request with { AvailableMinutes = 24 }, default);
        if (!enough.Fits || handler.Calls != 2) throw new Exception("Cached route must re-evaluate available time");
        try { await maps.Route(request with { FromLatitude = 100 }, default); throw new Exception("Invalid coordinates accepted"); }
        catch (ArgumentException) { }
        handler.Body = """{"elements":[{"tags":{"opening_hours":"Mo-Fr 08:00-17:00"}}]}""";
        var hours = System.Text.Json.JsonSerializer.Serialize(await maps.Hours("node", 123, default));
        if (!hours.Contains("Mo-Fr 08:00-17:00")) throw new Exception("Hours must retain source expression");
        handler.Body = """{"elements":[{"tags":{}}]}""";
        var unknown = System.Text.Json.JsonSerializer.Serialize(await maps.Hours("node", 124, default));
        if (!unknown.Contains("\"OpeningHours\":null")) throw new Exception("Absent hours must stay unknown");
        handler.Body = """{"code":"NoRoute","routes":[]}""";
        var missing = await maps.Route(request with { ToLatitude = 12 }, default);
        if (missing.Evidence.Status != "no_route" || missing.Fits || missing.RecommendedMinutes != null)
            throw new Exception("Missing route must retain explicit status and no invented duration");
        if (!Attribute.IsDefined(typeof(TravelPlannerAPI.Controllers.TravelMapsController), typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute)))
            throw new Exception("Map endpoints must require login");
        handler.Body = """{"code":"Ok","durations":[[0,600],[null,0]],"distances":[[0,5300],[null,0]],"sources":[{"distance":0},{"distance":0}],"destinations":[{"distance":0},{"distance":250}]}""";
        var matrix = await maps.Matrix(new[] { new MapPlace("A", "", 11.9, 108.4, "node", 1), new MapPlace("B", "", 11.95, 108.45, "node", 2) }, default);
        if (matrix[0, 1] != null || matrix[1, 0] != null || matrix[0, 0] != 0)
            throw new Exception("Unreachable or distant road snapping must not become verified travel time");
        if (route.Evidence.BufferMinutes != 13 || route.Evidence.DataVersion != "2026-10-18T00:00:00Z" || route.Evidence.FromSnapMeters != 5)
            throw new Exception("Route provenance and separate buffer lost");
        var now = DateTime.UtcNow;
        if (RouteEvidence.Evaluate(10, 10000, 0, 0, null, now).Status != "fallback" ||
            RouteEvidence.Evaluate(600, 5000, 201, 0, null, now).Status != "fallback" ||
            RouteEvidence.Evaluate(600, 5000, null, 0, null, now).Status != "fallback")
            throw new Exception("Implausible speed or missing/distant snapping must be rejected");
        handler.Body = """{"code":"Ok","durations":[[0]],"sources":[],"destinations":[]}""";
        var broken = await maps.DetailedMatrix(new[] { new MapPlace("C", "", 11.91, 108.4, "node", 3), new MapPlace("D", "", 11.96, 108.45, "node", 4) }, default);
        if (broken[0, 1].Status != "fallback") throw new Exception("Malformed matrix must not crash or become a route");
        handler.Body = """{"code":"Ok","routes":[{"duration":601,"distance":5300}],"waypoints":[{"distance":5},{"distance":201}]}""";
        var badSnap = await maps.Route(request with { ToLatitude = 11.96 }, default);
        if (badSnap.Evidence.Status != "fallback" || badSnap.Fits || badSnap.DrivingMinutes != null)
            throw new Exception("Manual route must apply the same snap rejection as the matrix");
        handler.Body = """{"code":"Ok","durations":[[0],[300,0]],"distances":[[0,300],[300,0]],"sources":[{"distance":0},{"distance":0}],"destinations":[{"distance":0},{"distance":0}]}""";
        var brokenRow = await maps.DetailedMatrix(new[] { new MapPlace("E", "", 11.92, 108.4, "node", 5), new MapPlace("F", "", 11.97, 108.45, "node", 6) }, default);
        if (brokenRow[0, 1].Status != "fallback") throw new Exception("Malformed rows must not be mistaken for unreachable routes");
        handler.Body = """{"code":"NoRoute"}""";
        var automatic = new AutomaticDalatRoutes(maps, new ConfigurationBuilder().Build());
        var fallback = await automatic.Prepare(new TravelPlannerAPI.DTOs.AiItineraryRequest { NumberOfDays = 3, Transport = "taxi", Accommodation = "Test hotel, Đà Lạt" });
        if (fallback == null || fallback.Minutes.Count != 0 || fallback.Warnings.Count == 0)
            throw new Exception("Unavailable provider must yield a labeled automatic-planner fallback");
        if (fallback.Warnings.Any(w => w.Contains("Google Places"))) throw new Exception("Local mode must not instruct users to configure or choose Google");
        handler.Body = """{"features":[{"properties":{"name":"Wrong city","osm_type":"N","osm_id":10},"geometry":{"coordinates":[105.9,10.2]}},{"properties":{"name":"Hotel","housenumber":"14/2","street":"Ba Tháng Tư","osm_type":"N","osm_id":11},"geometry":{"coordinates":[108.43,11.94]}}]}""";
        var local = await maps.Search("Hotel Đà Lạt", default, dalatOnly: true);
        if (local.Count != 1 || local[0].HouseNumber != "14/2" || !handler.Url.Contains("bbox="))
            throw new Exception("Regional search must send bounds, filter distant results and retain structured address");
        var addressHandler = new Handler();
        using var addressMaps = new TravelMapService(new Factory(addressHandler), new ConfigurationBuilder().Build());
        addressHandler.Responses.Enqueue("""{"features":[{"properties":{"name":"Cuong - Thien Huong","housenumber":"2c","street":"Bùi Thị Xuân","osm_type":"N","osm_id":1},"geometry":{"coordinates":[108.43,11.94]}},{"properties":{"name":"Hẻm 14 Đường 3 Tháng 4","street":"Ba Tháng Tư","osm_type":"W","osm_id":2},"geometry":{"coordinates":[108.43,11.94]}}]}""");
        addressHandler.Responses.Enqueue("""{"features":[{"properties":{"name":"Matched hotel","housenumber":"2C","street":"Ba Tháng Tư","osm_type":"N","osm_id":3},"geometry":{"coordinates":[108.43,11.94]}}]}""");
        var addressResults = await addressMaps.Search("2c Đường 3/4, Xuân Hương - Đà Lạt, Lâm Đồng, Việt Nam", default, true);
        if (addressResults.Count != 1 || addressResults[0].OsmId != 3 || addressHandler.Calls != 2 ||
            !Uri.UnescapeDataString(addressHandler.Url).Contains("3 Tháng 4"))
            throw new Exception("Address search must retry compact query and never return the same house number on another street");
        addressHandler.Body = """{"features":[{"properties":{"name":"Ana Mandara Villas Dalat","housenumber":"2","street":"Lê Lai","osm_type":"N","osm_id":4},"geometry":{"coordinates":[108.43,11.94]}},{"properties":{"name":"Lê Quý Đôn","street":"Lê Quý Đôn","osm_type":"W","osm_id":5},"geometry":{"coordinates":[108.43,11.94]}}]}""";
        var missingAddress = await addressMaps.Search("2 Lê Quý Đôn, Cam Ly - Đà Lạt, Lâm Đồng, Việt Nam", default, true);
        if (missingAddress.Count != 0) throw new Exception("Missing exact address must not return a street or different street's number 2");
        var station = new MapPlace("Ga Đà Lạt", "", 11.94, 108.43, "node", 8);
        if (!PlaceSearchPolicy.Matches("Ga Đà Lạt", station) || PlaceSearchPolicy.Matches("Cafe Tùng", station))
            throw new Exception("Name filtering must retain station and exclude unrelated places");
        Console.WriteLine("PASS: Map geocoding, coordinate order, caching, route budget, unknown hours, no-route handling and authorization.");
    }
}
