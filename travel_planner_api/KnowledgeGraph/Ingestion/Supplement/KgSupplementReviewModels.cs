using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgSupplementReviewBatch
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid ProposalId {get;set;}
    public int CatalogId {get;set;}
    public int CatalogSequence {get;set;}
    public int ActorId {get;set;}
    public DateTime CreatedAt {get;set;}
    public string PreviewToken {get;set;}="";
    public string RequestHash {get;set;}="";
    public string PayloadJson {get;set;}="";
    public string PayloadHash {get;set;}="";
}
public sealed class KgSupplementFieldDecision
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid BatchId {get;set;}
    public Guid ProposalId {get;set;}
    public int CatalogId {get;set;}
    public string Field {get;set;}="";
    public string Action {get;set;}="";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgSupplementReviewBatch> SupplementReviewBatches=>Set<KgSupplementReviewBatch>();
    public DbSet<KgSupplementFieldDecision> SupplementFieldDecisions=>Set<KgSupplementFieldDecision>();
    internal static void ConfigureSupplementReview(ModelBuilder m)
    {
        m.Entity<KgSupplementReviewBatch>(b=>{
            b.ToTable("KgSupplementReviewBatches",t=>{t.HasTrigger("TR_KgSupplementReviewBatches_Immutable");t.HasCheckConstraint("CK_KgSupplementReviewBatches_Json","ISJSON([PayloadJson])=1");t.HasCheckConstraint("CK_KgSupplementReviewBatches_Sequence","[CatalogSequence]>0");});b.HasKey(x=>x.Id);
            b.Property(x=>x.PreviewToken).HasMaxLength(64);b.Property(x=>x.RequestHash).HasMaxLength(64);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>new{x.ProposalId,x.ActorId,x.PreviewToken,x.RequestHash}).IsUnique();b.HasIndex(x=>new{x.CatalogId,x.CatalogSequence}).IsUnique();
            b.HasOne<KgSupplementProposal>().WithMany().HasForeignKey(x=>x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<KgSupplementFieldDecision>(b=>{
            b.ToTable("KgSupplementFieldDecisions",t=>{t.HasTrigger("TR_KgSupplementFieldDecisions_Immutable");t.HasTrigger("TR_KgSupplementFieldDecisions_Scope");t.HasCheckConstraint("CK_KgSupplementFieldDecisions_Action","[Action] IN ('accept','reject') AND NOT ([Field]='photon.name' AND [Action]='accept')");t.HasCheckConstraint("CK_KgSupplementFieldDecisions_Field","[Field] IN ('photon.name','photon.housenumber','photon.street','photon.latitude','photon.longitude')");});b.HasKey(x=>x.Id);
            b.Property(x=>x.Field).HasMaxLength(80);b.Property(x=>x.Action).HasMaxLength(10);b.HasIndex(x=>new{x.ProposalId,x.Field}).IsUnique();b.HasIndex(x=>new{x.CatalogId,x.Field});
            b.HasOne<KgSupplementReviewBatch>().WithMany().HasForeignKey(x=>x.BatchId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgSupplementProposal>().WithMany().HasForeignKey(x=>x.ProposalId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
public sealed record KgSupplementFieldChoice(string Field,string Action);
public sealed record KgSupplementReviewRequest(Guid ProposalId,string Token,KgSupplementFieldChoice[] Fields,string Note);
public sealed record KgSupplementReviewField(string Field,string? Before,string? Proposed,string? Locator,bool CanAccept,string[] Reasons,string? Decision);
public sealed record KgSupplementReviewPreview(Guid ProposalId,int CatalogId,string CatalogRevision,int CatalogSequence,string Token,string OriginalState,KgSupplementReviewField[] Fields,string[] Issues);
public sealed record KgSupplementAppliedField(Guid DecisionId,string Field,string Action,string? Before,string? Value,string? Locator);
public sealed record KgSupplementReviewBody(string Rule,OsmSupplementTarget Target,string TargetHash,Guid DocumentVersionId,string DocumentHash,string ExternalId,string SourceUrl,string Attribution,string LicenseUrl,DateTime RetentionDeadline,string Note,KgSupplementAppliedField[] Fields,
    string DecisionMethod="manual",string? AutomationPolicy=null,string? AutomationKey=null,int? AutomationExpectedRows=null);
public sealed record KgCatalogSupplementField(string Field,string? Value,bool Readable,Guid DecisionId,Guid BatchId,int ActorId,DateTime CreatedAt,string? SourceUrl,string? Attribution,string? LicenseUrl,DateTime? RetentionDeadline,string Reason);
