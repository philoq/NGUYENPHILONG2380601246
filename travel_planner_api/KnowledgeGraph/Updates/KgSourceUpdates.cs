using System.Text.Json;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgIndexItem(int AuditId,int? CatalogId,string? ExternalId,string Status,string[] Reasons,KgSourceLink? Link);
public sealed record KgIndexPreview(string Rule,string Token,KgIndexItem[] Items,int Ready,int AlreadyIndexed,int Held,bool PublicationEnabled=false);
public sealed record KgIndexRequest(string Token);
public sealed record KgUpdateRow(string ExternalId,int? CatalogId,string? Label,string Status,int Priority,Guid? BaselineCandidateId,Guid? LatestCandidateId,
    string? BaselineRevision,string? LatestRevision,string? CatalogRevision,string Token,KgFieldDelta[] Fields,string[] Reasons);
public sealed record KgUpdatePage(string Rule,string Scope,KgUpdateRow[] Items,bool HasNext,string? NextCursor,Dictionary<string,int> Counts,string CountsScope="page",bool PublicationEnabled=false);

public sealed class KgSourceUpdates(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access)
{
    public const string Rule="kg6-source-update-preview-v1";
    private static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true};
    private sealed record Receipt(Guid CandidateId,Guid SourceId,string ExternalId,Guid DocumentVersionId,string SourceRevision,string ParserVersion,
        Guid[] FactIds,Guid[] EvidenceIds,string Revision);
    private sealed record AuditReceipt(LocationCatalogAudit Audit,Receipt? Receipt);
    private static string ExpectedType(string? kind)=>kind is "cafe" or "restaurant" or "hotel" or "lodging"?"BusinessBranch":kind is "attraction" or "transport"?"Place":"";
    private static Receipt? Parse(string? value)
    {try{return value==null?null:JsonSerializer.Deserialize<Receipt>(value,Json);}catch(JsonException){return null;}}
    public async Task<KgIndexPreview> IndexPreview(CancellationToken ct=default)
    {
        access.RequireEditor();
        // Bounded bootstrap only; ordinary update previews subsequently use indexed source keys, not a full audit scan.
        var audits=await db.LocationCatalogAudits.AsNoTracking().Where(a=>a.Action=="kg_publish_v1").OrderBy(a=>a.Id).Take(2001).ToArrayAsync(ct);
        if(audits.Length>2000)throw new ArgumentException("Bootstrap vượt 2.000 biên bản; cần backfill theo phân vùng trước khi tiếp tục.");
        var receipts=audits.Select(a=>new AuditReceipt(a,Parse(a.After))).ToArray();var items=new List<KgIndexItem>();var stamps=new List<object>();
        foreach(var row in receipts)
        {
            var a=row.Audit;var r=row.Receipt;var reasons=new List<string>();KgSourceLink? proposed=null;
            if(r==null || !a.EntryId.HasValue || a.ActorId<=0 || r.FactIds==null || r.EvidenceIds==null || !WikidataClient.IsQid(r.ExternalId))
            {items.Add(new(a.Id,a.EntryId,r?.ExternalId,"held",["invalid_publication_receipt"],null));continue;}
            if(receipts.Count(x=>x.Receipt?.SourceId==r.SourceId && x.Receipt?.ExternalId==r.ExternalId)!=1)reasons.Add("ambiguous_publication_receipts");
            var catalog=await db.LocationCatalogEntries.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==a.EntryId,ct);
            if(catalog==null || catalog.CityKey!="dalat")reasons.Add("catalog_missing_or_wrong_scope");
            else if(catalog.Revision!=r.Revision)reasons.Add("catalog_revision_changed");
            var bindings=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==a.EntryId && e.Lifecycle=="active" && e.Visibility!="private" && (e.TypeCode=="Place" || e.TypeCode=="BusinessBranch") select e).ToArrayAsync(ct);
            if(bindings.Length!=1)reasons.Add("canonical_binding_not_unique");
            else if(bindings[0].TypeCode!=ExpectedType(catalog?.Kind))reasons.Add("canonical_level_mismatch");
            KgUpdateSnapshot? snapshot=null;
            if(!await kg.StagedEntities.AnyAsync(c=>c.Id==r.CandidateId,ct))reasons.Add("baseline_candidate_missing");
            else
            {
                snapshot=await new KgUpdateSnapshotReader(kg).Read(r.CandidateId,ct);reasons.AddRange(snapshot.Issues);
                var c=snapshot.Candidate;
                if(c.SourceId!=r.SourceId || c.ExternalId!=r.ExternalId || c.DocumentVersionId!=r.DocumentVersionId || c.SourceRevision!=r.SourceRevision || c.ParserVersion!=r.ParserVersion ||
                    !snapshot.Values.Select(v=>v.Value.FactId).ToHashSet().SetEquals(r.FactIds) || !snapshot.Values.Select(v=>v.Value.EvidenceId).ToHashSet().SetEquals(r.EvidenceIds))
                    reasons.Add("receipt_evidence_lineage_mismatch");
            }
            var indexed=await kg.SourceLinks.AsNoTracking().Where(l=>l.SourceId==r.SourceId && l.ExternalId==r.ExternalId).ToArrayAsync(ct);
            if(indexed.Length>1 || indexed.Any(l=>l.ReceiptAuditId!=a.Id || l.ReceiptHash!=KgOntology.Hash(a.After!) || l.CatalogId!=a.EntryId ||
                l.BaselineCandidateId!=r.CandidateId || bindings.Length==1 && l.EntityId!=bindings[0].Id))reasons.Add("existing_index_conflict");
            if(reasons.Count==0)
            {
                proposed=new(){SourceId=r.SourceId,ExternalId=r.ExternalId,EntityType=bindings[0].TypeCode,EntityId=bindings[0].Id,CatalogId=a.EntryId!.Value,
                    State=catalog!.IsActive && catalog.Status=="approved"?"active":"retracted",BaselineCandidateId=r.CandidateId,BaselineDocumentVersionId=r.DocumentVersionId,
                    BaselineSourceRevision=r.SourceRevision,ParserVersion=r.ParserVersion,ReceiptAuditId=a.Id,ReceiptHash=KgOntology.Hash(a.After!),CatalogRevision=r.Revision};
            }
            var status=reasons.Count>0?"held":indexed.Length==1?"already_indexed":"ready";
            if(status=="already_indexed")proposed=indexed[0];
            items.Add(new(a.Id,a.EntryId,r.ExternalId,status,reasons.Distinct().ToArray(),proposed));
            stamps.Add(new{a.Id,ReceiptHash=KgOntology.Hash(a.After!),Catalog=catalog?.Revision,CatalogState=catalog?.Status,catalog?.IsActive,
                Snapshot=snapshot?.Hash,Policy=snapshot?.PolicyHash,Bindings=bindings.Select(b=>new{b.Id,b.TypeCode,b.Lifecycle}),Indexed=indexed.Select(l=>new{l.Id,l.ReceiptHash,l.State,l.CatalogRevision})});
        }
        // Generated IDs, actor/time and array order never enter the preview token.
        var token=KgOntology.Hash(JsonSerializer.Serialize(new{Rule,Stamps=stamps,Items=items.Select(i=>new{i.AuditId,i.Status,i.Reasons})}));
        return new(Rule,token,items.ToArray(),items.Count(i=>i.Status=="ready"),items.Count(i=>i.Status=="already_indexed"),items.Count(i=>i.Status=="held"));
    }
    public async Task<object> BuildIndex(KgIndexRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            try
            {
                if(kg.Database.IsSqlServer())
                {
                    await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:SourceIndex',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Source index busy.',1; SELECT Id FROM dbo.LocationCatalogAudits WITH(UPDLOCK,HOLDLOCK) WHERE Action=N'kg_publish_v1'; SELECT Id FROM dbo.LocationCatalogEntries WITH(UPDLOCK,HOLDLOCK) WHERE CityKey=N'dalat';",ct);
                }
                var preview=await IndexPreview(ct);
                if(preview.Token!=request.Token)throw new DbUpdateConcurrencyException("Đối chiếu chỉ mục đã thay đổi; tải lại preview trước khi ghi.");
                foreach(var item in preview.Items.Where(i=>i.Status=="ready"))
                {var link=item.Link!;link.IndexedAt=DateTime.UtcNow;link.IndexedBy=access.UserId;kg.SourceLinks.Add(link);}
                await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);
                return (object)new{Indexed=preview.Ready,Skipped=preview.AlreadyIndexed,Held=preview.Held,PublicationEnabled=false};
            }
            catch{kg.ChangeTracker.Clear();throw;}
        });
    }
    public async Task<KgUpdatePage> Preview(string? after=null,int limit=20,CancellationToken ct=default)
    {
        access.RequireEditor();if(limit is <1 or >30 || after!=null && !WikidataClient.IsQid(after))throw new ArgumentException("Chọn 1–30 nhóm nguồn và cursor QID hợp lệ.");
        var source=await kg.Sources.AsNoTracking().SingleOrDefaultAsync(s=>s.SourceKey==WikidataClient.SourceKey,ct);
        if(source==null)return new(Rule,WikidataClient.Scope,[],false,null,new());
        var keysQuery=kg.StagedEntities.AsNoTracking().Where(c=>c.SourceId==source.Id).Select(c=>c.ExternalId).Distinct();
        if(after!=null)keysQuery=keysQuery.Where(id=>string.Compare(id,after)>0);
        var keys=await keysQuery.OrderBy(id=>id).Take(limit+1).ToArrayAsync(ct);var result=new List<KgUpdateRow>();
        foreach(var key in keys.Take(limit))result.Add(await Group(source.Id,key,ct));
        return new(Rule,WikidataClient.Scope,result.ToArray(),keys.Length>limit,keys.Length>limit?keys[limit-1]:null,
            result.GroupBy(r=>r.Status).ToDictionary(g=>g.Key,g=>g.Count()));
    }
    private async Task<KgUpdateRow> Group(Guid sourceId,string externalId,CancellationToken ct)
    {
        var links=await kg.SourceLinks.AsNoTracking().Where(l=>l.SourceId==sourceId && l.ExternalId==externalId).ToArrayAsync(ct);
        var history=await kg.StagedEntities.AsNoTracking().Where(c=>c.SourceId==sourceId && c.ExternalId==externalId).Take(101).ToArrayAsync(ct);
        var reasons=new List<string>();KgUpdateSnapshot? baseline=null,latest=null;KgFieldDelta[] fields=[];var link=links.Length==1?links[0]:null;
        if(history.Length>100)reasons.Add("history_limit_requires_partitioning");
        if(links.Length>1)reasons.Add("multiple_source_links");
        if(history.Any(c=>!long.TryParse(c.SourceRevision,NumberStyles.None,CultureInfo.InvariantCulture,out var n) || n<=0 || n.ToString(CultureInfo.InvariantCulture)!=c.SourceRevision))reasons.Add("invalid_source_revision");
        var highest=history.Length==0?null:history.OrderByDescending(c=>long.TryParse(c.SourceRevision,out var n)?n:long.MaxValue).First();
        if(highest!=null && reasons.Count==0)
        {
            var revisions=history.Where(c=>c.SourceRevision==highest.SourceRevision).ToArray();
            var current=revisions.Where(c=>c.ParserVersion==WikidataParser.Version).ToArray();
            if(current.Length!=1)reasons.Add("latest_parser_not_unique_or_unsupported");
            else {latest=await new KgUpdateSnapshotReader(kg).Read(current[0].Id,ct);reasons.AddRange(latest.Issues);}
        }
        if(highest!=null && await (from item in kg.IngestionItems.AsNoTracking() join c in kg.StagedEntities.AsNoTracking() on item.CandidateId equals c.Id
            where c.SourceId==sourceId && c.ExternalId==externalId && c.SourceRevision==highest.SourceRevision && item.ErrorCode=="revision_content_conflict" select item.Id).AnyAsync(ct))
            reasons.Add("revision_content_conflict");
        string? catalogRevision=null;
        if(link==null)
        {
            // Limited compatibility probe for the compact JSON produced by kg_publish_v1; never treat an unindexed publication as a new identity.
            var marker="\"ExternalId\":\""+externalId+"\"";
            var oldReceipts=await db.LocationCatalogAudits.AsNoTracking().Where(a=>a.Action=="kg_publish_v1" && a.After!=null && a.After.Contains(marker))
                .OrderBy(a=>a.Id).Take(101).ToArrayAsync(ct);
            if(oldReceipts.Length>100)reasons.Add("legacy_receipt_lookup_limit");
            else if(oldReceipts.Any(a=>Parse(a.After) is {} r && r.SourceId==sourceId && r.ExternalId==externalId))reasons.Add("publication_receipt_requires_index_review");
        }
        if(link!=null)
        {
            var catalog=await db.LocationCatalogEntries.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==link.CatalogId,ct);catalogRevision=catalog?.Revision;
            if(link.ScopeCode!=WikidataClient.Scope || link.State!="active" || catalog==null || !catalog.IsActive || catalog.Status!="approved" || catalog.CityKey!="dalat")reasons.Add("linked_catalog_not_active_in_scope");
            if(catalogRevision!=link.CatalogRevision)reasons.Add("catalog_changed_since_publication");
            if(link.EntityType!=ExpectedType(catalog?.Kind))reasons.Add("canonical_level_mismatch");
            if(!await kg.Entities.AnyAsync(e=>e.Id==link.EntityId && e.Lifecycle=="active" && e.Visibility!="private" && e.TypeCode==link.EntityType,ct) ||
                !await kg.LegacyBindings.AnyAsync(b=>b.EntityId==link.EntityId && b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==link.CatalogId,ct))reasons.Add("canonical_link_changed");
            var audit=await db.LocationCatalogAudits.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==link.ReceiptAuditId,ct);
            if(audit==null || audit.Action!="kg_publish_v1" || audit.EntryId!=link.CatalogId || audit.ActorId<=0 || audit.After==null || KgOntology.Hash(audit.After)!=link.ReceiptHash)reasons.Add("publication_receipt_changed");
            if(!await kg.StagedEntities.AnyAsync(c=>c.Id==link.BaselineCandidateId,ct))reasons.Add("baseline_candidate_missing");
            else
            {
                baseline=await new KgUpdateSnapshotReader(kg).Read(link.BaselineCandidateId,ct);reasons.AddRange(baseline.Issues);
                if(baseline.Candidate.SourceId!=sourceId || baseline.Candidate.ExternalId!=externalId || baseline.Candidate.DocumentVersionId!=link.BaselineDocumentVersionId ||
                    baseline.Candidate.SourceRevision!=link.BaselineSourceRevision || baseline.Candidate.ParserVersion!=link.ParserVersion)reasons.Add("baseline_index_lineage_mismatch");
            }
            if(await new KgPublicReferences(kg).OperationRisks([link.CatalogId],ct) is {} operation && operation.Contains(link.CatalogId))reasons.Add("published_operation_caution");
            if((await new KgPublicReferences(kg).IdentityRisks([link.CatalogId],ct)).Contains(link.CatalogId))reasons.Add("published_identity_caution");
        }
        if(baseline!=null && latest!=null && baseline.Hash!="" && latest.Hash!="")fields=KgSemanticDiff.Compare(baseline.Values,latest.Values);
        else if(link==null && latest?.Hash is {Length:>0})fields=KgSemanticDiff.Compare([],latest.Values);
        var status=reasons.Count>0?"held":link==null?"new_candidate":fields.Any(f=>f.Status!="unchanged")?"review_changes":"unchanged";
        var priority=reasons.Any(r=>r.Contains("identity") || r.Contains("link") || r.Contains("receipt"))?1:
            fields.Any(f=>f.Field=="coordinate" && f.Status!="unchanged")?2:reasons.Contains("published_operation_caution")?3:4;
        var token=KgOntology.Hash(JsonSerializer.Serialize(new{Rule,Diff=KgSemanticDiff.Version,link,Latest=latest?.Candidate.Id,LatestHash=latest?.Hash,
            LatestPolicy=latest?.PolicyHash,BaselineHash=baseline?.Hash,BaselinePolicy=baseline?.PolicyHash,CatalogRevision=catalogRevision,status,Fields=fields,Reasons=reasons.Distinct().Order().ToArray()}));
        return new(externalId,link?.CatalogId,latest?.Hash is {Length:>0}?latest.Candidate.Label:null,status,priority,link?.BaselineCandidateId,latest?.Candidate.Id,
            link?.BaselineSourceRevision,latest?.Candidate.SourceRevision,catalogRevision,token,fields,reasons.Distinct().ToArray());
    }
}
