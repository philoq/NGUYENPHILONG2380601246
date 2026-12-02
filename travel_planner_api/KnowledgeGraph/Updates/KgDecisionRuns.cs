using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgDecisionRun
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public int ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string RuleVersion { get; set; }="";
    public string RuleHash { get; set; }="";
    public string PreviewToken { get; set; }="";
    public string PayloadJson { get; set; }="";
    public string PayloadHash { get; set; }="";
    public string ServiceIdentity { get; set; }="kg63-rule-evaluator-v1";
}
public sealed class KgDecisionRetraction
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public Guid RunId { get; set; }
    public int ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Note { get; set; }="";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgDecisionRun> DecisionRuns=>Set<KgDecisionRun>();
    public DbSet<KgDecisionRetraction> DecisionRetractions=>Set<KgDecisionRetraction>();
    private static void ConfigureDecisionRuns(ModelBuilder m)
    {
        m.Entity<KgDecisionRun>(b=>{
            b.ToTable("KgDecisionRuns",t=>{t.HasCheckConstraint("CK_KgDecisionRuns_Json","ISJSON([PayloadJson])=1");t.HasTrigger("TR_KgDecisionRuns_Immutable");});b.HasKey(x=>x.Id);
            b.Property(x=>x.RuleVersion).HasMaxLength(60);b.Property(x=>x.RuleHash).HasMaxLength(64);b.Property(x=>x.PreviewToken).HasMaxLength(64);
            b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.ServiceIdentity).HasMaxLength(80);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>new{x.ActorId,x.PreviewToken}).IsUnique();b.HasIndex(x=>x.CreatedAt);
        });
        m.Entity<KgDecisionRetraction>(b=>{
            b.ToTable("KgDecisionRetractions",t=>t.HasTrigger("TR_KgDecisionRetractions_Immutable"));b.HasKey(x=>x.Id);b.Property(x=>x.Note).HasMaxLength(1000);
            b.HasIndex(x=>x.RunId).IsUnique();b.HasOne<KgDecisionRun>().WithMany().HasForeignKey(x=>x.RunId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
public sealed record KgDecisionRunRequest(string Token,string? After=null,int Limit=20);
public sealed record KgDecisionRetractRequest(string Note);
public sealed record KgDecisionRunView(Guid Id,DateTime CreatedAt,int ActorId,string RuleVersion,string PayloadHash,string ServiceIdentity,string Status,
    KgDecisionPreview Report,bool IsCurrentPreview,bool PublicationEnabled=false);

public sealed class KgDecisionRuns(KnowledgeGraphDbContext kg,KgDecisionPolicy policy,CatalogAccess access)
{
    private static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true};
    public async Task<KgDecisionPreview> Preview(string? after=null,int limit=20,CancellationToken ct=default)
    {access.RequireEditor();return await policy.Preview(after,limit,ct);}
    public async Task<KgDecisionRunView> Create(KgDecisionRunRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();Guid id=Guid.Empty;
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            try
            {
                if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:DecisionRun',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Decision run busy.',1;",ct);
                var fresh=await policy.Preview(request.After,request.Limit,ct);
                if(fresh.Token!=request.Token)throw new DbUpdateConcurrencyException("Đánh giá nguồn đã đổi; chạy lại preview trước khi ghi lô thử.");
                var existing=await kg.DecisionRuns.AsNoTracking().SingleOrDefaultAsync(r=>r.ActorId==access.UserId && r.PreviewToken==fresh.Token,ct);
                if(existing!=null){id=existing.Id;await tx.CommitAsync(ct);return;}
                // Durable audit contains only codes, references and digests, not copied source labels/values or coarse precision numbers.
                var archived=fresh with{Items=fresh.Items.Select(i=>i with{Label=null,DeclaredPrecisionDegrees=null}).ToArray()};
                var payload=JsonSerializer.Serialize(archived);var run=new KgDecisionRun{ActorId=access.UserId,CreatedAt=DateTime.UtcNow,
                    RuleVersion=fresh.Version,RuleHash=fresh.RuleHash,PreviewToken=fresh.Token,PayloadJson=payload,PayloadHash=KgOntology.Hash(payload)};
                kg.DecisionRuns.Add(run);await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);id=run.Id;
            }
            catch{kg.ChangeTracker.Clear();throw;}
        });
        return await Read(id,ct);
    }
    public async Task<KgDecisionRunView> Read(Guid id,CancellationToken ct=default)
    {
        access.RequireEditor();var run=await kg.DecisionRuns.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id,ct)??throw new KeyNotFoundException("Không tìm thấy lô chạy thử.");
        if(KgOntology.Hash(run.PayloadJson)!=run.PayloadHash)throw new InvalidDataException("Decision-run payload hash mismatch.");
        var stored=JsonSerializer.Deserialize<KgDecisionPreview>(run.PayloadJson,Json)!;
        var current=await policy.Preview(stored.After,stored.Limit,ct);
        var items=new List<KgDecisionItem>();
        foreach(var item in stored.Items)
        {
            if(item.CandidateId.HasValue && await kg.StagedEntities.AnyAsync(c=>c.Id==item.CandidateId,ct))
            {
                var snapshot=await new KgUpdateSnapshotReader(kg).Read(item.CandidateId.Value,ct);
                if(snapshot.Hash!="")
                {
                    double? precision=null;var coords=snapshot.Values.Where(v=>v.Field=="coordinate").ToArray();
                    if(coords.Length==1){using var j=JsonDocument.Parse(coords[0].Value.ValueJson);if(j.RootElement.TryGetProperty("precisionDegrees",out var p) && p.ValueKind==JsonValueKind.Number && p.TryGetDouble(out var n))precision=n;}
                    items.Add(item with{Label=snapshot.Candidate.Label,DeclaredPrecisionDegrees=precision});continue;
                }
            }
            items.Add(item with{Label=null,DeclaredPrecisionDegrees=null,Proofs=[],Reasons=item.Reasons.Append("historical_source_not_currently_accessible").ToArray()});
        }
        var revoked=await kg.DecisionRetractions.AnyAsync(r=>r.RunId==id,ct);
        return new(run.Id,run.CreatedAt,run.ActorId,run.RuleVersion,run.PayloadHash,run.ServiceIdentity,revoked?"retracted":"recorded_dry_run",stored with{Items=items.ToArray()},stored.Token==current.Token);
    }
    public async Task<object> List(int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        return await kg.DecisionRuns.AsNoTracking().OrderByDescending(r=>r.CreatedAt).ThenBy(r=>r.Id).Skip((page-1)*20).Take(20)
            .Select(r=>new{r.Id,r.CreatedAt,r.ActorId,r.RuleVersion,r.PayloadHash,Retracted=kg.DecisionRetractions.Any(x=>x.RunId==r.Id),PublicationEnabled=false}).ToArrayAsync(ct);
    }
    public async Task<KgDecisionRunView> Retract(Guid id,KgDecisionRetractRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();var note=request.Note?.Trim();if(string.IsNullOrWhiteSpace(note) || note.Length>1000 || note.Any(c=>char.IsControl(c) && c!='\n' && c!='\r' && c!='\t'))
            throw new ArgumentException("Nhập lý do thu hồi tối đa 1.000 ký tự.");
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            try
            {
                if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:DecisionRun',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Decision run busy.',1;",ct);
                if(!await kg.DecisionRuns.AnyAsync(r=>r.Id==id,ct))throw new KeyNotFoundException("Không tìm thấy lô chạy thử.");
                if(!await kg.DecisionRetractions.AnyAsync(r=>r.RunId==id,ct))kg.DecisionRetractions.Add(new(){RunId=id,ActorId=access.UserId,CreatedAt=DateTime.UtcNow,Note=note});
                await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            }
            catch{kg.ChangeTracker.Clear();throw;}
        });
        return await Read(id,ct);
    }
}
