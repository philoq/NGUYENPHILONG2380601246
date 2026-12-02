using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

// Decisions project into an attributed internal catalog layer. Base catalog and planner inputs are never overwritten.
public sealed class KgSupplementReview(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,KgOsmSupplement previews,IConfiguration config,TimeProvider? clock=null)
{
    public const string Rule="kg653-field-review-v1";
    static readonly string[] Fields=["photon.name","photon.housenumber","photon.street","photon.latitude","photon.longitude"];
    DateTime Now=>(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
    static string Hash(object value)=>KgOntology.HashJson(value);
    sealed record State(KgSupplementProposal Proposal,KgSupplementRun Run,KgDocumentVersion Version,KgSourcePolicy Policy,OsmSupplementTarget Target,OsmSupplementElement Source,bool Eligible);
    async Task<State> Load(Guid id,TravelPlannerDbContext main,CancellationToken ct)
    {
        access.RequireEditor();if(!config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))throw new InvalidOperationException("Nguồn Photon đang tắt.");
        var p=await kg.SupplementProposals.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==id,ct)??throw new KeyNotFoundException("Không có đề xuất nguồn.");
        var r=await kg.SupplementRuns.AsNoTracking().SingleAsync(r=>r.Id==p.RunId,ct);var v=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==r.DocumentVersionId,ct);var policy=await KgPhotonPolicy.Require(kg,Now,ct);
        if(v.PolicyId!=policy.Id || v.CaptureKind!="photon_geojson" || v.ContentJson==null || v.RetentionDeadline<=Now || v.RetentionDeadline==null)throw new InvalidOperationException("Nguồn hết hạn/thiếu quyền; chưa quyết định hoặc áp dụng dữ liệu.");
        if(HashText(r.PayloadJson)!=r.PayloadHash || HashText(p.PayloadJson)!=p.PayloadHash || HashText(v.ContentJson)!=v.ContentHash)throw new InvalidDataException("Bằng chứng không khớp hash.");
        var saved=JsonSerializer.Deserialize<KgSupplementRunBody>(r.PayloadJson)!;var target=await previews.Target(r.CatalogId,ct,main);
        if(r.RuleVersion!=KgSupplementStaging.Rule || r.ParserVersion!=PhotonParser.Version || saved.PolicyId!=policy.Id || saved.Snapshot.Provider!="photon" || saved.Snapshot.SourceKey!=KgPhotonPolicy.SourceKey || saved.Snapshot.DocumentHash!=v.ContentHash)throw new InvalidDataException("Không đúng hợp đồng snapshot Photon.");
        if(r.CatalogRevision!=target.CatalogRevision || Hash(saved.Snapshot.Target)!=Hash(target))throw new DbUpdateConcurrencyException("Danh mục đã đổi sau staging; cần tạo hồ sơ nguồn mới.");
        var doc=await kg.Documents.AsNoTracking().SingleAsync(d=>d.Id==v.DocumentId,ct);
        if(doc.SourceId!=policy.SourceId || doc.CanonicalUrl!=PhotonClient.QueryUrl(target) || doc.DocumentKey!=saved.Snapshot.QueryHash || HashText(doc.CanonicalUrl)!=doc.DocumentKey)throw new InvalidDataException("Snapshot không khớp query/danh mục.");
        var parsed=PhotonParser.Parse(v.ContentJson);var source=parsed.Elements.SingleOrDefault(e=>e.ExternalId==p.ExternalId)??throw new InvalidDataException("Ứng viên không có trong snapshot.");
        var stored=JsonSerializer.Deserialize<KgSupplementProposalBody>(p.PayloadJson)!;
        if(Hash(stored.Candidate.Source)!=Hash(source))throw new InvalidDataException("Payload ứng viên không khớp nguồn gốc.");
        var comparison=OsmSupplementMatcher.Compare(target,parsed);var candidate=comparison.Matches.SingleOrDefault(m=>m.Source.ExternalId==p.ExternalId);
        var eligible=p.State=="pending_review" && !parsed.LimitReached && comparison.State=="review_candidate" && candidate?.IdentityCompatible==true;
        return new(p,r,v,policy,target,source,eligible);
    }
    static string HashText(string value)=>KgOntology.Hash(value);
    async Task<int> Sequence(int catalogId,CancellationToken ct)=>await kg.SupplementReviewBatches.Where(b=>b.CatalogId==catalogId).Select(b=>(int?)b.CatalogSequence).MaxAsync(ct)??0;
    public async Task<KgSupplementReviewPreview> Preview(Guid id,CancellationToken ct=default)=>await Build(await Load(id,db,ct),ct);
    async Task<KgSupplementReviewPreview> Build(State s,CancellationToken ct)
    {
        var decided=await kg.SupplementFieldDecisions.AsNoTracking().Where(d=>d.ProposalId==s.Proposal.Id).OrderBy(d=>d.Field).ToArrayAsync(ct);
        var projected=await Project(s.Target,s.Policy,ct);var sequence=await Sequence(s.Target.CatalogId,ct);var source=s.Source.Facts.ToDictionary(f=>f.Field);
        var fields=Fields.Select(field=>{
            source.TryGetValue(field,out var fact);var reasons=new List<string>();var previous=decided.SingleOrDefault(d=>d.Field==field);
            if(previous!=null)reasons.Add("field_already_decided");if(!s.Eligible)reasons.Add("source_proposal_held");if(field=="photon.name")reasons.Add("identity_name_requires_separate_review");
            if(string.IsNullOrWhiteSpace(fact?.Value))reasons.Add("source_field_missing");
            if(fact!=null && (field=="photon.housenumber" && fact.Value.Length>40 || field=="photon.street" && fact.Value.Length>200))reasons.Add("catalog_field_length_exceeded");
            var old=projected.FirstOrDefault(p=>p.Field==field && p.Readable);
            return new KgSupplementReviewField(field,old?.Value??Base(s.Target,field),fact?.Value,fact?.Locator,reasons.Count==0,reasons.ToArray(),previous?.Action);
        }).ToArray();
        var token=Hash(new{Rule,Proposal=s.Proposal.Id,ProposalHash=s.Proposal.PayloadHash,RunHash=s.Run.PayloadHash,Version=s.Version.Id,s.Version.ContentHash,s.Version.RetentionDeadline,Policy=Hash(s.Policy),Target=Hash(s.Target),sequence,Decided=decided,Projected=projected});
        return new(s.Proposal.Id,s.Target.CatalogId,s.Target.CatalogRevision,sequence,token,s.Proposal.State,fields,s.Eligible?["internal_supplement_only_no_ai"]:["source_proposal_held","internal_supplement_only_no_ai"]);
    }
    static string? Base(OsmSupplementTarget t,string field)=>field switch{"photon.name"=>t.Name,"photon.housenumber"=>t.HouseNumber,"photon.street"=>t.Street,"photon.latitude"=>t.Latitude?.ToString("R",CultureInfo.InvariantCulture),"photon.longitude"=>t.Longitude?.ToString("R",CultureInfo.InvariantCulture),_=>null};
    public Task<object> Decide(KgSupplementReviewRequest request,CancellationToken ct=default)=>DecideCore(request,ct);
    internal Task<object> DecideAutomatic(KgSupplementReviewRequest request,string key,int expectedRows,CancellationToken ct=default)
    {
        if(key.Length!=64 || !key.All(Uri.IsHexDigit) || expectedRows is <1 or >10)throw new ArgumentException("Invalid automatic application key");
        return DecideCore(request,ct,key,expectedRows);
    }
    async Task<object> DecideCore(KgSupplementReviewRequest request,CancellationToken ct,string? automaticKey=null,int? expectedRows=null)
    {
        access.RequireEditor();if(request.ProposalId==Guid.Empty || request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit) || request.Fields==null || request.Fields.Length is <1 or >5 ||
            request.Fields.Any(f=>f==null || !Fields.Contains(f.Field) || f.Action is not ("accept" or "reject")) || request.Fields.Select(f=>f.Field).Distinct().Count()!=request.Fields.Length || string.IsNullOrWhiteSpace(request.Note) || request.Note.Length>1000)throw new ArgumentException("Chọn 1–5 trường, quyết định hợp lệ và ghi chú đối chiếu; không gửi giá trị thay thế.");
        var selected=request.Fields.OrderBy(f=>f.Field,StringComparer.Ordinal).ToArray();var note=request.Note.Trim();var requestHash=Hash(new{Fields=selected,Note=note});Guid id=Guid.Empty;
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear();var owns=kg.Database.CurrentTransaction==null;var tx=kg.Database.CurrentTransaction??await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);await using var owned=owns?tx:null;TravelPlannerDbContext? shared=null;
            try
            {
                var main=db;if(kg.Database.IsSqlServer())
                {
                    await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:SupplementReview',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Supplement review busy.',1;",ct);
                    shared=new(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(kg.Database.GetDbConnection()).Options);await shared.Database.UseTransactionAsync(tx.GetDbTransaction(),ct);main=shared;
                }
                var prior=await kg.SupplementReviewBatches.AsNoTracking().SingleOrDefaultAsync(b=>b.ProposalId==request.ProposalId && b.ActorId==access.UserId && b.PreviewToken==request.Token && b.RequestHash==requestHash,ct);
                if(prior!=null)
                {
                    if(automaticKey!=null && JsonSerializer.Deserialize<KgSupplementReviewBody>(prior.PayloadJson)?.AutomationKey!=automaticKey)throw new InvalidOperationException("Decision method mismatch");
                    id=prior.Id;if(owns)await tx.CommitAsync(ct);return;
                }
                var state=await Load(request.ProposalId,main,ct);var current=await Build(state,ct);
                if(current.Token!=request.Token)throw new DbUpdateConcurrencyException("Nguồn, danh mục hoặc quyết định đã đổi; tải lại preview duyệt.");
                if(automaticKey!=null)
                {
                    if(config["KnowledgeGraph:PlaceQuality:AutomaticFillPolicy"]!=KgCanonicalAddressFill.Policy || !config.GetValue("KnowledgeGraph:PlaceQuality:UseAutomaticFills",true))throw new InvalidOperationException("Tự bổ sung đang tắt.");
                    var catalog=await main.LocationCatalogEntries.AsNoTracking().SingleAsync(e=>e.Id==state.Target.CatalogId,ct);
                    if(KgCanonicalAddressFill.CatalogReasons(catalog.VerificationScope,catalog.SourceUrl,catalog.SourceReviewedOn,Now).Length>0)throw new InvalidOperationException("Địa chỉ danh mục chưa đủ phạm vi hoặc nguồn để tự bổ sung.");
                    var references=new KgPublicReferences(kg,clock);
                    if((await references.IdentityRisks([state.Target.CatalogId],ct)).Count>0 || (await references.OperationRisks([state.Target.CatalogId],ct)).Count>0)throw new InvalidOperationException("Cảnh báo danh tính/hoạt động cần đối chiếu thủ công.");
                    foreach(var choice in selected)
                    {
                        var field=current.Fields.Single(f=>f.Field==choice.Field);
                        var previous=await kg.SupplementFieldDecisions.AnyAsync(d=>d.CatalogId==state.Target.CatalogId && d.Field==choice.Field,ct);
                        if(choice.Action!="accept" || KgCanonicalAddressFill.Reasons(state.Target,choice.Field,field.Before,field.Proposed,state.Source.Street,field.CanAccept,previous).Length>0)
                            throw new InvalidOperationException("Trường không đạt quy tắc tự bổ sung địa chỉ đã duyệt.");
                    }
                }
                foreach(var choice in selected)
                {
                    var field=current.Fields.Single(f=>f.Field==choice.Field);if(field.Decision!=null)throw new InvalidOperationException("Trường đã có quyết định; lịch sử được giữ nguyên.");
                    if(choice.Action=="accept" && !field.CanAccept)throw new InvalidOperationException("Trường chưa đủ điều kiện chấp nhận: "+choice.Field);
                }
                var latitude=selected.Any(f=>f.Field=="photon.latitude" && f.Action=="accept");var longitude=selected.Any(f=>f.Field=="photon.longitude" && f.Action=="accept");
                if(latitude!=longitude)throw new ArgumentException("Chấp nhận tọa độ phải gồm cả vĩ độ và kinh độ trong cùng lượt.");
                var batch=new KgSupplementReviewBatch{ProposalId=state.Proposal.Id,CatalogId=state.Target.CatalogId,CatalogSequence=checked(current.CatalogSequence+1),ActorId=access.UserId,CreatedAt=Now,PreviewToken=request.Token,RequestHash=requestHash};
                var applied=new List<KgSupplementAppliedField>();foreach(var choice in selected)
                {
                    var field=current.Fields.Single(f=>f.Field==choice.Field);var decision=new KgSupplementFieldDecision{BatchId=batch.Id,ProposalId=state.Proposal.Id,CatalogId=state.Target.CatalogId,Field=choice.Field,Action=choice.Action};
                    kg.SupplementFieldDecisions.Add(decision);applied.Add(new(decision.Id,field.Field,choice.Action,field.Before,field.Proposed,field.Locator));
                }
                var payload=new KgSupplementReviewBody(Rule,state.Target,Hash(state.Target),state.Version.Id,state.Version.ContentHash,state.Source.ExternalId,state.Source.SourceUrl,KgOsmSupplement.Attribution,KgOsmSupplement.LicenseUrl,state.Version.RetentionDeadline!.Value,note,applied.ToArray(),
                    automaticKey==null?"manual":"automatic",automaticKey==null?null:KgCanonicalAddressFill.Policy,automaticKey,expectedRows);
                batch.PayloadJson=JsonSerializer.Serialize(payload);batch.PayloadHash=HashText(batch.PayloadJson);kg.SupplementReviewBatches.Add(batch);await kg.SaveChangesAsync(ct);if(owns)await tx.CommitAsync(ct);id=batch.Id;
            }
            finally{if(shared!=null)await shared.DisposeAsync();}
        });
        return await Receipt(id,ct);
    }
    async Task<bool> Readable(KgSupplementReviewBatch batch,KgSourcePolicy? policy,CancellationToken ct)
    {
        if(policy==null || !config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true))return false;
        var version=await (from p in kg.SupplementProposals.AsNoTracking() join r in kg.SupplementRuns.AsNoTracking() on p.RunId equals r.Id join v in kg.DocumentVersions.AsNoTracking() on r.DocumentVersionId equals v.Id where p.Id==batch.ProposalId select v).SingleAsync(ct);
        if(version.PolicyId!=policy.Id || version.CaptureKind!="photon_geojson" || version.RetentionDeadline<=Now || version.RetentionDeadline==null || version.ContentJson==null || HashText(version.ContentJson)!=version.ContentHash || HashText(batch.PayloadJson)!=batch.PayloadHash)return false;
        var body=JsonSerializer.Deserialize<KgSupplementReviewBody>(batch.PayloadJson);
        return body!=null && body.Rule==Rule && body.DocumentVersionId==version.Id && body.DocumentHash==version.ContentHash &&
            body.RetentionDeadline==version.RetentionDeadline && body.Target.CatalogId==batch.CatalogId && body.TargetHash==Hash(body.Target) &&
            body.Attribution==KgOsmSupplement.Attribution && body.LicenseUrl==KgOsmSupplement.LicenseUrl;
    }
    internal async Task<KgCatalogSupplementField[]> Project(OsmSupplementTarget target,KgSourcePolicy? policy,CancellationToken ct)
    {
        var rows=await (from d in kg.SupplementFieldDecisions.AsNoTracking() join b in kg.SupplementReviewBatches.AsNoTracking() on d.BatchId equals b.Id where d.CatalogId==target.CatalogId && d.Action=="accept" orderby b.CatalogSequence descending,d.Id select new{Decision=d,Batch=b}).Take(201).ToArrayAsync(ct);
        if(rows.Length>200)throw new InvalidOperationException("Lịch sử trường bổ sung vượt phạm vi thí điểm; cần phân vùng trước khi đọc.");
        var result=new List<KgCatalogSupplementField>();foreach(var row in rows.DistinctBy(r=>r.Decision.Field))
        {
            var readable=await Readable(row.Batch,policy,ct);var suppressed=false;KgSupplementReviewBody? body=null;KgSupplementAppliedField? field=null;
            if(readable)
            {
                if(HashText(row.Batch.PayloadJson)!=row.Batch.PayloadHash)throw new InvalidDataException("Biên bản không khớp hash.");body=JsonSerializer.Deserialize<KgSupplementReviewBody>(row.Batch.PayloadJson)!;
                field=body.Fields.Single(f=>f.DecisionId==row.Decision.Id && f.Field==row.Decision.Field && f.Action=="accept");readable=body.TargetHash==Hash(target);
                suppressed=body.DecisionMethod=="automatic" && (!config.GetValue("KnowledgeGraph:PlaceQuality:UseAutomaticFills",true) ||
                    config.GetSection("KnowledgeGraph:PlaceQuality:SuppressedAutomaticBatches").GetChildren().Any(item=>Guid.TryParse(item.Value,out var id) && id==row.Batch.Id));
                if(suppressed)readable=false;
            }
            result.Add(new(row.Decision.Field,readable?field?.Value:null,readable,row.Decision.Id,row.Batch.Id,row.Batch.ActorId,row.Batch.CreatedAt,readable?body?.SourceUrl:null,readable?body?.Attribution:null,readable?body?.LicenseUrl:null,body?.RetentionDeadline,readable?"accepted_internal_supplement":suppressed?"automatic_fill_suppressed":"source_expired_unavailable_or_catalog_changed"));
        }
        return result.OrderBy(r=>r.Field,StringComparer.Ordinal).ToArray();
    }
    public async Task<object> CatalogFields(int catalogId,CancellationToken ct=default)
    {
        access.RequireEditor();var target=await previews.Target(catalogId,ct);KgSourcePolicy? policy=null;try{policy=await KgPhotonPolicy.Require(kg,Now,ct);}catch(InvalidOperationException){}
        return new{CatalogId=catalogId,BaseCatalogRevision=target.CatalogRevision,CatalogSequence=await Sequence(catalogId,ct),Fields=await Project(target,policy,ct),Scope="internal_attributed_catalog_supplement",BaseCatalogChanged=false,AiInputsChanged=false,Published=false};
    }
    public async Task<object> Receipt(Guid id,CancellationToken ct=default)
    {
        access.RequireEditor();var batch=await kg.SupplementReviewBatches.AsNoTracking().SingleOrDefaultAsync(b=>b.Id==id,ct)??throw new KeyNotFoundException("Không có biên bản duyệt.");KgSourcePolicy? policy=null;try{policy=await KgPhotonPolicy.Require(kg,Now,ct);}catch(InvalidOperationException){}
        var readable=await Readable(batch,policy,ct);if(readable && HashText(batch.PayloadJson)!=batch.PayloadHash)throw new InvalidDataException("Biên bản không khớp hash.");
        return new{batch.Id,batch.ProposalId,batch.CatalogId,batch.CatalogSequence,batch.ActorId,batch.CreatedAt,Readable=readable,Body=readable?JsonSerializer.Deserialize<KgSupplementReviewBody>(batch.PayloadJson):null,AppliedTo="internal_catalog_supplement",BaseCatalogChanged=false,AiInputsChanged=false,Published=false};
    }
    public async Task<object> History(Guid proposalId,int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        var query=kg.SupplementReviewBatches.AsNoTracking().Where(b=>b.ProposalId==proposalId);
        return new{Page=page,Total=await query.CountAsync(ct),Items=await query.OrderByDescending(b=>b.CatalogSequence).Skip((page-1)*20).Take(20).Select(b=>new{b.Id,b.CatalogSequence,b.ActorId,b.CreatedAt}).ToArrayAsync(ct)};
    }
}
