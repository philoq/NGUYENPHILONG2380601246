using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

// Deterministic post-processing only. KG source policies are NOT widened and no KG facts are sent to an LLM.
public sealed class KgPlannerValidation(KnowledgeGraphDbContext kg,TravelPlannerDbContext legacy,KgVisitValidation visits,KgPricingService prices,KgRouting routes)
{
    private sealed record Identity(int CatalogId,Guid EntityId,string Name,string? AttractionType);

    internal static bool FitsReferenceHours(AiItineraryDestination item,int start,int duration)
        => item.KnowledgeCheck?.ReferenceVisitWindow is not {} hours ||
            (start >= hours.StartMinute && start + duration <= hours.EndMinute);
    public async Task<HashSet<int>?> CandidateIdentityRisks(int[] catalogIds,CancellationToken ct=default)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await new KgPublicReferences(kg).IdentityRisks(catalogIds,budget.Token); }
        catch(DbException) { return null; }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { return null; }
    }
    public async Task<HashSet<int>?> CandidateOperationRisks(int[] catalogIds,CancellationToken ct=default)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(10));
        try { return await new KgPublicReferences(kg).OperationRisks(catalogIds,budget.Token); }
        catch(DbException) { return null; }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { return null; }
    }
    public static void ValidateInput(AiItineraryRequest request)
    {
        if(request.NumberOfDays is <1 or >30 || request.NumberOfPeople is <1 or >100 || request.StartDate?.Year is <1901 or >2098 ||
            request.StartDate.HasValue && request.StartDate.Value.AddDays(request.NumberOfDays-1).Year>2098)
            throw new ArgumentException("Ngày đi 1901–2098, tối đa 30 ngày và 100 khách để kiểm tra KG.");
    }
    private static bool IsVisit(AiItineraryDestination d)=>d.ActivityType=="visit" || string.IsNullOrWhiteSpace(d.ActivityType);
    private static AiKnowledgeCheck Unknown(string message)=>new("unknown","unknown","unknown","unknown","unknown","unknown",new[]{message});
    internal static string SavedNote(AiKnowledgeCheck? check)
    {
        if(check==null) return "Chưa áp dụng kiểm tra KG cho loại hoạt động này.";
        static string State(string s)=>s=="valid"?"đã kiểm tra":s=="invalid"?"không phù hợp":"chưa rõ";
        var references = (check.ReferenceHints ?? [])
            .Where(h => h.Status == "reference_only" && h.Kind is ("operation" or "identity" or "hours" or "price" or "access"))
            .Where(h => Uri.TryCreate(h.SourceUrl, UriKind.Absolute, out var source) &&
                source.Scheme == Uri.UriSchemeHttps && source.UserInfo.Length == 0 && source.Query.Length == 0)
            .OrderByDescending(h => h.Kind is "operation" or "identity")
            .DistinctBy(h => new { h.Kind, h.Text, h.SourceUrl }).Take(12)
            .Select(h => $"Lưu ý nguồn tham khảo, chưa xác minh ngày đi: {h.Text.ReplaceLineEndings(" ")} Nguồn: {h.SourceUrl} (đối chiếu {h.CheckedAt:yyyy-MM-dd}).");
        var summary = $"Giờ {State(check.Hours)}; quyền tham quan {State(check.Admission)}; hoạt động {State(check.Operation)}; giá {State(check.Price)}; tuyến {State(check.Route)}.";
        return string.Join("\n", new[] { summary + " " + string.Join(" ", check.Messages) }.Concat(references)).TrimEnd();
    }
    private static int? Minute(AiItineraryDestination d)=>TimeOnly.TryParseExact(d.ExpectedArrivalTime,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var t)?t.Hour*60+t.Minute:null;
    private static void Reset(AiItineraryDestination d)
    {
        d.KnowledgeCheck=Unknown("Chưa đủ bằng chứng KG cho hoạt động này."); d.RouteChecked=false; d.OpeningHoursChecked=false; d.AccessStatus="unknown";
        d.RouteEvidence=RouteEvidence.Fallback("Chưa đủ bằng chứng điểm tiếp cận KG; thời gian theo khu vực là dự phòng.");
        d.CostEstimation=null;
    }
    private static void Remove(AiItineraryDestination d,string reason,AiItineraryResponse plan)
    {
        plan.SchedulerObservations.Add(new(d.PlaceId??"",d.LocationName,new(plan.Days.Single(day=>day.Destinations.Contains(d)).DayNumber,"verification","dropped_verification",reason)));
        plan.Warnings.Add($"{d.LocationName}: {reason} Đã bỏ điểm khỏi lịch, giữ khoảng trống để chọn hoạt động khác.");
        d.LocationName="Thời gian trống / chọn hoạt động khác"; d.ActivityType="rest"; d.PlaceId=null; d.LocationId=null; d.Latitude=null; d.Longitude=null; d.Address=""; d.SupplementalProofs=null;
        d.Notes="Điểm tham quan không phù hợp kiểm tra KG. Có thể nghỉ hoặc chọn hoạt động khác gần nơi đang ở.";
        d.ActivitySummary=d.Notes;
        d.CostEstimation=null; d.SourceUrl=null; d.SourceReviewedOn=null; d.Condition=null; d.AlternativeSuggestion=null;
        d.KnowledgeCheck=(d.KnowledgeCheck??Unknown(reason)) with { Messages=new[]{reason,"Điểm đã được loại khỏi lịch."} };
    }
    public async Task<AiItineraryResponse> Apply(AiItineraryRequest input,AiItineraryResponse plan,CancellationToken ct=default)
    {
        ValidateInput(input); plan.PlanningInput=input; plan.Warnings??=new();
        foreach(var d in plan.Days.SelectMany(day=>day.Destinations))
        { d.KnowledgeCheck=null; if(!IsVisit(d)) { d.RouteChecked=null; d.OpeningHoursChecked=null; d.AccessStatus=null; d.RouteEvidence=null; } }
        var selected=plan.Days.SelectMany(d=>d.Destinations).Where(IsVisit).ToArray();
        foreach(var d in selected) Reset(d);
        var removed=0; var checkedCount=0;
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct); budget.CancelAfter(TimeSpan.FromSeconds(25));
        var token=budget.Token;
        try
        {
            if(input.StartDate==null || !CuratedDalatPlanner.Supports(input.Destination))
            {
                foreach(var d in selected) d.KnowledgeCheck=Unknown(input.StartDate==null?"Chưa có ngày đi; chưa kiểm tra giờ, giá và tuyến theo ngày.":"Đợt này kiểm tra KG tự động cho Đà Lạt; điểm đến khác chưa được xác minh.");
            }
            else
            {
                var city=LocationCatalogService.Key(input.Destination);
                // Identity reads are bounded and never use a model-proposed canonical ID without a matching public catalog name.
                var candidates=await (from c in legacy.LocationCatalogEntries.AsNoTracking() where c.IsActive && c.Status=="approved" && c.CityKey==city
                    select new { c.Id,c.Location.Name,c.AttractionType }).Take(501).ToArrayAsync(token);
                if(candidates.Length>500) throw new InvalidOperationException("Planner identity scope too broad.");
                var catalogIds=candidates.Select(c=>c.Id).ToArray();
                var links=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                    where b.LegacyTable=="LocationCatalogEntries" && catalogIds.Contains(b.LegacyId) && e.Visibility=="public" && e.Lifecycle=="active" &&
                        (e.TypeCode=="Place" || e.TypeCode=="BusinessBranch") select new { b.LegacyId,b.EntityId }).ToArrayAsync(token);
                var identities=candidates.SelectMany(c=>links.Where(b=>b.LegacyId==c.Id).Select(b=>new Identity(c.Id,b.EntityId,c.Name,c.AttractionType))).ToArray();
                foreach(var day in plan.Days)
                {
                    if(day.DayNumber<1 || day.DayNumber>input.NumberOfDays) continue;
                    Identity? previous=null; AiItineraryDestination? previousVisit=null; var uninterrupted=false;
                    foreach(var d in day.Destinations.OrderBy(d=>Minute(d)??1440).ToArray())
                    {
                        token.ThrowIfCancellationRequested();
                        if(!IsVisit(d)) { uninterrupted=false; if(d.ActivityType is "checkin" or "checkout" or "arrival" or "departure" or "transfer") { previous=null; previousVisit=null; } continue; }
                        if(++checkedCount>48) { d.KnowledgeCheck=Unknown("Đã đạt giới hạn 48 hoạt động kiểm tra; phần còn lại chưa xác minh."); continue; }
                        var matches=identities.Where(p=>PlaceNameSearch.Matches(d.LocationName,p.Name,true)).ToArray();
                        if(d.PlaceId?.StartsWith("catalog:",StringComparison.Ordinal)==true)
                            matches=matches.Where(p=>d.PlaceId=="catalog:"+p.CatalogId).ToArray();
                        if(matches.Length!=1)
                        { d.KnowledgeCheck=Unknown(matches.Length>1?"Có nhiều danh tính công khai khớp tên; cần chọn đúng cơ sở.":"Chưa khớp danh tính KG công khai đang hoạt động với địa điểm trong danh mục."); previous=null; previousVisit=null; uninterrupted=false; continue; }
                        if(Minute(d) is not int minute || d.DurationMinutes is not (>=1 and <=1440) || minute+d.DurationMinutes>1440)
                        { d.KnowledgeCheck=Unknown("Giờ đến hoặc thời lượng hoạt động không hợp lệ để kiểm tra theo ngày."); previous=null; previousVisit=null; uninterrupted=false; continue; }
                        var identity=matches[0]; var date=input.StartDate.Value.AddDays(day.DayNumber-1);
                        var arrival=new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue,DateTimeKind.Unspecified).AddMinutes(minute),TimeSpan.FromHours(7));
                        var report=await visits.ForPlanner(identity.EntityId,new(arrival,d.DurationMinutes!.Value),token);
                        var messages=new List<string>();
                        if(report.Result.HoursStatus=="invalid" && report.Result.AdmissionStatus!="invalid" && report.Result.OperationStatus!="invalid")
                        {
                            var next=day.Destinations.Where(x=>x!=d && Minute(x)>minute).Select(x=>Minute(x)!.Value).DefaultIfEmpty(1140).Min();
                            // Preserve a 30-minute transfer margin before the next scheduled activity. Never move fixed appointments.
                            var latest=Math.Min(minute+120,next-d.DurationMinutes.Value-30);
                            for(var proposed=minute+15;proposed<=latest;proposed+=15)
                            {
                                var attempt=await visits.ForPlanner(identity.EntityId,new(arrival.AddMinutes(proposed-minute),d.DurationMinutes.Value),token);
                                if(attempt.Result.HoursStatus=="valid" && attempt.Result.AdmissionStatus!="invalid" && attempt.Result.OperationStatus!="invalid")
                                {
                                    report=attempt; arrival=arrival.AddMinutes(proposed-minute); minute=proposed; d.ExpectedArrivalTime=TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minute)).ToString("HH:mm");
                                    messages.Add("Đã lùi giờ tham quan để phù hợp lịch mở cửa có nguồn."); break;
                                }
                            }
                        }
                        d.KnowledgeCheck=new("valid",report.Result.HoursStatus,report.Result.AdmissionStatus,report.Result.OperationStatus,"unknown","unknown",messages.ToArray());
                        d.OpeningHoursChecked=report.Result.HoursStatus=="valid";
                        if(report.Result.Status=="invalid") { Remove(d,"Giờ, quyền tham quan hoặc tình trạng hoạt động không phù hợp theo bằng chứng hiện hành.",plan); removed++; uninterrupted=false; continue; }
                        var references=await new KgPublicReferences(kg).Read(identity.EntityId,token);
                        if(report.Result.HoursStatus=="unknown" && identity.AttractionType is ("museum_palace" or "religious_site" or "managed_attraction"))
                        {
                            var windows=references.Where(h=>h.Kind=="hours" && h.StartMinute.HasValue && h.EndMinute.HasValue)
                                .Select(h=>new AiReferenceVisitWindow(h.StartMinute!.Value,h.EndMinute!.Value)).Distinct().ToArray();
                            if(windows.Length==1)
                            {
                                d.KnowledgeCheck=d.KnowledgeCheck with { ReferenceVisitWindow=windows[0] };
                                if(!FitsReferenceHours(d,minute,d.DurationMinutes.Value))
                                {
                                    const string reason="Khung tham quan không vừa giờ tham khảo; chưa xác nhận giờ mở cửa ngày đi.";
                                    plan.UnscheduledSuggestions.Add(new(day.DayNumber,new AiItineraryDestination {
                                        LocationName=d.LocationName,Address=d.Address,SourceUrl=d.SourceUrl,ActivityType="visit"
                                    },reason));
                                    Remove(d,reason,plan); removed++; uninterrupted=false; continue;
                                }
                            }
                        }
                        if(report.Result.Status!="valid") messages.Add("Giờ, quyền tham quan hoặc tình trạng hoạt động còn thiếu bằng chứng.");
                        var price=await Price(identity.EntityId,date,input.NumberOfPeople,token);
                        var proofPairs=report.References.Select(r=>(r.AssertionId,r.EvidenceId)).Concat(price.Proofs).ToList();
                        d.CostEstimation=price.Amount;
                        if(price.Status!="valid") messages.Add("Chưa đủ điều kiện tính giá áp dụng; chi phí chưa biết không phải miễn phí.");
                        var routeStatus="unknown"; int? transfer=null;
                        if(previous!=null && previousVisit!=null && uninterrupted)
                        {
                            var gap=minute-(Minute(previousVisit)!.Value+previousVisit.DurationMinutes!.Value);
                            if(gap<0) { Remove(d,"Hoạt động bị chồng giờ với hoạt động trước.",plan); removed++; uninterrupted=false; previous=null; previousVisit=null; continue; }
                            var route=await routes.ForPlanner(new(previous.EntityId,identity.EntityId,arrival.AddMinutes(-gap),input.Transport=="taxi"?"car":input.Transport=="walking"?"foot":"motorbike",DestinationAt:arrival),token);
                            routeStatus=route.Status;
                            foreach(var endpoint in new[]{route.From,route.To})
                                foreach(var assertionId in endpoint.AssertionIds??[])
                                foreach(var evidenceId in endpoint.EvidenceIds??[])proofPairs.Add((assertionId,evidenceId));
                            if(route.Status=="valid")
                            {
                                transfer=route.TotalMinutes;
                                if(transfer>gap)
                                { d.KnowledgeCheck=d.KnowledgeCheck with { Route="invalid",Messages=new[]{"Khoảng trống không đủ cho chặng đi đã kiểm tra."} }; Remove(d,"Không đủ thời gian di chuyển từ hoạt động trước.",plan); removed++; uninterrupted=false; previous=null; previousVisit=null; continue; }
                                d.RouteChecked=true; d.AccessStatus="documented";
                                d.RouteEvidence=new("routed","Tuyến tĩnh giữa điểm tiếp cận đã duyệt; tổng gồm đoạn đi bộ và dự phòng.",route.Observation?.Meters/1000,route.DrivingMinutes,route.BufferMinutes,route.TotalMinutes,
                                    route.Observation?.FromSnapMeters,route.Observation?.ToSnapMeters,route.Observation?.DataVersion,route.Observation?.CheckedAt.UtcDateTime,"OSRM / KG-4.4");
                            }
                            else if(route.Status=="invalid") { Remove(d,"Bằng chứng điểm tiếp cận không phù hợp phương tiện.",plan); removed++; uninterrupted=false; previous=null; previousVisit=null; continue; }
                        }
                        else if(previous!=null && !uninterrupted) messages.Add("Có bữa ăn/nghỉ hoặc hoạt động chưa định vị giữa hai điểm; chưa xác minh toàn chặng.");
                        if(routeStatus!="valid") messages.Add("Chưa đủ bằng chứng tuyến từ điểm xuất phát thực tế; giữ dự phòng theo khu vực.");
                        d.KnowledgeCheck=d.KnowledgeCheck with { Price=price.Status,Route=routeStatus,TransferMinutes=transfer,VerifiedBaseCost=price.Amount,Messages=messages.ToArray(),
                            Sources=report.References.Select(r=>r.ReferenceUrl).Concat(price.Sources).Where(u=>u!=null && Uri.TryCreate(u,UriKind.Absolute,out var uri) && uri.Scheme=="https" && uri.UserInfo=="" && uri.Query=="").Select(u=>u!).Distinct().Take(8).ToArray(),
                            ReferenceHints=references,VerificationEvidence=await Proofs(proofPairs,token) };
                        previous=identity; previousVisit=d; uninterrupted=true;
                    }
                }
            }
        }
        catch(OperationCanceledException) when(!ct.IsCancellationRequested) { plan.Warnings.Add("Kiểm tra KG hết thời gian; phần chưa kiểm tra giữ trạng thái chưa xác minh."); }
        catch(Exception ex) when(ex is DbException or InvalidOperationException or JsonException or KeyNotFoundException)
        { plan.Warnings.Add("Chưa đọc được đầy đủ dữ liệu KG; không xác nhận toàn bộ lịch trình."); }
        var active=plan.Days.SelectMany(d=>d.Destinations).Where(IsVisit).ToArray();
        var complete=active.Length>0 && active.All(d=>d.KnowledgeCheck is { Identity:"valid",Hours:"valid",Admission:"valid",Operation:"valid",Price:"valid",Route:"valid" });
        plan.KnowledgeCheck=new(complete?"valid":"unknown","unknown",Math.Min(checkedCount,48),removed,DateTimeOffset.UtcNow);
        plan.Warnings.Add("KG kiểm tra theo ngày đi; dữ liệu chưa xác minh vẫn dùng dự phòng. Chưa đủ chi phí toàn chuyến để kết luận ngân sách.");
        plan.EstimatedActivityTotal=plan.Days.Sum(day=>day.Destinations.Sum(d=>d.CostEstimation??0)+(day.TransportEstimate??0));
        plan.Warnings=plan.Warnings.Distinct().ToList();
        return plan;
    }
    private async Task<VerificationEvidence[]> Proofs(List<(Guid AssertionId,Guid EvidenceId)> pairs,CancellationToken ct)
    {
        if(pairs.Count==0)return [];
        var assertions=pairs.Select(p=>p.AssertionId).Distinct().ToArray();var now=DateTime.UtcNow;
        var rows=await (from a in kg.Assertions.AsNoTracking() join link in kg.AssertionEvidence.AsNoTracking() on a.Id equals link.AssertionId
            join e in kg.Evidence.AsNoTracking() on link.EvidenceId equals e.Id join v in kg.DocumentVersions.AsNoTracking() on e.DocumentVersionId equals v.Id
            join doc in kg.Documents.AsNoTracking() on v.DocumentId equals doc.Id join p in kg.Policies.AsNoTracking() on v.PolicyId equals p.Id
            where assertions.Contains(a.Id) && link.Relation=="supports" && p.SourceId==doc.SourceId && p.Status=="approved" && p.AllowStoreMetadata && p.AllowDisplay &&
                (!p.ExpiresAt.HasValue || p.ExpiresAt>now) && (!v.RetentionDeadline.HasValue || v.RetentionDeadline>now) &&
                !kg.Policies.Any(newer=>newer.SourceId==p.SourceId && newer.RecordedAt>p.RecordedAt)
            select new VerificationEvidence(a.Id,e.Id,v.Id,v.ContentHash,p.Version)).Take(257).ToArrayAsync(ct);
        if(rows.Length>256)return [];
        return rows.Where(r=>pairs.Contains((r.AssertionId,r.EvidenceId))).Distinct().ToArray();
    }
    internal async Task<(string Status,decimal? Amount,string[] Sources,List<(Guid AssertionId,Guid EvidenceId)> Proofs)> Price(Guid id,DateOnly date,int people,CancellationToken ct)
    {
        var keys=await (from a in kg.Assertions.AsNoTracking() join p in kg.PriceOffers.AsNoTracking() on a.ObjectId equals p.EntityId
            join t in kg.PriceTerms.AsNoTracking() on p.EntityId equals t.EntityId join e in kg.Entities.AsNoTracking() on p.EntityId equals e.Id
            where a.SubjectId==id && a.PredicateCode=="PRICED_BY" && a.RecordedTo==null && a.ReviewState=="validated" && a.ContractVersion=="1.2.0" &&
                e.Visibility=="public" && e.Lifecycle=="active" && p.Mandatory==true && t.ServiceScope=="visiting" select t.ItemKey).Distinct().Take(3).ToArrayAsync(ct);
        if(keys.Length!=1) return ("unknown",null,Array.Empty<string>(),[]);
        var trip=new KgPricingRequest(date,"Asia/Ho_Chi_Minh",Enumerable.Range(1,people).Select(i=>new KgPricingGuest("guest:"+i)).ToArray(),new[]{new KgCostRequirement("visit",id,keys[0],"mandatory")});
        var result=await prices.ForPlanner(new(trip),ct); var item=result.Calculation.Items.Single();
        if(item.Status!="valid" || item.Slices.Length==0 || item.Slices.Any(s=>s.Cost.PriceKind!="exact" || s.Cost.CurrencyCode!="VND" || s.Tax!="included" ||
            s.FeesState!="complete" || s.ComponentsState!="complete" || s.Cost.LowerAmount==null || s.Cost.LowerAmount!=s.Cost.UpperAmount)) return ("unknown",null,Array.Empty<string>(),result.References.Select(r=>(r.AssertionId,r.EvidenceId)).ToList());
        return ("valid",item.Slices.Sum(s=>s.Cost.LowerAmount!.Value),result.References.Select(r=>r.SourceUrl).Where(u=>u!=null).Select(u=>u!).Distinct().ToArray(),result.References.Select(r=>(r.AssertionId,r.EvidenceId)).ToList());
    }
}
