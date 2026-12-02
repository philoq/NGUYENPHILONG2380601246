using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgRetentionAssessment
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public int ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string RuleVersion { get; set; }="";
    public string PreviewToken { get; set; }="";
    public string PayloadJson { get; set; }="";
    public string PayloadHash { get; set; }="";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgRetentionAssessment> RetentionAssessments=>Set<KgRetentionAssessment>();
    private static void ConfigureRetention(ModelBuilder m)
    {
        m.Entity<KgRetentionAssessment>(b=>{
            b.ToTable("KgRetentionAssessments",t=>{t.HasCheckConstraint("CK_KgRetentionAssessments_Json","ISJSON([PayloadJson])=1");t.HasTrigger("TR_KgRetentionAssessments_Immutable");});b.HasKey(x=>x.Id);
            b.Property(x=>x.RuleVersion).HasMaxLength(60);b.Property(x=>x.PreviewToken).HasMaxLength(64);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>new{x.ActorId,x.PreviewToken}).IsUnique();b.HasIndex(x=>x.CreatedAt);
        });
    }
}
public sealed record KgRetentionRefs(int Evidence,int AssertionLinks,int Staging,int Extractions,int SourceLinks,int FetchAttempts,int DiscoveryJobs,int? SavedTrips,int? PlanSnapshots,int? CatalogAudits,int? DecisionRuns,int SupplementRuns=0);
public sealed record KgRetentionItem(Guid VersionId,string ContentHash,DateTimeOffset Deadline,string State,string Action,KgRetentionRefs References,bool HistoryScanComplete,string PolicyDigest,bool ContentPresent=true);
public sealed record KgRetentionPreview(string Rule,string Token,DateTimeOffset CheckedAt,int ExpiredTotal,int DueWithin7DaysTotal,KgRetentionItem[] Items,
    Guid? After,int Limit,bool HasNext,Guid? NextCursor,bool DeletionEnabled=false,bool ManualErasureEnabled=false);
public sealed record KgRetentionRequest(string Token,Guid? After=null,int Limit=10);
public sealed record KgRetentionReceipt(Guid Id,int ActorId,DateTime CreatedAt,string RuleVersion,string PayloadHash,KgRetentionPreview Report,bool DeletionEnabled=false);

// Assessment only: source payloads are never read/copied, and no delete/content-erasure operation is exposed.
public sealed class KgRetention(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,TimeProvider? clock=null,IConfiguration? configuration=null)
{
    public const string Rule="kg643-retention-review-v1";
    public async Task<KgRetentionPreview> Preview(Guid? after=null,int limit=10,CancellationToken ct=default)
    {
        access.RequireEditor();if(limit is <1 or >20 || after==Guid.Empty)throw new ArgumentException("Chọn 1–20 tài liệu và cursor hợp lệ.");
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(25));var token=budget.Token;
        var checkedAt=(clock??TimeProvider.System).GetUtcNow();var now=checkedAt.UtcDateTime;var until=now.AddDays(7);
        var expired=await kg.DocumentVersions.CountAsync(v=>v.RetentionDeadline<=now,token);
        var due=await kg.DocumentVersions.CountAsync(v=>v.RetentionDeadline>now && v.RetentionDeadline<=until,token);
        var query=kg.DocumentVersions.AsNoTracking().Where(v=>v.RetentionDeadline<=until);
        if(after.HasValue)query=query.Where(v=>v.Id.CompareTo(after.Value)>0);
        var versions=await query.OrderBy(v=>v.Id).Select(v=>new{v.Id,v.ContentHash,v.RetentionDeadline,v.PolicyId,ContentPresent=v.ContentJson!=null}).Take(limit+1).ToArrayAsync(token);
        var tripScope=await db.Itineraries.CountAsync(token)<=2000;var snapshotScope=await db.PlanSnapshots.CountAsync(token)<=2000;var catalogAuditScope=await db.LocationCatalogAudits.CountAsync(token)<=2000;var decisionScope=await kg.DecisionRuns.CountAsync(token)<=2000;
        var items=new List<KgRetentionItem>();
        foreach(var v in versions.Take(limit))
        {
            var evidence=kg.Evidence.AsNoTracking().Where(e=>e.DocumentVersionId==v.Id);
            var evidenceCount=await evidence.CountAsync(token);
            // Count historical assertions too: closing a claim does not remove its evidence lineage.
            var assertionLinks=await (from l in kg.AssertionEvidence.AsNoTracking() join e in evidence on l.EvidenceId equals e.Id select l).CountAsync(token);
            var versionKey=v.Id.ToString().ToLowerInvariant();var hash=v.ContentHash.ToLowerInvariant();
            var validHash=hash.Length==64 && hash.All(Uri.IsHexDigit);
            var trips=tripScope && validHash?(int?)await db.Itineraries.CountAsync(s=>s.AiPlanningInputJson!=null && (s.AiPlanningInputJson.ToLower().Contains(versionKey) || s.AiPlanningInputJson.ToLower().Contains(hash)),token):null;
            var snapshots=snapshotScope && validHash?(int?)await db.PlanSnapshots.CountAsync(s=>s.PayloadJson.ToLower().Contains(versionKey) || s.PayloadJson.ToLower().Contains(hash),token):null;
            var audits=catalogAuditScope && validHash?(int?)await db.LocationCatalogAudits.CountAsync(a=>a.After!=null && (a.After.ToLower().Contains(versionKey) || a.After.ToLower().Contains(hash)) ||
                a.Before!=null && (a.Before.ToLower().Contains(versionKey) || a.Before.ToLower().Contains(hash)),token):null;
            var decisions=decisionScope && validHash?(int?)await kg.DecisionRuns.CountAsync(r=>r.PayloadJson.ToLower().Contains(versionKey) || r.PayloadJson.ToLower().Contains(hash),token):null;
            var refs=new KgRetentionRefs(evidenceCount,assertionLinks,await kg.StagedEntities.CountAsync(c=>c.DocumentVersionId==v.Id,token),
                await kg.ExtractionRuns.CountAsync(r=>r.DocumentVersionId==v.Id,token),await kg.SourceLinks.CountAsync(l=>l.BaselineDocumentVersionId==v.Id,token),
                await kg.FetchAttempts.CountAsync(a=>a.DocumentVersionId==v.Id,token),await kg.IngestionJobs.CountAsync(j=>j.DiscoveryVersionId==v.Id,token),trips,snapshots,audits,decisions,await kg.SupplementRuns.CountAsync(r=>r.DocumentVersionId==v.Id,token));
            var complete=trips.HasValue && snapshots.HasValue && audits.HasValue && decisions.HasValue;
            var referenced=refs.Evidence+refs.AssertionLinks+refs.Staging+refs.Extractions+refs.SourceLinks+refs.FetchAttempts+refs.DiscoveryJobs+
                (refs.SavedTrips??0)+(refs.PlanSnapshots??0)+(refs.CatalogAudits??0)+(refs.DecisionRuns??0)+refs.SupplementRuns>0;
            var state=v.RetentionDeadline<=now?"expired":"upcoming";
            var action=!v.ContentPresent?"payload_absent":state=="upcoming"?"not_due":!complete?"review_incomplete_history":referenced?"review_preserve_lineage":"review_unreferenced";
            var p=await kg.Policies.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==v.PolicyId,token);
            var current=p==null?[]:await kg.Policies.AsNoTracking().Where(n=>n.SourceId==p.SourceId).OrderByDescending(n=>n.RecordedAt).ThenBy(n=>n.Id).Take(2).ToArrayAsync(token);
            var digest=KgOntology.Hash(JsonSerializer.Serialize(new{Stored=p,Current=current}));
            items.Add(new(v.Id,v.ContentHash,new DateTimeOffset(DateTime.SpecifyKind(v.RetentionDeadline!.Value,DateTimeKind.Utc)),state,action,refs,complete,digest,v.ContentPresent));
        }
        var rows=items.ToArray();var hasNext=versions.Length>limit;
        var stamp=KgOntology.Hash(JsonSerializer.Serialize(new{Rule,After=after,Limit=limit,Expired=expired,Due=due,Items=rows,HasNext=hasNext}));
        return new(Rule,stamp,checkedAt,expired,due,rows,after,limit,hasNext,hasNext?rows[^1].VersionId:null,ManualErasureEnabled:configuration?.GetValue<bool>("KnowledgeGraph:Retention:ManualErasureEnabled")==true);
    }
    public async Task<KgRetentionReceipt> Record(KgRetentionRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();if(request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit))throw new ArgumentException("Cần token preview hợp lệ.");
        Guid id=Guid.Empty;
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:RetentionAssessment',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Retention assessment busy.',1;",ct);
            var fresh=await Preview(request.After,request.Limit,ct);if(fresh.Token!=request.Token)throw new DbUpdateConcurrencyException("Thời hạn, tham chiếu hoặc quyền nguồn đã đổi; xem lại preview trước khi ghi.");
            var existing=await kg.RetentionAssessments.AsNoTracking().SingleOrDefaultAsync(a=>a.ActorId==access.UserId && a.PreviewToken==fresh.Token,ct);
            if(existing!=null)id=existing.Id;
            else
            {
                var payload=JsonSerializer.Serialize(fresh);var audit=new KgRetentionAssessment{ActorId=access.UserId,CreatedAt=DateTime.UtcNow,RuleVersion=Rule,PreviewToken=fresh.Token,PayloadJson=payload,PayloadHash=KgOntology.Hash(payload)};
                kg.RetentionAssessments.Add(audit);await kg.SaveChangesAsync(ct);id=audit.Id;
            }
            await tx.CommitAsync(ct);
        });
        return await Read(id,ct);
    }
    public async Task<KgRetentionReceipt> Read(Guid id,CancellationToken ct=default)
    {
        access.RequireEditor();var row=await kg.RetentionAssessments.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==id,ct)??throw new KeyNotFoundException("Không có biên bản retention.");
        if(KgOntology.Hash(row.PayloadJson)!=row.PayloadHash)throw new InvalidDataException("Biên bản không khớp hash.");
        return new(row.Id,row.ActorId,row.CreatedAt,row.RuleVersion,row.PayloadHash,JsonSerializer.Deserialize<KgRetentionPreview>(row.PayloadJson)!);
    }
    public async Task<object> History(int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        return new{Page=page,Total=await kg.RetentionAssessments.CountAsync(ct),Items=await kg.RetentionAssessments.AsNoTracking().OrderByDescending(a=>a.CreatedAt).ThenBy(a=>a.Id).Skip((page-1)*20).Take(20)
            .Select(a=>new{a.Id,a.ActorId,a.CreatedAt,a.RuleVersion,a.PayloadHash}).ToArrayAsync(ct),DeletionEnabled=false};
    }
}
