using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.Models;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgAutoFillField(string Field,string? Before,string? Proposed,bool Eligible,string[] Reasons);
public sealed record KgAutoFillRow(int CatalogId,string Name,Guid? ProposalId,string? ReviewToken,KgAutoFillField[] Fields,string[] Reasons);
public sealed record KgAutoFillPreview(string Policy,string Token,bool Enabled,int EligibleRows,KgAutoFillRow[] Rows);
public sealed record KgAutoFillRequest(string Token);
public sealed record KgAutoFillReceipt(Guid Id,int CatalogId,string[] Fields);
public sealed record KgAutoFillResult(string Policy,string Token,bool Replay,int ExpectedRows,KgAutoFillReceipt[] Receipts,int[] SkippedCatalogIds);

public sealed class KgQualityAutoFill(KnowledgeGraphDbContext kg,CatalogAccess access,KgPlaceQualityService quality,
    KgOsmSupplement previews,KgSupplementStaging staging,KgSupplementReview review,IConfiguration config,TravelPlannerDbContext db,TimeProvider? clock=null)
{
    bool Enabled=>config.GetValue("KnowledgeGraph:PlaceQuality:Enabled",true) && config.GetValue("KnowledgeGraph:PlaceQuality:UseAutomaticFills",true) && config["KnowledgeGraph:PlaceQuality:AutomaticFillPolicy"]==KgCanonicalAddressFill.Policy;
    public async Task<object> History(int page=1,CancellationToken ct=default)
    {
        access.RequireEditor();if(page is <1 or >10000)throw new ArgumentException("Trang không hợp lệ.");
        var query=kg.SupplementReviewBatches.AsNoTracking().Where(b=>b.PayloadJson.Contains("\"DecisionMethod\":\"automatic\""));
        var rows=await query.OrderByDescending(b=>b.CreatedAt).ThenBy(b=>b.Id).Skip((page-1)*20).Take(20).ToArrayAsync(ct);
        var items=rows.Select(b=>{
            if(KgOntology.Hash(b.PayloadJson)!=b.PayloadHash)throw new InvalidDataException("Biên bản không khớp hash.");
            var body=JsonSerializer.Deserialize<KgSupplementReviewBody>(b.PayloadJson)!;
            return new{b.Id,b.CatalogId,b.ActorId,b.CreatedAt,Policy=body.AutomationPolicy,Fields=body.Fields.Select(f=>f.Field).ToArray(),ExpectedRows=body.AutomationExpectedRows};
        }).ToArray();
        return new{Page=page,Total=await query.CountAsync(ct),Items=items,MetadataOnly=true};
    }
    public async Task<KgAutoFillPreview> Preview(CancellationToken ct=default)
    {
        access.RequireEditor();var rows=new List<KgAutoFillRow>();var candidates=await quality.CurrentReviewCandidates(ct);
        if(candidates.Length>100)throw new InvalidOperationException("Cần phân vùng nhóm đề xuất trước khi tự bổ sung.");
        var ids=candidates.Select(c=>c.CatalogId).ToArray();var references=new KgPublicReferences(kg);
        var risks=(await references.IdentityRisks(ids,ct)).Concat(await references.OperationRisks(ids,ct)).ToHashSet();
        foreach(var candidate in candidates)
        {
            try
            {
                var target=await previews.Target(candidate.CatalogId,ct);var detail=JsonSerializer.SerializeToElement(await staging.Read(candidate.StagingRunId!.Value,ct));
                var catalog=await db.LocationCatalogEntries.AsNoTracking().SingleAsync(e=>e.Id==candidate.CatalogId,ct);
                var catalogReasons=KgCanonicalAddressFill.CatalogReasons(catalog.VerificationScope,catalog.SourceUrl,catalog.SourceReviewedOn,(clock??TimeProvider.System).GetUtcNow().UtcDateTime);
                if(!detail.GetProperty("Readable").GetBoolean())throw new InvalidOperationException("Source unavailable");
                var proposals=detail.GetProperty("Proposals").EnumerateArray().ToArray();
                if(proposals.Length!=1 || proposals[0].GetProperty("State").GetString()!="pending_review")throw new InvalidOperationException("Identity unresolved");
                var proposal=proposals[0].GetProperty("Id").GetGuid();var source=proposals[0].GetProperty("Body").Deserialize<KgSupplementProposalBody>()!.Candidate.Source;
                var preview=await review.Preview(proposal,ct);var selected=new List<KgAutoFillField>();
                foreach(var field in preview.Fields.Where(f=>candidate.Findings!.ProposedFields.Contains(f.Field)))
                {
                    var decided=await kg.SupplementFieldDecisions.AnyAsync(d=>d.CatalogId==candidate.CatalogId && d.Field==field.Field,ct);
                    var reasons=KgCanonicalAddressFill.Reasons(target,field.Field,field.Before,field.Proposed,source.Street,field.CanAccept,decided).ToList();
                    reasons.AddRange(catalogReasons);
                    if(risks.Contains(candidate.CatalogId))reasons.Add("published_identity_or_operation_caution");
                    if(!Enabled)reasons.Add("automatic_fill_disabled");
                    selected.Add(new(field.Field,field.Before,field.Proposed,reasons.Count==0,reasons.ToArray()));
                }
                rows.Add(new(candidate.CatalogId,candidate.Name,proposal,preview.Token,selected.ToArray(),[]));
            }
            catch(Exception ex)when(ex is KeyNotFoundException or InvalidOperationException or InvalidDataException or DbUpdateConcurrencyException)
            {rows.Add(new(candidate.CatalogId,candidate.Name,null,null,[],["source_or_catalog_requires_recheck"]));}
        }
        var eligible=rows.Count(r=>r.Fields.Any(f=>f.Eligible));if(eligible>10)throw new InvalidOperationException("Mỗi đợt tự bổ sung tối đa 10 địa điểm; cần phân nhóm.");
        var token=KgOntology.Hash(JsonSerializer.Serialize(new{Policy=KgCanonicalAddressFill.Policy,Actor=access.UserId,Enabled,Rows=rows}));
        return new(KgCanonicalAddressFill.Policy,token,Enabled,eligible,rows.ToArray());
    }
    public async Task<KgAutoFillResult> Apply(KgAutoFillRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();if(request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit))throw new ArgumentException("Cần token phương án tự bổ sung hợp lệ.");
        var marker="\"AutomationKey\":\""+request.Token+"\"";
        var prior=await kg.SupplementReviewBatches.AsNoTracking().Where(b=>b.ActorId==access.UserId && b.PayloadJson.Contains(marker)).OrderBy(b=>b.CatalogId).Take(11).ToArrayAsync(ct);
        if(prior.Length>10)throw new InvalidDataException("Automatic batch exceeds policy limit");
        if(prior.Length>0)
        {
            var receipts=new List<KgAutoFillReceipt>();var expected=0;
            foreach(var batch in prior)
            {
                if(KgOntology.Hash(batch.PayloadJson)!=batch.PayloadHash)throw new InvalidDataException("Biên bản không khớp hash.");
                var body=JsonSerializer.Deserialize<KgSupplementReviewBody>(batch.PayloadJson)!;
                if(body.AutomationKey!=request.Token || body.AutomationPolicy!=KgCanonicalAddressFill.Policy || body.DecisionMethod!="automatic")throw new InvalidDataException("Automatic receipt mismatch");
                expected=Math.Max(expected,body.AutomationExpectedRows??0);receipts.Add(new(batch.Id,batch.CatalogId,body.Fields.Select(f=>f.Field).ToArray()));
            }
            return new(KgCanonicalAddressFill.Policy,request.Token,true,expected,receipts.ToArray(),[]);
        }
        if(!Enabled)throw new InvalidOperationException("Tự bổ sung đang tắt trong cấu hình.");
        var current=await Preview(ct);if(current.Token!=request.Token)throw new DbUpdateConcurrencyException("Nguồn, quyết định hoặc danh mục đã đổi; xem trước lại nhóm tự bổ sung.");
        var rows=current.Rows.Where(r=>r.Fields.Any(f=>f.Eligible)).ToArray();var applied=new List<KgAutoFillReceipt>();var skipped=new List<int>();
        foreach(var row in rows)
        {
            try
            {
                var fields=row.Fields.Where(f=>f.Eligible).Select(f=>new KgSupplementFieldChoice(f.Field,"accept")).ToArray();
                var note="Tự bổ sung theo "+KgCanonicalAddressFill.Policy+". Chỉ tách thành phần còn thiếu đã có trong địa chỉ đầy đủ được duyệt, có nguồn Photon đối chiếu; giữ nguyên tên/tọa độ. Batch "+request.Token;
                var receipt=JsonSerializer.SerializeToElement(await review.DecideAutomatic(new(row.ProposalId!.Value,row.ReviewToken!,fields,note),request.Token,rows.Length,ct));
                applied.Add(new(receipt.GetProperty("Id").GetGuid(),row.CatalogId,fields.Select(f=>f.Field).ToArray()));
            }
            catch(Exception ex)when(ex is DbUpdateConcurrencyException or InvalidOperationException or KeyNotFoundException or InvalidDataException)
            {skipped.Add(row.CatalogId);}
        }
        return new(KgCanonicalAddressFill.Policy,request.Token,false,rows.Length,applied.ToArray(),skipped.ToArray());
    }
}
