IF OBJECT_ID(N'[__KgMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__KgMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___KgMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgContractVersions] (
        [Version] nvarchar(30) NOT NULL,
        [ContentHash] nvarchar(64) NOT NULL,
        [RegisteredAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgContractVersions] PRIMARY KEY ([Version])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgSources] (
        [Id] uniqueidentifier NOT NULL,
        [SourceKey] nvarchar(255) NOT NULL,
        [Publisher] nvarchar(255) NOT NULL,
        [SourceType] nvarchar(30) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgSources] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgEntityTypes] (
        [Code] nvarchar(60) NOT NULL,
        [ContractVersion] nvarchar(30) NOT NULL,
        [Group] nvarchar(30) NOT NULL,
        [Visibility] nvarchar(10) NOT NULL,
        [IsImplemented] bit NOT NULL,
        [RequiredPropertiesJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_KgEntityTypes] PRIMARY KEY ([ContractVersion], [Code]),
        CONSTRAINT [FK_KgEntityTypes_KgContractVersions_ContractVersion] FOREIGN KEY ([ContractVersion]) REFERENCES [KgContractVersions] ([Version]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgImportRuns] (
        [Id] uniqueidentifier NOT NULL,
        [Kind] nvarchar(30) NOT NULL,
        [ContractVersion] nvarchar(30) NOT NULL,
        [ActorKey] nvarchar(100) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [StartedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        [RecordsImported] int NOT NULL,
        [RecordsUnchanged] int NOT NULL,
        CONSTRAINT [PK_KgImportRuns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgImportRuns_KgContractVersions_ContractVersion] FOREIGN KEY ([ContractVersion]) REFERENCES [KgContractVersions] ([Version]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgPredicateDefinitions] (
        [Code] nvarchar(60) NOT NULL,
        [ContractVersion] nvarchar(30) NOT NULL,
        [ValueKind] nvarchar(10) NOT NULL,
        [IsImplemented] bit NOT NULL,
        [DomainJson] nvarchar(max) NOT NULL,
        [RangeJson] nvarchar(max) NOT NULL,
        [ContextKeysJson] nvarchar(max) NOT NULL,
        [OutMin] int NOT NULL,
        [OutMax] int NULL,
        [UnitCode] nvarchar(20) NULL,
        CONSTRAINT [PK_KgPredicateDefinitions] PRIMARY KEY ([ContractVersion], [Code]),
        CONSTRAINT [CK_KgPredicates_Count] CHECK ([OutMin] >= 0 AND ([OutMax] IS NULL OR [OutMax] >= [OutMin])),
        CONSTRAINT [FK_KgPredicateDefinitions_KgContractVersions_ContractVersion] FOREIGN KEY ([ContractVersion]) REFERENCES [KgContractVersions] ([Version]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgSourceDocuments] (
        [Id] uniqueidentifier NOT NULL,
        [SourceId] uniqueidentifier NOT NULL,
        [DocumentKey] nvarchar(64) NOT NULL,
        [CanonicalUrl] nvarchar(1000) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgSourceDocuments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgSourceDocuments_KgSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [KgSources] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgSourcePolicies] (
        [Id] uniqueidentifier NOT NULL,
        [SourceId] uniqueidentifier NOT NULL,
        [Version] nvarchar(60) NOT NULL,
        [AllowFetch] bit NOT NULL,
        [AllowStoreMetadata] bit NOT NULL,
        [AllowStoreContent] bit NOT NULL,
        [AllowDisplay] bit NOT NULL,
        [AllowModelInference] bit NOT NULL,
        [AllowEmbedding] bit NOT NULL,
        [AllowTraining] bit NOT NULL,
        [RightsBasis] nvarchar(1000) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [RecordedAt] datetime2 NOT NULL,
        [ExpiresAt] datetime2 NULL,
        CONSTRAINT [PK_KgSourcePolicies] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgSourcePolicies_Expiry] CHECK ([ExpiresAt] IS NULL OR [ExpiresAt] > [RecordedAt]),
        CONSTRAINT [FK_KgSourcePolicies_KgSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [KgSources] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgEntities] (
        [Id] uniqueidentifier NOT NULL,
        [TypeCode] nvarchar(60) NOT NULL,
        [ContractVersion] nvarchar(30) NOT NULL,
        [Visibility] nvarchar(10) NOT NULL,
        [Lifecycle] nvarchar(20) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgEntities] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgEntities_Lifecycle] CHECK ([Lifecycle] IN ('active','retired','merged')),
        CONSTRAINT [CK_KgEntities_Visibility] CHECK ([Visibility] IN ('public','control','private')),
        CONSTRAINT [FK_KgEntities_KgEntityTypes_ContractVersion_TypeCode] FOREIGN KEY ([ContractVersion], [TypeCode]) REFERENCES [KgEntityTypes] ([ContractVersion], [Code]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgDocumentVersions] (
        [Id] uniqueidentifier NOT NULL,
        [DocumentId] uniqueidentifier NOT NULL,
        [PolicyId] uniqueidentifier NOT NULL,
        [ImportRunId] uniqueidentifier NOT NULL,
        [ContentHash] nvarchar(64) NOT NULL,
        [CaptureKind] nvarchar(30) NOT NULL,
        [ContentJson] nvarchar(max) NULL,
        [ReferenceUrl] nvarchar(1000) NULL,
        [RecordedAt] datetime2 NOT NULL,
        [FetchedAt] datetime2 NULL,
        [LegacyReviewedOn] date NULL,
        [RetentionDeadline] datetime2 NULL,
        CONSTRAINT [PK_KgDocumentVersions] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgDocumentVersions_Legacy] CHECK ([CaptureKind] <> 'legacy_record' OR [FetchedAt] IS NULL),
        CONSTRAINT [FK_KgDocumentVersions_KgImportRuns_ImportRunId] FOREIGN KEY ([ImportRunId]) REFERENCES [KgImportRuns] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgDocumentVersions_KgSourceDocuments_DocumentId] FOREIGN KEY ([DocumentId]) REFERENCES [KgSourceDocuments] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgDocumentVersions_KgSourcePolicies_PolicyId] FOREIGN KEY ([PolicyId]) REFERENCES [KgSourcePolicies] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgAccessPoints] (
        [EntityId] uniqueidentifier NOT NULL,
        [AccessKind] nvarchar(20) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [Mode] nvarchar(20) NOT NULL,
        CONSTRAINT [PK_KgAccessPoints] PRIMARY KEY ([EntityId]),
        CONSTRAINT [FK_KgAccessPoints_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgAddresses] (
        [EntityId] uniqueidentifier NOT NULL,
        [DisplayText] nvarchar(500) NOT NULL,
        [HouseNumber] nvarchar(40) NULL,
        [Street] nvarchar(200) NULL,
        [Language] nvarchar(20) NOT NULL,
        CONSTRAINT [PK_KgAddresses] PRIMARY KEY ([EntityId]),
        CONSTRAINT [FK_KgAddresses_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgAssertions] (
        [Id] uniqueidentifier NOT NULL,
        [SubjectId] uniqueidentifier NOT NULL,
        [PredicateCode] nvarchar(60) NOT NULL,
        [ContractVersion] nvarchar(30) NOT NULL,
        [ObjectId] uniqueidentifier NULL,
        [ScalarType] nvarchar(10) NULL,
        [ScalarText] nvarchar(1000) NULL,
        [ScalarInteger] bigint NULL,
        [UnitCode] nvarchar(20) NULL,
        [ContextJson] nvarchar(max) NOT NULL,
        [ContextHash] nvarchar(64) NOT NULL,
        [KnowledgeClass] nvarchar(30) NOT NULL,
        [ReviewState] nvarchar(20) NOT NULL,
        [EvidenceStatus] nvarchar(20) NOT NULL,
        [OriginKey] nvarchar(100) NOT NULL,
        [OriginRevision] nvarchar(64) NOT NULL,
        [ValidFrom] datetime2 NULL,
        [ValidTo] datetime2 NULL,
        [RecordedAt] datetime2 NOT NULL,
        [RecordedTo] datetime2 NULL,
        CONSTRAINT [PK_KgAssertions] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgAssertions_Context] CHECK (ISJSON([ContextJson]) = 1),
        CONSTRAINT [CK_KgAssertions_State] CHECK ([ReviewState] IN ('extracted','validated','quarantined','retracted') AND [EvidenceStatus] IN ('supported','conflicting','insufficient') AND [KnowledgeClass] IN ('sourced','derived','planning_assumption','user_report')),
        CONSTRAINT [CK_KgAssertions_Time] CHECK (([ValidTo] IS NULL OR [ValidFrom] IS NULL OR [ValidTo] > [ValidFrom]) AND ([RecordedTo] IS NULL OR [RecordedTo] >= [RecordedAt])),
        CONSTRAINT [CK_KgAssertions_Value] CHECK (([ObjectId] IS NOT NULL AND [ScalarType] IS NULL AND [ScalarText] IS NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'text' AND [ScalarText] IS NOT NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'integer' AND [ScalarText] IS NULL AND [ScalarInteger] IS NOT NULL)),
        CONSTRAINT [FK_KgAssertions_KgEntities_ObjectId] FOREIGN KEY ([ObjectId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgAssertions_KgEntities_SubjectId] FOREIGN KEY ([SubjectId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgAssertions_KgPredicateDefinitions_ContractVersion_PredicateCode] FOREIGN KEY ([ContractVersion], [PredicateCode]) REFERENCES [KgPredicateDefinitions] ([ContractVersion], [Code]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgBusinessBranches] (
        [EntityId] uniqueidentifier NOT NULL,
        [BranchKind] nvarchar(30) NOT NULL,
        CONSTRAINT [PK_KgBusinessBranches] PRIMARY KEY ([EntityId]),
        CONSTRAINT [FK_KgBusinessBranches_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgExternalIdentifiers] (
        [Id] uniqueidentifier NOT NULL,
        [EntityId] uniqueidentifier NOT NULL,
        [Provider] nvarchar(60) NOT NULL,
        [ExternalId] nvarchar(255) NOT NULL,
        [MappingRole] nvarchar(10) NOT NULL,
        [DatasetVersion] nvarchar(100) NULL,
        [RecordedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgExternalIdentifiers] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgExternalIdentifiers_Role] CHECK ([MappingRole] IN ('exact','part','related')),
        CONSTRAINT [FK_KgExternalIdentifiers_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgLegacyBindings] (
        [Id] uniqueidentifier NOT NULL,
        [LegacyTable] nvarchar(60) NOT NULL,
        [LegacyId] int NOT NULL,
        [EntityId] uniqueidentifier NOT NULL,
        [ClassificationBasis] nvarchar(100) NOT NULL,
        [OriginRevision] nvarchar(64) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [LastSeenAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgLegacyBindings] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgLegacyBindings_Key] CHECK ([LegacyId] > 0 AND [LegacyTable] IN ('Locations','LocationCatalogEntries','Properties')),
        CONSTRAINT [FK_KgLegacyBindings_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgNames] (
        [EntityId] uniqueidentifier NOT NULL,
        [Text] nvarchar(255) NOT NULL,
        [NormalizedText] nvarchar(255) NOT NULL,
        [Language] nvarchar(20) NOT NULL,
        [NameKind] nvarchar(20) NOT NULL,
        CONSTRAINT [PK_KgNames] PRIMARY KEY ([EntityId]),
        CONSTRAINT [FK_KgNames_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgPlaces] (
        [EntityId] uniqueidentifier NOT NULL,
        [PlaceKind] nvarchar(30) NOT NULL,
        CONSTRAINT [PK_KgPlaces] PRIMARY KEY ([EntityId]),
        CONSTRAINT [FK_KgPlaces_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgPositions] (
        [EntityId] uniqueidentifier NOT NULL,
        [Latitude] float NOT NULL,
        [Longitude] float NOT NULL,
        [Crs] nvarchar(20) NOT NULL,
        [Role] nvarchar(30) NOT NULL,
        [AccuracyMeters] float NULL,
        CONSTRAINT [PK_KgPositions] PRIMARY KEY ([EntityId]),
        CONSTRAINT [CK_KgPositions_Range] CHECK ([Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180 AND ([AccuracyMeters] IS NULL OR [AccuracyMeters] >= 0) AND [Crs] = 'EPSG:4326'),
        CONSTRAINT [FK_KgPositions_KgEntities_EntityId] FOREIGN KEY ([EntityId]) REFERENCES [KgEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgEvidenceFragments] (
        [Id] uniqueidentifier NOT NULL,
        [DocumentVersionId] uniqueidentifier NOT NULL,
        [Locator] nvarchar(255) NOT NULL,
        [Basis] nvarchar(30) NOT NULL,
        [ContentHash] nvarchar(64) NOT NULL,
        CONSTRAINT [PK_KgEvidenceFragments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgEvidenceFragments_KgDocumentVersions_DocumentVersionId] FOREIGN KEY ([DocumentVersionId]) REFERENCES [KgDocumentVersions] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgReviewDecisions] (
        [Id] uniqueidentifier NOT NULL,
        [AssertionId] uniqueidentifier NOT NULL,
        [ActorKey] nvarchar(100) NOT NULL,
        [Action] nvarchar(60) NOT NULL,
        [PolicyVersion] nvarchar(60) NOT NULL,
        [Note] nvarchar(1000) NOT NULL,
        [DecidedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgReviewDecisions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgReviewDecisions_KgAssertions_AssertionId] FOREIGN KEY ([AssertionId]) REFERENCES [KgAssertions] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE TABLE [KgAssertionEvidence] (
        [AssertionId] uniqueidentifier NOT NULL,
        [EvidenceId] uniqueidentifier NOT NULL,
        [Relation] nvarchar(10) NOT NULL,
        CONSTRAINT [PK_KgAssertionEvidence] PRIMARY KEY ([AssertionId], [EvidenceId]),
        CONSTRAINT [FK_KgAssertionEvidence_KgAssertions_AssertionId] FOREIGN KEY ([AssertionId]) REFERENCES [KgAssertions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgAssertionEvidence_KgEvidenceFragments_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [KgEvidenceFragments] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgAssertionEvidence_EvidenceId] ON [KgAssertionEvidence] ([EvidenceId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgAssertions_ContractVersion_PredicateCode] ON [KgAssertions] ([ContractVersion], [PredicateCode]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgAssertions_ObjectId] ON [KgAssertions] ([ObjectId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgAssertions_OriginKey_OriginRevision] ON [KgAssertions] ([OriginKey], [OriginRevision]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgAssertions_SubjectId_PredicateCode_RecordedTo] ON [KgAssertions] ([SubjectId], [PredicateCode], [RecordedTo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgDocumentVersions_DocumentId_ContentHash] ON [KgDocumentVersions] ([DocumentId], [ContentHash]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgDocumentVersions_ImportRunId] ON [KgDocumentVersions] ([ImportRunId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgDocumentVersions_PolicyId] ON [KgDocumentVersions] ([PolicyId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgEntities_ContractVersion_TypeCode] ON [KgEntities] ([ContractVersion], [TypeCode]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgEntities_TypeCode_Visibility] ON [KgEntities] ([TypeCode], [Visibility]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgEvidenceFragments_DocumentVersionId_Locator] ON [KgEvidenceFragments] ([DocumentVersionId], [Locator]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgExternalIdentifiers_EntityId_Provider_ExternalId_MappingRole] ON [KgExternalIdentifiers] ([EntityId], [Provider], [ExternalId], [MappingRole]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgImportRuns_ContractVersion] ON [KgImportRuns] ([ContractVersion]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgLegacyBindings_EntityId] ON [KgLegacyBindings] ([EntityId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgLegacyBindings_LegacyTable_LegacyId] ON [KgLegacyBindings] ([LegacyTable], [LegacyId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgNames_NormalizedText] ON [KgNames] ([NormalizedText]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE INDEX [IX_KgReviewDecisions_AssertionId] ON [KgReviewDecisions] ([AssertionId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgSourceDocuments_SourceId_DocumentKey] ON [KgSourceDocuments] ([SourceId], [DocumentKey]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgSourcePolicies_SourceId_Version] ON [KgSourcePolicies] ([SourceId], [Version]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgSources_SourceKey] ON [KgSources] ([SourceKey]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105324_KgCoreIdentityAndEvidence'
)
BEGIN
    INSERT INTO [__KgMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025105324_KgCoreIdentityAndEvidence', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgAssertions_CoreContract ON dbo.KgAssertions AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) AND
           (UPDATE(Id) OR UPDATE(SubjectId) OR UPDATE(ObjectId) OR UPDATE(PredicateCode) OR UPDATE(ContractVersion)
            OR UPDATE(ScalarType) OR UPDATE(ScalarText) OR UPDATE(ScalarInteger) OR UPDATE(UnitCode)
            OR UPDATE(ContextJson) OR UPDATE(ContextHash) OR UPDATE(KnowledgeClass) OR UPDATE(ReviewState)
            OR UPDATE(EvidenceStatus) OR UPDATE(OriginKey) OR UPDATE(OriginRevision) OR UPDATE(ValidFrom)
            OR UPDATE(ValidTo) OR UPDATE(RecordedAt))
            THROW 51001, ''KG assertions are immutable; create a new version.'', 1;
        IF EXISTS (SELECT 1 FROM deleted d JOIN inserted i ON i.Id = d.Id
                   WHERE d.RecordedTo IS NOT NULL AND (i.RecordedTo IS NULL OR i.RecordedTo <> d.RecordedTo))
            THROW 51005, ''KG closed history cannot be reopened or rewritten.'', 1;
        IF EXISTS (
            SELECT 1 FROM inserted i
            JOIN dbo.KgEntities s ON s.Id = i.SubjectId
            JOIN dbo.KgPredicateDefinitions p ON p.Code = i.PredicateCode AND p.ContractVersion = i.ContractVersion
            LEFT JOIN dbo.KgEntities o ON o.Id = i.ObjectId
            WHERE p.IsImplemented = 0 OR s.Visibility = ''private'' OR o.Visibility = ''private''
               OR s.ContractVersion <> i.ContractVersion OR (o.Id IS NOT NULL AND o.ContractVersion <> i.ContractVersion)
               OR NOT EXISTS (SELECT 1 FROM OPENJSON(p.DomainJson) d WHERE d.value = s.TypeCode)
               OR (i.ObjectId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM OPENJSON(p.RangeJson) r WHERE r.value = o.TypeCode))
               OR ISNULL(i.ScalarType, ''entity'') <> p.ValueKind
               OR ISNULL(i.UnitCode, '''') <> ISNULL(p.UnitCode, '''')
               OR LEFT(LTRIM(i.ContextJson),1) <> ''{''
               OR EXISTS (SELECT 1 FROM OPENJSON(p.ContextKeysJson) c WHERE NULLIF(JSON_VALUE(i.ContextJson, ''$.'' + c.value), '''') IS NULL)
               OR (i.PredicateCode IN (''PLANNING_AREA_LABEL'',''SUGGESTED_VISIT_MINUTES'') AND i.KnowledgeClass <> ''planning_assumption'')
               OR (i.PredicateCode = ''SUGGESTED_VISIT_MINUTES'' AND i.ScalarInteger NOT BETWEEN 5 AND 720)
        ) THROW 51002, ''KG predicate domain/range, context, unit or scope is invalid.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgPlaces_TypedPayload ON dbo.KgPlaces AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''Place'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgBusinessBranches_TypedPayload ON dbo.KgBusinessBranches AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''BusinessBranch'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgNames_TypedPayload ON dbo.KgNames AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''NameVariant'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgAddresses_TypedPayload ON dbo.KgAddresses AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''Address'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgPositions_TypedPayload ON dbo.KgPositions AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''GeoPosition'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    EXEC(N'CREATE OR ALTER TRIGGER dbo.TR_KgAccessPoints_TypedPayload ON dbo.KgAccessPoints AFTER INSERT, UPDATE AS
    BEGIN
        SET NOCOUNT ON;
        IF EXISTS (SELECT 1 FROM deleted) THROW 51003, ''KG value payloads are immutable.'', 1;
        IF EXISTS (SELECT 1 FROM inserted i JOIN dbo.KgEntities e ON e.Id = i.EntityId WHERE e.TypeCode <> ''AccessPoint'')
            THROW 51004, ''KG value payload type does not match entity.'', 1;
    END');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025105948_KgCoreInvariantGuards'
)
BEGIN
    INSERT INTO [__KgMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025105948_KgCoreInvariantGuards', N'8.0.11');
END;
GO

COMMIT;
GO

