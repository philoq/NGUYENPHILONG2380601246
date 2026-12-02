namespace TravelPlannerAPI.DTOs;

public class CatalogDraft
{
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string City { get; set; } = "Đà Lạt";
    public string Kind { get; set; } = "attraction";
    public string? AttractionType { get; set; }
    public string Area { get; set; } = "";
    public int? SuggestedMinutes { get; set; }
    public string? HouseNumber { get; set; }
    public string? Street { get; set; }
    public string[] Aliases { get; set; } = Array.Empty<string>();
    public string SourceUrl { get; set; } = "";
    public DateOnly? SourceReviewedOn { get; set; }
    public string VerificationScope { get; set; } = "name_only";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? AccessLatitude { get; set; }
    public double? AccessLongitude { get; set; }
    public string? AccessSourceUrl { get; set; }
    public DateOnly? AccessReviewedOn { get; set; }
    public string? AccessVehicle { get; set; }
    public string? SeedKey { get; set; }
}
public record CatalogReviewRequest(string Revision, string Action, string Note);
public record CatalogUpdateRequest(string Revision, CatalogDraft Draft,Guid? AddressProposalRunId=null,bool SourceConfirmed=false,bool BranchConfirmed=false);
public record CatalogImportRequest(List<CatalogDraft> Items, bool Commit = false);
public record CatalogCsvRequest(string Content, bool Commit = false);
public record CatalogProposalRequest(CatalogDraft Draft, int? EntryId = null);
public record CatalogProposalReview(string Action, string Note);
public record CatalogSearchResult(int LocationId, int CatalogId, string Name, string Address, string City, string Kind,
    double? Latitude, double? Longitude, string SourceUrl, DateOnly? SourceReviewedOn, string VerificationScope,
    string CoordinateStatus, string MatchType, string Provider = "local",
    TravelPlannerAPI.KnowledgeGraph.ApprovedPlaceProof[]? SupplementalProofs = null);
