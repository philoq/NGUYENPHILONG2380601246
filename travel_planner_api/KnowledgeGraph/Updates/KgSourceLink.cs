using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgSourceLink
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public Guid SourceId { get; set; }
    public string ExternalId { get; set; }="";
    public string EntityType { get; set; }="";
    public Guid EntityId { get; set; }
    public int CatalogId { get; set; }
    public string ScopeCode { get; set; }=WikidataClient.Scope;
    public string State { get; set; }="active";
    public Guid BaselineCandidateId { get; set; }
    public Guid BaselineDocumentVersionId { get; set; }
    public string BaselineSourceRevision { get; set; }="";
    public string ParserVersion { get; set; }="";
    public int ReceiptAuditId { get; set; }
    public string ReceiptHash { get; set; }="";
    public string CatalogRevision { get; set; }="";
    public string RuleVersion { get; set; }=KgSourceUpdates.Rule;
    public int IndexedBy { get; set; }
    public DateTime IndexedAt { get; set; }
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgSourceLink> SourceLinks=>Set<KgSourceLink>();
    private static void ConfigureSourceUpdates(ModelBuilder m)
    {
        m.Entity<KgSourceLink>(b=>{
            b.ToTable("KgSourceLinks",t=>t.HasCheckConstraint("CK_KgSourceLinks_State","[State] IN ('active','retracted')"));b.HasKey(x=>x.Id);
            b.Property(x=>x.ExternalId).HasMaxLength(30);b.Property(x=>x.EntityType).HasMaxLength(60);b.Property(x=>x.ScopeCode).HasMaxLength(50);
            b.Property(x=>x.State).HasMaxLength(20);b.Property(x=>x.BaselineSourceRevision).HasMaxLength(40);b.Property(x=>x.ParserVersion).HasMaxLength(60);
            b.Property(x=>x.ReceiptHash).HasMaxLength(64);b.Property(x=>x.CatalogRevision).HasMaxLength(64);b.Property(x=>x.RuleVersion).HasMaxLength(60);
            b.HasIndex(x=>new{x.SourceId,x.ExternalId,x.EntityType}).IsUnique();b.HasIndex(x=>x.ReceiptAuditId).IsUnique();
            b.HasIndex(x=>new{x.ScopeCode,x.State,x.CatalogId});
            b.HasOne<KgSource>().WithMany().HasForeignKey(x=>x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgEntity>().WithMany().HasForeignKey(x=>x.EntityId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgStagedEntity>().WithMany().HasForeignKey(x=>x.BaselineCandidateId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x=>x.BaselineDocumentVersionId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
