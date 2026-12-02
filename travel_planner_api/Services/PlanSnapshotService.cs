using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
namespace TravelPlannerAPI.Services;

public sealed class PlanSnapshotService(TravelPlannerDbContext db,IDataProtectionProvider protection,IHttpContextAccessor http,TimeProvider? clock=null)
{
    public const string Version="kg53-plan-snapshot-v1";
    private readonly IDataProtector protector=protection.CreateProtector("TravelPlanner.KG53.GenerationReceipt.v1");
    private DateTimeOffset Now=>(clock??TimeProvider.System).GetUtcNow();
    private int UserId=>int.TryParse(http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier),out var id)?id:0;
    public static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    private static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value);
    private static JsonElement Activities(AiItineraryResponse plan)=>Json(plan.Days.OrderBy(d=>d.DayNumber).Select(d=>new{
        d.DayNumber,Activities=d.Destinations.Select((a,i)=>new{Order=i+1,a.LocationId,a.PlaceId,a.LocationName,a.Address,a.Latitude,a.Longitude,
            a.ExpectedArrivalTime,a.DurationMinutes,a.ActivityType,a.CostEstimation,a.Condition,NotesHash=Hash(a.Notes??""),
            Check=a.KnowledgeCheck==null?null:new{a.KnowledgeCheck.Identity,a.KnowledgeCheck.Hours,a.KnowledgeCheck.Admission,a.KnowledgeCheck.Operation,
                a.KnowledgeCheck.Price,a.KnowledgeCheck.Route,a.KnowledgeCheck.VerifiedBaseCost,ReferencesHash=Hash(JsonSerializer.Serialize(a.KnowledgeCheck.Sources)),
                MessagesHash=Hash(JsonSerializer.Serialize(a.KnowledgeCheck.Messages)),a.KnowledgeCheck.VerificationEvidence}})}));
    public PlanSnapshotPayload Capture(AiItineraryResponse plan,string stage,Guid? parent,ModelRankingTrace? model=null,PlannerKnowledgeSelection? selection=null)
    {
        var input=Json(plan.PlanningInput??new AiItineraryRequest());var activities=Activities(plan);selection??=plan.KnowledgeSelection;
        var selectedIds=plan.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit" && d.PlaceId?.StartsWith("catalog:")==true)
            .Select(d=>int.TryParse(d.PlaceId![8..],out var id)?id:0).Where(id=>id>0).Distinct().ToArray();
        // Keep identifiers/hashes, never source excerpts, control drafts or historical source URLs.
        JsonElement? candidates=selection==null?null:Json(new{selection.Version,selection.Status,selection.CandidateHash,selection.RetrievedAt,
            selection.SelectionMethod,SelectedCatalogIds=selectedIds,Candidates=selection.Candidates.Select(c=>new{
                c.CatalogId,c.LocationId,c.EntityId,c.Revision,c.Name,c.Kind,c.Cluster,c.HasCoordinates,c.IdentityRisk,c.OperationRisk,c.ModelEligible,c.Score,c.Reasons,
                c.CandidateRank,c.ModelRank,c.Decision,c.DecisionReason,c.SchedulerSteps,
                Evidence=c.Evidence.Select(e=>new{e.AssertionId,e.Predicate,e.EvidenceId,e.DocumentVersionId,e.ContentHash,e.PolicyVersion,e.ModelAllowed})})});
        return new(Version,Guid.NewGuid(),stage,parent,Now,input,Hash(input.GetRawText()),TripEstimateService.ScheduleKey(plan),Hash(activities.GetRawText()),activities,
            candidates,model,plan.Estimation==null?null:Json(plan.Estimation),plan.KnowledgeCheck==null?null:Json(plan.KnowledgeCheck),
            (selection?.Candidates.Where(c=>selectedIds.Contains(c.CatalogId)==false).Select(c=>$"candidate:{c.CatalogId}:"+
                (c.OperationRisk?"held_operation_caution":c.IdentityRisk?"lower_identity_confidence":"not_selected_by_rank_or_constraints"))??[])
                .Concat(plan.Warnings).ToArray(),
            ["Metadata and hashes only for candidate identity evidence; raw source content is not archived.",
             "Verifier evidence contains only the references surfaced by the actual check; unavailable evidence stays missing, not reconstructed.",
             "Retrieval is bounded and timestamped, not a transactionally frozen version of the entire knowledge graph.",
             "Model name is configuration metadata, not an immutable model-weight digest; no exact model replay is promised.",
             "Current-versus-saved status checks timeline fields; manual note-only changes are outside that comparison."],
            Json(new { Policy = TravelPlannerAPI.KnowledgeGraph.KgApprovedPlaceFields.UsePolicy,
                Places = plan.SelectedPlaces.Where(p => p.SupplementalProofs?.Length > 0).Select(p => new { p.Role, p.CatalogId,
                    Fields = p.SupplementalProofs!.Select(f => new { f.Field, f.DecisionId, f.BatchId, f.ValidUntil, f.UsePolicy }) }),
                Activities = plan.Days.SelectMany(d => d.Destinations).Where(d => d.SupplementalProofs?.Length > 0).Select(d => new { d.PlaceId,
                    Fields = d.SupplementalProofs!.Select(f => new { f.Field, f.DecisionId, f.BatchId, f.ValidUntil, f.UsePolicy }) }) }));
    }
    public async Task ValidateReplan(AiItineraryRequest input)
    {
        if(input.ReplanFromTripId is not int id)return;
        await RequireMember(id,UserId);
        if(!CuratedDalatPlanner.Supports(input.Destination) || !await db.PlanSnapshots.AnyAsync(s=>s.ItineraryId==id && s.Stage!="generation"))
            throw new ArgumentException("Đề xuất lại có liên kết snapshot hiện hỗ trợ Đà Lạt từ chuyến đã có bản lưu mới.");
    }
    public async Task Issue(AiItineraryResponse plan,ModelRankingTrace? model,PlannerKnowledgeSelection? selection)
    {
        if(UserId<=0)throw new UnauthorizedAccessException("Cần đăng nhập để tạo biên nhận phương án.");
        Guid? parent=null;
        if(plan.PlanningInput?.ReplanFromTripId is int tripId)
        {
            await RequireMember(tripId,UserId);
            parent=await db.PlanSnapshots.AsNoTracking().Where(s=>s.ItineraryId==tripId && s.Stage!="generation")
                .OrderByDescending(s=>s.CapturedAt).Select(s=>(Guid?)s.Id).FirstOrDefaultAsync();
            if(parent==null)throw new ArgumentException("Chuyến gốc chưa có snapshot để liên kết đề xuất lại.");
        }
        var snapshot=Capture(plan,"generation",parent,model,selection);
        plan.GenerationReceipt=protector.Protect(JsonSerializer.Serialize(new PlanSnapshotEnvelope(UserId,Now.AddHours(24),snapshot)));
        plan.PlanSnapshot=new(snapshot.Id,snapshot.Version,snapshot.CapturedAt,snapshot.Stage,snapshot.InputHash,snapshot.ScheduleHash);
    }
    public PlanSnapshotPayload? Verify(string? receipt,int userId)
    {
        if(receipt==null)return null;
        if(receipt.Length is <1 or >3000000)throw new ArgumentException("Biên nhận phương án không hợp lệ.");
        PlanSnapshotEnvelope? envelope;
        try{envelope=JsonSerializer.Deserialize<PlanSnapshotEnvelope>(protector.Unprotect(receipt));}
        catch(Exception ex) when(ex is CryptographicException or JsonException or FormatException)
        {throw new ArgumentException("Biên nhận phương án không hợp lệ; hãy tạo lại lịch.");}
        if(envelope==null || envelope.OwnerId!=userId || envelope.ExpiresAt<=Now || envelope.Snapshot.Version!=Version || envelope.Snapshot.Stage!="generation")
            throw new ArgumentException("Biên nhận hết hạn hoặc không thuộc tài khoản này; hãy tạo lại lịch.");
        return envelope.Snapshot;
    }
    public void Append(int itineraryId,int actorId,PlanSnapshotPayload? generation,AiItineraryResponse plan,PlannerKnowledgeSelection? selection,string? savedScheduleHash=null)
    {
        void Add(PlanSnapshotPayload payload)
        {
            var json=JsonSerializer.Serialize(payload);db.PlanSnapshots.Add(new(){Id=payload.Id,ItineraryId=itineraryId,ActorId=actorId,Stage=payload.Stage,
                ParentId=payload.ParentId,CapturedAt=payload.CapturedAt,PayloadHash=Hash(json),PayloadJson=json});
        }
        if(generation!=null)Add(generation);
        var saved=Capture(plan,generation==null?"save_only":"save_revalidation",generation?.Id,selection:selection);
        if(savedScheduleHash!=null)saved=saved with{ScheduleHash=savedScheduleHash};
        if(generation!=null)saved=saved with{Decisions=saved.Decisions.Concat(new[]{
            generation.InputHash==saved.InputHash?"generation_input_preserved":"input_changed_since_generation",
            generation.ScheduleHash==saved.ScheduleHash?"generation_timeline_preserved":"timeline_changed_since_generation",
            generation.Candidates?.GetRawText()==saved.Candidates?.GetRawText()?"candidate_metadata_preserved":"candidate_metadata_retrieved_again"}).ToArray()};
        Add(saved);
    }
    private async Task RequireMember(int tripId,int userId)
    {
        if(userId<=0 || !await db.Itineraries.AnyAsync(t=>t.ItineraryId==tripId && (t.OwnerId==userId ||
            db.ItineraryMembers.Any(m=>m.ItineraryId==tripId && m.UserId==userId && m.Status=="Accepted"))))
            throw new UnauthorizedAccessException("Chỉ chủ chuyến và thành viên đã tham gia được xem lịch sử phương án.");
    }
    public async Task<AiItineraryRequest> ReplanInput(int tripId,int userId)
    {
        await RequireMember(tripId,userId);
        var row=await db.PlanSnapshots.AsNoTracking().Where(s=>s.ItineraryId==tripId && s.Stage!="generation")
            .OrderByDescending(s=>s.CapturedAt).FirstOrDefaultAsync()??throw new ArgumentException("Chuyến này chưa có bản lưu mới để đề xuất lại.");
        if(Hash(row.PayloadJson)!=row.PayloadHash)throw new InvalidDataException("Snapshot integrity check failed.");
        var payload=JsonSerializer.Deserialize<PlanSnapshotPayload>(row.PayloadJson)!;
        var input=payload.Input.Deserialize<AiItineraryRequest>()??throw new ArgumentException("Bản lưu chưa có đầu vào lập lịch.");
        if(!CuratedDalatPlanner.Supports(input.Destination))throw new ArgumentException("Đề xuất lại từ lịch sử hiện hỗ trợ Đà Lạt.");
        input.ProvinceCode = await db.Itineraries.AsNoTracking().Where(t => t.ItineraryId == tripId)
            .Select(t => t.ProvinceCode).SingleAsync();
        if (!TripProvinces.IsValid(input.ProvinceCode))
            throw new ArgumentException("Hãy bổ sung tỉnh/thành phố của chuyến trước khi đề xuất phương án khác.");
        input.ReplanFromTripId=tripId;return input;
    }
    public async Task<object> Read(int tripId,int userId)
    {
        await RequireMember(tripId,userId);
        var trip=await db.Itineraries.AsNoTracking().Include(t=>t.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location)
            .SingleAsync(t=>t.ItineraryId==tripId);
        var currentKey=TripEstimateService.SavedScheduleKey(trip);
        var rows=await db.PlanSnapshots.AsNoTracking().Where(s=>s.ItineraryId==tripId).OrderBy(s=>s.CapturedAt).Take(101).ToArrayAsync();
        if(rows.Length>100)throw new InvalidOperationException("Vượt giới hạn lịch sử phương án.");
        var payloads=rows.ToDictionary(row=>row.Id,row=>{
            if(Hash(row.PayloadJson)!=row.PayloadHash)throw new InvalidDataException("Snapshot integrity check failed.");
            return JsonSerializer.Deserialize<PlanSnapshotPayload>(row.PayloadJson)!;
        });
        var catalogIds=payloads.Values.Where(p=>p.Candidates.HasValue).SelectMany(p=>p.Candidates!.Value.GetProperty("Candidates").EnumerateArray())
            .Select(c=>c.GetProperty("CatalogId").GetInt32()).Distinct().ToArray();
        if(catalogIds.Length>1000)throw new InvalidOperationException("Vượt phạm vi đối chiếu tên danh mục lịch sử.");
        // Resolve current public catalog labels, never expose retained historical source labels.
        var currentNames=await db.LocationCatalogEntries.AsNoTracking().Where(c=>catalogIds.Contains(c.Id) && c.IsActive && c.Status=="approved")
            .Select(c=>new{c.Id,c.Location.Name}).ToDictionaryAsync(c=>c.Id,c=>c.Name);
        return rows.Select(row=>
        {
            var p=payloads[row.Id];
            var candidateDecisions=p.Candidates.HasValue && p.Candidates.Value.TryGetProperty("Candidates",out var candidateRows)
                ? candidateRows.EnumerateArray().Select(c=>new{
                    CatalogId=c.GetProperty("CatalogId").GetInt32(),
                    CurrentName=currentNames.GetValueOrDefault(c.GetProperty("CatalogId").GetInt32()),
                    Decision=c.TryGetProperty("Decision",out var decision) && decision.ValueKind==JsonValueKind.String?decision.GetString():null,
                    ModelRank=c.TryGetProperty("ModelRank",out var rank) && rank.ValueKind==JsonValueKind.Number?(int?)rank.GetInt32():null,
                    CandidateRank=c.TryGetProperty("CandidateRank",out var position) && position.ValueKind==JsonValueKind.Number?(int?)position.GetInt32():null,
                    SchedulerSteps=c.TryGetProperty("SchedulerSteps",out var steps) && steps.ValueKind==JsonValueKind.Array?
                        (JsonSerializer.Deserialize<PlannerDecisionStep[]>(steps.GetRawText())??[]).Take(48).ToArray():[]
                }).ToArray():[];
            return new{row.Id,row.Stage,row.ParentId,row.CapturedAt,row.PayloadHash,p.Version,p.InputHash,p.ScheduleHash,
                TimelineStatus=p.ScheduleHash==currentKey?"current":"changed",p.Model,
                CandidateCount=p.Candidates?.GetProperty("Candidates").GetArrayLength()??0,CandidateDecisions=candidateDecisions,
                Days=p.Activities.GetArrayLength(),p.Decisions,p.Limitations};
        }).ToArray();
    }
}
