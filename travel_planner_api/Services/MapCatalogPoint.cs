namespace TravelPlannerAPI.Services;

public sealed record MapCatalogPoint(string Id, string Name, double Latitude, double Longitude,
    string OsmType, long OsmId, string CoordinateKind, string SourceUrl, string ReviewedOn,
    string AccessStatus, double? AccessLatitude, double? AccessLongitude, string? AccessSourceUrl,
    string? AccessReviewedOn, string? AccessVehicle)
{
    public bool HasVerifiedCarAccess => AccessStatus == "verified" && AccessVehicle == "car" &&
        AccessLatitude is >= -90 and <= 90 && AccessLongitude is >= -180 and <= 180 &&
        Uri.TryCreate(AccessSourceUrl, UriKind.Absolute, out var source) && source.Scheme == "https" &&
        DateOnly.TryParseExact(AccessReviewedOn, "yyyy-MM-dd", out _);

    // A centroid is a display location, never a vehicle access point.
    public bool CanRoute => HasVerifiedCarAccess || CoordinateKind == "poi" || CoordinateKind == "viewpoint";
    public MapPlace DisplayPoint => new(Name, "Đà Lạt", Latitude, Longitude, OsmType, OsmId);
    public MapPlace RoutingPoint => HasVerifiedCarAccess
        ? DisplayPoint with { Latitude = AccessLatitude!.Value, Longitude = AccessLongitude!.Value }
        : DisplayPoint;
}
