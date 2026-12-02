using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgIngestionJob> IngestionJobs => Set<KgIngestionJob>();
    public DbSet<KgIngestionItem> IngestionItems => Set<KgIngestionItem>();
    public DbSet<KgFetchAttempt> FetchAttempts => Set<KgFetchAttempt>();
    public DbSet<KgExtractionRun> ExtractionRuns => Set<KgExtractionRun>();
    public DbSet<KgStagedEntity> StagedEntities => Set<KgStagedEntity>();
    public DbSet<KgStagedFact> StagedFacts => Set<KgStagedFact>();

    private static void ConfigureIngestion(ModelBuilder m)
    {
        m.Entity<KgIngestionJob>(b => {
            b.ToTable("KgIngestionJobs", t => {
                t.HasCheckConstraint("CK_KgIngestionJobs_Limit", "[Limit] BETWEEN 1 AND 30 AND [DiscoveryAttempts] BETWEEN 0 AND 3");
                t.HasCheckConstraint("CK_KgIngestionJobs_State", "[Status] IN ('queued','running','retry_wait','completed','completed_with_errors','failed','cancelled')");
                t.HasCheckConstraint("CK_KgIngestionJobs_Manifest", "[ManifestJson] IS NULL OR ISJSON([ManifestJson]) = 1");
            });
            b.HasKey(x => x.Id); b.Property(x => x.ScopeCode).HasMaxLength(50); b.Property(x => x.ParserVersion).HasMaxLength(60);
            b.Property(x => x.Status).HasMaxLength(30); b.Property(x => x.LastErrorCode).HasMaxLength(80);
            b.Property(x => x.LeaseToken).HasMaxLength(32); b.Property(x => x.Revision).HasMaxLength(32).IsConcurrencyToken();
            b.HasIndex(x => new { x.SourceId, x.ScopeCode }).IsUnique().HasFilter("[CompletedAt] IS NULL");
            b.HasIndex(x => new { x.Status, x.NextAttemptAt, x.CreatedAt });
            b.HasOne<KgSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgSourcePolicy>().WithMany().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgImportRun>().WithMany().HasForeignKey(x => x.ImportRunId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x => x.DiscoveryVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgIngestionItem>(b => {
            b.ToTable("KgIngestionItems", t => {
                t.HasCheckConstraint("CK_KgIngestionItems_Attempts", "[Attempts] BETWEEN 0 AND 3 AND [Sequence] BETWEEN 0 AND 29");
                t.HasCheckConstraint("CK_KgIngestionItems_State", "[Status] IN ('pending','completed','unchanged','quarantined','failed')");
            });
            b.HasKey(x => x.Id); b.Property(x => x.ExternalId).HasMaxLength(30); b.Property(x => x.Status).HasMaxLength(20); b.Property(x => x.ErrorCode).HasMaxLength(80);
            b.HasIndex(x => new { x.JobId, x.ExternalId }).IsUnique(); b.HasIndex(x => new { x.JobId, x.Sequence }).IsUnique();
            b.HasOne<KgIngestionJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgStagedEntity>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgFetchAttempt>(b => {
            b.ToTable("KgFetchAttempts"); b.HasKey(x => x.Id); b.Property(x => x.RequestKey).HasMaxLength(80);
            b.Property(x => x.RequestUrl).HasMaxLength(4000); b.Property(x => x.ErrorCode).HasMaxLength(80);
            b.HasIndex(x => new { x.JobId, x.CompletedAt });
            b.HasOne<KgIngestionJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x => x.DocumentVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgExtractionRun>(b => {
            b.ToTable("KgExtractionRuns"); b.HasKey(x => x.Id); b.Property(x => x.ExternalId).HasMaxLength(30);
            b.Property(x => x.SourceRevision).HasMaxLength(40); b.Property(x => x.ParserVersion).HasMaxLength(60);
            b.Property(x => x.SchemaVersion).HasMaxLength(60); b.Property(x => x.Method).HasMaxLength(30);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x => x.DocumentVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgStagedEntity>(b => {
            b.ToTable("KgStagedEntities", t => t.HasCheckConstraint("CK_KgStagedEntities_Status", "[Status] IN ('pending','quarantined')"));
            b.HasKey(x => x.Id); b.Property(x => x.ExternalId).HasMaxLength(30); b.Property(x => x.SourceRevision).HasMaxLength(40);
            b.Property(x => x.ParserVersion).HasMaxLength(60); b.Property(x => x.Label).HasMaxLength(255); b.Property(x => x.Status).HasMaxLength(20);
            b.HasIndex(x => new { x.SourceId, x.ExternalId, x.SourceRevision, x.ParserVersion }).IsUnique();
            b.HasIndex(x => new { x.Status, x.CreatedAt });
            b.HasOne<KgSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x => x.DocumentVersionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgExtractionRun>().WithMany().HasForeignKey(x => x.ExtractionRunId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgStagedFact>(b => {
            b.ToTable("KgStagedFacts", t => {
                t.HasCheckConstraint("CK_KgStagedFacts_Field", "[FieldCode] IN ('name','alias','address','coordinate','instance_of') AND [Status] IN ('pending','quarantined')");
                t.HasCheckConstraint("CK_KgStagedFacts_Json", "ISJSON([ValueJson]) = 1 AND ISJSON([DiagnosticsJson]) = 1");
            });
            b.HasKey(x => x.Id); b.Property(x => x.FieldCode).HasMaxLength(30); b.Property(x => x.Language).HasMaxLength(20);
            b.Property(x => x.ValueHash).HasMaxLength(64); b.Property(x => x.Status).HasMaxLength(20);
            b.HasIndex(x => new { x.CandidateId, x.FieldCode, x.ValueHash }).IsUnique();
            b.HasOne<KgStagedEntity>().WithMany().HasForeignKey(x => x.CandidateId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgEvidenceFragment>().WithMany().HasForeignKey(x => x.EvidenceId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
