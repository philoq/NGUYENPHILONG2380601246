using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public static class KgRetentionContent
{
    public static bool Available(KgDocumentVersion v)=>v.ContentJson!=null && (v.RetentionDeadline==null || v.RetentionDeadline>DateTime.UtcNow);
    public static void Require(KgDocumentVersion v){if(!Available(v))throw new InvalidOperationException("Nội dung nguồn hết hạn hoặc không còn; cần đối chiếu metadata trong mục retention.");}
}

public sealed class KgRetentionErasure
{
    public Guid Id { get; set; }=Guid.NewGuid();
    public Guid VersionId { get; set; }
    public int ActorId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string ContentHash { get; set; }="";
    public string PayloadJson { get; set; }="";
    public string PayloadHash { get; set; }="";
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgRetentionErasure> RetentionErasures=>Set<KgRetentionErasure>();
    internal Guid? RetentionEraseVersion { get; set; }
    private static void ConfigureRetentionExecution(ModelBuilder m)
    {
        m.Entity<KgRetentionErasure>(b=>{
            b.ToTable("KgRetentionErasures",t=>{t.HasCheckConstraint("CK_KgRetentionErasures_Json","ISJSON([PayloadJson])=1");t.HasTrigger("TR_KgRetentionErasures_Immutable");});b.HasKey(x=>x.Id);
            b.Property(x=>x.ContentHash).HasMaxLength(64);b.Property(x=>x.PayloadHash).HasMaxLength(64);b.Property(x=>x.PayloadJson).HasColumnType("nvarchar(max)");
            b.HasIndex(x=>x.VersionId).IsUnique();b.HasOne<KgDocumentVersion>().WithMany().HasForeignKey(x=>x.VersionId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
public sealed record KgRetentionEraseRequest(Guid VersionId,string Token,Guid? After=null,int Limit=10);
public sealed record KgRetentionEraseReceipt(Guid Id,Guid VersionId,int ActorId,DateTime CreatedAt,string ContentHash,string PayloadHash);

// Only orphan payloads may be erased. A referenced snapshot needs a separate derivative/lineage plan.
public sealed class KgRetentionExecution(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,IConfiguration config,TimeProvider? clock=null)
{
    public async Task<object> History(int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        var rows=await kg.RetentionErasures.AsNoTracking().OrderByDescending(e=>e.CreatedAt).ThenBy(e=>e.Id).Skip((page-1)*20).Take(20).ToArrayAsync(ct);
        if(rows.Any(e=>KgOntology.Hash(e.PayloadJson)!=e.PayloadHash))throw new InvalidDataException("Biên bản xử lý không khớp hash.");
        return new{Page=page,Total=await kg.RetentionErasures.CountAsync(ct),Items=rows.Select(Receipt).ToArray()};
    }
    public async Task<KgRetentionEraseReceipt> Erase(KgRetentionEraseRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();
        if(!config.GetValue<bool>("KnowledgeGraph:Retention:ManualErasureEnabled"))throw new InvalidOperationException("Xử lý nội dung hết hạn thủ công chưa bật; không có nội dung nào bị xóa.");
        if(request.VersionId==Guid.Empty || request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit))throw new ArgumentException("Cần ID và token preview hợp lệ.");
        KgRetentionEraseReceipt? receipt=null;
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();
            var ownsTransaction=kg.Database.CurrentTransaction==null;
            var tx=kg.Database.CurrentTransaction??await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            await using var owned=ownsTransaction?tx:null;
            // SQL history scans share the same serializable transaction: no cross-context reference race.
            TravelPlannerDbContext? shared=null;
            try
            {
                var main=db;
                if(kg.Database.IsSqlServer())
                {
                    await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:RetentionErase',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Retention erasure busy.',1;",ct);
                    shared=new(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(kg.Database.GetDbConnection()).Options);
                    await shared.Database.UseTransactionAsync(tx.GetDbTransaction(),ct);main=shared;
                }
                var existing=await kg.RetentionErasures.AsNoTracking().SingleOrDefaultAsync(e=>e.VersionId==request.VersionId,ct);
                if(existing!=null)
                {
                    if(KgOntology.Hash(existing.PayloadJson)!=existing.PayloadHash || await kg.DocumentVersions.AnyAsync(v=>v.Id==request.VersionId && v.ContentJson!=null,ct))throw new InvalidDataException("Biên bản xử lý không khớp trạng thái nguồn.");
                    receipt=Receipt(existing);if(ownsTransaction)await tx.CommitAsync(ct);return;
                }
                var preview=await new KgRetention(kg,main,access,clock).Preview(request.After,request.Limit,ct);
                if(preview.Token!=request.Token)throw new DbUpdateConcurrencyException("Preview đã đổi; kiểm tra lại trước khi xử lý nội dung.");
                var item=preview.Items.SingleOrDefault(i=>i.VersionId==request.VersionId)??throw new ArgumentException("Tài liệu không nằm trong trang đã xem.");
                if(item.Action!="review_unreferenced" || !item.HistoryScanComplete || !item.ContentPresent)throw new InvalidOperationException("Chỉ xử lý tài liệu quá hạn, đủ kiểm tra lịch sử và không còn tham chiếu.");
                var version=await kg.DocumentVersions.SingleAsync(v=>v.Id==item.VersionId,ct);
                var document=await kg.Documents.AsNoTracking().SingleAsync(d=>d.Id==version.DocumentId,ct);
                var policies=await kg.Policies.AsNoTracking().Where(p=>p.SourceId==document.SourceId).OrderByDescending(p=>p.RecordedAt).ThenBy(p=>p.Id).Take(2).ToArrayAsync(ct);
                var now=(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
                if(policies.Length==0 || policies[0].RecordedAt>now || policies.Length>1 && policies[0].RecordedAt==policies[1].RecordedAt ||
                    policies[0].Status!="approved" || !policies[0].AllowStoreMetadata || policies[0].ExpiresAt<=now || version.RetentionDeadline==null || version.RetentionDeadline>now)
                    throw new InvalidOperationException("Chưa đủ quyền giữ metadata truy vết hoặc chưa đến hạn; cần đối chiếu riêng.");
                var payload=JsonSerializer.Serialize(new{Rule="kg644-orphan-payload-v1",Preview=preview,VersionId=version.Id,BeforeHash=version.ContentHash,Outcome="payload_erased_metadata_preserved"});
                var audit=new KgRetentionErasure{VersionId=version.Id,ActorId=access.UserId,CreatedAt=now,ContentHash=version.ContentHash,PayloadJson=payload,PayloadHash=KgOntology.Hash(payload)};
                kg.RetentionErasures.Add(audit);await kg.SaveChangesAsync(ct);
                kg.RetentionEraseVersion=version.Id;version.ContentJson=null;
                await kg.SaveChangesAsync(ct);if(ownsTransaction)await tx.CommitAsync(ct);receipt=Receipt(audit);
            }
            finally{kg.RetentionEraseVersion=null;if(shared!=null)await shared.DisposeAsync();}
        });
        return receipt!;
    }
    static KgRetentionEraseReceipt Receipt(KgRetentionErasure e)=>new(e.Id,e.VersionId,e.ActorId,e.CreatedAt,e.ContentHash,e.PayloadHash);
}
