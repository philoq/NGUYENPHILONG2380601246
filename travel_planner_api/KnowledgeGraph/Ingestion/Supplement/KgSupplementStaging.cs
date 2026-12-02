using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgSupplementStaging(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,KgOsmSupplement previews,IConfiguration config,TimeProvider? clock=null)
{
    public const string Rule="kg652-photon-staging-v1";
    DateTime Now=>(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
    public async Task<object> Source(CancellationToken ct)
    {
        access.RequireEditor();var ready=true;try{await KgPhotonPolicy.Require(kg,Now,ct);}catch(InvalidOperationException){ready=false;}
        return new{Ready=ready,Rule,PolicyVersion=KgPhotonPolicy.Version,RetentionDays=7,AllowsPublication=false,AllowsModelInference=false,
            Note="Hồ sơ dữ liệu Photon bổ sung, không thay trạng thái duyệt của địa điểm. Hạn đọc nguồn/đề xuất 7 ngày là giới hạn nội bộ; chưa tự công bố hoặc dùng cho AI."};
    }
    public async Task<object> Stage(KgSupplementStageRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();if(request.CatalogId<=0 || request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit))throw new ArgumentException("Cần ID và token preview Photon hợp lệ.");
        if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))throw new InvalidOperationException("Nguồn Photon đang tắt.");
        await KgPhotonPolicy.Require(kg,Now,ct);
        var capture=await previews.Capture(request.CatalogId,ct,"photon");var preview=capture.Preview;var fetch=capture.Evidence.Fetch;
        if(preview.Token!=request.Token)throw new DbUpdateConcurrencyException("Preview đã đổi; đối chiếu lại trước khi lưu snapshot.");
        if(fetch.Body==null || fetch.ErrorCode!=null || fetch.HttpStatus!=200 || capture.Evidence.Parsed==null || preview.Provider!="photon" || preview.SourceKey!=KgPhotonPolicy.SourceKey || preview.Parser!=PhotonParser.Version)
            throw new InvalidOperationException("Chưa có phản hồi Photon hợp lệ để lưu; không tạo hồ sơ từ lỗi nguồn.");
        var url=PhotonClient.QueryUrl(preview.Target);
        if(fetch.QueryHash!=KgOntology.Hash(url) || preview.DocumentHash!=KgOntology.Hash(fetch.Body) || fetch.FetchedAt.UtcDateTime>Now || Now-fetch.FetchedAt.UtcDateTime>TimeSpan.FromMinutes(5))throw new DbUpdateConcurrencyException("Snapshot nguồn không khớp hoặc quá cũ so với preview.");
        Guid id=Guid.Empty;
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();var owns=kg.Database.CurrentTransaction==null;var tx=kg.Database.CurrentTransaction??await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);await using var owned=owns?tx:null;
            TravelPlannerDbContext? shared=null;
            try
            {
                var main=db;
                if(kg.Database.IsSqlServer())
                {
                    await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:SupplementStage',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Supplement staging busy.',1;",ct);
                    shared=new(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(kg.Database.GetDbConnection()).Options);await shared.Database.UseTransactionAsync(tx.GetDbTransaction(),ct);main=shared;
                }
                var current=await previews.Target(request.CatalogId,ct,main);
                if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))throw new InvalidOperationException("Nguồn Photon đang tắt.");
                if(KgOntology.HashJson(current)!=KgOntology.HashJson(preview.Target))throw new DbUpdateConcurrencyException("Danh mục hoặc liên kết danh tính đã đổi sau preview.");
                var policy=await KgPhotonPolicy.Require(kg,Now,ct);
                var existing=await kg.SupplementRuns.AsNoTracking().SingleOrDefaultAsync(r=>r.CatalogId==request.CatalogId && r.PreviewToken==request.Token,ct);
                if(existing!=null){id=existing.Id;if(owns)await tx.CommitAsync(ct);return;}
                var doc=await kg.Documents.SingleOrDefaultAsync(d=>d.SourceId==policy.SourceId && d.DocumentKey==preview.QueryHash,ct);
                if(doc==null){doc=new(){SourceId=policy.SourceId,DocumentKey=preview.QueryHash,CanonicalUrl=url,CreatedAt=Now};kg.Documents.Add(doc);}
                if(doc.CanonicalUrl!=url)throw new InvalidDataException("Query hash không khớp tài liệu nguồn.");
                var version=await kg.DocumentVersions.SingleOrDefaultAsync(v=>v.DocumentId==doc.Id && v.ContentHash==preview.DocumentHash,ct);
                if(version!=null && (version.PolicyId!=policy.Id || version.ContentJson==null || version.RetentionDeadline<=Now))throw new InvalidOperationException("Phiên bản cùng hash đã hết quyền/hạn hoặc nội dung không còn; cần quy trình thu thập lại riêng.");
                if(version==null)
                {
                    var import=new KgImportRun{Kind="photon_capture",ContractVersion=KgOntology.Default.Version,ActorKey=$"user:{access.UserId}",Status="completed",StartedAt=fetch.FetchedAt.UtcDateTime,CompletedAt=Now,RecordsImported=1};
                    version=new(){DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=import.Id,CaptureKind="photon_geojson",ContentJson=fetch.Body,ContentHash=preview.DocumentHash!,FetchedAt=fetch.FetchedAt.UtcDateTime,RecordedAt=Now,ReferenceUrl=PhotonClient.Endpoint,RetentionDeadline=fetch.FetchedAt.UtcDateTime.AddDays(7)};
                    kg.AddRange(import,version);
                }
                var savedPreview=preview with{Persisted=true,PolicyScope="editor_snapshot_staging_no_publication_no_inference"};
                var payload=JsonSerializer.Serialize(new KgSupplementRunBody(Rule,policy.Id,policy.Version,preview.Attribution,preview.LicenseUrl,savedPreview));
                var run=new KgSupplementRun{DocumentVersionId=version.Id,CatalogId=current.CatalogId,CatalogRevision=current.CatalogRevision,PreviewToken=request.Token,ParserVersion=preview.Parser,RuleVersion=Rule,ActorId=access.UserId,CreatedAt=Now,PayloadJson=payload,PayloadHash=KgOntology.Hash(payload)};
                kg.SupplementRuns.Add(run);
                foreach(var candidate in preview.Comparison.Matches)
                {
                    var state=preview.Comparison.State=="ambiguous"?"held_ambiguous":preview.Comparison.State=="response_requires_review"?"held_incomplete":!candidate.IdentityCompatible?"held_conflict":"pending_review";
                    var body=JsonSerializer.Serialize(new KgSupplementProposalBody(candidate,Changes(current,candidate.Source)));
                    kg.SupplementProposals.Add(new(){RunId=run.Id,ExternalId=candidate.Source.ExternalId,State=state,PayloadJson=body,PayloadHash=KgOntology.Hash(body)});
                }
                await kg.SaveChangesAsync(ct);if(owns)await tx.CommitAsync(ct);id=run.Id;
            }
            finally{if(shared!=null)await shared.DisposeAsync();}
        });
        return await Read(id,ct);
    }
    static KgSupplementChange[] Changes(OsmSupplementTarget target,OsmSupplementElement source)
    {
        var known=new Dictionary<string,string?>{{"photon.name",target.Name},{"photon.housenumber",target.HouseNumber},{"photon.street",target.Street},
            {"photon.latitude",target.Latitude?.ToString("R",CultureInfo.InvariantCulture)},{"photon.longitude",target.Longitude?.ToString("R",CultureInfo.InvariantCulture)}};
        var facts=source.Facts.ToDictionary(f=>f.Field);return known.Select(p=>{
            facts.TryGetValue(p.Key,out var fact);return new KgSupplementChange(p.Key,fact==null?"missing_in_source":string.IsNullOrWhiteSpace(p.Value)?"missing_in_catalog":p.Value==fact.Value?"same":"different",p.Value,fact?.Value,fact?.Locator);
        }).ToArray();
    }
    public async Task<object> Read(Guid id,CancellationToken ct=default)
    {
        access.RequireEditor();var run=await kg.SupplementRuns.AsNoTracking().SingleOrDefaultAsync(r=>r.Id==id,ct)??throw new KeyNotFoundException("Không có hồ sơ staging Photon.");
        var version=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==run.DocumentVersionId,ct);var readable=version.ContentJson!=null && version.RetentionDeadline>Now;
        try{var policy=await KgPhotonPolicy.Require(kg,Now,ct);readable=readable && policy.Id==version.PolicyId;}catch(InvalidOperationException){readable=false;}
        if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))readable=false;
        var proposals=readable?await kg.SupplementProposals.AsNoTracking().Where(p=>p.RunId==run.Id).OrderBy(p=>p.ExternalId).ToArrayAsync(ct):[];
        if(readable && (KgOntology.Hash(run.PayloadJson)!=run.PayloadHash || KgOntology.Hash(version.ContentJson!)!=version.ContentHash || proposals.Any(p=>KgOntology.Hash(p.PayloadJson)!=p.PayloadHash)))throw new InvalidDataException("Snapshot hoặc đề xuất không khớp hash.");
        return new{run.Id,run.CatalogId,run.CatalogRevision,run.DocumentVersionId,run.ActorId,run.CreatedAt,run.ParserVersion,run.RuleVersion,version.RetentionDeadline,
            Readable=readable,Reason=readable?"staging_only":"source_unavailable_or_expired",Persisted=true,Published=false,CatalogStatusChanged=false,
            Report=readable?JsonSerializer.Deserialize<KgSupplementRunBody>(run.PayloadJson):null,
            Difference=readable?KgSupplementDifferences.Explain(JsonSerializer.Deserialize<KgSupplementRunBody>(run.PayloadJson)!.Snapshot.Target,JsonSerializer.Deserialize<KgSupplementRunBody>(run.PayloadJson)!.Snapshot.Comparison):null,
            Proposals=proposals.Select(p=>new{p.Id,p.ExternalId,p.State,p.PayloadHash,Body=JsonSerializer.Deserialize<KgSupplementProposalBody>(p.PayloadJson),
                FieldComparisons=JsonSerializer.Deserialize<KgSupplementProposalBody>(p.PayloadJson)!.Changes.Select(c=>new{c.Field,Kind=KgSupplementDifferences.Kind(c.Field,c.Before,c.Proposed)}).ToArray()}).ToArray()};
    }
    public async Task<object> Queue(int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        var runs=await kg.SupplementRuns.AsNoTracking().OrderByDescending(r=>r.CreatedAt).ThenBy(r=>r.Id).Skip((page-1)*20).Take(20).ToArrayAsync(ct);
        return new{Page=page,Total=await kg.SupplementRuns.CountAsync(ct),Items=runs.Select(r=>new{r.Id,r.CatalogId,r.ActorId,r.CreatedAt,r.DocumentVersionId}),Published=false};
    }
}
