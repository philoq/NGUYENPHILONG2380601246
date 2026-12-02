using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgSupplementRun
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid DocumentVersionId {get;set;}
    public int CatalogId {get;set;}
    public string CatalogRevision {get;set;}="";
    public string PreviewToken {get;set;}="";
    public string ParserVersion {get;set;}="";
    public string RuleVersion {get;set;}="";
    public int ActorId {get;set;}
    public DateTime CreatedAt {get;set;}
    public string PayloadJson {get;set;}="";
    public string PayloadHash {get;set;}="";
}
public sealed class KgSupplementProposal
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid RunId {get;set;}
    public string ExternalId {get;set;}="";
    public string State {get;set;}="";
    public string PayloadJson {get;set;}="";
    public string PayloadHash {get;set;}="";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgSupplementRun> SupplementRuns=>Set<KgSupplementRun>();
    public DbSet<KgSupplementProposal> SupplementProposals=>Set<KgSupplementProposal>();
    internal static void ConfigureSupplementStaging(ModelBuilder m)
    {
        m.Entity<KgSupplementRun>(b=>{
            b.ToTable("KgSupplementRuns",t=>{t.HasTrigger("TR_KgSupplementRuns_Immutable");t.HasCheckConstraint("CK_KgSupplementRuns_Json","ISJSON([PayloadJson])=1");});b.HasKey(x=>x.Id);
            b.Property(x=>x.CatalogRevision).HasMaxLength(64);b.Property(x=>x.PreviewToken).HasMaxLength(64);b.Property(x=>x.ParserVersion).HasMaxLength(60);b.Property(x=>x.RuleVersion).HasMaxLength(60);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>new{x.CatalogId,x.PreviewToken}).IsUnique();b.HasIndex(x=>x.CreatedAt);b.HasIndex(x=>x.DocumentVersionId);
            b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x=>x.DocumentVersionId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgSupplementProposal>(b=>{
            b.ToTable("KgSupplementProposals",t=>{t.HasTrigger("TR_KgSupplementProposals_Immutable");t.HasCheckConstraint("CK_KgSupplementProposals_Json","ISJSON([PayloadJson])=1");t.HasCheckConstraint("CK_KgSupplementProposals_State","[State] IN ('pending_review','held_ambiguous','held_conflict','held_incomplete')");});b.HasKey(x=>x.Id);
            b.Property(x=>x.ExternalId).HasMaxLength(40);b.Property(x=>x.State).HasMaxLength(30);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>new{x.RunId,x.ExternalId}).IsUnique();b.HasOne<KgSupplementRun>().WithMany().HasForeignKey(x=>x.RunId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
public sealed record KgSupplementChange(string Field,string Status,string? Before,string? Proposed,string? Locator);
public sealed record KgSupplementProposalBody(OsmSupplementMatch Candidate,KgSupplementChange[] Changes);
public sealed record KgSupplementStageRequest(int CatalogId,string Token);
public sealed record KgSupplementRunBody(string Rule,Guid PolicyId,string PolicyVersion,string Attribution,string LicenseUrl,OsmSupplementPreview Snapshot);
