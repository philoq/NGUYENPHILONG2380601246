using System.Text.Json;
namespace TravelPlannerAPI.DTOs;
public sealed record ModelRankingTrace(string Version,string Provider,string? Model,string Outcome,string? PromptHash,string? SchemaHash,
    int[] AllowedIds,int[]? ReturnedIds,int MaxTokens=512,int TimeoutSeconds=20,string? ModelConfigHash=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? FailureCode=null);
public sealed record PlanSnapshotPayload(string Version,Guid Id,string Stage,Guid? ParentId,DateTimeOffset CapturedAt,
    JsonElement Input,string InputHash,string ScheduleHash,string ActivityHash,JsonElement Activities,JsonElement? Candidates,
    ModelRankingTrace? Model,JsonElement? Estimate,JsonElement? Verifier,string[] Decisions,string[] Limitations,
    JsonElement? ApprovedFieldUse = null);
public sealed record PlanSnapshotEnvelope(int OwnerId,DateTimeOffset ExpiresAt,PlanSnapshotPayload Snapshot);
public sealed record PlanSnapshotPreview(Guid Id,string Version,DateTimeOffset CapturedAt,string Stage,string InputHash,string ScheduleHash);
