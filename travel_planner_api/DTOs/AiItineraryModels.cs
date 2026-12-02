using System.Collections.Generic;

namespace TravelPlannerAPI.DTOs
{
    public class AiItineraryRequest
    {
        public string Destination { get; set; } = string.Empty;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? ProvinceCode { get; set; }
        public System.DateOnly? StartDate { get; set; }
        public int NumberOfDays { get; set; }
        public int NumberOfPeople { get; set; } = 1;
        public decimal? Budget { get; set; }
        public string? Preferences { get; set; } // e.g., "Nature, Historical, Food"
        public string Transport { get; set; } = "taxi";
        public string Pace { get; set; } = "balanced";
        public string ArrivalTime { get; set; } = "06:00";
        public string DepartureTime { get; set; } = "21:00";
        public string StayArea { get; set; } = "center";
        public string? Accommodation { get; set; }
        public string? ArrivalPlace { get; set; }
        public string? DeparturePlace { get; set; }
        public int? AccommodationCatalogId { get; set; }
        public int? ArrivalCatalogId { get; set; }
        public int? DepartureCatalogId { get; set; }
        public string? AccommodationGooglePlaceId { get; set; }
        public string? ArrivalGooglePlaceId { get; set; }
        public string? DepartureGooglePlaceId { get; set; }
        public string? CheckInTime { get; set; }
        public string? CheckOutTime { get; set; }
        public int? ReplanFromTripId { get; set; }
        public bool? CanStoreLuggage { get; set; }
        public int? NumberOfRooms { get; set; } // Legacy input only; lodging costs are excluded from the budget.
    }

    public class AiItineraryResponse
    {
        // Server runtime only: never deserialize client-supplied explanations as scheduler evidence.
        [System.Text.Json.Serialization.JsonIgnore]
        public List<PlannerSchedulerObservation> SchedulerObservations { get; } = new();
        [System.Text.Json.Serialization.JsonIgnore]
        public HashSet<int> SelectionHeldCatalogIds { get; } = new();
        [System.Text.Json.Serialization.JsonIgnore]
        public PlannerPoolPlace[] PlannerPool { get; internal set; } = [];
        [System.Text.Json.Serialization.JsonIgnore]
        public int[] RetrievedCatalogIds { get; internal set; } = [];
        public string? GenerationReceipt { get; set; }
        public PlanSnapshotPreview? PlanSnapshot { get; set; }
        public PlannerKnowledgeSelection? KnowledgeSelection { get; set; }
        public AiItineraryRequest? PlanningInput { get; set; }
        public AiKnowledgeSummary? KnowledgeCheck { get; set; }
        public AiPlaceValidationSummary? PlaceValidation { get; set; }
        public List<GooglePlaceReference> GooglePlaceReferences { get; set; } = new();
        public List<AiPlanningPlace> SelectedPlaces { get; set; } = new();
        public AiTripEstimate? Estimation { get; set; }
        public string Title { get; set; } = string.Empty;
        public string? PlanningMethod { get; set; }
        public List<string> Warnings { get; set; } = new();
        public List<AiUnscheduledSuggestion> UnscheduledSuggestions { get; set; } = new();
        public bool RequiresPlaceReview { get; set; }
        public decimal? EstimatedActivityTotal { get; set; }
        public List<AiItineraryDay> Days { get; set; } = new List<AiItineraryDay>();
    }

    public record AiUnscheduledSuggestion(int DayNumber, AiItineraryDestination Place, string Reason);
    public record GooglePlaceReference(string Role, string PlaceId, string Url);
    public record AiPlanningPlace(string Role, int CatalogId, int LocationId, string Name, string Address,
        double? Latitude, double? Longitude, string CoordinateBasis, string SourceUrl, string Revision,
        TravelPlannerAPI.KnowledgeGraph.ApprovedPlaceProof[]? SupplementalProofs = null);
    public record AiPlanningContext(AiItineraryRequest Input, List<AiPlanningPlace> SelectedPlaces, AiTripEstimate? Estimation = null,
        PlannerKnowledgeSelection? KnowledgeSelection = null);

    public class AiItineraryDay
    {
        public int DayNumber { get; set; }
        public decimal? TransportEstimate { get; set; }
        public string? TransportNote { get; set; }
        public List<AiItineraryDestination> Destinations { get; set; } = new List<AiItineraryDestination>();
    }

    public class AiItineraryDestination
    {
        // Resolved from the active approved catalog on the server, never trusted from the client.
        public int? LocationId { get; set; }
        public AiKnowledgeCheck? KnowledgeCheck { get; set; }
        public AiPlaceValidation? PlaceValidation { get; set; }
        public AiPlaceCandidateLookup? PlaceCandidates { get; set; }
        public string? CandidateChoiceReceipt { get; set; }
        public string LocationName { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public string ExpectedArrivalTime { get; set; } = string.Empty; // HH:mm
        public string Notes { get; set; } = string.Empty;
        public decimal? CostEstimation { get; set; }
        public string? PlaceId { get; set; }
        public TravelPlannerAPI.KnowledgeGraph.ApprovedPlaceProof[]? SupplementalProofs { get; set; }
        public string? SourceUrl { get; set; }
        public string? SourceReviewedOn { get; set; }
        public string? ActivityType { get; set; }
        public int? DurationMinutes { get; set; }
        public string? EstimateSlot { get; set; }
        public string? Condition { get; set; }
        public string? AlternativeSuggestion { get; set; }
        public string? ActivitySummary { get; set; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        [System.ComponentModel.DataAnnotations.StringLength(500)]
        public string? UserNote { get; set; }
        public bool? RouteChecked { get; set; }
        public TravelPlannerAPI.Services.RouteEvidence? RouteEvidence { get; set; }
        public string? AccessStatus { get; set; }
        public bool? OpeningHoursChecked { get; set; }
    }
    public class AiSaveRequest
    {
        public System.Guid? SaveRequestId { get; set; }
        public int OwnerId { get; set; }
        public System.DateTime? StartDate { get; set; }
        public AiItineraryResponse GeneratedData { get; set; } = null!;
    }
    public record AiKnowledgeCheck(string Identity,string Hours,string Admission,string Operation,string Price,string Route,
        string[] Messages,int? TransferMinutes=null,decimal? VerifiedBaseCost=null,string[]? Sources=null,TravelPlannerAPI.KnowledgeGraph.KgReferenceHint[]? ReferenceHints=null,
        VerificationEvidence[]? VerificationEvidence=null, AiReferenceVisitWindow? ReferenceVisitWindow=null);
    public sealed record AiReferenceVisitWindow(int StartMinute,int EndMinute);
    public sealed record VerificationEvidence(Guid AssertionId,Guid EvidenceId,Guid DocumentVersionId,string ContentHash,string PolicyVersion);
    public record AiPlaceValidation(string Status, string[] Reasons, int? CatalogId = null, string? SourceUrl = null);
    public record AiPlaceValidationSummary(int Matched, int Unverified, int Conflicts, string RuleVersion = "ai-place-quality-v1");
    public record AiPlaceCandidate(string Name, string Address, string City, double? Latitude, double? Longitude,
        string Provider, string MatchBasis, string SourceUrl, int? CatalogId = null, string VerificationScope = "unverified", string AddressComparison = "unknown");
    public record AiPlaceCandidateLookup(string Status, AiPlaceCandidate[] Items, string Message,
        DateTimeOffset CheckedAt, string RuleVersion = "ai-place-candidates-v1");
    public record AiCandidateChangeRequest(AiItineraryResponse Plan, int DayNumber, int DestinationIndex,
        string Provider, int? CatalogId = null, string? SourceUrl = null);
    public record AiCandidateApplyRequest(Guid PreviewId, AiItineraryResponse Plan);
    public record AiCandidateChangePreview(Guid PreviewId, string BeforeName, string BeforeAddress, double? BeforeLatitude, double? BeforeLongitude,
        AiPlaceCandidate Candidate, bool CanApply, string[] Issues, string[] Warnings,
        AiEstimatedLeg[] Legs, AiMoneyRange? BeforeTotal, AiMoneyRange? AfterTotal, DateTimeOffset ExpiresAt,
        string[]? ScheduleChanges = null);
    public record AiKnowledgeSummary(string Status,string BudgetStatus,int CheckedActivities,int RemovedActivities,
        System.DateTimeOffset CheckedAt,string RuleVersion="kg45-planner-v1");
}
