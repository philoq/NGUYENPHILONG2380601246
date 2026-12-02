BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    DECLARE @var0 sysname;
    SELECT @var0 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[KgSourceDocuments]') AND [c].[name] = N'CanonicalUrl');
    IF @var0 IS NOT NULL EXEC(N'ALTER TABLE [KgSourceDocuments] DROP CONSTRAINT [' + @var0 + '];');
    ALTER TABLE [KgSourceDocuments] ALTER COLUMN [CanonicalUrl] nvarchar(4000) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgExtractionRuns] (
        [Id] uniqueidentifier NOT NULL,
        [DocumentVersionId] uniqueidentifier NOT NULL,
        [ExternalId] nvarchar(30) NOT NULL,
        [SourceRevision] nvarchar(40) NOT NULL,
        [ParserVersion] nvarchar(60) NOT NULL,
        [SchemaVersion] nvarchar(60) NOT NULL,
        [Method] nvarchar(30) NOT NULL,
        [ExtractedAt] datetime2 NOT NULL,
        [DiagnosticsJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_KgExtractionRuns] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgExtractionRuns_KgDocumentVersions_DocumentVersionId] FOREIGN KEY ([DocumentVersionId]) REFERENCES [KgDocumentVersions] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgIngestionJobs] (
        [Id] uniqueidentifier NOT NULL,
        [SourceId] uniqueidentifier NOT NULL,
        [PolicyId] uniqueidentifier NOT NULL,
        [ImportRunId] uniqueidentifier NOT NULL,
        [RequestedBy] int NOT NULL,
        [ScopeCode] nvarchar(50) NOT NULL,
        [Limit] int NOT NULL,
        [ParserVersion] nvarchar(60) NOT NULL,
        [Status] nvarchar(30) NOT NULL,
        [ManifestJson] nvarchar(max) NULL,
        [DiscoveryVersionId] uniqueidentifier NULL,
        [LastErrorCode] nvarchar(80) NULL,
        [DiscoveryAttempts] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        [NextAttemptAt] datetime2 NULL,
        [LeaseExpiresAt] datetime2 NULL,
        [LeaseToken] nvarchar(32) NULL,
        [Revision] nvarchar(32) NOT NULL,
        CONSTRAINT [PK_KgIngestionJobs] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgIngestionJobs_Limit] CHECK ([Limit] BETWEEN 1 AND 30 AND [DiscoveryAttempts] BETWEEN 0 AND 3),
        CONSTRAINT [CK_KgIngestionJobs_Manifest] CHECK ([ManifestJson] IS NULL OR ISJSON([ManifestJson]) = 1),
        CONSTRAINT [CK_KgIngestionJobs_State] CHECK ([Status] IN ('queued','running','retry_wait','completed','completed_with_errors','failed','cancelled')),
        CONSTRAINT [FK_KgIngestionJobs_KgDocumentVersions_DiscoveryVersionId] FOREIGN KEY ([DiscoveryVersionId]) REFERENCES [KgDocumentVersions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgIngestionJobs_KgImportRuns_ImportRunId] FOREIGN KEY ([ImportRunId]) REFERENCES [KgImportRuns] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgIngestionJobs_KgSourcePolicies_PolicyId] FOREIGN KEY ([PolicyId]) REFERENCES [KgSourcePolicies] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgIngestionJobs_KgSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [KgSources] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgStagedEntities] (
        [Id] uniqueidentifier NOT NULL,
        [SourceId] uniqueidentifier NOT NULL,
        [DocumentVersionId] uniqueidentifier NOT NULL,
        [ExtractionRunId] uniqueidentifier NOT NULL,
        [ExternalId] nvarchar(30) NOT NULL,
        [SourceRevision] nvarchar(40) NOT NULL,
        [ParserVersion] nvarchar(60) NOT NULL,
        [Label] nvarchar(255) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [DiagnosticsJson] nvarchar(max) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_KgStagedEntities] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgStagedEntities_Status] CHECK ([Status] IN ('pending','quarantined')),
        CONSTRAINT [FK_KgStagedEntities_KgDocumentVersions_DocumentVersionId] FOREIGN KEY ([DocumentVersionId]) REFERENCES [KgDocumentVersions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgStagedEntities_KgExtractionRuns_ExtractionRunId] FOREIGN KEY ([ExtractionRunId]) REFERENCES [KgExtractionRuns] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgStagedEntities_KgSources_SourceId] FOREIGN KEY ([SourceId]) REFERENCES [KgSources] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgFetchAttempts] (
        [Id] uniqueidentifier NOT NULL,
        [JobId] uniqueidentifier NOT NULL,
        [RequestKey] nvarchar(80) NOT NULL,
        [RequestUrl] nvarchar(4000) NOT NULL,
        [HttpStatus] int NULL,
        [ErrorCode] nvarchar(80) NULL,
        [BytesReceived] int NOT NULL,
        [StartedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NOT NULL,
        [RetryAfter] datetime2 NULL,
        [DocumentVersionId] uniqueidentifier NULL,
        CONSTRAINT [PK_KgFetchAttempts] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_KgFetchAttempts_KgDocumentVersions_DocumentVersionId] FOREIGN KEY ([DocumentVersionId]) REFERENCES [KgDocumentVersions] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgFetchAttempts_KgIngestionJobs_JobId] FOREIGN KEY ([JobId]) REFERENCES [KgIngestionJobs] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgIngestionItems] (
        [Id] uniqueidentifier NOT NULL,
        [JobId] uniqueidentifier NOT NULL,
        [ExternalId] nvarchar(30) NOT NULL,
        [Sequence] int NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [Attempts] int NOT NULL,
        [ErrorCode] nvarchar(80) NULL,
        [CandidateId] uniqueidentifier NULL,
        [CompletedAt] datetime2 NULL,
        CONSTRAINT [PK_KgIngestionItems] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgIngestionItems_Attempts] CHECK ([Attempts] BETWEEN 0 AND 3 AND [Sequence] BETWEEN 0 AND 29),
        CONSTRAINT [CK_KgIngestionItems_State] CHECK ([Status] IN ('pending','completed','unchanged','quarantined','failed')),
        CONSTRAINT [FK_KgIngestionItems_KgIngestionJobs_JobId] FOREIGN KEY ([JobId]) REFERENCES [KgIngestionJobs] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgIngestionItems_KgStagedEntities_CandidateId] FOREIGN KEY ([CandidateId]) REFERENCES [KgStagedEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE TABLE [KgStagedFacts] (
        [Id] uniqueidentifier NOT NULL,
        [CandidateId] uniqueidentifier NOT NULL,
        [EvidenceId] uniqueidentifier NOT NULL,
        [FieldCode] nvarchar(30) NOT NULL,
        [Language] nvarchar(20) NULL,
        [ValueJson] nvarchar(max) NOT NULL,
        [ValueHash] nvarchar(64) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [DiagnosticsJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_KgStagedFacts] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_KgStagedFacts_Field] CHECK ([FieldCode] IN ('name','alias','address','coordinate','instance_of') AND [Status] IN ('pending','quarantined')),
        CONSTRAINT [CK_KgStagedFacts_Json] CHECK (ISJSON([ValueJson]) = 1 AND ISJSON([DiagnosticsJson]) = 1),
        CONSTRAINT [FK_KgStagedFacts_KgEvidenceFragments_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [KgEvidenceFragments] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_KgStagedFacts_KgStagedEntities_CandidateId] FOREIGN KEY ([CandidateId]) REFERENCES [KgStagedEntities] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgExtractionRuns_DocumentVersionId] ON [KgExtractionRuns] ([DocumentVersionId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgFetchAttempts_DocumentVersionId] ON [KgFetchAttempts] ([DocumentVersionId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgFetchAttempts_JobId_CompletedAt] ON [KgFetchAttempts] ([JobId], [CompletedAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgIngestionItems_CandidateId] ON [KgIngestionItems] ([CandidateId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgIngestionItems_JobId_ExternalId] ON [KgIngestionItems] ([JobId], [ExternalId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgIngestionItems_JobId_Sequence] ON [KgIngestionItems] ([JobId], [Sequence]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgIngestionJobs_DiscoveryVersionId] ON [KgIngestionJobs] ([DiscoveryVersionId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgIngestionJobs_ImportRunId] ON [KgIngestionJobs] ([ImportRunId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgIngestionJobs_PolicyId] ON [KgIngestionJobs] ([PolicyId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_KgIngestionJobs_SourceId_ScopeCode] ON [KgIngestionJobs] ([SourceId], [ScopeCode]) WHERE [CompletedAt] IS NULL');
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgIngestionJobs_Status_NextAttemptAt_CreatedAt] ON [KgIngestionJobs] ([Status], [NextAttemptAt], [CreatedAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgStagedEntities_DocumentVersionId] ON [KgStagedEntities] ([DocumentVersionId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgStagedEntities_ExtractionRunId] ON [KgStagedEntities] ([ExtractionRunId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgStagedEntities_SourceId_ExternalId_SourceRevision_ParserVersion] ON [KgStagedEntities] ([SourceId], [ExternalId], [SourceRevision], [ParserVersion]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgStagedEntities_Status_CreatedAt] ON [KgStagedEntities] ([Status], [CreatedAt]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KgStagedFacts_CandidateId_FieldCode_ValueHash] ON [KgStagedFacts] ([CandidateId], [FieldCode], [ValueHash]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    CREATE INDEX [IX_KgStagedFacts_EvidenceId] ON [KgStagedFacts] ([EvidenceId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025115626_KgWikidataIngestion'
)
BEGIN
    INSERT INTO [__KgMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025115626_KgWikidataIngestion', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025121033_KgCollectionStatusWidth'
)
BEGIN
    DECLARE @var1 sysname;
    SELECT @var1 = [d].[name]
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[KgImportRuns]') AND [c].[name] = N'Status');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [KgImportRuns] DROP CONSTRAINT [' + @var1 + '];');
    ALTER TABLE [KgImportRuns] ALTER COLUMN [Status] nvarchar(30) NOT NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__KgMigrationsHistory]
    WHERE [MigrationId] = N'20261025121033_KgCollectionStatusWidth'
)
BEGIN
    INSERT INTO [__KgMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025121033_KgCollectionStatusWidth', N'8.0.11');
END;
GO

COMMIT;
GO

