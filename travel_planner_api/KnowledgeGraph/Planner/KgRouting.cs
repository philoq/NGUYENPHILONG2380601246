using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgAccessEndpoint(string Status,string[] Reasons,Guid EntityId,Guid? AccessPointId=null,Guid? PositionId=null,
    double? Latitude=null,double? Longitude=null,int? WalkMinutes=null,Guid[]? AssertionIds=null,Guid[]? EvidenceIds=null,string? Label=null,string? AccessKey=null);
public sealed record KgRouteRequest(Guid FromEntityId,Guid ToEntityId,DateTimeOffset At,string Mode="car",Guid? FromAccessPointId=null,Guid? ToAccessPointId=null,DateTimeOffset? DestinationAt=null);
public sealed record KgRouteObservation(string Status,DateTimeOffset CheckedAt,double? Meters=null,double? Seconds=null,double? FromSnapMeters=null,double? ToSnapMeters=null,string? DataVersion=null,string? Reason=null);
public sealed record KgRouteInspection(string Status,string[] Reasons,KgAccessEndpoint From,KgAccessEndpoint To,string Mode,string Profile,
    KgRouteObservation? Observation=null,int? DrivingMinutes=null,int? WalkingMinutes=null,int? BufferMinutes=null,int? TotalMinutes=null,
    bool CacheHit=false,Guid? RouteEntityId=null,string RuleVersion="kg4-route-v1",string[]? Limitations=null);

public interface IKgRouteProvider
{
    string Identity { get; }
    string Profile { get; }
    string Mode { get; }
    Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct);
}

// New KG path deliberately bypasses TravelMapService's raw-response cache: CheckedAt is never renewed on a cache hit.
public sealed class KgOsrmProvider(IHttpClientFactory clients,IConfiguration config):IKgRouteProvider
{
    public string Identity=>(config["TravelMaps:OsrmUrl"]??"https://router.project-osrm.org").TrimEnd('/');
    public string Profile=>"osrm-driving:"+(config["TravelMaps:OsrmProfileVersion"]??"unreported");
    public string Mode=>config["TravelMaps:OsrmMode"]??"car";
    public async Task<KgRouteObservation> Fetch(KgAccessEndpoint from,KgAccessEndpoint to,CancellationToken ct)
    {
        if(Mode!="car") return new("unknown",DateTimeOffset.UtcNow,Reason:"provider_mode_not_supported");
        if(!Uri.TryCreate(Identity,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo!="") throw new InvalidOperationException("Cấu hình OSRM không hợp lệ.");
        string Point(KgAccessEndpoint p)=>p.Longitude!.Value.ToString("R",CultureInfo.InvariantCulture)+","+p.Latitude!.Value.ToString("R",CultureInfo.InvariantCulture);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var client=clients.CreateClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("TravelPlannerAcademicDemo/1.0");
            using var response=await client.GetAsync(Identity+"/route/v1/driving/"+Point(from)+";"+Point(to)+"?overview=false&radiuses=200;200",timeout.Token);
            var body=await response.Content.ReadAsStringAsync(timeout.Token); var now=DateTimeOffset.UtcNow;
            if(body.Length>1000000) return new("unknown",now,Reason:"provider_response_too_large");
            if(!response.IsSuccessStatusCode && response.StatusCode!=System.Net.HttpStatusCode.BadRequest)
                return new("unknown",now,Reason:"provider_http_error");
            // OSRM can return NoRoute/NoSegment with HTTP 400; inspect the code before the HTTP fallback.
            using var doc=JsonDocument.Parse(body);
            if(!response.IsSuccessStatusCode && (doc.RootElement.ValueKind!=JsonValueKind.Object || !doc.RootElement.TryGetProperty("code",out var code) || code.GetString() is not ("NoRoute" or "NoSegment")))
                return new("unknown",now,Reason:"provider_http_error");
            return Parse(doc.RootElement,from,to,now);
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { return new("timeout",DateTimeOffset.UtcNow,Reason:"provider_timeout"); }
        catch(Exception ex) when(ex is HttpRequestException or JsonException or InvalidOperationException or FormatException)
        { return new("unknown",DateTimeOffset.UtcNow,Reason:"provider_unavailable_or_malformed"); }
    }
    public static KgRouteObservation Parse(JsonElement root,KgAccessEndpoint from,KgAccessEndpoint to,DateTimeOffset now)
    {
        if(root.ValueKind!=JsonValueKind.Object || !root.TryGetProperty("code",out var c) || c.ValueKind!=JsonValueKind.String) return new("unknown",now,Reason:"malformed_response");
        var version=root.TryGetProperty("data_version",out var v) && v.ValueKind==JsonValueKind.String && v.GetString()!.Length<=160?v.GetString():null;
        if(c.GetString() is "NoRoute" or "NoSegment") return new("no_route",now,DataVersion:version,Reason:c.GetString());
        if(c.GetString()!="Ok" || !root.TryGetProperty("routes",out var routes) || routes.ValueKind!=JsonValueKind.Array || routes.GetArrayLength()==0 ||
            !root.TryGetProperty("waypoints",out var w) || w.ValueKind!=JsonValueKind.Array || w.GetArrayLength()!=2) return new("unknown",now,DataVersion:version,Reason:"malformed_response");
        var a=RouteEvidence.Number(w[0],"distance"); var b=RouteEvidence.Number(w[1],"distance");
        var meters=RouteEvidence.Number(routes[0],"distance"); var seconds=RouteEvidence.Number(routes[0],"duration");
        var assessment=RouteEvidence.Evaluate(seconds,meters,a,b,version,now.UtcDateTime);
        if(assessment.Status!="routed" || !Snap(w[0],from) || !Snap(w[1],to))
            return new("unknown",now,DataVersion:version,Reason:"route_metrics_or_snap_invalid");
        return new("routed",now,meters,seconds,a,b,version);
    }
    private static bool Snap(JsonElement waypoint,KgAccessEndpoint original)
    {
        if(waypoint.ValueKind!=JsonValueKind.Object || !waypoint.TryGetProperty("location",out var p) || p.ValueKind!=JsonValueKind.Array || p.GetArrayLength()!=2 ||
            p[0].ValueKind!=JsonValueKind.Number || p[1].ValueKind!=JsonValueKind.Number || !p[0].TryGetDouble(out var lon) || !p[1].TryGetDouble(out var lat) ||
            !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat)>90 || Math.Abs(lon)>180) return false;
        var rad=Math.PI/180; var dlat=(lat-original.Latitude!.Value)*rad; var dlon=(lon-original.Longitude!.Value)*rad;
        var h=Math.Pow(Math.Sin(dlat/2),2)+Math.Cos(lat*rad)*Math.Cos(original.Latitude.Value*rad)*Math.Pow(Math.Sin(dlon/2),2);
        return 6371000*2*Math.Asin(Math.Sqrt(Math.Clamp(h,0,1)))<=201;
    }
}

public sealed class KgRouting(KnowledgeGraphDbContext kg,KgAccessReview reviews,KgOperatingEvidence evidence,CatalogAccess access,IKgRouteProvider provider)
{
    public async Task<KgAccessEndpoint[]> Candidates(Guid entityId,string mode,DateTimeOffset at,bool origin,CancellationToken ct)
    { access.RequireEditor(); return await CandidatesCore(entityId,mode,at,origin,ct,false); }
    private async Task<KgAccessEndpoint[]> CandidatesCore(Guid entityId,string mode,DateTimeOffset at,bool origin,CancellationToken ct,bool publicOnly)
    {
        await reviews.RequireRoot(entityId,ct);
        if(publicOnly && !await kg.Entities.AnyAsync(e=>e.Id==entityId && e.Visibility=="public",ct)) throw new ArgumentException("Danh tính chưa công khai.");
        if(publicOnly && await kg.Assertions.AnyAsync(a=>a.SubjectId==entityId && a.PredicateCode=="HAS_ACCESS_POINT" && a.RecordedTo==null && a.ReviewState=="validated" &&
            kg.Entities.Any(e=>e.Id==a.ObjectId && e.Visibility!="public"),ct)) return new[]{new KgAccessEndpoint("unknown",new[]{"access_evidence_not_publishable"},entityId)};
        if(mode is not ("car" or "motorbike" or "foot") || at.Year<2000) throw new ArgumentException("Phương tiện hoặc ngày không hợp lệ.");
        var links=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==entityId && a.PredicateCode=="HAS_ACCESS_POINT" && a.RecordedTo==null &&
            (!publicOnly || a.ReviewState=="validated" && kg.Entities.Any(e=>e.Id==a.ObjectId && e.Visibility=="public" && e.Lifecycle=="active"))).Take(101).ToArrayAsync(ct);
        if(links.Length>100) throw new InvalidOperationException("Quá nhiều điểm tiếp cận; cần xử lý danh mục trước khi định tuyến.");
        var result=new List<KgAccessEndpoint>(); var reviewedKeys=new Dictionary<Guid,string>();
        foreach(var link in links)
        {
            var point=await kg.AccessPoints.AsNoTracking().SingleOrDefaultAsync(p=>p.EntityId==link.ObjectId,ct);
            var positions=await kg.Assertions.AsNoTracking().Where(a=>a.SubjectId==link.ObjectId && a.PredicateCode=="HAS_POSITION" && a.RecordedTo==null).Take(3).ToArrayAsync(ct);
            var reasons=new List<string>(); var ids=new List<Guid> { link.Id }; var proofs=new List<Guid>();
            var first=await evidence.Check(link,at,at,2160,ct); if(first.Status!="valid") reasons.AddRange(first.Reasons); proofs.AddRange(first.EvidenceIds);
            KgPosition? position=null;
            if(positions.Length!=1) reasons.Add("one_access_position_required");
            else
            {
                var check=await evidence.Check(positions[0],at,at,2160,ct); if(check.Status!="valid") reasons.AddRange(check.Reasons);
                ids.Add(positions[0].Id); proofs.AddRange(check.EvidenceIds);
                position=await kg.Positions.AsNoTracking().SingleOrDefaultAsync(p=>p.EntityId==positions[0].ObjectId,ct);
            }
            var draft=await SourceDraft(link.Id,ct);
            if(link.ReviewState=="validated" && draft!=null && point!=null && point.Mode==mode) reviewedKeys[point.EntityId]=draft.AccessKey;
            if(draft==null) reasons.Add("access_conditions_not_reviewed");
            if(point?.Status!="documented") reasons.Add("access_not_documented");
            if(point?.Mode!=mode) reasons.Add("access_mode_mismatch");
            if(point?.AccessKind=="unknown" || origin && point?.AccessKind=="entrance" || !origin && point?.AccessKind=="exit") reasons.Add("access_direction_not_supported");
            if(position==null || position.Role is "centroid" or "viewpoint" or "point") reasons.Add("position_not_access_endpoint");
            if(draft?.ConditionState is not "unrestricted") reasons.Add(draft?.ConditionState=="not_allowed"?"access_not_allowed":"access_conditions_unknown_or_restricted");
            if(draft?.WalkMinutes==null) reasons.Add("last_mile_unknown");
            if(draft!=null && (draft.EntityId!=entityId || point?.Mode!=draft.Mode || point.AccessKind!=draft.Kind || point.Status!=draft.Status ||
                position?.Latitude!=draft.Latitude || position.Longitude!=draft.Longitude || position.Role!=draft.PositionRole)) reasons.Add("access_payload_source_mismatch");
            result.Add(new(reasons.Count==1 && reasons[0]=="access_not_allowed"?"invalid":reasons.Count==0?"valid":"unknown",reasons.Distinct().ToArray(),entityId,point?.EntityId,
                position?.EntityId,position?.Latitude,position?.Longitude,draft?.WalkMinutes,ids.ToArray(),proofs.Distinct().ToArray(),draft?.Label,draft?.AccessKey));
        }
        // Competing reviewed claims for a logical point cannot be bypassed by selecting the convenient source.
        var conflicts=reviewedKeys.GroupBy(p=>p.Value).Where(g=>g.Count()>1).SelectMany(g=>g.Select(p=>p.Key)).ToHashSet();
        for(var i=0;i<result.Count;i++) if(result[i].AccessPointId.HasValue && conflicts.Contains(result[i].AccessPointId!.Value))
            result[i]=result[i] with { Status="unknown",Reasons=result[i].Reasons.Append("source_conflict").Distinct().ToArray() };
        return result.ToArray();
    }
    private async Task<KgAccessDraft?> SourceDraft(Guid assertionId,CancellationToken ct)
    {
        var docs=await (from l in kg.AssertionEvidence.AsNoTracking() join e in kg.Evidence.AsNoTracking() on l.EvidenceId equals e.Id
            join v in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals v.Id join r in kg.ImportRuns.AsNoTracking() on v.ImportRunId equals r.Id
            where l.AssertionId==assertionId && l.Relation=="supports" && r.Kind=="access_proposal" && v.ContentJson!=null && (v.RetentionDeadline==null || v.RetentionDeadline>DateTime.UtcNow) select v.ContentJson).Distinct().Take(2).ToArrayAsync(ct);
        if(docs.Length!=1) return null;
        try { return JsonSerializer.Deserialize<KgAccessDraft>(docs[0]!,KgAccessReview.Json); } catch(JsonException) { return null; }
    }
    private static KgAccessEndpoint Choose(Guid id,KgAccessEndpoint[] points,Guid? selected)
    {
        if(selected.HasValue) return points.SingleOrDefault(p=>p.AccessPointId==selected) ?? new("unknown",new[]{"selected_access_not_current"},id);
        var valid=points.Where(p=>p.Status=="valid").ToArray();
        if(valid.Length==1 && !points.Any(p=>p.Status=="invalid")) return valid[0];
        if(points.Length==1) return points[0];
        return new("unknown",new[]{valid.Length>1?"multiple_access_candidates":points.Length==0?"missing_access_point":"no_unambiguous_eligible_access"}.Concat(points.SelectMany(p=>p.Reasons)).Distinct().ToArray(),id);
    }
    public async Task<KgRouteInspection> Inspect(KgRouteRequest request,CancellationToken ct)
    { access.RequireEditor(); return await InspectCore(request,ct,false); }
    internal Task<KgRouteInspection> ForPlanner(KgRouteRequest request,CancellationToken ct)=>InspectCore(request,ct,true);
    internal async Task<string> PlannerAccessStatus(Guid entityId, string mode, DateTimeOffset at, CancellationToken ct) =>
        Choose(entityId, await CandidatesCore(entityId, mode, at, false, ct, true), null).Status;
    private async Task<KgRouteInspection> InspectCore(KgRouteRequest request,CancellationToken ct,bool publicOnly)
    {
        if(request.DestinationAt<request.At) throw new ArgumentException("Giờ đến không thể trước giờ rời điểm xuất phát.");
        var from=Choose(request.FromEntityId,await CandidatesCore(request.FromEntityId,request.Mode,request.At,true,ct,publicOnly),request.FromAccessPointId);
        var to=Choose(request.ToEntityId,await CandidatesCore(request.ToEntityId,request.Mode,request.DestinationAt??request.At,false,ct,publicOnly),request.ToAccessPointId);
        KgRouteInspection Unknown(params string[] reasons)=>new("unknown",reasons,from,to,request.Mode,provider.Profile);
        if(from.Status!="valid" || to.Status!="valid") return Unknown("endpoints_not_eligible") with { Status=from.Status=="invalid" || to.Status=="invalid"?"invalid":"unknown" };
        if(request.Mode!="car" || provider.Mode!=request.Mode) return Unknown("provider_mode_not_supported");
        if(provider.Profile.Length>100) return Unknown("provider_profile_invalid");
        if(!await RoutePolicyAllowed(ct)) return Unknown("source_use_not_allowed");
        if(from.AccessPointId==to.AccessPointId || from.Latitude==to.Latitude && from.Longitude==to.Longitude) return Unknown("same_access_point_requires_local_transfer");
        // Direction, immutable position versions, assertions/conditions and provider build identify the cache.
        var key=KgOntology.Hash(JsonSerializer.Serialize(new { From=from,To=to,provider.Identity,provider.Profile,Rule="kg4-route-v1" },KgAccessReview.Json));
        var doc=await kg.Documents.AsNoTracking().SingleOrDefaultAsync(d=>d.CanonicalUrl=="urn:travelplanner:route:"+key,ct);
        KgRouteObservation? observation=null; Guid? routeId=null; var hit=false;
        if(doc!=null)
        {
            var latest=await kg.DocumentVersions.AsNoTracking().Where(v=>v.DocumentId==doc.Id).OrderByDescending(v=>v.RecordedAt).FirstOrDefaultAsync(ct);
            if(latest!=null && KgRetentionContent.Available(latest))
            {
                var stored=JsonSerializer.Deserialize<StoredRoute>(latest.ContentJson!,KgAccessReview.Json)!;
                if(stored.Observation.CheckedAt<=DateTimeOffset.UtcNow && DateTimeOffset.UtcNow-stored.Observation.CheckedAt<TimeSpan.FromMinutes(15))
                { observation=stored.Observation; routeId=stored.RouteEntityId; hit=true; }
            }
        }
        if(observation==null)
        {
            observation=await provider.Fetch(from,to,ct);
            // Access may have changed while the provider was running. Never cache/publish against retired claims.
            var freshFrom=Choose(request.FromEntityId,await CandidatesCore(request.FromEntityId,request.Mode,request.At,true,ct,publicOnly),request.FromAccessPointId);
            var freshTo=Choose(request.ToEntityId,await CandidatesCore(request.ToEntityId,request.Mode,request.DestinationAt??request.At,false,ct,publicOnly),request.ToAccessPointId);
            if(JsonSerializer.Serialize(from)!=JsonSerializer.Serialize(freshFrom) || JsonSerializer.Serialize(to)!=JsonSerializer.Serialize(freshTo)) return Unknown("access_changed_during_routing");
            routeId=await Store(key,from,to,observation,ct);
        }
        if(observation.Status!="routed") return Unknown(observation.Reason??observation.Status) with { Observation=observation,CacheHit=hit,RouteEntityId=routeId };
        var driving=(int)Math.Ceiling(observation.Seconds!.Value/60); var buffer=(int)Math.Ceiling(driving*.25)+10;
        var walking=from.WalkMinutes!.Value+to.WalkMinutes!.Value;
        return new("valid",Array.Empty<string>(),from,to,request.Mode,provider.Profile,observation,driving,walking,buffer,driving+walking+buffer,hit,routeId,
            Limitations:new[]{"static_routing_not_live_traffic","provider_data_age_not_verified","visit_admission_not_evaluated"});
    }
    private sealed record StoredRoute(Guid RouteEntityId,KgRouteObservation Observation,KgAccessEndpoint From,KgAccessEndpoint To,
        string Provider,string Profile,string ContextKey,string RuleVersion="kg4-route-v1");
    private async Task<bool> RoutePolicyAllowed(CancellationToken ct)
    {
        var policy=await (from p in kg.Policies.AsNoTracking() join s in kg.Sources.AsNoTracking() on p.SourceId equals s.Id
            where s.SourceKey=="internal:route-observations" && p.Version=="route-observation-v1" select p).SingleOrDefaultAsync(ct);
        return policy==null || policy.Status=="approved" && policy.AllowStoreMetadata && policy.AllowStoreContent && policy.AllowDisplay &&
            (!policy.ExpiresAt.HasValue || policy.ExpiresAt>DateTime.UtcNow);
    }
    private async Task<Guid> Store(string key,KgAccessEndpoint from,KgAccessEndpoint to,KgRouteObservation o,CancellationToken ct)
    {
        return await kg.Database.CreateExecutionStrategy().ExecuteAsync(async()=>{
            kg.ChangeTracker.Clear(); await using var tx=await kg.Database.BeginTransactionAsync(ct); await reviews.Lock(ct);
            var requiredIds=from.AssertionIds!.Concat(to.AssertionIds!).Distinct().ToArray();
            if(await kg.Assertions.CountAsync(a=>requiredIds.Contains(a.Id) && a.RecordedTo==null && a.ReviewState=="validated",ct)!=requiredIds.Length || !await RoutePolicyAllowed(ct))
                throw new DbUpdateConcurrencyException("Điểm tiếp cận hoặc quyền nguồn đã đổi trong lúc tính tuyến; kiểm tra lại.");
            var now=DateTime.UtcNow;
            var source=await kg.Sources.SingleOrDefaultAsync(s=>s.SourceKey=="internal:route-observations",ct);
            if(source==null) { source=new() { SourceKey="internal:route-observations",Publisher="TravelPlanner OSRM checker",SourceType="internal_review",CreatedAt=now }; kg.Add(source); }
            var policy=await kg.Policies.SingleOrDefaultAsync(p=>p.SourceId==source.Id && p.Version=="route-observation-v1",ct);
            if(policy==null) { policy=new() { SourceId=source.Id,Version="route-observation-v1",Status="approved",AllowStoreMetadata=true,AllowStoreContent=true,AllowDisplay=true,RecordedAt=now,
                RightsBasis="Derived numeric routing observation and context only; no map tiles, route geometry or model inference. OSM contributors / OSRM." }; kg.Add(policy); }
            var doc=await kg.Documents.SingleOrDefaultAsync(d=>d.SourceId==source.Id && d.DocumentKey==key,ct);
            if(doc==null) { doc=new() { SourceId=source.Id,DocumentKey=key,CanonicalUrl="urn:travelplanner:route:"+key,CreatedAt=now }; kg.Add(doc); }
            var run=new KgImportRun { Kind="route_observation",ContractVersion="1.1.0",ActorKey="user:"+access.UserId,Status="completed",StartedAt=now,CompletedAt=now,RecordsImported=1 };
            var route=new KgEntity { TypeCode="RouteEstimate",ContractVersion="1.1.0",Visibility="control",CreatedAt=now };
            var mode=new KgEntity { TypeCode="TravelMode",ContractVersion="1.1.0",Visibility="control",CreatedAt=now };
            var buffer=o.Status=="routed"?(int)Math.Ceiling(Math.Ceiling(o.Seconds!.Value/60)*.25)*60+600:0;
            var text=JsonSerializer.Serialize(new StoredRoute(route.Id,o,from,to,provider.Identity,provider.Profile,key),KgAccessReview.Json); var hash=KgOntology.Hash(text);
            var v=new KgDocumentVersion { DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentJson=text,ContentHash=hash,CaptureKind="legacy_record",RecordedAt=now };
            var proof=new KgEvidenceFragment { DocumentVersionId=v.Id,ContentHash=hash,Locator="OSRM static numeric route observation",Basis="derived" };
            kg.AddRange(run,route,mode,v,proof,new KgTravelMode { EntityId=mode.Id,Mode="car",ProfileVersion=provider.Profile },new KgRouteEstimate {
                EntityId=route.Id,Status=o.Status,Provider=provider.Identity.Length<=80?provider.Identity:"configured-osrm",ProfileVersion=provider.Profile,CheckedAt=o.CheckedAt.UtcDateTime,TrafficContext="static",DataVersion=o.DataVersion,
                FromPositionId=from.PositionId!.Value,ToPositionId=to.PositionId!.Value,DistanceMeters=o.Meters,RawSeconds=o.Seconds,FromSnapMeters=o.FromSnapMeters,ToSnapMeters=o.ToSnapMeters,BufferSeconds=buffer });
            foreach(var (predicate,target) in new[]{("ROUTE_FROM",from.AccessPointId!.Value),("ROUTE_TO",to.AccessPointId!.Value),("USING_MODE",mode.Id)})
            {
                var a=new KgAssertion { SubjectId=route.Id,ObjectId=target,PredicateCode=predicate,ContractVersion="1.1.0",ContextJson="{}",ContextHash=KgOntology.Hash("{}"),OriginKey="route:"+key,OriginRevision=hash,
                    RecordedAt=now,KnowledgeClass="derived",ReviewState="extracted",EvidenceStatus="supported" };
                kg.AddRange(a,new KgAssertionEvidence { AssertionId=a.Id,EvidenceId=proof.Id,Relation="supports" });
            }
            await kg.SaveChangesAsync(ct); await tx.CommitAsync(ct); return route.Id;
        });
    }
}
