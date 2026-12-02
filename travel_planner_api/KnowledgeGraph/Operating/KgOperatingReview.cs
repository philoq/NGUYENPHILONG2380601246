using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgHoursDraft(string Pattern, string Timezone, KgWindowDraft[] Windows, string Tier = "weekly", bool NoSeparateLastAdmission = false);
public sealed record KgWindowDraft(int? Weekday, int StartMinute, int EndMinute, int? LastAdmissionMinute = null);
public sealed record KgExceptionDraft(DateOnly LocalDate, string Kind, int Priority, KgWindowDraft[] Windows, bool NoSeparateLastAdmission = false);
public sealed record KgAdmissionDraft(string VisitorAccess, string? Conditions = null);
public sealed record KgReportedHours(int StartMinute, int EndMinute, string ScopeNote);
public sealed record KgPublicReferenceFact(string Kind,string Text,string? SourceUrl=null);
public sealed record KgOperatingDraft(Guid EntityId, string SourceUrl, string Locator, DateTimeOffset SourceCheckedAt,
    string Note, string ServiceScope = "visiting", DateTimeOffset? ValidFrom = null, DateTimeOffset? ValidTo = null,
    KgHoursDraft? Hours = null, KgAdmissionDraft? Admission = null, KgExceptionDraft[]? Exceptions = null,
    string? OperationalStatus = null, KgReportedHours? ReportedHours = null, DateTimeOffset? StatusObservedAt = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] KgPublicReferenceFact[]? ReferenceFacts=null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? AppProfileHash=null);
public sealed record KgOperatingDecision(Guid VersionId, string Revision, string Decision, string Note, Guid[] AssertionIds);
public sealed record KgOperatingReviewItem(Guid VersionId, string Revision, KgOperatingDraft Draft, string[] Blockers,
    KgOperatingReviewField[] Fields);
public sealed record KgOperatingReviewField(Guid AssertionId, string Field, string State);

// Editor proposals are immutable internal factual review records, not downloaded page snapshots.
public sealed class KgOperatingReview(KnowledgeGraphDbContext kg, TravelPlannerDbContext legacy, CatalogAccess access)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string SourceKey = "internal:operating-review";
    public static void Validate(KgOperatingDraft d)
    {
        if(d.AppProfileHash!=null && (d.ServiceScope!=KgTravelProfiles.Scope || d.AppProfileHash.Length!=64 || !d.AppProfileHash.All(Uri.IsHexDigit)))
            throw new ArgumentException("Digest hồ sơ ứng dụng chỉ hợp lệ trong phạm vi trải nghiệm tham khảo.");
        if(d.ReferenceFacts?.Length>8 || d.ReferenceFacts?.Any(f=>f==null || f.Kind is not ("price" or "duration" or "scope" or "access" or "identity" or "operation") ||
            string.IsNullOrWhiteSpace(f.Text) || f.Text.Length>400 || f.SourceUrl!=null && (!Uri.TryCreate(f.SourceUrl,UriKind.Absolute,out var referenceUrl) || referenceUrl.Scheme!="https" || referenceUrl.UserInfo!="" || referenceUrl.Query!="" || f.SourceUrl.Length>1000))==true)
            throw new ArgumentException("Thông tin tham khảo cần loại, nội dung ngắn và liên kết HTTPS công khai hợp lệ.");
        if (d.EntityId == Guid.Empty || !Uri.TryCreate(d.SourceUrl,UriKind.Absolute,out var url) || url.Scheme!="https" ||
            !string.IsNullOrEmpty(url.UserInfo) || d.SourceUrl.Length>1000 || string.IsNullOrWhiteSpace(d.Locator) || d.Locator.Length>255 ||
            string.IsNullOrWhiteSpace(d.Note) || d.Note.Length>2000 || string.IsNullOrWhiteSpace(d.ServiceScope) || d.ServiceScope.Length>80 ||
            d.SourceCheckedAt > DateTimeOffset.UtcNow.AddMinutes(1) || d.SourceCheckedAt.Year<2000 ||
            d.ValidFrom.HasValue && d.ValidTo.HasValue && d.ValidTo<=d.ValidFrom ||
            d.Hours==null && d.Admission==null && d.OperationalStatus==null || (d.Exceptions?.Length ?? 0)>30)
            throw new ArgumentException("Thiếu danh tính, nguồn HTTPS, thời điểm đối chiếu, phạm vi hoặc nội dung vận hành hợp lệ.");
        if (d.Hours != null)
        {
            KgOperationalValidation.Validate(new KgOpeningSchedule { Timezone=d.Hours.Timezone, ServiceScope=d.ServiceScope, Pattern=d.Hours.Pattern });
            if (d.Hours.Tier is not ("weekly" or "date_range") || d.Hours.Tier=="date_range" && (!d.ValidFrom.HasValue || !d.ValidTo.HasValue))
                throw new ArgumentException("Lịch theo khoảng ngày cần ngày hiệu lực có nguồn.");
            if(d.Hours.Tier=="date_range")
            {
                var timezone=TimeZoneInfo.FindSystemTimeZoneById(d.Hours.Timezone);
                if(TimeZoneInfo.ConvertTime(d.ValidFrom!.Value,timezone).TimeOfDay!=TimeSpan.Zero || TimeZoneInfo.ConvertTime(d.ValidTo!.Value,timezone).TimeOfDay!=TimeSpan.Zero)
                    throw new ArgumentException("Lịch theo khoảng ngày dùng mốc 00:00 địa phương, ngày kết thúc không bao gồm.");
            }
            Slots(d.Hours.Windows,d.Hours.Pattern=="weekly",d.Hours.Pattern=="weekly");
            if(d.Hours.NoSeparateLastAdmission && d.Hours.Windows.Any(w=>w.LastAdmissionMinute.HasValue)) throw new ArgumentException("Không thể vừa khai có giờ nhận cuối vừa xác nhận không có hạn nhận khách riêng.");
        }
        if (d.Admission!=null) KgOperationalValidation.Validate(new KgAdmissionPolicy { ServiceScope=d.ServiceScope,
            VisitorAccess=d.Admission.VisitorAccess, Conditions=d.Admission.Conditions });
        if (d.OperationalStatus!=null)
        {
            if(!d.StatusObservedAt.HasValue || d.StatusObservedAt.Value.Year<2000 || d.StatusObservedAt>d.SourceCheckedAt)
                throw new ArgumentException("Trạng thái cần thời điểm quan sát do nguồn ghi nhận; không dùng ngày đọc trang thay thế.");
            KgOperationalValidation.Validate(new KgOperationalStatus { Status=d.OperationalStatus, ObservedAt=d.StatusObservedAt.Value.UtcDateTime });
        }
        if ((d.Exceptions?.Length ?? 0)>0 && d.Hours==null) throw new ArgumentException("Ngoại lệ phải gắn với lịch giờ cùng đề xuất.");
        foreach(var x in d.Exceptions ?? Array.Empty<KgExceptionDraft>())
        { if(x==null) throw new ArgumentException("Ngoại lệ không được rỗng."); KgOperationalValidation.Validate(new KgScheduleException { LocalDate=x.LocalDate, ExceptionKind=x.Kind, Priority=x.Priority }); Slots(x.Windows,false,x.Kind=="custom");
            if(x.NoSeparateLastAdmission && x.Windows.Any(w=>w.LastAdmissionMinute.HasValue)) throw new ArgumentException("Ngoại lệ có thông tin hạn nhận khách mâu thuẫn."); }
        if(d.ReportedHours is {} h && (h.StartMinute is <0 or >1439 || h.EndMinute<=h.StartMinute || h.EndMinute>h.StartMinute+1440 ||
            string.IsNullOrWhiteSpace(h.ScopeNote) || h.ScopeNote.Length>500)) throw new ArgumentException("Khung giờ tham khảo không hợp lệ.");
        static void Slots(KgWindowDraft[] windows,bool weekly,bool required)
        {
            if(windows==null || windows.Length>100 || required!=(windows.Length>0)) throw new ArgumentException("Số khoảng giờ không khớp loại lịch.");
            foreach(var w in windows)
            {
                if(w==null) throw new ArgumentException("Khoảng giờ không được rỗng.");
                if(weekly!=(w.Weekday!=null)) throw new ArgumentException("Thứ trong tuần chỉ dùng cho lịch tuần.");
                KgOperationalValidation.Validate(new KgOpeningWindow { OwnerEntityId=Guid.NewGuid(), Weekday=w.Weekday,
                    StartMinute=w.StartMinute, EndMinute=w.EndMinute, LastAdmissionMinute=w.LastAdmissionMinute });
            }
        }
    }

    public async Task<KgOperatingReviewItem> Submit(KgOperatingDraft draft,CancellationToken ct)
    {
        access.RequireEditor(); Validate(draft);
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            kg.ChangeTracker.Clear(); await using var tx = await kg.Database.BeginTransactionAsync(ct); await Lock(ct);
            await RequireRoot(draft.EntityId,ct);
            if(draft.Admission!=null && !await kg.Entities.AnyAsync(e=>e.Id==draft.EntityId && e.TypeCode=="Place",ct))
                throw new ArgumentException("Đợt này chỉ ghi quyền tham quan cho địa điểm vật lý; cơ sở kinh doanh có thể bổ sung lịch giờ riêng.");
            if(!await kg.Contracts.AnyAsync(c=>c.Version=="1.1.0" && c.ContentHash==KgOntology.Operations.ContentHash,ct)) throw new InvalidOperationException("Cần nâng cấp hợp đồng KG-4.1 trước khi nhập dữ liệu vận hành.");
            var text=JsonSerializer.Serialize(draft,Json); var hash=KgOntology.Hash(text); var now=DateTime.UtcNow;
            var source=await kg.Sources.SingleOrDefaultAsync(s=>s.SourceKey==SourceKey,ct);
            if(source==null) { source=new() { SourceKey=SourceKey,Publisher="TravelPlanner operating editor review",SourceType="internal_review",CreatedAt=now }; kg.Sources.Add(source); }
            var policy=await kg.Policies.SingleOrDefaultAsync(p=>p.SourceId==source.Id && p.Version=="operating-review-v1",ct);
            if(policy==null) { policy=new() { SourceId=source.Id,Version="operating-review-v1",Status="approved",AllowStoreMetadata=true,
                AllowStoreContent=true,AllowDisplay=true,AllowModelInference=false,RecordedAt=now,
                RightsBasis="User-authorized internal factual review and source links only; no external article/media retention, automated fetching, embedding or model rights inferred." }; kg.Policies.Add(policy); }
            var key=KgOntology.Hash(draft.EntityId+"|"+draft.ServiceScope+"|"+draft.SourceUrl);
            var doc=await kg.Documents.SingleOrDefaultAsync(d=>d.SourceId==source.Id && d.DocumentKey==key,ct);
            if(doc==null) { doc=new() { SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:travelplanner:operating:"+key,CreatedAt=now }; kg.Documents.Add(doc); }
            var version=await kg.DocumentVersions.SingleOrDefaultAsync(v=>v.DocumentId==doc.Id && v.ContentHash==hash,ct);
            if(version!=null) { await tx.CommitAsync(ct); return await Preview(version.Id,ct); }
            var run=new KgImportRun { Kind="operating_proposal",ContractVersion="1.1.0",ActorKey="user:"+access.UserId,Status="completed",StartedAt=now,CompletedAt=now,RecordsImported=1 };
            version=new() { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=text,ContentHash=hash,ReferenceUrl=draft.SourceUrl,
                CaptureKind="legacy_record",RecordedAt=now };
            var evidence=new KgEvidenceFragment { DocumentVersionId=version.Id,ContentHash=hash,Locator=draft.Locator,Basis="manual_source_review" };
            kg.AddRange(run,version,evidence);
            KgEntity Node(string type) { var n=new KgEntity { TypeCode=type,ContractVersion="1.1.0",CreatedAt=now }; kg.Entities.Add(n); return n; }
            void Link(string predicate,Guid subject,Guid target,string context,DateTime? validFrom=null,DateTime? validTo=null)
            {
                if(predicate=="HAS_OPENING_SCHEDULE" && draft.Hours?.Pattern=="unknown" && draft.ReferenceFacts?.Length>0)
                {
                    var referenceContext=JsonSerializer.Deserialize<Dictionary<string,string>>(context)!;
                    referenceContext["referenceOnly"]="true"; context=JsonSerializer.Serialize(referenceContext);
                }
                var a=new KgAssertion { SubjectId=subject,ObjectId=target,PredicateCode=predicate,ContractVersion="1.1.0",ContextJson=context,
                    ContextHash=KgOntology.Hash(context),OriginKey="operating:"+key,OriginRevision=hash,RecordedAt=now,
                    ValidFrom=validFrom??draft.ValidFrom?.UtcDateTime,ValidTo=validTo??draft.ValidTo?.UtcDateTime,ReviewState="extracted",EvidenceStatus="insufficient" };
                kg.AddRange(a,new KgAssertionEvidence { AssertionId=a.Id,EvidenceId=evidence.Id });
            }
            void Windows(Guid owner,KgWindowDraft[] slots) { foreach(var w in slots) kg.OpeningWindows.Add(new() { OwnerEntityId=owner,
                Weekday=w.Weekday,StartMinute=w.StartMinute,EndMinute=w.EndMinute,LastAdmissionMinute=w.LastAdmissionMinute }); }
            var context=KgOntology.Context(("serviceScope",draft.ServiceScope));
            if(draft.Hours is {} hours)
            {
                var node=Node("OpeningSchedule"); kg.OpeningSchedules.Add(new() { EntityId=node.Id,Timezone=hours.Timezone,ServiceScope=draft.ServiceScope,Pattern=hours.Pattern }); Windows(node.Id,hours.Windows);
                Link("HAS_OPENING_SCHEDULE",draft.EntityId,node.Id,KgOntology.Context(("serviceScope",draft.ServiceScope),("calendarTier",hours.Tier),
                    ("lastAdmissionPolicy",hours.NoSeparateLastAdmission?"not_applicable":"unknown")));
                foreach(var x in draft.Exceptions ?? Array.Empty<KgExceptionDraft>())
                {
                    var ex=Node("ScheduleException"); kg.ScheduleExceptions.Add(new() { EntityId=ex.Id,LocalDate=x.LocalDate,ExceptionKind=x.Kind,Priority=x.Priority }); Windows(ex.Id,x.Windows);
                    var zone=TimeZoneInfo.FindSystemTimeZoneById(hours.Timezone);
                    var localFrom=x.LocalDate.ToDateTime(TimeOnly.MinValue,DateTimeKind.Unspecified);
                    var localTo=localFrom.AddMinutes(Math.Max(1440,x.Windows.Select(w=>w.EndMinute).DefaultIfEmpty(1440).Max()));
                    if(zone.IsInvalidTime(localFrom) || zone.IsAmbiguousTime(localFrom) || zone.IsInvalidTime(localTo) || zone.IsAmbiguousTime(localTo)) throw new ArgumentException("Mốc ngoại lệ trùng giờ đổi mùa; cần đối chiếu riêng.");
                    Link("HAS_SCHEDULE_EXCEPTION",node.Id,ex.Id,KgOntology.Context(("calendarScope",x.LocalDate.ToString("yyyy-MM-dd")),
                        ("lastAdmissionPolicy",x.NoSeparateLastAdmission?"not_applicable":"unknown")),
                        TimeZoneInfo.ConvertTimeToUtc(localFrom,zone),TimeZoneInfo.ConvertTimeToUtc(localTo,zone));
                }
            }
            if(draft.Admission is {} admission)
            { var node=Node("AdmissionPolicy"); kg.AdmissionPolicies.Add(new() { EntityId=node.Id,ServiceScope=draft.ServiceScope,VisitorAccess=admission.VisitorAccess,Conditions=admission.Conditions }); Link("HAS_ADMISSION_POLICY",draft.EntityId,node.Id,context); }
            if(draft.OperationalStatus is {} status)
            { var node=Node("OperationalStatusObservation"); kg.OperationalStatuses.Add(new() { EntityId=node.Id,Status=status,ObservedAt=draft.StatusObservedAt!.Value.UtcDateTime }); Link("HAS_OPERATIONAL_STATUS",draft.EntityId,node.Id,context); }
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(version.Id,ct);
        });
    }

    public async Task<KgOperatingReviewItem[]> Queue(Guid? entityId,CancellationToken ct)
    {
        access.RequireEditor();
        var ids=await (from v in kg.DocumentVersions.AsNoTracking() join r in kg.ImportRuns.AsNoTracking() on v.ImportRunId equals r.Id
            where r.Kind=="operating_proposal" && v.ContentJson!=null && (v.RetentionDeadline==null || v.RetentionDeadline>DateTime.UtcNow) orderby v.RecordedAt descending select v.Id).Take(201).ToArrayAsync(ct);
        if(ids.Length>200) throw new InvalidOperationException("Hàng đợi vượt 200 phiên bản; cần phân trang trước khi mở rộng.");
        var rows=new List<KgOperatingReviewItem>();
        foreach(var id in ids) { var row=await Preview(id,ct); if(entityId==null || row.Draft.EntityId==entityId) rows.Add(row); }
        return rows.ToArray();
    }
    public async Task<KgOperatingReviewItem> Preview(Guid versionId,CancellationToken ct)
    {
        access.RequireEditor();
        var v=await kg.DocumentVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.Id==versionId,ct) ?? throw new KeyNotFoundException("Không có đề xuất vận hành.");
        if(!await kg.ImportRuns.AnyAsync(r=>r.Id==v.ImportRunId && r.Kind=="operating_proposal",ct)) throw new ArgumentException("Phiên bản không thuộc đề xuất vận hành.");
        KgRetentionContent.Require(v);
        var draft=JsonSerializer.Deserialize<KgOperatingDraft>(v.ContentJson!,Json)!;
        var facts=await (from a in kg.Assertions.AsNoTracking() join l in kg.AssertionEvidence.AsNoTracking() on a.Id equals l.AssertionId
            join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id where e.DocumentVersionId==v.Id select a).Distinct().ToListAsync(ct);
        var allCurrent=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==draft.EntityId && a.RecordedTo==null).OrderBy(a=>a.Id).Select(a=>a.Id).ToArrayAsync(ct);
        var blockers=new List<string>();
        var root=await kg.Entities.AsNoTracking().SingleAsync(e=>e.Id==draft.EntityId,ct);
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==draft.EntityId && b.LegacyTable=="LocationCatalogEntries",ct);
        var entry=binding==null?null:await legacy.LocationCatalogEntries.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==binding.LegacyId,ct);
        if(root.Lifecycle!="active" || root.Visibility=="private" || entry?.Status!="approved" || !entry.IsActive) blockers.Add("Danh tính cần còn hoạt động và được duyệt trong danh mục.");
        if(await kg.DocumentVersions.AnyAsync(x=>x.DocumentId==v.DocumentId && x.RecordedAt>v.RecordedAt,ct)) blockers.Add("Đã có đề xuất mới hơn từ cùng nguồn/phạm vi.");
        if(DateTimeOffset.UtcNow-draft.SourceCheckedAt>TimeSpan.FromDays(30)) blockers.Add("Ghi nhận nguồn quá 30 ngày; cần đối chiếu mới.");
        var fields=new List<KgOperatingReviewField>();
        foreach(var fact in facts.OrderBy(a=>a.Id))
        {
            var rejected=await kg.ReviewDecisions.AnyAsync(r=>r.AssertionId==fact.Id && r.Action=="reject_operational_v1",ct);
            fields.Add(new(fact.Id,fact.PredicateCode,rejected?"rejected":fact.RecordedTo!=null?"superseded":fact.ReviewState=="validated"?"approved":"pending"));
        }
        var revision=KgOntology.Hash(v.ContentHash+"|"+root.Lifecycle+"|"+root.Visibility+"|"+entry?.Revision+"|"+
            string.Join(',',allCurrent)+"|"+string.Join(';',fields.Select(f=>f.AssertionId+":"+f.State)));
        return new(v.Id,revision,draft,blockers.ToArray(),fields.ToArray());
    }
    public async Task<KgOperatingReviewItem> Review(KgOperatingDecision decision,CancellationToken ct)
    {
        access.RequireEditor();
        if(decision.Decision is not ("approve" or "reject") || string.IsNullOrWhiteSpace(decision.Note) || decision.Note.Length>1000 ||
            decision.AssertionIds==null || decision.AssertionIds.Length is <1 or >40 || decision.AssertionIds.Distinct().Count()!=decision.AssertionIds.Length)
            throw new ArgumentException("Chọn trường, quyết định và lý do duyệt hợp lệ.");
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async () => {
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await Lock(ct);
            var preview=await Preview(decision.VersionId,ct);
            if(preview.Revision!=decision.Revision) throw new DbUpdateConcurrencyException("Đề xuất đã đổi; tải lại trước khi duyệt.");
            if(decision.Decision=="approve" && preview.Blockers.Length>0) throw new InvalidOperationException(string.Join(' ',preview.Blockers));
            if(decision.AssertionIds.Any(id=>!preview.Fields.Any(f=>f.AssertionId==id && f.State=="pending"))) throw new ArgumentException("Chỉ duyệt các trường đang chờ thuộc đúng đề xuất.");
            var selected=await kg.Assertions.Where(a=>decision.AssertionIds.Contains(a.Id)).ToArrayAsync(ct);
            foreach(var parent in selected.Where(a=>a.PredicateCode=="HAS_OPENING_SCHEDULE"))
                if(decision.Decision=="approve" && await kg.Assertions.AnyAsync(a=>a.SubjectId==parent.ObjectId && a.PredicateCode=="HAS_SCHEDULE_EXCEPTION" &&
                    a.RecordedTo==null && a.ReviewState=="extracted" && !decision.AssertionIds.Contains(a.Id),ct))
                    throw new ArgumentException("Cần duyệt các ngoại lệ đang chờ cùng lịch cha để không bỏ sót ngày đóng cửa.");
            var exceptionParents=await kg.Assertions.Where(a=>a.PredicateCode=="HAS_OPENING_SCHEDULE" && a.RecordedTo==null && a.ReviewState=="validated").Select(a=>a.ObjectId).ToArrayAsync(ct);
            foreach(var x in selected.Where(a=>a.PredicateCode=="HAS_SCHEDULE_EXCEPTION"))
                if(decision.Decision=="approve" && !selected.Any(a=>a.PredicateCode=="HAS_OPENING_SCHEDULE" && a.ObjectId==x.SubjectId) && !exceptionParents.Contains(x.SubjectId))
                    throw new ArgumentException("Duyệt lịch cha trước hoặc cùng các ngoại lệ.");
            var now=DateTime.UtcNow;
            foreach(var old in selected)
            {
                old.RecordedTo=now;
                if(decision.Decision=="reject") { kg.ReviewDecisions.Add(new() { AssertionId=old.Id,ActorKey="user:"+access.UserId,Action="reject_operational_v1",PolicyVersion="kg4-eligibility-v1",Note=decision.Note,DecidedAt=now }); continue; }
                // Replace only the same source + predicate + subject. Other sources remain as independent claims/conflicts.
                foreach(var prior in await kg.Assertions.Where(a=>a.Id!=old.Id && a.SubjectId==old.SubjectId && a.PredicateCode==old.PredicateCode &&
                    a.OriginKey==old.OriginKey && a.RecordedTo==null && a.ReviewState=="validated").ToArrayAsync(ct)) prior.RecordedTo=now;
                var replacement=new KgAssertion { SubjectId=old.SubjectId,ObjectId=old.ObjectId,PredicateCode=old.PredicateCode,ContractVersion=old.ContractVersion,
                    ContextJson=old.ContextJson,ContextHash=old.ContextHash,OriginKey=old.OriginKey,OriginRevision=old.OriginRevision,RecordedAt=now,
                    ValidFrom=old.ValidFrom,ValidTo=old.ValidTo,ReviewState="validated",EvidenceStatus="supported",KnowledgeClass="sourced" };
                kg.Assertions.Add(replacement);
                foreach(var proof in await kg.AssertionEvidence.Where(e=>e.AssertionId==old.Id).ToArrayAsync(ct)) kg.AssertionEvidence.Add(new() { AssertionId=replacement.Id,EvidenceId=proof.EvidenceId,Relation=proof.Relation });
                kg.ReviewDecisions.Add(new() { AssertionId=replacement.Id,ActorKey="user:"+access.UserId,Action="approve_operational_v1",PolicyVersion="kg4-eligibility-v1",Note=decision.Note,DecidedAt=now });
                (await kg.Entities.SingleAsync(e=>e.Id==old.ObjectId,ct)).Visibility="public";
                (await kg.Entities.SingleAsync(e=>e.Id==preview.Draft.EntityId,ct)).Visibility="public";
            }
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Preview(decision.VersionId,ct);
        });
    }
    private async Task RequireRoot(Guid id,CancellationToken ct)
    {
        var entity=await kg.Entities.AsNoTracking().SingleOrDefaultAsync(e=>e.Id==id,ct);
        var binding=await kg.LegacyBindings.AsNoTracking().SingleOrDefaultAsync(b=>b.EntityId==id && b.LegacyTable=="LocationCatalogEntries",ct);
        if(entity==null || entity.Lifecycle!="active" || entity.Visibility=="private" || entity.TypeCode is not ("Place" or "BusinessBranch") || binding==null ||
            !await legacy.LocationCatalogEntries.AnyAsync(e=>e.Id==binding.LegacyId && e.Status=="approved" && e.IsActive,ct))
            throw new ArgumentException("Cần đúng danh tính đang hoạt động, đã duyệt và liên kết danh mục.");
        // AdmissionPolicy's v1.1 domain currently only supports physical Place.
    }
    private Task Lock(CancellationToken ct) => kg.Database.IsSqlServer() ? kg.Database.ExecuteSqlRawAsync(
        "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:OperatingReview',@LockMode=N'Exclusive',@LockOwner=N'Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,'Operating review busy.',1;",ct) : Task.CompletedTask;
}
