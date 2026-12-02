namespace TravelPlannerAPI.DTOs;

public record PlannerCandidateEvidence(Guid AssertionId,string Predicate,Guid EvidenceId,Guid DocumentVersionId,
    string ContentHash,string SourceUrl,string PolicyVersion,bool ModelAllowed);
public record PlannerDecisionStep(int DayNumber,string Stage,string Code,string Reason);
public record PlannerSchedulerObservation(string PlaceKey,string Name,PlannerDecisionStep Step);
public record PlannerPoolPlace(string PlaceKey, string Name, string? HoldReason);
public record PlannerKnowledgeCandidate(int CatalogId,int LocationId,Guid? EntityId,string Name,string Kind,string Cluster,
    bool HasCoordinates,bool IdentityRisk,bool ModelEligible,int Score,string Revision,string[] Reasons,PlannerCandidateEvidence[] Evidence,bool OperationRisk=false,
    int? CandidateRank=null,int? ModelRank=null,string? Decision=null,string? DecisionReason=null,PlannerDecisionStep[]? SchedulerSteps=null);
public record PlannerKnowledgeSelection(string Version,string Status,string SelectionMethod,DateTimeOffset RetrievedAt,
    string CandidateHash,int CandidateCount,PlannerKnowledgeCandidate[] Candidates,int[] SelectedCatalogIds,string[] Notes);
