namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgContractVersion
{
    public string Version { get; set; } = "";
    public string ContentHash { get; set; } = "";
    public DateTime RegisteredAt { get; set; }
}

public sealed class KgEntityType
{
    public string Code { get; set; } = "";
    public string ContractVersion { get; set; } = "";
    public string Group { get; set; } = "";
    public string Visibility { get; set; } = "";
    public bool IsImplemented { get; set; }
    public string RequiredPropertiesJson { get; set; } = "[]";
}

public sealed class KgPredicateDefinition
{
    public string Code { get; set; } = "";
    public string ContractVersion { get; set; } = "";
    public string ValueKind { get; set; } = "entity";
    public bool IsImplemented { get; set; }
    public string DomainJson { get; set; } = "[]";
    public string RangeJson { get; set; } = "[]";
    public string ContextKeysJson { get; set; } = "[]";
    public int OutMin { get; set; }
    public int? OutMax { get; set; }
    public string? UnitCode { get; set; }
}

public sealed class KgEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TypeCode { get; set; } = "";
    public string ContractVersion { get; set; } = "";
    public string Visibility { get; set; } = "control";
    public string Lifecycle { get; set; } = "active";
    public DateTime CreatedAt { get; set; }
}

public sealed class KgPlace { public Guid EntityId { get; set; } public string PlaceKind { get; set; } = ""; }
public sealed class KgBusinessBranch { public Guid EntityId { get; set; } public string BranchKind { get; set; } = ""; }
public sealed class KgName
{
    public Guid EntityId { get; set; }
    public string Text { get; set; } = "";
    public string NormalizedText { get; set; } = "";
    public string Language { get; set; } = "und";
    public string NameKind { get; set; } = "primary";
}
public sealed class KgAddress
{
    public Guid EntityId { get; set; }
    public string DisplayText { get; set; } = "";
    public string? HouseNumber { get; set; }
    public string? Street { get; set; }
    public string Language { get; set; } = "und";
}
public sealed class KgPosition
{
    public Guid EntityId { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string Crs { get; set; } = "EPSG:4326";
    public string Role { get; set; } = "point";
    public double? AccuracyMeters { get; set; }
}
public sealed class KgAccessPoint
{
    public Guid EntityId { get; set; }
    public string AccessKind { get; set; } = "unknown";
    public string Status { get; set; } = "unknown";
    public string Mode { get; set; } = "unknown";
}

public sealed class KgExternalIdentifier
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid EntityId { get; set; }
    public string Provider { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public string MappingRole { get; set; } = "related";
    public string? DatasetVersion { get; set; }
    public DateTime RecordedAt { get; set; }
}

public sealed class KgLegacyBinding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string LegacyTable { get; set; } = "";
    public int LegacyId { get; set; }
    public Guid EntityId { get; set; }
    public string ClassificationBasis { get; set; } = "";
    public string OriginRevision { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}

public sealed class KgSource
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string SourceKey { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string SourceType { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
public sealed class KgSourcePolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceId { get; set; }
    public string Version { get; set; } = "";
    public bool AllowFetch { get; set; }
    public bool AllowStoreMetadata { get; set; }
    public bool AllowStoreContent { get; set; }
    public bool AllowDisplay { get; set; }
    public bool AllowModelInference { get; set; }
    public bool AllowEmbedding { get; set; }
    public bool AllowTraining { get; set; }
    public string RightsBasis { get; set; } = "";
    public string Status { get; set; } = "unreviewed";
    public DateTime RecordedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
}
public sealed class KgSourceDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceId { get; set; }
    public string DocumentKey { get; set; } = "";
    public string CanonicalUrl { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}
public sealed class KgDocumentVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentId { get; set; }
    public Guid PolicyId { get; set; }
    public Guid ImportRunId { get; set; }
    public string ContentHash { get; set; } = "";
    public string CaptureKind { get; set; } = "legacy_record";
    public string? ContentJson { get; set; }
    public string? ReferenceUrl { get; set; }
    public DateTime RecordedAt { get; set; }
    public DateTime? FetchedAt { get; set; }
    public DateOnly? LegacyReviewedOn { get; set; }
    public DateTime? RetentionDeadline { get; set; }
}
public sealed class KgEvidenceFragment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DocumentVersionId { get; set; }
    public string Locator { get; set; } = "";
    public string Basis { get; set; } = "legacy_record";
    public string ContentHash { get; set; } = "";
}
public sealed class KgAssertion
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubjectId { get; set; }
    public string PredicateCode { get; set; } = "";
    public string ContractVersion { get; set; } = "";
    public Guid? ObjectId { get; set; }
    public string? ScalarType { get; set; }
    public string? ScalarText { get; set; }
    public long? ScalarInteger { get; set; }
    public string? UnitCode { get; set; }
    public string ContextJson { get; set; } = "{}";
    public string ContextHash { get; set; } = "";
    public string KnowledgeClass { get; set; } = "sourced";
    public string ReviewState { get; set; } = "extracted";
    public string EvidenceStatus { get; set; } = "insufficient";
    public string OriginKey { get; set; } = "";
    public string OriginRevision { get; set; } = "";
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public DateTime RecordedAt { get; set; }
    public DateTime? RecordedTo { get; set; }
}
public sealed class KgAssertionEvidence
{
    public Guid AssertionId { get; set; }
    public Guid EvidenceId { get; set; }
    public string Relation { get; set; } = "supports";
}
public sealed class KgReviewDecision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AssertionId { get; set; }
    public string ActorKey { get; set; } = "";
    public string Action { get; set; } = "";
    public string PolicyVersion { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTime DecidedAt { get; set; }
}
public sealed class KgImportRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Kind { get; set; } = "legacy_bridge";
    public string ContractVersion { get; set; } = "";
    public string ActorKey { get; set; } = "";
    public string Status { get; set; } = "running";
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int RecordsImported { get; set; }
    public int RecordsUnchanged { get; set; }
}
