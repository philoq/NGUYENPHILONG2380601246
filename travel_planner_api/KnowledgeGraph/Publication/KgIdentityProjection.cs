using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgIdentityProjectionRow(int CatalogId,string Name,Guid? CandidateId,string? ExternalId,Guid? EntityId,
    string Status,string Token,double? DistanceMeters,string[] Reasons);
public sealed record KgIdentityProjectionChoice(int CatalogId,string Token);

// New sourced assertions from original CC0 snapshots and a publication receipt. Never promotes legacy evidence or changes a source policy.
public sealed class KgIdentityProjection(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access)
{
    public const string Rule="kg52-exact-identity-v1";
    private static string MatchingRule(string source,string catalog)=>PlaceNameSearch.Key(source)==PlaceNameSearch.Key(catalog)?Rule:"kg63-dalat-terminal-qualifier-v1";
    private static readonly JsonSerializerOptions Json=new(){PropertyNameCaseInsensitive=true};
    private sealed record Receipt(Guid CandidateId,Guid SourceId,string ExternalId,Guid DocumentVersionId,string SourceRevision,
        string ParserVersion,Guid[] FactIds,Guid[] EvidenceIds,string Revision);
    private sealed record Source(KgStagedEntity Candidate,KgDocumentVersion Version,KgSourcePolicy Policy,KgStagedFact Name,
        KgStagedFact Coordinate,KgEvidenceFragment NameEvidence,KgEvidenceFragment CoordinateEvidence,string Text,double Latitude,double Longitude);
    private sealed record Plan(KgIdentityProjectionRow Row,LocationCatalogEntry Catalog,Source? Source,KgPublicationPreview? Publication,long? ReceiptId);

    public async Task<KgIdentityProjectionRow[]> Preview(CancellationToken ct=default)
    { access.RequireEditor();return (await Plans(ct)).Select(p=>p.Row).ToArray(); }

    private async Task<Source?> ReadSource(KgStagedEntity c,string catalogName,CancellationToken ct)
    {
        if(c.Status!="pending" || c.ParserVersion!=WikidataParser.Version)return null;
        var now=DateTime.UtcNow;
        var v=await kg.DocumentVersions.AsNoTracking().SingleAsync(v=>v.Id==c.DocumentVersionId,ct);
        var policy=await kg.Policies.AsNoTracking().SingleAsync(p=>p.Id==v.PolicyId,ct);
        var doc=await kg.Documents.AsNoTracking().SingleAsync(d=>d.Id==v.DocumentId,ct);
        if(!await kg.Sources.AnyAsync(s=>s.Id==c.SourceId && s.SourceKey==WikidataClient.SourceKey,ct) ||
            policy.SourceId!=c.SourceId || doc.SourceId!=c.SourceId || policy.Status!="approved" || !policy.AllowDisplay || !policy.AllowModelInference ||
            !policy.AllowStoreMetadata || !policy.AllowStoreContent || policy.ExpiresAt<=now || policy.RecordedAt>now ||
            await kg.Policies.AnyAsync(p=>p.SourceId==c.SourceId && p.Id!=policy.Id && p.RecordedAt>=policy.RecordedAt,ct) ||
            v.CaptureKind!="wikidata_json" || v.FetchedAt==null || v.FetchedAt>now || v.RetentionDeadline<=now || v.ContentJson==null ||
            v.ContentHash!=KgOntology.Hash(v.ContentJson) || doc.CanonicalUrl!=WikidataClient.EntityUrl(c.ExternalId) ||
            !WikidataClient.IsAllowedDocumentUrl(doc.CanonicalUrl,"wikidata_json"))return null;
        ParsedWikidataEntity parsed;
        try { parsed=WikidataParser.Parse(v.ContentJson,c.ExternalId); }
        catch(Exception ex) when(ex is JsonException or InvalidDataException or ArgumentException){return null;}
        if(parsed.Quarantined || parsed.Revision!=c.SourceRevision)return null;
        var facts=await kg.StagedFacts.AsNoTracking().Where(f=>f.CandidateId==c.Id).ToArrayAsync(ct);
        var coords=facts.Where(f=>f.FieldCode=="coordinate").ToArray();
        if(coords.Length!=1 || coords[0].Status!="pending")return null;
        var names=facts.Where(f=>f.FieldCode is "name" or "alias" && f.Status=="pending")
            .OrderBy(f=>f.FieldCode=="name"?0:1).ThenBy(f=>f.Language=="vi"?0:1).ThenBy(f=>f.Id);
        foreach(var n in names)
        {
            string text;try { WikidataParser.ValidateFact(n);using var value=JsonDocument.Parse(n.ValueJson);text=value.RootElement.GetProperty("text").GetString()!; }
            catch(Exception ex) when(ex is ArgumentException or JsonException){continue;}
            if(!DalatPlanningIdentity.SameName(text,catalogName))continue;
            var coordinate=coords[0];WikidataParser.ValidateFact(coordinate);
            var proofs=await kg.Evidence.AsNoTracking().Where(e=>e.Id==n.EvidenceId || e.Id==coordinate.EvidenceId).ToArrayAsync(ct);
            bool Matches(KgStagedFact fact)=>proofs.Any(e=>e.Id==fact.EvidenceId && e.DocumentVersionId==v.Id && e.ContentHash==v.ContentHash &&
                parsed.Facts.Any(p=>!p.Quarantined && p.FieldCode==fact.FieldCode && p.Language==fact.Language && p.ValueJson==fact.ValueJson && p.Locator==e.Locator));
            if(!Matches(n)||!Matches(coordinate))continue;
            using var point=JsonDocument.Parse(coordinate.ValueJson);
            return new(c,v,policy,n,coordinate,proofs.Single(e=>e.Id==n.EvidenceId),proofs.Single(e=>e.Id==coordinate.EvidenceId),text,
                point.RootElement.GetProperty("latitude").GetDouble(),point.RootElement.GetProperty("longitude").GetDouble());
        }
        return null;
    }
    private async Task<Plan[]> Plans(CancellationToken ct)
    {
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>c.Status=="approved" && c.IsActive &&
            c.CityKey=="dalat" && (c.Kind=="attraction" || c.Kind=="cafe")).OrderBy(c=>c.Id).Take(101).ToArrayAsync(ct);
        if(entries.Length>100)throw new ArgumentException("Phạm vi đối chiếu tối đa 100 địa điểm.");
        var candidates=await kg.StagedEntities.AsNoTracking().Where(c=>!kg.StagedEntities.Any(n=>n.SourceId==c.SourceId && n.ExternalId==c.ExternalId && n.CreatedAt>c.CreatedAt))
            .OrderBy(c=>c.Id).Take(101).ToArrayAsync(ct);
        if(candidates.Length>100)throw new ArgumentException("Phạm vi nguồn tối đa 100 ứng viên.");
        var publicService=new KgPublicationService(kg,db,access);
        var previews=new List<KgPublicationPreview>();
        foreach(var batch in candidates.Where(c=>c.Status=="pending").Chunk(30))previews.AddRange(await publicService.Preview(batch.Select(c=>c.Id).ToList(),ct));
        var audits=await db.LocationCatalogAudits.AsNoTracking().Where(a=>a.Action=="kg_publish_v1" && a.EntryId.HasValue).OrderBy(a=>a.Id).Take(2001).ToArrayAsync(ct);
        if(audits.Length>2000)throw new ArgumentException("Phạm vi biên bản quá lớn.");
        var result=new List<Plan>();
        foreach(var entry in entries)
        {
            var pair=new List<(Source Source,KgPublicationPreview Preview,double Distance)>();
            foreach(var c in candidates.Where(c=>c.Status=="pending"))
            {
                var preview=previews.Single(p=>p.CandidateId==c.Id);
                if(preview.Blockers.Length>0 || preview.PublishedCatalogId.HasValue && preview.PublishedCatalogId!=entry.Id)continue;
                var match=preview.Matches.Where(m=>m.CanLink && m.SameName && m.DistanceMeters<=150).ToArray();
                if(match.Length!=1 || match[0].Id!=entry.Id)continue;
                var source=await ReadSource(c,entry.Location.Name,ct);if(source==null)continue;
                // Exact normalized source name + <=150m + unique match, not fuzzy aliases or nearest-place-only matching.
                if(!entry.Location.Latitude.HasValue || !entry.Location.Longitude.HasValue)continue;
                var meters=TripEstimateService.StraightKm(source.Latitude,source.Longitude,entry.Location.Latitude.Value,entry.Location.Longitude.Value)*1000;
                if(meters<=150)pair.Add((source,preview,meters));
            }
            var bindings=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==entry.Id && e.Lifecycle=="active" &&
                    (e.TypeCode=="Place" || e.TypeCode=="BusinessBranch") select e).ToArrayAsync(ct);
            if(pair.Count!=1 || bindings.Length!=1)
            { result.Add(new(new(entry.Id,entry.Location.Name,null,null,null,"held","",null,["Chưa có đúng một nguồn khớp tên chính xác, tọa độ trong 150m và liên kết canonical; giữ nguyên."]),entry,null,null,null));continue; }
            var selected=pair[0];var s=selected.Source;var root=bindings[0];
            var receiptRow=audits.Where(a=>a.EntryId==entry.Id && a.ActorId>0).Select(a=>new {Audit=a,Receipt=ReadReceipt(a.After)})
                .LastOrDefault(r=>r.Receipt?.CandidateId==s.Candidate.Id);
            var receipt=receiptRow?.Receipt;
            var hasReceipt=receipt!=null && receipt.SourceId==s.Candidate.SourceId && receipt.DocumentVersionId==s.Version.Id &&
                receipt.ExternalId==s.Candidate.ExternalId && receipt.SourceRevision==s.Candidate.SourceRevision && receipt.ParserVersion==s.Candidate.ParserVersion &&
                receipt.Revision==entry.Revision && receipt.FactIds.Contains(s.Name.Id) && receipt.FactIds.Contains(s.Coordinate.Id) &&
                receipt.EvidenceIds.Contains(s.Name.EvidenceId) && receipt.EvidenceIds.Contains(s.Coordinate.EvidenceId);
            var status=hasReceipt?"ready":selected.Preview.PublishedCatalogId.HasValue?"held":"needs_publication";
            var revision=KgOntology.Hash(JsonSerializer.Serialize(new {Rule=MatchingRule(s.Text,entry.Location.Name),entry.Revision,Root=root.Id,Candidate=s.Candidate.Id,s.Candidate.SourceRevision,
                s.Version.ContentHash,Policy=s.Policy.Id,Name=s.Name.ValueHash,Coordinate=s.Coordinate.ValueHash,ReceiptId=receiptRow?.Audit.Id}));
            if(hasReceipt && root.Visibility=="public" && await kg.Assertions.AnyAsync(a=>a.OriginKey=="kg52:identity:"+entry.Id && a.OriginRevision==revision && a.RecordedTo==null,ct))status="already_projected";
            result.Add(new(new(entry.Id,entry.Location.Name,s.Candidate.Id,s.Candidate.ExternalId,root.Id,status,revision,Math.Round(selected.Distance,2),
                status=="held"?["Biên bản xuất bản không còn khớp phiên bản danh mục; cần đối chiếu riêng."]:
                ["Tên chuẩn khớp nguồn; một tọa độ cách tối đa 150m; snapshot và quyền nguồn hợp lệ. Chỉ công bố danh tính/tọa độ đại diện, không phải giờ/giá/cổng vào."]),entry,s,selected.Preview,receiptRow?.Audit.Id));
        }
        // A Wikidata identity may not be linked to two approved catalog entries by this automatic path.
        var duplicates=result.Where(p=>p.Source!=null).GroupBy(p=>p.Source!.Candidate.ExternalId).Where(g=>g.Count()>1).SelectMany(g=>g.Select(p=>p.Row.CatalogId)).ToHashSet();
        return result.Select(p=>duplicates.Contains(p.Row.CatalogId)?p with {Row=p.Row with {Status="held",Reasons=["Một danh tính nguồn khớp nhiều hồ sơ; không tự gộp."]}}:p).ToArray();
    }
    private static Receipt? ReadReceipt(string? value)
    {try{return value==null?null:JsonSerializer.Deserialize<Receipt>(value,Json);}catch(JsonException){return null;}}

    public async Task<KgIdentityProjectionRow[]> Apply(IReadOnlyList<KgIdentityProjectionChoice> choices,CancellationToken ct=default)
    {
        access.RequireEditor();if(choices.Count is <1 or >30 || choices.Select(c=>c.CatalogId).Distinct().Count()!=choices.Count)throw new ArgumentException("Chọn 1–30 địa điểm khác nhau.");
        var initial=await Plans(ct);
        foreach(var choice in choices)
        {
            var plan=initial.SingleOrDefault(p=>p.Row.CatalogId==choice.CatalogId);
            if(plan==null || plan.Row.Token!=choice.Token || plan.Row.Status is not ("ready" or "needs_publication" or "already_projected"))
                throw new DbUpdateConcurrencyException("Bản đối chiếu đã đổi hoặc còn mâu thuẫn; tải lại trước khi nối bằng chứng.");
        }
        foreach(var plan in initial.Where(p=>choices.Any(c=>c.CatalogId==p.Row.CatalogId) && p.Row.Status=="needs_publication"))
            await new KgPublicationService(kg,db,access).Publish(new([new(plan.Source!.Candidate.Id,plan.Publication!.Token,plan.Catalog.Kind,plan.Catalog.Id)],"KG-5.2: liên kết nguồn khớp tên chuẩn và tọa độ trong 150m với danh mục đã duyệt; giữ nguyên giá trị địa điểm."),ct);
        // Reuse the ordinary bridge to refresh revision bindings; it remains insufficient and is never used as external proof.
        var bridge=new KnowledgeGraphService(kg,db,access,KgOntology.Default);var preview=await bridge.Import(new(),ct);
        await bridge.Import(new(true,preview.Preview.PreviewHash),ct);
        foreach(var choice in choices)await ProjectExisting(choice.CatalogId,ct);
        return (await Plans(ct)).Where(p=>choices.Any(c=>c.CatalogId==p.Row.CatalogId)).Select(p=>p.Row).ToArray();
    }
    public async Task<int> ProjectPublished(CancellationToken ct=default)
    {
        access.RequireEditor();var ready=(await Plans(ct)).Where(p=>p.Row.Status=="ready").Select(p=>p.Row.CatalogId).Take(30).ToArray();
        foreach(var id in ready)await ProjectExisting(id,ct);return ready.Length;
    }
    private async Task ProjectExisting(int id,CancellationToken ct)
    {
        await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>
        {
            await using var tx=await kg.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct);
            try
            {
            if(kg.Database.IsSqlServer())await kg.Database.ExecuteSqlInterpolatedAsync($"SELECT [Id] FROM [LocationCatalogEntries] WITH (UPDLOCK,HOLDLOCK) WHERE [Id]={id}",ct);
            var plan=(await Plans(ct)).Single(p=>p.Row.CatalogId==id);
            if(plan.Row.Status=="already_projected"){await tx.CommitAsync(ct);return;}
            if(plan.Row.Status!="ready")throw new DbUpdateConcurrencyException("Nguồn hoặc danh mục không còn đủ điều kiện công bố danh tính.");
            var source=plan.Source!;var now=DateTime.UtcNow;var root=await kg.Entities.SingleAsync(e=>e.Id==plan.Row.EntityId,ct);
            foreach(var previous in await kg.Assertions.Where(a=>a.OriginKey=="kg52:identity:"+id && a.RecordedTo==null).ToArrayAsync(ct))previous.RecordedTo=now;
            var previousVisibility=root.Visibility;root.Visibility="public";
            void Assert(string predicate,KgEntity target,string context,KgEvidenceFragment proof)
            {
                var a=new KgAssertion{SubjectId=root.Id,ObjectId=target.Id,PredicateCode=predicate,ContractVersion="1.0.0",ContextJson=context,ContextHash=KgOntology.Hash(context),
                    KnowledgeClass="sourced",ReviewState="validated",EvidenceStatus="supported",OriginKey="kg52:identity:"+id,OriginRevision=plan.Row.Token,RecordedAt=now};
                kg.AddRange(target,a,new KgAssertionEvidence{AssertionId=a.Id,EvidenceId=proof.Id,Relation="supports"},
                    new KgReviewDecision{AssertionId=a.Id,ActorKey="user:"+access.UserId,Action="approve_identity_projection_v1",PolicyVersion=MatchingRule(source.Text,plan.Catalog.Location.Name),DecidedAt=now,
                        Note=JsonSerializer.Serialize(new{plan.ReceiptId,CandidateId=source.Candidate.Id,NameFact=source.Name.Id,CoordinateFact=source.Coordinate.Id,source.Version.ContentHash,PreviousVisibility=previousVisibility,Rule=MatchingRule(source.Text,plan.Catalog.Location.Name)})});
            }
            var name=new KgEntity{TypeCode="NameVariant",ContractVersion="1.0.0",Visibility="public",CreatedAt=now};
            var nameKind=source.Name.FieldCode=="alias"?"alias":"primary";
            kg.Names.Add(new(){EntityId=name.Id,Text=source.Text,Language=source.Name.Language??"und",NameKind=nameKind,NormalizedText=LocationCatalogService.Key(source.Text)});
            Assert("NAMED_AS",name,KgOntology.Context(("language",source.Name.Language??"und"),("nameKind",nameKind)),source.NameEvidence);
            if(root.TypeCode=="Place")
            {
                var position=new KgEntity{TypeCode="GeoPosition",ContractVersion="1.0.0",Visibility="public",CreatedAt=now};
                kg.Positions.Add(new(){EntityId=position.Id,Latitude=source.Latitude,Longitude=source.Longitude,Role="point"});
                Assert("HAS_POSITION",position,KgOntology.Context(("positionRole","point")),source.CoordinateEvidence);
            }
            await kg.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            }
            catch { kg.ChangeTracker.Clear();throw; }
        });
    }
}
