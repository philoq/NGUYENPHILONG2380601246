using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

// Classify and gather structured evidence in batches. Never approves fields or publishes places.
public sealed partial class KgPlaceQualityService(KnowledgeGraphDbContext kg,TravelPlannerDbContext db,CatalogAccess access,
    KgOsmSupplement previews,KgSupplementStaging staging,IConfiguration config,TimeProvider? clock=null,KgSupplementReview? review=null)
{
    public const string Rule="kg657-quality-discovery-v2";
    static readonly SemaphoreSlim Gate=new(1,1);
    DateTime Now=>(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
    static string Hash(object value)=>KgOntology.HashJson(value);
    bool Enabled=>config.GetValue("KnowledgeGraph:PlaceQuality:Enabled",true);
    static KgQualityTaskBody Body(KgPlaceQualityTask task)
    {
        if(KgOntology.Hash(task.PayloadJson)!=task.PayloadHash)throw new InvalidDataException("Tác vụ không khớp hash.");
        return JsonSerializer.Deserialize<KgQualityTaskBody>(task.PayloadJson)??throw new InvalidDataException("Thiếu nội dung tác vụ.");
    }
    public static string[] Classify(OsmSupplementTarget t,DateOnly? reviewed,DateTime now,bool currentConflict=false,bool currentAmbiguous=false,bool sourceExpired=false)
    {
        var issues=new List<string>();
        if(string.IsNullOrWhiteSpace(t.Address))issues.Add("missing_address");
        // An attraction, lake or public transport facility need not have a numbered street address.
        if(t.Kind is "hotel" or "restaurant" or "cafe")
        {
            if(string.IsNullOrWhiteSpace(t.HouseNumber))issues.Add("house_number_not_reported");
            if(string.IsNullOrWhiteSpace(t.Street))issues.Add("missing_street");
        }
        if(!t.Latitude.HasValue || !t.Longitude.HasValue)issues.Add("missing_coordinate_pair");
        else if(!double.IsFinite(t.Latitude.Value) || !double.IsFinite(t.Longitude.Value) || !OsmSupplementClient.InScope(t.Latitude.Value,t.Longitude.Value))issues.Add("outside_supported_coordinate_scope");
        if(t.WikidataIds.Length>1)issues.Add("multiple_identity_links");
        if(reviewed==null || reviewed.Value>DateOnly.FromDateTime(now) || reviewed.Value<DateOnly.FromDateTime(now.AddDays(-30)))issues.Add("reference_requires_refresh");
        if(currentConflict)issues.Add("source_identity_conflict");if(currentAmbiguous)issues.Add("source_candidates_ambiguous");if(sourceExpired)issues.Add("source_evidence_expired");
        // A read date is never proof that a source was updated or that the place is operating.
        issues.Add("source_currency_unverified");
        return issues.Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }
    async Task<T> Exclusive<T>(Func<Task<T>> action,CancellationToken ct)
    {
        access.RequireEditor();if(!Enabled)throw new InvalidOperationException("Tự đối chiếu dữ liệu đang tắt.");
        if(!await Gate.WaitAsync(0,ct))throw new InvalidOperationException("Đang có lượt phân tích; tải lại sau khi hoàn tất.");
        bool opened=false,locked=false;
        try
        {
            if(kg.Database.IsSqlServer())
            {
                await kg.Database.OpenConnectionAsync(ct);opened=true;
                await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:PlaceQuality',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0; IF @r<0 THROW 51000,'Quality discovery busy.',1;",ct);locked=true;
            }
            return await action();
        }
        finally
        {
            try{if(locked)await kg.Database.ExecuteSqlRawAsync("EXEC sys.sp_releaseapplock @Resource=N'TravelPlanner:KG:PlaceQuality',@LockOwner=N'Session';",CancellationToken.None);}
            finally{if(opened)await kg.Database.CloseConnectionAsync();Gate.Release();}
        }
    }
    public Task<object> Scan(KgQualityScanRequest request,CancellationToken ct=default)=>Exclusive<object>(async()=>
    {
        if(request.After<0 || request.CatalogIds is {Length:>50} || request.CatalogIds?.Any(id=>id<=0)==true)throw new ArgumentException("Cursor hoặc danh sách tối đa 50 mã danh mục không hợp lệ.");
        var entries=await db.LocationCatalogEntries.AsNoTracking().Where(e=>e.Id>request.After && e.Status=="approved" && e.IsActive && e.CityKey=="dalat" && (request.CatalogIds==null || request.CatalogIds.Contains(e.Id)))
            .OrderBy(e=>e.Id).Take(51).ToArrayAsync(ct);var created=0;
        var sourcePolicy=await (from p in kg.Policies.AsNoTracking() join s in kg.Sources.AsNoTracking() on p.SourceId equals s.Id
            where s.SourceKey==KgPhotonPolicy.SourceKey orderby p.RecordedAt descending,p.Id descending
            select new{p.Id,p.Version,p.Status,p.RecordedAt,p.ExpiresAt,p.AllowFetch,p.AllowStoreContent,p.AllowDisplay}).FirstOrDefaultAsync(ct);
        foreach(var e in entries.Take(50))
        {
            var target=await previews.Target(e.Id,ct);
            var run=await kg.SupplementRuns.AsNoTracking().Where(r=>r.CatalogId==e.Id && r.CatalogRevision==e.Revision).OrderByDescending(r=>r.CreatedAt).ThenBy(r=>r.Id).FirstOrDefaultAsync(ct);
            var conflict=false;var ambiguous=false;var expired=false;var unreadable=false;
            if(run!=null)
            {
                var report=JsonSerializer.SerializeToElement(await staging.Read(run.Id,ct));
                var deadline=await kg.DocumentVersions.Where(v=>v.Id==run.DocumentVersionId).Select(v=>v.RetentionDeadline).SingleAsync(ct);
                expired=deadline.HasValue && deadline<=Now;unreadable=!report.GetProperty("Readable").GetBoolean();
                if(!unreadable){var states=report.GetProperty("Proposals").EnumerateArray().Select(p=>p.GetProperty("State").GetString()).ToArray();conflict=states.Contains("held_conflict");ambiguous=states.Contains("held_ambiguous");}
            }
            var issues=Classify(target,e.SourceReviewedOn,Now,conflict,ambiguous,expired);
            if(unreadable && !expired)issues=issues.Append("source_evidence_unreadable").OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            var actions=issues.Select(i=>i switch{"missing_coordinate_pair"=>"needs_anchor_geocoding_provider","outside_supported_coordinate_scope"=>"expand_scope_before_discovery",_=>"fetch_compare_photon"}).Distinct().ToArray();
            var payload=new KgQualityTaskBody(Rule,target,issues,actions);
            // Findings produced by this task must not generate another task on the next scan.
            var key=Hash(new{Rule,MatchingRule=OsmSupplementMatcher.Rule,Target=target,e.SourceReviewedOn,SourcePolicy=sourcePolicy,PhotonEnabled=config.GetValue("KnowledgeGraph:SupplementalPhoton:Enabled",true),Window=Now.Date.Ticks/TimeSpan.TicksPerDay/7});
            if(await kg.PlaceQualityTasks.AnyAsync(t=>t.TaskKey==key,ct))continue;
            var json=JsonSerializer.Serialize(payload);kg.PlaceQualityTasks.Add(new(){TaskKey=key,CatalogId=e.Id,CatalogRevision=e.Revision,ActorId=access.UserId,CreatedAt=Now,PayloadJson=json,PayloadHash=KgOntology.Hash(json)});created++;
        }
        await kg.SaveChangesAsync(ct);
        return new{Created=created,Scanned=Math.Min(entries.Length,50),HasNext=entries.Length>50,NextCursor=entries.Length>50?(int?)entries[49].Id:null,AutomaticPublication=false};
    },ct);
    public async Task<object> Queue(int page=1,CancellationToken ct=default,bool history=false,int pageSize=20)
    {
        access.RequireEditor();if(page is <1 or >10000 || pageSize is <1 or >200)throw new ArgumentException("Trang hoặc kích thước trang không hợp lệ.");
        var all=await History(ct);var current=all.DistinctBy(t=>t.CatalogId).ToArray();
        var visible=history?all:current;var tasks=visible.Skip((page-1)*pageSize).Take(pageSize).ToArray();
        var ids=current.Concat(tasks).Select(t=>t.Id).Distinct().ToArray();var attempts=await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>ids.Contains(a.TaskId)).OrderByDescending(a=>a.Number).ToArrayAsync(ct);
        foreach(var a in attempts)if(KgOntology.Hash(a.PayloadJson)!=a.PayloadHash)throw new InvalidDataException("Lượt đối chiếu không khớp hash.");
        var rows=new List<KgQualityQueueRow>();foreach(var t in current)rows.Add(await Assess(t,attempts.FirstOrDefault(a=>a.TaskId==t.Id),ct));
        var pageRows=new List<KgQualityQueueRow>();foreach(var t in tasks)
            pageRows.Add(rows.FirstOrDefault(r=>r.Id==t.Id)??await Assess(t,attempts.FirstOrDefault(a=>a.TaskId==t.Id),ct,historical:true));
        return new{Page=page,Total=visible.Length,CurrentPlaces=current.Length,HistoryTasks=all.Length,History=history,Enabled,Rule,Provider="photon",AutomaticPublication=false,
            Summary=rows.GroupBy(r=>r.State).ToDictionary(g=>g.Key,g=>g.Count()),Items=pageRows};
    }
    public Task<object> Run(KgQualityRunRequest request,CancellationToken ct=default)=>Exclusive<object>(async()=>
    {
        if(request.Limit is <1 or >3)throw new ArgumentException("Mỗi lượt tự đối chiếu từ 1 đến 3 hồ sơ.");
        if(request.CatalogIds is {Length:0 or >50} || request.CatalogIds?.Any(id=>id<=0)==true)
            throw new ArgumentException("Phạm vi đối chiếu cần từ 1 đến 50 mã danh mục hợp lệ.");
        var history=await History(ct);
        var tasks=history.Where(t=>request.CatalogIds==null || request.CatalogIds.Contains(t.CatalogId)).DistinctBy(t=>t.CatalogId).OrderBy(t=>t.CreatedAt).ThenBy(t=>t.CatalogId).Take(201).ToArray();
        if(tasks.Length>200)throw new InvalidOperationException("Cần phân vùng hàng đợi trước khi vượt 200 tác vụ thí điểm.");
        var processed=0;var results=new List<object>();
        foreach(var task in tasks)
        {
            if(processed>=request.Limit)break;
            var previous=await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>a.TaskId==task.Id).OrderByDescending(a=>a.Number).FirstOrDefaultAsync(ct);
            if(previous!=null && (previous.State!="retry" || previous.Number>=3 || previous.RetryAt>Now))continue;
            var body=Body(task);var number=(previous?.Number??0)+1;string state="blocked";var findings=new List<string>();var fields=new List<string>();Guid? stagingId=null;DateTime? retry=null;
            try
            {
                var current=await previews.Target(task.CatalogId,ct);
                if(body.Rule!=Rule){state="obsolete";findings.Add("classifier_version_changed_rescan_required");}
                else if(Hash(current)!=Hash(body.Target)){state="obsolete";findings.Add(CatalogChanged(current,body.Target)?"catalog_changed_rescan_required":"evidence_context_changed_rescan_required");}
                else if(current.Latitude==null || current.Longitude==null)findings.Add("anchor_missing_provider_requires_coordinate_pair");
                else if(!OsmSupplementClient.InScope(current.Latitude.Value,current.Longitude.Value))findings.Add("outside_supported_coordinate_scope");
                else
                {
                    // Denied/expired policy is checked before any network call.
                    await KgPhotonPolicy.Require(kg,Now,ct);
                    var p=await previews.Preview(task.CatalogId,ct,"photon");
                    if(p.HttpStatus!=200 || p.DocumentHash==null || p.Comparison.State is "source_unavailable" or "response_requires_review")
                    {
                        findings.AddRange(p.Comparison.Issues);findings.Add("source_not_sufficient_no_proposal");
                        if(number<3 && p.Comparison.State!="response_requires_review" && (p.HttpStatus==null || p.HttpStatus==429 || p.HttpStatus>=500))
                        {state="retry";retry=Now.AddSeconds(Math.Max(p.RetryAfterSeconds??0,30*Math.Pow(2,number-1)));}
                    }
                    else
                    {
                        var staged=JsonSerializer.SerializeToElement(await staging.Stage(new(task.CatalogId,p.Token),ct));stagingId=staged.GetProperty("Id").GetGuid();
                        if(!staged.GetProperty("Readable").GetBoolean())throw new InvalidOperationException("Source rights changed");
                        var report=staged.GetProperty("Report").Deserialize<KgSupplementRunBody>()!;
                        if(report.Snapshot.Comparison.State!=p.Comparison.State || report.Snapshot.Token!=p.Token)throw new InvalidDataException("Staging does not match discovery");
                        findings.AddRange(p.Comparison.Issues);findings.AddRange(p.Comparison.Matches.SelectMany(m=>m.Issues));
                        if(p.Comparison.State=="not_found")findings.Add("source_no_identity_match");
                        var proposals=staged.GetProperty("Proposals").EnumerateArray().ToArray();
                        var candidate=proposals.Length==1 && proposals[0].GetProperty("State").GetString()=="pending_review" && p.Comparison.State=="review_candidate";
                        state=candidate?"needs_review":"held";
                        foreach(var proposal in proposals)
                        {
                            var value=proposal.GetProperty("Body").Deserialize<KgSupplementProposalBody>()!;
                            fields.AddRange(value.Changes.Where(c=>c.Status=="missing_in_catalog" && !string.IsNullOrWhiteSpace(c.Proposed)).Select(c=>c.Field));
                        }
                        findings.Add(candidate?"single_candidate_review_required":"identity_not_resolved_no_auto_accept");
                        findings.Add("single_provider_not_independent_corroboration");
                        if(candidate)
                        {
                            var changes=proposals[0].GetProperty("Body").Deserialize<KgSupplementProposalBody>()!.Changes;
                            var pending=await PendingFields(current,changes,ct);
                            fields.Clear();fields.AddRange(pending);
                            if(pending.Length==0){state="unchanged";findings.Remove("single_candidate_review_required");findings.Add("no_new_fields_to_review");}
                        }
                    }
                }
            }
            catch(KeyNotFoundException){state="obsolete";findings.Add("catalog_no_longer_eligible");}
            catch(DbUpdateConcurrencyException)
            {
                // A refreshed response/token is not proof that the catalog changed.
                try
                {
                    var latest=await previews.Target(task.CatalogId,ct);
                    if(Hash(latest)!=Hash(body.Target)){state="obsolete";findings.Add(CatalogChanged(latest,body.Target)?"catalog_changed_rescan_required":"evidence_context_changed_rescan_required");}
                    else{state=number<3?"retry":"blocked";retry=number<3?Now.AddSeconds(30):null;findings.Add("evidence_changed_retry_required");}
                }
                catch(KeyNotFoundException){state="obsolete";findings.Add("catalog_no_longer_eligible");}
            }
            catch(InvalidOperationException){state="blocked";findings.Add("source_disabled_rights_or_preconditions_require_review");}
            ct.ThrowIfCancellationRequested();
            var result=new KgQualityAttemptBody(Rule,findings.Distinct().Take(30).ToArray(),fields.Distinct().Take(5).ToArray());var json=JsonSerializer.Serialize(result);
            kg.PlaceQualityAttempts.Add(new(){TaskId=task.Id,Number=number,ActorId=access.UserId,CreatedAt=Now,RetryAt=retry,StagingRunId=stagingId,State=state,PayloadJson=json,PayloadHash=KgOntology.Hash(json)});
            await kg.SaveChangesAsync(ct);processed++;results.Add(new{task.Id,task.CatalogId,State=state,RetryAt=retry,StagingRunId=stagingId});
            // Provider already enforces global backoff; avoid sending the next request inside it.
            if(processed<request.Limit)await Task.Delay(TimeSpan.FromSeconds(3.1),ct);
        }
        var taskIds=tasks.Select(t=>t.Id).ToArray();var allAttempts=await kg.PlaceQualityAttempts.AsNoTracking().Where(a=>taskIds.Contains(a.TaskId)).OrderByDescending(a=>a.Number).ToArrayAsync(ct);
        var due=0;var waiting=0;DateTime? nextRetry=null;
        foreach(var t in tasks)
        {
            var a=allAttempts.FirstOrDefault(a=>a.TaskId==t.Id);
            if(a==null || a.State=="retry" && a.Number<3 && a.RetryAt<=Now)due++;
            else if(a.State=="retry" && a.Number<3 && a.RetryAt>Now){waiting++;if(nextRetry==null || a.RetryAt<nextRetry)nextRetry=a.RetryAt;}
        }
        return new{Processed=processed,Results=results,RemainingDue=due,WaitingRetry=waiting,NextRetryAt=nextRetry,AutomaticPublication=false};
    },ct);
}
