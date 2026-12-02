using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgPriceInput(string Item,decimal? Amount,string CurrencyCode="VND",string ChargeUnit="per_person",
    string PriceKind="exact",decimal? UpperAmount=null,string ParticipantCategory="unknown",string Basis="listed",
    string Tax="unknown",string Inclusions="Chưa xác định",string? BookingChannel=null,bool? Mandatory=null);
public sealed record KgPriceTermsInput(string ItemKey,string ServiceScope="visiting",string EligibilityState="unknown",
    string ComponentsState="unknown",string FeesState="unknown",string? AlternativeKey=null,int? Capacity=null,
    DateOnly? UseFrom=null,DateOnly? UseUntil=null,DateTimeOffset? BookingFrom=null,DateTimeOffset? BookingUntil=null,
    string Timezone="Asia/Ho_Chi_Minh");
public sealed record KgPriceRuleInput(int? MinAge=null,int? MaxAge=null,int? MinHeightCm=null,int? MaxHeightCm=null,int? MinPeople=null,int? MaxPeople=null);
public sealed record KgPriceComponentInput(string ComponentKey,string Role,int Quantity=1);
public sealed record KgPricingDraft(Guid EntityId,string OfferKey,string SourceUrl,DateTimeOffset SourceCheckedAt,string Note,
    KgPriceInput Price,KgPriceTermsInput Terms,KgPriceRuleInput[] Rules,KgPriceComponentInput[] Components,
    DateTimeOffset? ValidFrom=null,DateTimeOffset? ValidTo=null,string[]? SourceReviewFlags=null);
public sealed record KgPricingDecisionAudit(string ActorKey,string Action,string Note,DateTime DecidedAt);
public sealed record KgPricingReviewRow(Guid VersionId,string Revision,string State,KgPricingDraft Draft,string[] Blockers,KgPricingDraft? PreviousDraft=null,KgPricingDecisionAudit[]? Decisions=null,string[]? DataGaps=null);
public sealed record KgPricingReviewPage(KgPricingReviewRow[] Items,int Page,bool HasMore);
public sealed record KgPricingDecision(Guid VersionId,string Revision,string Decision,string Note);

public sealed class KgPricingReview(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,CatalogAccess access)
{
    private const string SourceKey="internal:pricing-review";
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    public static void Validate(KgPricingDraft d)
    {
        if(d.EntityId==Guid.Empty || !KgPricingContract.Key(d.OfferKey) ||
            !Uri.TryCreate(d.SourceUrl,UriKind.Absolute,out var uri) || uri.Scheme!="https" || uri.UserInfo!="" || d.SourceUrl.Length>1000 ||
            string.IsNullOrWhiteSpace(d.Note) || d.Note.Length>2000 || d.SourceCheckedAt.Year<2000 || d.SourceCheckedAt>DateTimeOffset.UtcNow.AddMinutes(1) ||
            d.Price==null || d.Price.Amount==null || d.Terms==null || d.Rules==null || d.Components==null || d.Rules.Length>20 || d.Components.Length>100 ||
            d.ValidFrom.HasValue && d.ValidTo.HasValue && d.ValidTo<=d.ValidFrom)
            throw new ArgumentException("Đề xuất cần danh tính, mã phiên bản giá, nguồn HTTPS, thời điểm đối chiếu và dữ liệu hợp lệ.");
        var price=Price(Guid.NewGuid(),d.Price); KgOperationalValidation.Validate(price);
        if((d.SourceReviewFlags?.Length??0)>4 || d.SourceReviewFlags?.Any(f=>f is not ("unsupported_conditions" or "source_integrity_review_required" or "price_scope_unclear" or "identity_unverified"))==true)
            throw new ArgumentException("Cờ đối chiếu nguồn không hợp lệ.");
        var terms=Terms(price.EntityId,d); KgPricingContract.Validate(terms);
        if((d.Terms.EligibilityState=="rules")!=(d.Rules.Length>0) || d.Rules.Any(r=>r==null) || d.Components.Any(c=>c==null))
            throw new ArgumentException("Bộ quy tắc phải đầy đủ theo trạng thái điều kiện áp dụng.");
        foreach(var rule in d.Rules) KgOperationalValidation.Validate(Rule(Guid.NewGuid(),rule));
        foreach(var c in d.Components) KgPricingContract.Validate(new KgPriceComponent { PriceEntityId=price.EntityId,ComponentKey=c.ComponentKey,Role=c.Role,Quantity=c.Quantity });
        if(d.Components.Select(c=>c.ComponentKey).Distinct(StringComparer.Ordinal).Count()!=d.Components.Length || d.Components.Any(c=>c.ComponentKey==d.Terms.ItemKey) ||
            KgPricingContract.AtomicKey(d.Terms.ItemKey) && d.Components.Any(c=>c.Role=="included") ||
            d.Terms.ItemKey.StartsWith("package:",StringComparison.Ordinal) && d.Terms.ComponentsState=="complete" && !d.Components.Any(c=>c.Role=="included"))
            throw new ArgumentException("Thành phần trùng, tự chứa hoặc không phù hợp loại dịch vụ/gói.");
    }
    public async Task<KgPricingReviewRow> Submit(KgPricingDraft draft,CancellationToken ct)
    {
        access.RequireEditor(); Validate(draft);
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=> {
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await Lock(ct); await RequireRoot(draft.EntityId,ct);
            if(!await kg.Contracts.AnyAsync(c=>c.Version=="1.2.0" && c.ContentHash==KgOntology.Pricing.ContentHash,ct)) throw new InvalidOperationException("Cần nâng cấp hợp đồng giá 1.2.");
            var now=DateTime.UtcNow; var content=JsonSerializer.Serialize(draft,Json); var hash=KgOntology.Hash(content);
            var source=await kg.Sources.SingleOrDefaultAsync(s=>s.SourceKey==SourceKey,ct);
            if(source==null) { source=new() { SourceKey=SourceKey,SourceType="internal_review",Publisher="TravelPlanner pricing editor",CreatedAt=now }; kg.Add(source); }
            var policy=await kg.Policies.SingleOrDefaultAsync(p=>p.SourceId==source.Id && p.Version=="pricing-review-v1",ct);
            if(policy==null) { policy=new() { SourceId=source.Id,Version="pricing-review-v1",Status="approved",AllowStoreMetadata=true,AllowStoreContent=true,
                AllowDisplay=true,AllowModelInference=false,RecordedAt=now,RightsBasis="Internal factual review with source links only; no external article/media capture, fetching, embedding or model permission inferred." }; kg.Add(policy); }
            var key=KgOntology.Hash(draft.EntityId+"|"+draft.OfferKey+"|"+draft.SourceUrl);
            var doc=await kg.Documents.SingleOrDefaultAsync(d=>d.SourceId==source.Id && d.DocumentKey==key,ct);
            if(doc==null) { doc=new() { SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:travelplanner:pricing:"+key,CreatedAt=now }; kg.Add(doc); }
            var existing=await kg.DocumentVersions.SingleOrDefaultAsync(v=>v.DocumentId==doc.Id && v.ContentHash==hash,ct);
            if(existing!=null) { await tx.CommitAsync(ct); return await Preview(existing.Id,ct); }
            var run=new KgImportRun { Kind="pricing_proposal",ContractVersion="1.2.0",ActorKey="user:"+access.UserId,Status="completed",StartedAt=now,CompletedAt=now,RecordsImported=1 };
            var version=new KgDocumentVersion { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=content,ContentHash=hash,ReferenceUrl=draft.SourceUrl,RecordedAt=now,CaptureKind="legacy_record" };
            var evidence=new KgEvidenceFragment { DocumentVersionId=version.Id,ContentHash=hash,Locator="Giá và điều kiện áp dụng",Basis="manual_source_review" };
            kg.AddRange(run,version,evidence); AddAggregate(draft,key,hash,evidence.Id,false,now);
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(version.Id,ct);
        });
    }
    public async Task<KgPricingReviewPage> Queue(Guid entityId,int page,CancellationToken ct)
    {
        access.RequireEditor(); if(entityId==Guid.Empty || page is <1 or >100000) throw new ArgumentException("Cần địa điểm và trang hợp lệ.");
        var query=(from v in kg.DocumentVersions.AsNoTracking() join run in kg.ImportRuns.AsNoTracking() on v.ImportRunId equals run.Id
            join e in kg.Evidence.AsNoTracking() on v.Id equals e.DocumentVersionId join l in kg.AssertionEvidence.AsNoTracking() on e.Id equals l.EvidenceId
            join a in kg.Assertions.AsNoTracking() on l.AssertionId equals a.Id
            where run.Kind=="pricing_proposal" && a.SubjectId==entityId && a.PredicateCode=="PRICED_BY" && v.ContentJson!=null && (v.RetentionDeadline==null || v.RetentionDeadline>DateTime.UtcNow) select new { v.Id,v.RecordedAt }).Distinct();
        var ids=await query.OrderByDescending(v=>v.RecordedAt).ThenBy(v=>v.Id).Skip((page-1)*20).Take(21).Select(v=>v.Id).ToArrayAsync(ct);
        var result=new List<KgPricingReviewRow>(); foreach(var id in ids.Take(20)) result.Add(await Preview(id,ct));
        return new(result.ToArray(),page,ids.Length>20);
    }
    public async Task<KgPricingReviewRow> Preview(Guid versionId,CancellationToken ct)
    {
        access.RequireEditor();
        var version=await kg.DocumentVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==versionId,ct)??throw new KeyNotFoundException("Không có đề xuất giá.");
        if(!await kg.ImportRuns.AnyAsync(r=>r.Id==version.ImportRunId && r.Kind=="pricing_proposal",ct)) throw new ArgumentException("Phiên bản không phải đề xuất giá.");
        KgRetentionContent.Require(version);
        var draft=JsonSerializer.Deserialize<KgPricingDraft>(version.ContentJson!,Json)!;
        var facts=await Facts(versionId,ct); var prices=facts.Where(a=>a.PredicateCode=="PRICED_BY").ToArray();
        var rejected=await kg.ReviewDecisions.AnyAsync(r=>prices.Select(p=>p.Id).Contains(r.AssertionId) && r.Action=="reject_pricing_v1",ct);
        var state=prices.Any(p=>p.RecordedTo==null && p.ReviewState=="validated")?"approved":rejected?"rejected":prices.Any(p=>p.RecordedTo==null && p.ReviewState=="extracted")?"pending":"superseded";
        var blockers=new List<string>();
        var entity=await kg.Entities.AsNoTracking().SingleAsync(e=>e.Id==draft.EntityId,ct);
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==draft.EntityId && b.LegacyTable=="LocationCatalogEntries",ct);
        var entry=binding==null?null:await legacy.LocationCatalogEntries.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==binding.LegacyId,ct);
        if(entity.Lifecycle!="active" || entity.Visibility=="private" || entry?.Status!="approved" || !entry.IsActive) blockers.Add("Danh tính cần đang hoạt động và được duyệt trong danh mục.");
        if(await kg.DocumentVersions.AnyAsync(v=>v.DocumentId==version.DocumentId && v.RecordedAt>version.RecordedAt,ct)) blockers.Add("Đã có đề xuất mới hơn cho mã giá và nguồn này.");
        if(DateTimeOffset.UtcNow-draft.SourceCheckedAt>TimeSpan.FromHours(336)) blockers.Add("Nguồn giá quá 14 ngày; cần đối chiếu lại.");
        if((draft.SourceReviewFlags?.Length??0)>0) blockers.Add("Nguồn còn điều kiện hoặc phạm vi cần xử lý: "+string.Join(", ",draft.SourceReviewFlags!));
        var current=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==draft.EntityId && a.PredicateCode=="PRICED_BY" && a.RecordedTo==null).OrderBy(a=>a.Id).Select(a=>a.Id).ToArrayAsync(ct);
        var revision=KgOntology.Hash(version.ContentHash+"|"+state+"|"+entity.Lifecycle+"|"+entity.Visibility+"|"+entry?.Revision+"|"+entry?.Status+"|"+entry?.IsActive+"|"+string.Join(',',current));
        var previous=await kg.DocumentVersions.AsNoTracking().Where(v=>v.DocumentId==version.DocumentId && v.RecordedAt<version.RecordedAt).OrderByDescending(v=>v.RecordedAt).FirstOrDefaultAsync(ct);
        var factIds=facts.Select(a=>a.Id).ToArray();
        var decisions=await kg.ReviewDecisions.AsNoTracking().Where(r=>factIds.Contains(r.AssertionId)).OrderBy(r=>r.DecidedAt)
            .Select(r=>new KgPricingDecisionAudit(r.ActorKey,r.Action,r.Note,r.DecidedAt)).ToArrayAsync(ct);
        return new(version.Id,revision,state,draft,blockers.ToArray(),previous==null || !KgRetentionContent.Available(previous)?null:JsonSerializer.Deserialize<KgPricingDraft>(previous.ContentJson!,Json),decisions.Distinct().ToArray(),KgPricingReadiness.Gaps(draft));
    }
    public async Task<KgPricingReviewRow> Review(KgPricingDecision decision,CancellationToken ct)
    {
        access.RequireEditor();
        if(decision.Decision is not ("approve" or "reject") || string.IsNullOrWhiteSpace(decision.Note) || decision.Note.Length>1000) throw new ArgumentException("Cần quyết định và lý do duyệt hợp lệ.");
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=> {
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await Lock(ct);
            var preview=await Preview(decision.VersionId,ct);
            if(preview.Revision!=decision.Revision || preview.State!="pending") throw new DbUpdateConcurrencyException("Đề xuất đã đổi; tải lại trước khi quyết định.");
            if(decision.Decision=="approve" && preview.Blockers.Length>0) throw new InvalidOperationException(string.Join(' ',preview.Blockers));
            var facts=await Facts(decision.VersionId,ct); var now=DateTime.UtcNow;
            foreach(var fact in facts.Where(a=>a.RecordedTo==null))
            {
                (await kg.Assertions.SingleAsync(a=>a.Id==fact.Id,ct)).RecordedTo=now;
                if(decision.Decision=="reject") kg.ReviewDecisions.Add(new() { AssertionId=fact.Id,ActorKey="user:"+access.UserId,Action="reject_pricing_v1",PolicyVersion="kg4-eligibility-v1",Note=decision.Note,DecidedAt=now });
            }
            if(decision.Decision=="approve")
            {
                var original=facts.Single(a=>a.PredicateCode=="PRICED_BY" && a.ReviewState=="extracted");
                var prior=await kg.Assertions.Where(a=>a.SubjectId==preview.Draft.EntityId && a.PredicateCode=="PRICED_BY" && a.OriginKey==original.OriginKey && a.RecordedTo==null && a.ReviewState=="validated").ToArrayAsync(ct);
                foreach(var price in prior)
                {
                    price.RecordedTo=now;
                    foreach(var rule in await kg.Assertions.Where(a=>a.SubjectId==price.ObjectId && a.PredicateCode=="HAS_ELIGIBILITY" && a.RecordedTo==null).ToArrayAsync(ct)) rule.RecordedTo=now;
                }
                var version=await kg.DocumentVersions.SingleAsync(v=>v.Id==decision.VersionId,ct);
                var proof=await kg.Evidence.SingleAsync(e=>e.DocumentVersionId==version.Id,ct);
                AddAggregate(preview.Draft,original.OriginKey["pricing:".Length..],version.ContentHash,proof.Id,true,now,decision.Note);
                (await kg.Entities.SingleAsync(e=>e.Id==preview.Draft.EntityId,ct)).Visibility="public";
            }
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(decision.VersionId,ct);
        });
    }
    private void AddAggregate(KgPricingDraft d,string key,string hash,Guid evidence,bool approved,DateTime now,string note="")
    {
        KgEntity Node(string type) { var e=new KgEntity { TypeCode=type,ContractVersion="1.2.0",Visibility=approved?"public":"control",CreatedAt=now }; kg.Add(e); return e; }
        void Link(string predicate,Guid subject,Guid target)
        {
            var context=KgOntology.Context(KgOntology.Strings(KgOntology.Pricing.Relations[predicate].GetProperty("contextKeys"))
                .Select(k=>(k,k=="serviceScope"?d.Terms.ServiceScope:k=="currencyCode"?d.Price.CurrencyCode:d.OfferKey)).ToArray());
            var a=new KgAssertion { SubjectId=subject,ObjectId=target,ContractVersion="1.2.0",PredicateCode=predicate,ContextJson=context,ContextHash=KgOntology.Hash(context),
                OriginKey="pricing:"+key,OriginRevision=hash,ReviewState=approved?"validated":"extracted",EvidenceStatus=approved?"supported":"insufficient",
                KnowledgeClass=d.Price.Basis=="planning_estimate"?"planning_assumption":"sourced",ValidFrom=d.ValidFrom?.UtcDateTime,ValidTo=d.ValidTo?.UtcDateTime,RecordedAt=now };
            // Eligibility rules remain sourced even when the offered amount is a planning estimate.
            if(predicate=="HAS_ELIGIBILITY") a.KnowledgeClass="sourced";
            kg.AddRange(a,new KgAssertionEvidence { AssertionId=a.Id,EvidenceId=evidence });
            if(approved) kg.ReviewDecisions.Add(new() { AssertionId=a.Id,ActorKey="user:"+access.UserId,Action="approve_operational_v1",PolicyVersion="kg4-eligibility-v1",Note=note,DecidedAt=now });
        }
        var price=Node("PriceOffer"); kg.AddRange(Price(price.Id,d.Price),Terms(price.Id,d));
        foreach(var c in d.Components) kg.Add(new KgPriceComponent { PriceEntityId=price.Id,ComponentKey=c.ComponentKey,Role=c.Role,Quantity=c.Quantity });
        foreach(var r in d.Rules) { var rule=Node("EligibilityRule"); kg.Add(Rule(rule.Id,r)); Link("HAS_ELIGIBILITY",price.Id,rule.Id); }
        Link("PRICED_BY",d.EntityId,price.Id);
    }
    private Task<KgAssertion[]> Facts(Guid version,CancellationToken ct)=>(from a in kg.Assertions.AsNoTracking()
        join l in kg.AssertionEvidence.AsNoTracking() on a.Id equals l.AssertionId join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id
        where e.DocumentVersionId==version select a).Distinct().ToArrayAsync(ct);
    private async Task RequireRoot(Guid id,CancellationToken ct)
    {
        var e=await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==id,ct);
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==id && b.LegacyTable=="LocationCatalogEntries",ct);
        if(e==null || e.Lifecycle!="active" || e.Visibility=="private" || e.TypeCode is not ("Place" or "BusinessBranch") || binding==null ||
            !await legacy.LocationCatalogEntries.AnyAsync(c=>c.Id==binding.LegacyId && c.IsActive && c.Status=="approved",ct)) throw new ArgumentException("Cần danh tính đang hoạt động, đã duyệt và liên kết danh mục.");
    }
    private static KgPriceOffer Price(Guid id,KgPriceInput p)=>new() { EntityId=id,Item=p.Item,Amount=p.Amount!.Value,UpperAmount=p.UpperAmount,CurrencyCode=p.CurrencyCode,ChargeUnit=p.ChargeUnit,
        PriceKind=p.PriceKind,ParticipantCategory=p.ParticipantCategory,Basis=p.Basis,Tax=p.Tax,Inclusions=p.Inclusions,BookingChannel=p.BookingChannel,Mandatory=p.Mandatory };
    private static KgPriceTerms Terms(Guid id,KgPricingDraft d)=>new() { EntityId=id,ScopeEntityId=d.EntityId,ItemKey=d.Terms.ItemKey,ServiceScope=d.Terms.ServiceScope,
        EligibilityState=d.Terms.EligibilityState,ComponentsState=d.Terms.ComponentsState,FeesState=d.Terms.FeesState,AlternativeKey=d.Terms.AlternativeKey,Capacity=d.Terms.Capacity,
        UseFrom=d.Terms.UseFrom,UseUntil=d.Terms.UseUntil,BookingFrom=d.Terms.BookingFrom?.UtcDateTime,BookingUntil=d.Terms.BookingUntil?.UtcDateTime,Timezone=d.Terms.Timezone,
        QuantityBasis=d.Price.ChargeUnit switch { "per_person"=>"person","per_group"=>"group","per_room_per_night"=>"room_night","per_vehicle"=>"vehicle",_=>"trip" } };
    private static KgEligibilityRule Rule(Guid id,KgPriceRuleInput r)=>new() { EntityId=id,MinAge=r.MinAge,MaxAge=r.MaxAge,MinHeightCm=r.MinHeightCm,MaxHeightCm=r.MaxHeightCm,MinPeople=r.MinPeople,MaxPeople=r.MaxPeople };
    private Task Lock(CancellationToken ct)=>kg.Database.IsSqlServer()?kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:PricingReview',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Pricing review busy.',1;",ct):Task.CompletedTask;
}
