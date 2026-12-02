using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgControlledItem(Guid CandidateId,string ExternalId,string Label,string Kind,int? TargetId,string PublicationToken,KgDecisionProof[] Proofs);
public sealed record KgControlledPreview(string Token,string DecisionToken,string RuleVersion,string RuleHash,string? After,int Limit,
    KgControlledItem[] Items,int Excluded,bool HasNext,string? NextCursor,string Mode="editor_controlled");
public sealed record KgControlledRequest(string Token,string Note,string? After=null,int Limit=20);
public sealed record KgControlledResult(int AuditId,bool AlreadyApplied,JsonElement Items,KgCatalogSyncResult Sync,int Indexed,int IndexHeld);

// Explicit editor publication only. Dry-run receipts never authorize publication by themselves.
public sealed class KgControlledPublication(KgDecisionPolicy policy,KgPublicationService publication,KgSourceUpdates updates,
    TravelPlannerDbContext db,CatalogAccess access,IKgCatalogSynchronizer synchronizer)
{
    public async Task<KgControlledPreview> Preview(string? after=null,int limit=20,CancellationToken ct=default)
    {
        access.RequireEditor();var decisions=await policy.Preview(after,limit,ct);var items=new List<KgControlledItem>();
        foreach(var item in decisions.Items.Where(i=>i.Decision is "eligible_new_proposal" or "eligible_link_proposal"))
        {
            var p=(await publication.Preview([item.CandidateId!.Value],ct)).Single();
            if(p.Blockers.Length>0 || p.PublishedCatalogId.HasValue)throw new DbUpdateConcurrencyException("Đề xuất đã đổi; đánh giá lại lô nguồn.");
            items.Add(new(item.CandidateId.Value,item.ExternalId,p.Label,item.ProposedKind!,item.Targets.SingleOrDefault()?.CatalogId,p.Token,item.Proofs));
        }
        var token=KgOntology.Hash(JsonSerializer.Serialize(new{decisions.Token,decisions.RuleHash,Items=items,Mode="editor_controlled_v1"}));
        return new(token,decisions.Token,decisions.Version,decisions.RuleHash,after,limit,items.ToArray(),decisions.Items.Length-items.Count,decisions.HasNext,decisions.NextCursor);
    }
    private async Task<LocationCatalogAudit?> Receipt(string token,CancellationToken ct)
    {
        // Compact JSON is created by this service; exact token marker is followed by parsed equality.
        var marker="\"Token\":\""+token+"\"";
        var rows=await db.LocationCatalogAudits.AsNoTracking().Where(a=>a.Action=="kg63_batch_v1" && a.After!=null && a.After.Contains(marker)).Take(2).ToArrayAsync(ct);
        return rows.SingleOrDefault(a=>JsonDocument.Parse(a.After!).RootElement.GetProperty("Decision").GetProperty("Token").GetString()==token);
    }
    public async Task<KgControlledResult> Apply(KgControlledRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();
        if(request.Token?.Length!=64 || !request.Token.All(Uri.IsHexDigit) || string.IsNullOrWhiteSpace(request.Note) || request.Note.Length>700)
            throw new ArgumentException("Cần preview hợp lệ và ghi chú công bố tối đa 700 ký tự.");
        var receipt=await Receipt(request.Token,ct);var already=receipt!=null;
        if(receipt==null)
        {
            var preview=await Preview(request.After,request.Limit,ct);
            if(preview.Token!=request.Token)throw new DbUpdateConcurrencyException("Lô công bố đã đổi; mở lại bản xem trước.");
            if(preview.Items.Length==0)throw new ArgumentException("Không có đề xuất đủ điều kiện công bố trong trang.");
            var metadata=JsonSerializer.Serialize(new{preview.Token,preview.DecisionToken,preview.RuleVersion,preview.RuleHash,preview.After,preview.Limit,
                ServiceIdentity="kg63-editor-controlled-v1",ActorId=access.UserId,Items=preview.Items.Select(i=>new{i.CandidateId,i.ExternalId,i.TargetId,i.Kind,i.Proofs})});
            try
            {
                await publication.Publish(new(preview.Items.Select(i=>new KgPublishChoice(i.CandidateId,i.PublicationToken,i.Kind,i.TargetId)).ToList(),
                    "KG-6.3 controlled batch · "+preview.RuleVersion+" · "+request.Note.Trim()),ct,async token=>{
                        if((await Preview(request.After,request.Limit,token)).Token!=preview.Token)
                            throw new DbUpdateConcurrencyException("Điều kiện công bố đã đổi trong lúc ghi; chưa áp dụng lô.");
                    },metadata,false);
            }
            catch(DbUpdateConcurrencyException)
            {
                // Another request may already have committed the identical batch while we waited for the publication lock.
                if(await Receipt(request.Token,ct)==null)throw;already=true;
            }
            receipt=await Receipt(request.Token,ct)??throw new InvalidOperationException("Chưa tìm thấy biên bản công bố lô.");
        }
        // Projection/index are retryable after the atomic catalog+audit commit. Never republish to repair a projection failure.
        var sync=await synchronizer.Sync(ct);var indexed=0;var held=0;
        if(sync.Succeeded)
        {
            try{var index=await updates.IndexPreview(ct);var result=await updates.BuildIndex(new(index.Token),ct);
                indexed=JsonSerializer.SerializeToElement(result).GetProperty("Indexed").GetInt32();held=index.Held;}
            catch(Exception ex)when(ex is not OperationCanceledException && ex is not UnauthorizedAccessException)
            {sync=new(false,"Danh mục đã công bố; cần thử lại đồng bộ/chỉ mục từ biên bản lô.");}
        }
        using var payload=JsonDocument.Parse(receipt.After!);
        return new(receipt.Id,already,payload.RootElement.GetProperty("Items").Clone(),sync,indexed,held);
    }
}
