using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public class LocationCatalogEntry
{
    public int Id { get; set; }
    public int LocationId { get; set; }
    public string? SeedKey { get; set; }
    public string City { get; set; } = "";
    public string CityKey { get; set; } = "";
    public string Kind { get; set; } = "attraction";
    [System.ComponentModel.DataAnnotations.MaxLength(32)]
    public string? AttractionType { get; set; }
    public string Area { get; set; } = "";
    public int? SuggestedMinutes { get; set; }
    public string? HouseNumber { get; set; }
    public string? Street { get; set; }
    public string SearchText { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    public string Status { get; set; } = "pending";
    public bool IsActive { get; set; } = true;
    public string SourceUrl { get; set; } = "";
    public string VerificationScope { get; set; } = "name_only";
    public DateOnly? SourceReviewedOn { get; set; }
    public string CoordinateStatus { get; set; } = "unverified";
    public double? AccessLatitude { get; set; }
    public double? AccessLongitude { get; set; }
    public string? AccessSourceUrl { get; set; }
    public DateOnly? AccessReviewedOn { get; set; }
    public string? AccessVehicle { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string Revision { get; set; } = Guid.NewGuid().ToString("N");
    public Location Location { get; set; } = null!;
    public List<LocationCatalogAlias> Aliases { get; set; } = new();
}

public class LocationCatalogAlias
{
    public int Id { get; set; }
    public int EntryId { get; set; }
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    [JsonIgnore] public LocationCatalogEntry Entry { get; set; } = null!;
}

public class LocationCatalogProposal
{
    public int Id { get; set; }
    public int SubmittedBy { get; set; }
    public int? EntryId { get; set; }
    public string Payload { get; set; } = "";
    public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; }
    public int? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}

public class LocationCatalogAudit
{
    public int Id { get; set; }
    public int? EntryId { get; set; }
    public int ActorId { get; set; }
    public string Action { get; set; } = "";
    public string? Before { get; set; }
    public string? After { get; set; }
    public DateTime CreatedAt { get; set; }
}
