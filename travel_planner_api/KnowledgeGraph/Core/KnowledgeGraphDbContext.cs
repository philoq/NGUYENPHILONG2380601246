using Microsoft.EntityFrameworkCore;

namespace TravelPlannerAPI.KnowledgeGraph;

// Separate migration history prevents the KG upgrade from replaying legacy application migrations.
public sealed partial class KnowledgeGraphDbContext(DbContextOptions<KnowledgeGraphDbContext> options) : DbContext(options)
{
    public DbSet<KgContractVersion> Contracts => Set<KgContractVersion>();
    public DbSet<KgEntityType> EntityTypes => Set<KgEntityType>();
    public DbSet<KgPredicateDefinition> Predicates => Set<KgPredicateDefinition>();
    public DbSet<KgEntity> Entities => Set<KgEntity>();
    public DbSet<KgPlace> Places => Set<KgPlace>();
    public DbSet<KgBusinessBranch> Branches => Set<KgBusinessBranch>();
    public DbSet<KgName> Names => Set<KgName>();
    public DbSet<KgAddress> Addresses => Set<KgAddress>();
    public DbSet<KgPosition> Positions => Set<KgPosition>();
    public DbSet<KgAccessPoint> AccessPoints => Set<KgAccessPoint>();
    public DbSet<KgExternalIdentifier> ExternalIdentifiers => Set<KgExternalIdentifier>();
    public DbSet<KgLegacyBinding> LegacyBindings => Set<KgLegacyBinding>();
    public DbSet<KgSource> Sources => Set<KgSource>();
    public DbSet<KgSourcePolicy> Policies => Set<KgSourcePolicy>();
    public DbSet<KgSourceDocument> Documents => Set<KgSourceDocument>();
    public DbSet<KgDocumentVersion> DocumentVersions => Set<KgDocumentVersion>();
    public DbSet<KgEvidenceFragment> Evidence => Set<KgEvidenceFragment>();
    public DbSet<KgAssertion> Assertions => Set<KgAssertion>();
    public DbSet<KgAssertionEvidence> AssertionEvidence => Set<KgAssertionEvidence>();
    public DbSet<KgReviewDecision> ReviewDecisions => Set<KgReviewDecision>();
    public DbSet<KgImportRun> ImportRuns => Set<KgImportRun>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        ConfigureIngestion(m);
        ConfigureRecurring(m);
        ConfigureRetention(m);
        ConfigureRetentionExecution(m);
        ConfigureSupplementStaging(m);
        ConfigureSupplementReview(m);
        ConfigurePlaceQuality(m);
        ConfigureAddressDiscovery(m);
        ConfigureSourceUpdates(m);
        ConfigureDecisionRuns(m);
        ConfigureOperations(m);
        ConfigurePricing(m);
        m.Entity<KgContractVersion>(b => { b.ToTable("KgContractVersions"); b.HasKey(x => x.Version); b.Property(x => x.Version).HasMaxLength(30); b.Property(x => x.ContentHash).HasMaxLength(64); });
        m.Entity<KgEntityType>(b => {
            b.ToTable("KgEntityTypes"); b.HasKey(x => new { x.ContractVersion, x.Code });
            b.Property(x => x.Code).HasMaxLength(60); b.Property(x => x.ContractVersion).HasMaxLength(30);
            b.Property(x => x.Group).HasMaxLength(30); b.Property(x => x.Visibility).HasMaxLength(10);
            b.HasOne<KgContractVersion>().WithMany().HasForeignKey(x => x.ContractVersion).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgPredicateDefinition>(b => {
            b.ToTable("KgPredicateDefinitions", t => t.HasCheckConstraint("CK_KgPredicates_Count", "[OutMin] >= 0 AND ([OutMax] IS NULL OR [OutMax] >= [OutMin])"));
            b.HasKey(x => new { x.ContractVersion, x.Code }); b.Property(x => x.Code).HasMaxLength(60);
            b.Property(x => x.ContractVersion).HasMaxLength(30); b.Property(x => x.ValueKind).HasMaxLength(10); b.Property(x => x.UnitCode).HasMaxLength(20);
            b.HasOne<KgContractVersion>().WithMany().HasForeignKey(x => x.ContractVersion).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgEntity>(b => {
            b.ToTable("KgEntities", t => {
                t.HasCheckConstraint("CK_KgEntities_Visibility", "[Visibility] IN ('public','control','private')");
                t.HasCheckConstraint("CK_KgEntities_Lifecycle", "[Lifecycle] IN ('active','retired','merged')");
            });
            b.HasKey(x => x.Id); b.Property(x => x.TypeCode).HasMaxLength(60); b.Property(x => x.ContractVersion).HasMaxLength(30);
            b.Property(x => x.Visibility).HasMaxLength(10); b.Property(x => x.Lifecycle).HasMaxLength(20);
            b.HasOne<KgEntityType>().WithMany().HasForeignKey(x => new { x.ContractVersion, Code = x.TypeCode }).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.TypeCode, x.Visibility });
        });
        Value<KgPlace>(m, "KgPlaces"); m.Entity<KgPlace>().Property(x => x.PlaceKind).HasMaxLength(30);
        Value<KgBusinessBranch>(m, "KgBusinessBranches"); m.Entity<KgBusinessBranch>().Property(x => x.BranchKind).HasMaxLength(30);
        Value<KgName>(m, "KgNames"); m.Entity<KgName>(b => {
            b.Property(x => x.Text).HasMaxLength(255); b.Property(x => x.NormalizedText).HasMaxLength(255);
            b.Property(x => x.Language).HasMaxLength(20); b.Property(x => x.NameKind).HasMaxLength(20);
            b.HasIndex(x => x.NormalizedText); // Names are deliberately NOT globally unique.
        });
        Value<KgAddress>(m, "KgAddresses"); m.Entity<KgAddress>(b => {
            b.Property(x => x.DisplayText).HasMaxLength(500); b.Property(x => x.HouseNumber).HasMaxLength(40);
            b.Property(x => x.Street).HasMaxLength(200); b.Property(x => x.Language).HasMaxLength(20);
        });
        Value<KgPosition>(m, "KgPositions"); m.Entity<KgPosition>(b => {
            b.ToTable("KgPositions", t => t.HasCheckConstraint("CK_KgPositions_Range", "[Latitude] BETWEEN -90 AND 90 AND [Longitude] BETWEEN -180 AND 180 AND ([AccuracyMeters] IS NULL OR [AccuracyMeters] >= 0) AND [Crs] = 'EPSG:4326'"));
            b.Property(x => x.Crs).HasMaxLength(20); b.Property(x => x.Role).HasMaxLength(30);
        });
        Value<KgAccessPoint>(m, "KgAccessPoints"); m.Entity<KgAccessPoint>(b => {
            b.Property(x => x.AccessKind).HasMaxLength(20); b.Property(x => x.Status).HasMaxLength(20); b.Property(x => x.Mode).HasMaxLength(20);
        });
        m.Entity<KgExternalIdentifier>(b => {
            b.ToTable("KgExternalIdentifiers", t => t.HasCheckConstraint("CK_KgExternalIdentifiers_Role", "[MappingRole] IN ('exact','part','related')"));
            b.HasKey(x => x.Id); b.Property(x => x.Provider).HasMaxLength(60); b.Property(x => x.ExternalId).HasMaxLength(255);
            b.Property(x => x.MappingRole).HasMaxLength(10); b.Property(x => x.DatasetVersion).HasMaxLength(100);
            b.HasIndex(x => new { x.EntityId, x.Provider, x.ExternalId, x.MappingRole }).IsUnique();
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x => x.EntityId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgLegacyBinding>(b => {
            b.ToTable("KgLegacyBindings", t => t.HasCheckConstraint("CK_KgLegacyBindings_Key", "[LegacyId] > 0 AND [LegacyTable] IN ('Locations','LocationCatalogEntries','Properties')"));
            b.HasKey(x => x.Id); b.Property(x => x.LegacyTable).HasMaxLength(60); b.Property(x => x.ClassificationBasis).HasMaxLength(100);
            b.Property(x => x.OriginRevision).HasMaxLength(64); b.HasIndex(x => new { x.LegacyTable, x.LegacyId }).IsUnique();
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x => x.EntityId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgSource>(b => {
            b.ToTable("KgSources"); b.HasKey(x => x.Id); b.Property(x => x.SourceKey).HasMaxLength(255);
            b.Property(x => x.Publisher).HasMaxLength(255); b.Property(x => x.SourceType).HasMaxLength(30); b.HasIndex(x => x.SourceKey).IsUnique();
        });
        m.Entity<KgSourcePolicy>(b => {
            b.ToTable("KgSourcePolicies", t => t.HasCheckConstraint("CK_KgSourcePolicies_Expiry", "[ExpiresAt] IS NULL OR [ExpiresAt] > [RecordedAt]"));
            b.HasKey(x => x.Id); b.Property(x => x.Version).HasMaxLength(60); b.Property(x => x.Status).HasMaxLength(20);
            b.Property(x => x.RightsBasis).HasMaxLength(1000); b.HasIndex(x => new { x.SourceId, x.Version }).IsUnique();
            b.HasOne<KgSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgSourceDocument>(b => {
            b.ToTable("KgSourceDocuments"); b.HasKey(x => x.Id); b.Property(x => x.DocumentKey).HasMaxLength(64);
            b.Property(x => x.CanonicalUrl).HasMaxLength(4000);
            b.HasIndex(x => new { x.SourceId, x.DocumentKey }).IsUnique();
            b.HasOne<KgSource>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgImportRun>(b => {
            b.ToTable("KgImportRuns"); b.HasKey(x => x.Id); b.Property(x => x.Kind).HasMaxLength(30);
            b.Property(x => x.ContractVersion).HasMaxLength(30); b.Property(x => x.ActorKey).HasMaxLength(100); b.Property(x => x.Status).HasMaxLength(30);
            b.HasOne<KgContractVersion>().WithMany().HasForeignKey(x => x.ContractVersion).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgDocumentVersion>(b => {
            b.ToTable("KgDocumentVersions", t => {t.HasCheckConstraint("CK_KgDocumentVersions_Legacy", "[CaptureKind] <> 'legacy_record' OR [FetchedAt] IS NULL");t.HasTrigger("TR_KgDocumentVersions_Retention");});
            b.HasKey(x => x.Id); b.Property(x => x.ContentHash).HasMaxLength(64); b.Property(x => x.CaptureKind).HasMaxLength(30);
            b.Property(x => x.ReferenceUrl).HasMaxLength(1000);
            b.HasIndex(x => new { x.DocumentId, x.ContentHash }).IsUnique();
            b.HasOne<KgSourceDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgSourcePolicy>().WithMany().HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgImportRun>().WithMany().HasForeignKey(x => x.ImportRunId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgEvidenceFragment>(b => {
            b.ToTable("KgEvidenceFragments"); b.HasKey(x => x.Id); b.Property(x => x.Locator).HasMaxLength(255);
            b.Property(x => x.Basis).HasMaxLength(30); b.Property(x => x.ContentHash).HasMaxLength(64);
            b.HasIndex(x => new { x.DocumentVersionId, x.Locator }).IsUnique();
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x => x.DocumentVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgAssertion>(b => {
            b.ToTable("KgAssertions", t => {
                t.UseSqlOutputClause(false);
                t.HasCheckConstraint("CK_KgAssertions_Value", "([ObjectId] IS NOT NULL AND [ScalarType] IS NULL AND [ScalarText] IS NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'text' AND [ScalarText] IS NOT NULL AND [ScalarInteger] IS NULL) OR ([ObjectId] IS NULL AND [ScalarType] = 'integer' AND [ScalarText] IS NULL AND [ScalarInteger] IS NOT NULL)");
                t.HasCheckConstraint("CK_KgAssertions_Time", "([ValidTo] IS NULL OR [ValidFrom] IS NULL OR [ValidTo] > [ValidFrom]) AND ([RecordedTo] IS NULL OR [RecordedTo] >= [RecordedAt])");
                t.HasCheckConstraint("CK_KgAssertions_State", "[ReviewState] IN ('extracted','validated','quarantined','retracted') AND [EvidenceStatus] IN ('supported','conflicting','insufficient') AND [KnowledgeClass] IN ('sourced','derived','planning_assumption','user_report')");
                t.HasCheckConstraint("CK_KgAssertions_Context", "ISJSON([ContextJson]) = 1");
            });
            b.HasKey(x => x.Id); b.Property(x => x.PredicateCode).HasMaxLength(60); b.Property(x => x.ContractVersion).HasMaxLength(30);
            b.Property(x => x.ScalarType).HasMaxLength(10); b.Property(x => x.ScalarText).HasMaxLength(1000); b.Property(x => x.UnitCode).HasMaxLength(20);
            b.Property(x => x.ContextHash).HasMaxLength(64); b.Property(x => x.ReviewState).HasMaxLength(20);
            b.Property(x => x.KnowledgeClass).HasMaxLength(30); b.Property(x => x.EvidenceStatus).HasMaxLength(20);
            b.Property(x => x.OriginKey).HasMaxLength(100); b.Property(x => x.OriginRevision).HasMaxLength(64);
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x => x.SubjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x => x.ObjectId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgPredicateDefinition>().WithMany().HasForeignKey(x => new { x.ContractVersion, Code = x.PredicateCode }).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.SubjectId, x.PredicateCode, x.RecordedTo });
            b.HasIndex(x => new { x.OriginKey, x.OriginRevision });
        });
        m.Entity<KgAssertionEvidence>(b => {
            b.ToTable("KgAssertionEvidence"); b.HasKey(x => new { x.AssertionId, x.EvidenceId }); b.Property(x => x.Relation).HasMaxLength(10);
            b.HasOne<KgAssertion>().WithMany().HasForeignKey(x => x.AssertionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgEvidenceFragment>().WithMany().HasForeignKey(x => x.EvidenceId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgReviewDecision>(b => {
            b.ToTable("KgReviewDecisions"); b.HasKey(x => x.Id); b.Property(x => x.ActorKey).HasMaxLength(100);
            b.Property(x => x.Action).HasMaxLength(60); b.Property(x => x.PolicyVersion).HasMaxLength(60); b.Property(x => x.Note).HasMaxLength(1000);
            b.HasOne<KgAssertion>().WithMany().HasForeignKey(x => x.AssertionId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void Value<T>(ModelBuilder m, string table) where T : class
    {
        var b = m.Entity<T>(); b.ToTable(table, t => t.UseSqlOutputClause(false)); b.HasKey("EntityId");
        b.HasOne<KgEntity>().WithOne().HasForeignKey<T>("EntityId").OnDelete(DeleteBehavior.Restrict);
    }

    private void GuardHistory()
    {
        KgEntity Entity(Guid id) => ChangeTracker.Entries<KgEntity>().Select(e => e.Entity).FirstOrDefault(e => e.Id == id)
            ?? Entities.Find(id) ?? throw new ArgumentException("Khẳng định hoặc payload trỏ tới thực thể không tồn tại.");
        var payloadTypes = new Dictionary<Type, string> {
            [typeof(KgPlace)] = "Place", [typeof(KgBusinessBranch)] = "BusinessBranch", [typeof(KgName)] = "NameVariant",
            [typeof(KgAddress)] = "Address", [typeof(KgPosition)] = "GeoPosition", [typeof(KgAccessPoint)] = "AccessPoint" };
        foreach (var pair in KgOperationalValidation.PayloadTypes) payloadTypes.Add(pair.Key, pair.Value);
        var added = ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList();
        foreach (var entry in added)
        {
            ValidateQualityRecord(entry.Entity);
            ValidateAddressDiscovery(entry.Entity,entry.State);
            if (entry.Entity is KgEntity entity)
            {
                KgOntology.ForVersion(entity.ContractVersion).ValidateEntity(entity);
                if (added.Count(p => payloadTypes.TryGetValue(p.Entity.GetType(), out var type) && type == entity.TypeCode &&
                        (Guid)p.Property("EntityId").CurrentValue! == entity.Id) != 1)
                    throw new ArgumentException("Thực thể KG-1 cần đúng một payload có kiểu tương ứng.");
            }
            if (payloadTypes.TryGetValue(entry.Entity.GetType(), out var expected) && Entity((Guid)entry.Property("EntityId").CurrentValue!).TypeCode != expected)
                throw new ArgumentException("Payload không đúng loại thực thể.");
            if (entry.Entity is KgAssertion assertion)
            {
                KgOntology.ForVersion(assertion.ContractVersion).ValidateAssertion(assertion, Entity(assertion.SubjectId), assertion.ObjectId.HasValue ? Entity(assertion.ObjectId.Value) : null);
                if (!added.Any(e => e.Entity is KgAssertionEvidence link && link.AssertionId == assertion.Id))
                    throw new ArgumentException("Khẳng định mới phải có liên kết bằng chứng trong cùng lần ghi.");
            }
            KgOperationalValidation.Validate(entry.Entity);
            if (entry.Entity is KgOpeningWindow window && !added.Any(e => e.Entity is KgEntity owner && owner.Id == window.OwnerEntityId))
                throw new InvalidOperationException("Khoảng giờ chỉ được thêm cùng phiên bản lịch mới; không nối thêm vào payload đã lưu.");
            if (entry.Entity is KgPosition p && (!double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude) || Math.Abs(p.Latitude) > 90 ||
                Math.Abs(p.Longitude) > 180 || p.Crs != "EPSG:4326" || p.AccuracyMeters.HasValue && (!double.IsFinite(p.AccuracyMeters.Value) || p.AccuracyMeters < 0)))
                throw new ArgumentException("Tọa độ, CRS hoặc độ chính xác không hợp lệ.");
            if (entry.Entity is KgName n && (string.IsNullOrWhiteSpace(n.Text) || n.Text.Length > 255 || string.IsNullOrWhiteSpace(n.NormalizedText) ||
                    n.NormalizedText.Length > 255 || string.IsNullOrWhiteSpace(n.Language) || n.Language.Length > 20 || n.NameKind is not ("primary" or "alias")) ||
                entry.Entity is KgAddress address && (string.IsNullOrWhiteSpace(address.DisplayText) || address.DisplayText.Length > 500 || address.HouseNumber?.Length > 40 || address.Street?.Length > 200) ||
                entry.Entity is KgPlace place && place.PlaceKind is not ("attraction" or "transport") ||
                entry.Entity is KgBusinessBranch branch && branch.BranchKind is not ("cafe" or "restaurant" or "hotel" or "lodging") ||
                entry.Entity is KgAccessPoint ap && (ap.AccessKind is not ("unknown" or "entrance" or "exit" or "parking" or "boarding" or "dropoff") ||
                    ap.Status is not ("unknown" or "documented") || ap.Mode is not ("unknown" or "car" or "motorbike" or "foot")))
                throw new ArgumentException("Payload không đúng kiểu/giới hạn của core profile.");
            if (entry.Entity is KgDocumentVersion v)
            {
                if (v.ContentJson == null || KgOntology.Hash(v.ContentJson) != v.ContentHash || v.CaptureKind is not ("legacy_record" or "wikidata_json" or "wikidata_discovery" or "photon_geojson") ||
                    v.CaptureKind == "legacy_record" && v.FetchedAt != null || v.CaptureKind != "legacy_record" && v.FetchedAt == null)
                    throw new ArgumentException("Snapshot cần hash và loại thu thập đúng; nguồn ngoài phải có thời điểm tải thực tế.");
                if (v.CaptureKind != "legacy_record")
                {
                    using var json = System.Text.Json.JsonDocument.Parse(v.ContentJson);
                    var policy = ChangeTracker.Entries<KgSourcePolicy>().Select(e => e.Entity).FirstOrDefault(p => p.Id == v.PolicyId) ?? Policies.Find(v.PolicyId);
                    var doc = ChangeTracker.Entries<KgSourceDocument>().Select(e => e.Entity).FirstOrDefault(d => d.Id == v.DocumentId) ?? Documents.Find(v.DocumentId);
                    if (policy == null || doc == null || doc.SourceId != policy.SourceId || policy.Status != "approved" || !policy.AllowFetch || !policy.AllowStoreContent ||
                        policy.ExpiresAt <= v.FetchedAt || (v.CaptureKind=="photon_geojson"?!PhotonClient.IsAllowedSnapshotUrl(doc.CanonicalUrl):!WikidataClient.IsAllowedDocumentUrl(doc.CanonicalUrl, v.CaptureKind)))
                        throw new ArgumentException("Policy hoặc URL không cho phép snapshot nguồn này.");
                    if(v.CaptureKind=="photon_geojson")
                    {
                        if(v.RetentionDeadline==null || v.RetentionDeadline<=v.FetchedAt || v.RetentionDeadline>v.FetchedAt!.Value.AddDays(7))throw new ArgumentException("Snapshot Photon cần hạn lưu nội bộ tối đa 7 ngày.");
                        PhotonParser.Parse(v.ContentJson);
                    }
                }
            }
            if (entry.Entity is KgStagedFact fact) WikidataParser.ValidateFact(fact);
            if (entry.Entity is KgStagedEntity candidate && (!WikidataClient.IsQid(candidate.ExternalId) || !long.TryParse(candidate.SourceRevision, out var sourceRevision) || sourceRevision <= 0 ||
                    candidate.ParserVersion != WikidataParser.Version || string.IsNullOrWhiteSpace(candidate.Label) || candidate.Label.Length > 255 || candidate.Status is not ("pending" or "quarantined")))
                throw new ArgumentException("Ứng viên staging thiếu danh tính nguồn, phiên bản hoặc trạng thái hợp lệ.");
        }
        ValidateOperationalAggregate(added);
        ValidatePricingAggregate(added);
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is KgAssertion)
            {
                if (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && p.Metadata.Name != nameof(KgAssertion.RecordedTo)))
                    throw new InvalidOperationException("Khẳng định đã lưu là bất biến; tạo phiên bản mới thay vì ghi đè.");
                var recordedTo = entry.Property(nameof(KgAssertion.RecordedTo));
                if (recordedTo.IsModified && (recordedTo.OriginalValue != null || recordedTo.CurrentValue == null))
                    throw new InvalidOperationException("Không mở lại hoặc viết lại khoảng lịch sử đã đóng.");
            }
            else if (entry.Entity is KgEntity && (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && p.Metadata.Name is not (nameof(KgEntity.Visibility) or nameof(KgEntity.Lifecycle)))))
                throw new InvalidOperationException("Danh tính, loại và phiên bản entity là bất biến.");
            else if (entry.Entity is KgLegacyBinding && (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && p.Metadata.Name is not (nameof(KgLegacyBinding.OriginRevision) or nameof(KgLegacyBinding.LastSeenAt)))))
                throw new InvalidOperationException("KG-1 không tự thay đổi khóa hoặc đích ánh xạ legacy.");
            else if(entry.Entity is KgDocumentVersion erased && entry.State==EntityState.Modified && RetentionEraseVersion==erased.Id && erased.ContentJson==null &&
                entry.Property(nameof(KgDocumentVersion.ContentJson)).OriginalValue!=null && entry.Properties.All(p=>!p.IsModified || p.Metadata.Name==nameof(KgDocumentVersion.ContentJson)))
                continue;
            else if (entry.Entity is KgScheduleState or KgWorkerState && entry.State==EntityState.Deleted)
                throw new InvalidOperationException("Không xóa checkpoint vận hành qua đường ghi thông thường.");
            else if (entry.Entity is not (KgLegacyBinding or KgImportRun or KgEntity or KgIngestionJob or KgIngestionItem or KgScheduleState or KgWorkerState))
                throw new InvalidOperationException("Dữ liệu tri thức và bằng chứng đã lưu là bất biến; tạo phiên bản mới.");
        }
    }
    public override int SaveChanges(bool acceptAllChangesOnSuccess) { GuardHistory(); return base.SaveChanges(acceptAllChangesOnSuccess); }
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    { GuardHistory(); return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }
}
