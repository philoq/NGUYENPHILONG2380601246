using System.Text.Json;
using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgPlaceQualityTask
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public string TaskKey {get;set;}="";
    public int CatalogId {get;set;}
    public string CatalogRevision {get;set;}="";
    public int ActorId {get;set;}
    public DateTime CreatedAt {get;set;}
    public string PayloadJson {get;set;}="";
    public string PayloadHash {get;set;}="";
}
public sealed class KgPlaceQualityAttempt
{
    public Guid Id {get;set;}=Guid.NewGuid();
    public Guid TaskId {get;set;}
    public int Number {get;set;}
    public int ActorId {get;set;}
    public DateTime CreatedAt {get;set;}
    public DateTime? RetryAt {get;set;}
    public Guid? StagingRunId {get;set;}
    public string State {get;set;}="";
    public string PayloadJson {get;set;}="";
    public string PayloadHash {get;set;}="";
}
public sealed record KgQualityTaskBody(string Rule,OsmSupplementTarget Target,string[] Issues,string[] Actions);
public sealed record KgQualityAttemptBody(string Rule,string[] Findings,string[] ProposedFields,bool CatalogChanged=false);
public sealed record KgQualityScanRequest(int After=0,int[]? CatalogIds=null);
public sealed record KgQualityRunRequest(int Limit=3,int[]? CatalogIds=null);

public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgPlaceQualityTask> PlaceQualityTasks=>Set<KgPlaceQualityTask>();
    public DbSet<KgPlaceQualityAttempt> PlaceQualityAttempts=>Set<KgPlaceQualityAttempt>();
    internal static void ConfigurePlaceQuality(ModelBuilder m)
    {
        m.Entity<KgPlaceQualityTask>(b=>{
            b.ToTable("KgPlaceQualityTasks",t=>{t.HasTrigger("TR_KgPlaceQualityTasks_Immutable");t.HasCheckConstraint("CK_KgPlaceQualityTasks_Json","ISJSON([PayloadJson])=1");});b.HasKey(x=>x.Id);
            b.Property(x=>x.TaskKey).HasMaxLength(64);b.Property(x=>x.CatalogRevision).HasMaxLength(64);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>x.TaskKey).IsUnique();b.HasIndex(x=>new{x.CatalogId,x.CreatedAt});
        });
        m.Entity<KgPlaceQualityAttempt>(b=>{
            b.ToTable("KgPlaceQualityAttempts",t=>{t.HasTrigger("TR_KgPlaceQualityAttempts_Immutable");t.HasCheckConstraint("CK_KgPlaceQualityAttempts_Json","ISJSON([PayloadJson])=1");t.HasCheckConstraint("CK_KgPlaceQualityAttempts_State","[State] IN ('needs_review','held','retry','blocked','obsolete','unchanged') AND [Number] BETWEEN 1 AND 3");});b.HasKey(x=>x.Id);
            b.Property(x=>x.State).HasMaxLength(20);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");b.HasIndex(x=>new{x.TaskId,x.Number}).IsUnique();b.HasIndex(x=>new{x.State,x.RetryAt});
            b.HasOne<KgPlaceQualityTask>().WithMany().HasForeignKey(x=>x.TaskId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<KgSupplementRun>().WithMany().HasForeignKey(x=>x.StagingRunId).OnDelete(DeleteBehavior.Restrict);
        });
    }
    static void ValidateQualityRecord(object entity)
    {
        if(entity is KgPlaceQualityTask t)
        {
            var body=JsonSerializer.Deserialize<KgQualityTaskBody>(t.PayloadJson);
            if(t.ActorId<=0 || t.CatalogId<=0 || t.TaskKey.Length!=64 || t.PayloadHash!=KgOntology.Hash(t.PayloadJson) || body==null || body.Rule!=KgPlaceQualityService.Rule ||
                body.Target.CatalogId!=t.CatalogId || body.Target.CatalogRevision!=t.CatalogRevision || body.Issues.Length is <1 or >20 || body.Actions.Length>20)throw new ArgumentException("Tác vụ chất lượng không hợp lệ.");
        }
        if(entity is KgPlaceQualityAttempt a)
        {
            var body=JsonSerializer.Deserialize<KgQualityAttemptBody>(a.PayloadJson);
            if(a.ActorId<=0 || a.Number is <1 or >3 || a.State is not ("needs_review" or "held" or "retry" or "blocked" or "obsolete" or "unchanged") ||
                (a.State=="retry")!=a.RetryAt.HasValue || a.PayloadHash!=KgOntology.Hash(a.PayloadJson) || body==null || body.Rule!=KgPlaceQualityService.Rule || body.CatalogChanged || body.Findings.Length>30 || body.ProposedFields.Length>5)
                throw new ArgumentException("Kết quả chất lượng không hợp lệ.");
        }
    }
}
