using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

// Application review contract; typed entities retain the frozen ontology 1.1.0.
public sealed record KgAccessDraft(Guid EntityId,string AccessKey,string Label,string Kind,string Mode,string Status,
    double Latitude,double Longitude,string PositionRole,string ConditionState,string? Conditions,int? WalkMinutes,
    string SourceUrl,DateTimeOffset SourceCheckedAt,string Note,DateTimeOffset? ValidFrom=null,DateTimeOffset? ValidTo=null);
public sealed record KgAccessDecision(Guid VersionId,string Revision,string Decision,string Note);
public sealed record KgAccessRow(Guid VersionId,string Revision,string State,KgAccessDraft Draft,string[] Blockers);
public sealed record KgAccessPage(KgAccessRow[] Items,int Page,bool HasMore);

public sealed class KgAccessReview(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,CatalogAccess access)
{
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static void Validate(KgAccessDraft d)
    {
        if(d.EntityId==Guid.Empty || !KgPricingContract.Key(d.AccessKey) || d.AccessKey.Length>100 ||
            string.IsNullOrWhiteSpace(d.Label) || d.Label.Length>160 || d.Kind is not ("entrance" or "exit" or "parking" or "boarding" or "dropoff" or "unknown") ||
            d.Mode is not ("car" or "motorbike" or "foot" or "unknown") || d.Status is not ("unknown" or "documented") ||
            !double.IsFinite(d.Latitude) || !double.IsFinite(d.Longitude) || Math.Abs(d.Latitude)>90 || Math.Abs(d.Longitude)>180 ||
            d.PositionRole is not ("entrance" or "parking" or "boarding" or "dropoff" or "point" or "centroid" or "viewpoint") ||
            d.ConditionState is not ("unknown" or "unrestricted" or "restricted" or "not_allowed") || d.Conditions?.Length>1000 ||
            d.ConditionState=="restricted" && string.IsNullOrWhiteSpace(d.Conditions) || d.WalkMinutes is <0 or >240 ||
            !Uri.TryCreate(d.SourceUrl,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo!="" || d.SourceUrl.Length>1000 ||
            d.SourceCheckedAt.Year<2000 || d.SourceCheckedAt>DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(d.Note) || d.Note.Length>2000 ||
            d.ValidFrom.HasValue && d.ValidTo.HasValue && d.ValidTo<=d.ValidFrom)
            throw new ArgumentException("Điểm tiếp cận cần đúng danh tính, tọa độ lat/lon, phương tiện, vai trò và nguồn HTTPS; thiếu điều kiện giữ unknown.");
    }
    internal async Task RequireRoot(Guid id,CancellationToken ct)
    {
        var root=await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==id,ct);
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==id && b.LegacyTable=="LocationCatalogEntries",ct);
        if(root==null || root.Lifecycle!="active" || root.Visibility=="private" || root.TypeCode is not ("Place" or "BusinessBranch") || binding==null ||
            !await legacy.LocationCatalogEntries.AnyAsync(e=>e.Id==binding.LegacyId && e.IsActive && e.Status=="approved",ct))
            throw new ArgumentException("Cần danh tính đang hoạt động đã duyệt và liên kết danh mục.");
    }
    public async Task<KgAccessRow> Submit(KgAccessDraft draft,CancellationToken ct)
    {
        access.RequireEditor(); Validate(draft);
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await Lock(ct);
            await RequireRoot(draft.EntityId,ct);
            if(!await kg.Contracts.AnyAsync(c=>c.Version=="1.1.0" && c.ContentHash==KgOntology.Operations.ContentHash,ct)) throw new InvalidOperationException("Cần hợp đồng KG-4.1.");
            var now=DateTime.UtcNow; var text=JsonSerializer.Serialize(draft,Json); var hash=KgOntology.Hash(text);
            var key=KgOntology.Hash(draft.EntityId+"|"+draft.AccessKey+"|"+draft.Mode+"|"+draft.SourceUrl);
            var source=await kg.Sources.SingleOrDefaultAsync(s=>s.SourceKey=="internal:access-review",ct);
            if(source==null) { source=new() { SourceKey="internal:access-review",Publisher="TravelPlanner access editor",SourceType="internal_review",CreatedAt=now }; kg.Add(source); }
            var policy=await kg.Policies.SingleOrDefaultAsync(p=>p.SourceId==source.Id && p.Version=="access-review-v1",ct);
            if(policy==null) { policy=new() { SourceId=source.Id,Version="access-review-v1",Status="approved",AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,AllowModelInference=false,RecordedAt=now,
                RightsBasis="Internal structured factual review with source links; no page/media capture or model-use permission inferred." }; kg.Add(policy); }
            var doc=await kg.Documents.SingleOrDefaultAsync(d=>d.SourceId==source.Id && d.DocumentKey==key,ct);
            if(doc==null) { doc=new() { SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:travelplanner:access:"+key,CreatedAt=now }; kg.Add(doc); }
            var v=await kg.DocumentVersions.SingleOrDefaultAsync(v=>v.DocumentId==doc.Id && v.ContentHash==hash,ct);
            if(v!=null) { await tx.CommitAsync(ct); return await Preview(v.Id,ct); }
            var run=new KgImportRun { Kind="access_proposal",ContractVersion="1.1.0",ActorKey="user:"+access.UserId,Status="completed",StartedAt=now,CompletedAt=now,RecordsImported=1 };
            v=new() { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=text,ContentHash=hash,ReferenceUrl=draft.SourceUrl,CaptureKind="legacy_record",RecordedAt=now };
            var proof=new KgEvidenceFragment { DocumentVersionId=v.Id,ContentHash=hash,Locator=draft.Label,Basis="manual_source_review" };
            var point=new KgEntity { TypeCode="AccessPoint",ContractVersion="1.1.0",CreatedAt=now };
            var position=new KgEntity { TypeCode="GeoPosition",ContractVersion="1.1.0",CreatedAt=now };
            kg.AddRange(run,v,proof,point,position,new KgAccessPoint { EntityId=point.Id,AccessKind=draft.Kind,Mode=draft.Mode,Status=draft.Status },
                new KgPosition { EntityId=position.Id,Latitude=draft.Latitude,Longitude=draft.Longitude,Role=draft.PositionRole });
            AddLink(draft.EntityId,point.Id,"HAS_ACCESS_POINT","{}",key,hash,proof.Id,draft,now);
            AddLink(point.Id,position.Id,"HAS_POSITION",JsonSerializer.Serialize(new { positionRole=draft.PositionRole }),key,hash,proof.Id,draft,now);
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(v.Id,ct);
        });
    }
    private void AddLink(Guid subject,Guid target,string predicate,string context,string key,string hash,Guid proof,KgAccessDraft draft,DateTime now)
    {
        var a=new KgAssertion { SubjectId=subject,ObjectId=target,PredicateCode=predicate,ContractVersion="1.1.0",ContextJson=context,ContextHash=KgOntology.Hash(context),
            OriginKey="access:"+key,OriginRevision=hash,RecordedAt=now,ValidFrom=draft.ValidFrom?.UtcDateTime,ValidTo=draft.ValidTo?.UtcDateTime,ReviewState="extracted",EvidenceStatus="insufficient" };
        kg.AddRange(a,new KgAssertionEvidence { AssertionId=a.Id,EvidenceId=proof,Relation="supports" });
    }
    internal async Task<KgAssertion[]> Facts(Guid versionId,CancellationToken ct)=>await (from a in kg.Assertions.AsNoTracking()
        join l in kg.AssertionEvidence.AsNoTracking() on a.Id equals l.AssertionId join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id
        where e.DocumentVersionId==versionId select a).Distinct().ToArrayAsync(ct);
    public async Task<KgAccessRow> Preview(Guid versionId,CancellationToken ct)
    {
        access.RequireEditor();
        var v=await kg.DocumentVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==versionId,ct) ?? throw new KeyNotFoundException("Không có đề xuất tiếp cận.");
        if(!await kg.ImportRuns.AnyAsync(r=>r.Id==v.ImportRunId && r.Kind=="access_proposal",ct)) throw new ArgumentException("Sai loại đề xuất.");
        KgRetentionContent.Require(v);
        var draft=JsonSerializer.Deserialize<KgAccessDraft>(v.ContentJson!,Json)!; var facts=await Facts(v.Id,ct);
        var blockers=new List<string>();
        try { await RequireRoot(draft.EntityId,ct); } catch(ArgumentException ex) { blockers.Add(ex.Message); }
        if(await kg.DocumentVersions.AnyAsync(x=>x.DocumentId==v.DocumentId && x.RecordedAt>v.RecordedAt,ct)) blockers.Add("Có phiên bản nguồn mới hơn.");
        if(DateTimeOffset.UtcNow-draft.SourceCheckedAt>TimeSpan.FromDays(90)) blockers.Add("Nguồn quá 90 ngày; cần đối chiếu lại.");
        var pending=facts.Where(a=>a.RecordedTo==null && a.ReviewState=="extracted").ToArray();
        var state=pending.Length>0?"pending":facts.Any(a=>a.RecordedTo==null && a.ReviewState=="validated")?"approved":
            await kg.ReviewDecisions.AnyAsync(r=>facts.Select(a=>a.Id).Contains(r.AssertionId) && r.Action=="reject_operational_v1",ct)?"rejected":"superseded";
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==draft.EntityId && b.LegacyTable=="LocationCatalogEntries",ct);
        var entry=binding==null?null:await legacy.LocationCatalogEntries.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==binding.LegacyId,ct);
        var current=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==draft.EntityId && a.RecordedTo==null).OrderBy(a=>a.Id).Select(a=>a.Id).ToArrayAsync(ct);
        var revision=KgOntology.Hash(v.ContentHash+"|"+entry?.Revision+"|"+state+"|"+string.Join(',',current));
        return new(v.Id,revision,state,draft,blockers.ToArray());
    }
    public async Task<KgAccessPage> Queue(Guid entityId,int page,CancellationToken ct)
    {
        access.RequireEditor(); await RequireRoot(entityId,ct); if(page is <1 or >100000) throw new ArgumentException("Trang không hợp lệ.");
        var ids=await (from v in kg.DocumentVersions.AsNoTracking() join r in kg.ImportRuns.AsNoTracking() on v.ImportRunId equals r.Id
            join e in kg.Evidence.AsNoTracking() on v.Id equals e.DocumentVersionId join l in kg.AssertionEvidence.AsNoTracking() on e.Id equals l.EvidenceId
            join a in kg.Assertions.AsNoTracking() on l.AssertionId equals a.Id
            where r.Kind=="access_proposal" && a.SubjectId==entityId && a.PredicateCode=="HAS_ACCESS_POINT" && v.ContentJson!=null && (v.RetentionDeadline==null || v.RetentionDeadline>DateTime.UtcNow) select new { v.Id,v.RecordedAt }).Distinct()
            .OrderByDescending(v=>v.RecordedAt).ThenBy(v=>v.Id).Skip((page-1)*20).Take(21).ToArrayAsync(ct);
        var rows=new List<KgAccessRow>(); foreach(var id in ids.Take(20)) rows.Add(await Preview(id.Id,ct));
        return new(rows.ToArray(),page,ids.Length>20);
    }
    public async Task<KgAccessRow> Review(KgAccessDecision d,CancellationToken ct)
    {
        access.RequireEditor(); if(d.Decision is not ("approve" or "reject") || string.IsNullOrWhiteSpace(d.Note) || d.Note.Length>1000) throw new ArgumentException("Cần quyết định và lý do.");
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await Lock(ct);
            var row=await Preview(d.VersionId,ct);
            if(row.Revision!=d.Revision) throw new DbUpdateConcurrencyException("Dữ liệu đã đổi; tải lại trước khi duyệt.");
            if(row.State!="pending" || d.Decision=="approve" && row.Blockers.Length>0) throw new InvalidOperationException("Đề xuất không còn chờ hoặc đang bị chặn.");
            var facts=(await Facts(d.VersionId,ct)).Where(a=>a.RecordedTo==null && a.ReviewState=="extracted").ToArray();
            if(facts.Length!=2) throw new InvalidOperationException("Cần duyệt đồng thời điểm tiếp cận và đúng một tọa độ.");
            var now=DateTime.UtcNow;
            if(d.Decision=="approve")
            {
                // Only supersede the same source/key/mode; independent claims remain visible as conflicts.
                var prior=await kg.Assertions.Where(a=>a.OriginKey==facts[0].OriginKey && a.RecordedTo==null && a.ReviewState=="validated").ToArrayAsync(ct);
                foreach(var a in prior) a.RecordedTo=now;
            }
            foreach(var fact in facts)
            {
                (await kg.Assertions.SingleAsync(a=>a.Id==fact.Id,ct)).RecordedTo=now;
                if(d.Decision=="reject") { kg.Add(new KgReviewDecision { AssertionId=fact.Id,ActorKey="user:"+access.UserId,Action="reject_operational_v1",PolicyVersion="kg4-eligibility-v1",Note=d.Note,DecidedAt=now }); continue; }
                var replacement=new KgAssertion { SubjectId=fact.SubjectId,ObjectId=fact.ObjectId,PredicateCode=fact.PredicateCode,ContractVersion=fact.ContractVersion,
                    ContextJson=fact.ContextJson,ContextHash=fact.ContextHash,OriginKey=fact.OriginKey,OriginRevision=fact.OriginRevision,RecordedAt=now,
                    ValidFrom=fact.ValidFrom,ValidTo=fact.ValidTo,ReviewState="validated",EvidenceStatus="supported",KnowledgeClass="sourced" };
                kg.Add(replacement);
                foreach(var proof in await kg.AssertionEvidence.AsNoTracking().Where(e=>e.AssertionId==fact.Id).ToArrayAsync(ct)) kg.Add(new KgAssertionEvidence { AssertionId=replacement.Id,EvidenceId=proof.EvidenceId,Relation=proof.Relation });
                kg.Add(new KgReviewDecision { AssertionId=replacement.Id,ActorKey="user:"+access.UserId,Action="approve_operational_v1",PolicyVersion="kg4-eligibility-v1",Note=d.Note,DecidedAt=now });
                (await kg.Entities.SingleAsync(e=>e.Id==fact.SubjectId,ct)).Visibility="public";
                (await kg.Entities.SingleAsync(e=>e.Id==fact.ObjectId,ct)).Visibility="public";
            }
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(d.VersionId,ct);
        });
    }
    internal Task Lock(CancellationToken ct)=>kg.Database.IsSqlServer()?kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:AccessReview',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Access review busy.',1;",ct):Task.CompletedTask;
}
