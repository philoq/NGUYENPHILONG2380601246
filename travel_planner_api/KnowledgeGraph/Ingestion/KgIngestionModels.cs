namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgIngestionJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceId { get; set; }
    public Guid PolicyId { get; set; }
    public Guid ImportRunId { get; set; }
    public int RequestedBy { get; set; }
    public string ScopeCode { get; set; } = "dalat-tourism-v1";
    public int Limit { get; set; } = 30;
    public string ParserVersion { get; set; } = WikidataParser.Version;
    public string Status { get; set; } = "queued";
    public string? ManifestJson { get; set; }
    public Guid? DiscoveryVersionId { get; set; }
    public string? LastErrorCode { get; set; }
    public int DiscoveryAttempts { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }
    public string? LeaseToken { get; set; }
    public string Revision { get; set; } = Guid.NewGuid().ToString("N");
}

public sealed class KgIngestionItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    public string ExternalId { get; set; } = "";
    public int Sequence { get; set; }
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public string? ErrorCode { get; set; }
    public Guid? CandidateId { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public sealed class KgFetchAttempt
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JobId { get; set; }
    public string RequestKey { get; set; } = "";
    public string RequestUrl { get; set; } = "";
    public int? HttpStatus { get; set; }
    public string? ErrorCode { get; set; }
    public int BytesReceived { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime CompletedAt { get; set; }
    public DateTime? RetryAfter { get; set; }
    public Guid? DocumentVersionId { get; set; }
}

public sealed class KgExtractionRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentVersionId { get; set; }
    public string ExternalId { get; set; } = "";
    public string SourceRevision { get; set; } = "";
    public string ParserVersion { get; set; } = "";
    public string SchemaVersion { get; set; } = "wikidata-place-stage-v1";
    public string Method { get; set; } = "structured_parser";
    public DateTime ExtractedAt { get; set; }
    public string DiagnosticsJson { get; set; } = "[]";
}

public sealed class KgStagedEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceId { get; set; }
    public Guid DocumentVersionId { get; set; }
    public Guid ExtractionRunId { get; set; }
    public string ExternalId { get; set; } = "";
    public string SourceRevision { get; set; } = "";
    public string ParserVersion { get; set; } = "";
    public string Label { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string DiagnosticsJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; }
}

public sealed class KgStagedFact
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CandidateId { get; set; }
    public Guid EvidenceId { get; set; }
    public string FieldCode { get; set; } = "";
    public string? Language { get; set; }
    public string ValueJson { get; set; } = "{}";
    public string ValueHash { get; set; } = "";
    public string Status { get; set; } = "pending";
    public string DiagnosticsJson { get; set; } = "[]";
}
