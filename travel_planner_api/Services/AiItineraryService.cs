using System;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public class AiItineraryService : IAiItineraryService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly GeminiService _geminiService;
        private readonly AutomaticDalatRoutes? _routes;
        private readonly TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation? _knowledge;
        private readonly TravelPlannerAPI.KnowledgeGraph.KgPlannerCandidates? _candidates;
        private readonly PlanSnapshotService? _snapshots;
        private readonly TravelPlannerAPI.KnowledgeGraph.KgTravelProfiles? _profiles;
        private readonly TravelPlannerAPI.KnowledgeGraph.KgApprovedPlaceFields? _supplements;
        private readonly AiPlaceCandidates? _placeCandidates;
        private readonly AiCandidateChangeService? _candidateChanges;

        public AiItineraryService(TravelPlannerDbContext context, GeminiService geminiService, AutomaticDalatRoutes? routes = null, TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation? knowledge = null,
            TravelPlannerAPI.KnowledgeGraph.KgPlannerCandidates? candidates=null,PlanSnapshotService? snapshots=null,TravelPlannerAPI.KnowledgeGraph.KgTravelProfiles? profiles=null,TravelPlannerAPI.KnowledgeGraph.KgApprovedPlaceFields? supplements=null,AiPlaceCandidates? placeCandidates=null,AiCandidateChangeService? candidateChanges=null)
        {
            _context = context;
            _geminiService = geminiService;
            _routes = routes;
            _knowledge = knowledge;
            _candidates = candidates;
            _snapshots = snapshots;
            _profiles = profiles;
            _supplements = supplements;
            _placeCandidates = placeCandidates;
            _candidateChanges = candidateChanges;
        }

        public async Task<AiItineraryResponse?> GenerateItineraryAsync(AiItineraryRequest request)
        {
            var result = await GenerateCoreAsync(request);
            if (result != null) await new AiPlaceQuality(_context).Apply(request.Destination, result);
            if(result!=null && !CuratedDalatPlanner.Supports(request.Destination)) {
                // Only IDs from the server's exact name/address match; never a fuzzy model/provider choice.
                foreach(var item in result.Days.SelectMany(d=>d.Destinations))
                    if(item.PlaceValidation is {Status:"catalog_matched",CatalogId:{ } id})item.PlaceId="catalog:"+id;
                await new PlannerPlaceBinding(_context,_supplements).Apply(request,result);
                await new AiPlaceQuality(_context).Apply(request.Destination,result);
                await ApprovedActivityContent.Apply(_context,result);
            }
            if (result != null && _placeCandidates != null) await _placeCandidates.Apply(request,result);
            if(result!=null && !CuratedDalatPlanner.Supports(request.Destination)) {
                foreach(var day in result.Days)foreach(var item in day.Destinations.Where(d=>d.PlaceValidation?.CatalogId is int id && result.SelectionHeldCatalogIds.Contains(id)).ToArray()) {
                    day.Destinations.Remove(item);
                    result.UnscheduledSuggestions.Add(new(day.DayNumber,item,"Hồ sơ đang bị giữ lại hoặc thiếu dữ liệu chọn điểm; chưa đưa vào lịch tự động."));
                }
                AiGeneratedScheduleQuality.SeparateUnverified(result);
                await new AiPlaceQuality(_context).Apply(request.Destination,result);
                await new NhaTrangEstimateService(_context).Apply(request,result);
            }
            return result;
        }

        private async Task<AiItineraryResponse?> GenerateCoreAsync(AiItineraryRequest request)
        {
            TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation.ValidateInput(request);
            if(_snapshots!=null)await _snapshots.ValidateReplan(request);
            var binding = new PlannerPlaceBinding(_context, _supplements);
            await binding.ResolveInput(request);
            foreach (var id in new[] { request.AccommodationGooglePlaceId, request.ArrivalGooglePlaceId, request.DepartureGooglePlaceId })
                if (!string.IsNullOrEmpty(id) && !GooglePlacesService.ValidId(id)) throw new ArgumentException("Mã địa điểm Google không hợp lệ.");
            if (CuratedDalatPlanner.Supports(request.Destination))
            {
                CuratedDalatPlanner.Plan(request); // Validate before database/external calls.
                var approved = await DalatPlannerCatalog.Load(_context, _supplements);
                var places = DalatPlannerCatalog.Located(approved);
                var selection=_candidates==null?null:await _candidates.Retrieve(request);
                var identityRisks=selection!=null?(selection.Status=="available"?selection.Candidates.Where(c=>c.IdentityRisk).Select(c=>c.CatalogId).ToHashSet():null):
                    _knowledge==null?null:await _knowledge.CandidateIdentityRisks(approved.Select(p=>p.Id).ToArray());
                var riskNames=approved.Where(p=>identityRisks?.Contains(p.Id)==true).Select(p=>p.Name).ToArray();
                var operationRisks=selection!=null?(selection.Status=="available"?selection.Candidates.Where(c=>c.OperationRisk).Select(c=>c.CatalogId).ToHashSet():null):
                    _knowledge==null?null:await _knowledge.CandidateOperationRisks(approved.Select(p=>p.Id).ToArray());
                var operationNames=approved.Where(p=>operationRisks?.Contains(p.Id)==true).Select(p=>p.Name).ToArray();
                var priority=selection?.Candidates.ToArray();var method="deterministic";
                if(priority!=null)
                {
                    var ordered=await _geminiService.RankKnowledgeCandidatesAsync(request.Preferences,priority);
                    if(ordered!=null)
                    {
                        var reordered=ordered.Select(id=>priority.Single(c=>c.CatalogId==id)).ToArray();var cursor=0;
                        priority=priority.Select(c=>ordered.Contains(c.CatalogId)?reordered[cursor++]:c).ToArray();
                        method=_geminiService.LastRankingTrace?.Provider=="OpenRouter"?"openrouter_bounded_rerank":"ollama_bounded_rerank";
                    }
                    else selection=selection! with {Notes=selection.Notes.Append("Sử dụng xếp hạng theo quy tắc khi mô hình chưa trả kết quả hợp lệ.").ToArray()};
                    selection=selection! with {Candidates=priority};
                    riskNames=riskNames.Concat(priority.Where(c=>c.IdentityRisk).Select(c=>c.Name)).Distinct().ToArray();
                }
                var experienceProfiles=_profiles==null?null:await _profiles.ForPlanning(approved.Select(p=>p.Id).ToArray());
                var routing=_knowledge!=null || _routes==null?null:await _routes.Prepare(request);
                AiItineraryResponse? recoveryAnchors=null;
                async Task<AiItineraryResponse> BuildPlan(IReadOnlyCollection<string>? excluded=null)
                {
                    var generated=WithGoogleReferences(CuratedDalatPlanner.Plan(request,routing,places,riskNames,priority?.Select(c=>c.Name).ToArray(),operationNames,experienceProfiles:experienceProfiles,estimateExcludedNames:excluded),request)!;
                    await binding.Apply(request,generated,generatedByCuratedPlanner:true);
                    if(_knowledge!=null)generated=await _knowledge.Apply(request,generated);
                    if(excluded!=null && recoveryAnchors!=null)PlannerRecovery.RestoreAnchors(recoveryAnchors,generated);
                    await new TripEstimateService(_context).Apply(request,generated,allowVerifiedPrices:_knowledge!=null,preserveFixedMeals:excluded!=null);
                    return generated;
                }
                var plan=await BuildPlan();
                recoveryAnchors=plan;
                plan=await PlannerRecovery.Improve(request,plan,names=>BuildPlan(names));
                if(_knowledge!=null && operationRisks==null) plan.Warnings.Add("Chưa đọc được cảnh báo hoạt động KG; chưa đánh giá được tình trạng tiếp đón khi chọn địa điểm.");
                if(_knowledge!=null && identityRisks==null) plan.Warnings.Add("Chưa đọc được cảnh báo chi nhánh KG; chưa đánh giá mức độ mâu thuẫn khi chọn địa điểm.");
                if(selection!=null)plan.KnowledgeSelection=TravelPlannerAPI.KnowledgeGraph.KgPlannerCandidates.Explain(selection,plan,method,_geminiService.LastRankingTrace?.ReturnedIds);
                plan.RetrievedCatalogIds = selection?.Candidates.Select(c => c.CatalogId).ToArray() ?? [];
                if(_snapshots!=null)await _snapshots.Issue(plan,_geminiService.LastRankingTrace,plan.KnowledgeSelection);
                return plan;
            }
            // Bounded retrieval: do not send descriptions (may contain AI-generated claims),
            // private trips, user profiles or reviews to the model.
            var destination = request.Destination.Trim();
            var destinationKey = LocationCatalogService.Key(destination);
            var locations = await _context.LocationCatalogEntries.AsNoTracking()
                .Where(e => e.Status == "approved" && e.IsActive && e.VerificationScope=="name_address" && e.CityKey == destinationKey)
                .OrderBy(e => e.LocationId)
                .Select(e => new { e.Id, e.Location.Name, e.Location.Address,e.SeedKey,e.SourceUrl,e.Kind,e.Location.Latitude,e.Location.Longitude,e.SuggestedMinutes })
                .Take(12).ToListAsync();
            var poolIds=locations.Select(p=>p.Id).ToArray();
            var identityHolds=_knowledge==null?new HashSet<int>():await _knowledge.CandidateIdentityRisks(poolIds);
            var operationHolds=_knowledge==null?new HashSet<int>():await _knowledge.CandidateOperationRisks(poolIds);
            var choices=locations.Select(p=>new ModelCatalogChoice("catalog:"+p.Id,p.Name,p.Address??"",
                ApprovedActivityContent.Resolve(p.SeedKey,p.Name,p.Address??"",p.SourceUrl),p.Kind,
                new(destinationKey,p.Kind,p.Name,p.Address??"",p.Latitude,p.Longitude,p.SuggestedMinutes,
                    IdentityRisk:identityHolds?.Contains(p.Id)==true,OperationRisk:operationHolds?.Contains(p.Id)==true,
                    RiskStatusAvailable:identityHolds!=null && operationHolds!=null))).ToArray();
            var allowedChoices=choices.Where(c=>PlannerPlaceSelection.HoldReason(c,destinationKey,request.Preferences)==null).ToArray();
            var context = allowedChoices.Length == 0 ? null : System.Text.Json.JsonSerializer.Serialize(allowedChoices);
            AiItineraryResponse? modelPlan;
            try {modelPlan=await _geminiService.GenerateItineraryAsync(request,context,allowedChoices);}
            catch(System.Net.Http.HttpRequestException) when(NhaTrangBalancedSchedule.CanBuildWithoutModel(request,allowedChoices)) {
                modelPlan=new(){Days=Enumerable.Range(1,request.NumberOfDays).Select(n=>new AiItineraryDay{DayNumber=n}).ToList(),
                    Warnings=["Chưa có thứ tự địa điểm từ AI đủ điều kiện. Dùng bộ chọn điểm theo quy tắc trên danh mục đã duyệt; không coi đây là kết quả AI đã hợp lệ."]};
            }
            var generated=WithGoogleReferences(modelPlan,request);
            if(generated!=null)NhaTrangBalancedSchedule.Apply(request,generated,choices);
            if(generated!=null)foreach(var row in locations.Where(p=>!allowedChoices.Any(c=>c.PlaceId=="catalog:"+p.Id)))generated.SelectionHeldCatalogIds.Add(row.Id);
            if(generated!=null && allowedChoices.Length<choices.Length)generated.Warnings.Add("Một số hồ sơ bị giữ lại do mâu thuẫn, thiếu tọa độ hoặc chưa đọc được trạng thái rủi ro; không gửi các hồ sơ này làm ứng viên cho AI.");
            if (generated != null) await binding.Apply(request, generated);
            return generated==null || _knowledge==null?generated:await _knowledge.Apply(request,generated);
        }

        private static AiItineraryResponse? WithGoogleReferences(AiItineraryResponse? response, AiItineraryRequest request)
        {
            if (response == null) return null;
            response.GooglePlaceReferences = new();
            foreach (var (role, id) in new[] { ("Nơi lưu trú", request.AccommodationGooglePlaceId), ("Nơi đến", request.ArrivalGooglePlaceId), ("Nơi khởi hành về", request.DepartureGooglePlaceId) })
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (!GooglePlacesService.ValidId(id)) throw new ArgumentException("Mã địa điểm Google không hợp lệ.");
                var url = GooglePlacesService.MapsLink(id);
                response.GooglePlaceReferences.Add(new(role, id, url));
                var first = response.Days.SelectMany(d => d.Destinations).FirstOrDefault();
                if (first != null) first.Notes += $"\n{role} do người dùng chọn trên Google Maps: {url}. Chặng liên quan chưa được tính tuyến tự động.";
            }
            return response;
        }

        public async Task<object> SaveGeneratedItineraryAsync(AiSaveRequest request, int currentUserId)
        {
            if (request.SaveRequestId == Guid.Empty) throw new ArgumentException("Mã lưu không hợp lệ.");
            if (!request.SaveRequestId.HasValue) return await SaveCoreAsync(request, currentUserId, null);
            if (currentUserId <= 0 || !await _context.Users.AnyAsync(u => u.UserId == currentUserId))
                throw new UnauthorizedAccessException("Không tìm thấy tài khoản đăng nhập.");
            var id = request.SaveRequestId.Value;
            // Hash before validation enriches/mutates the supplied result. OwnerId is not trusted or hashed.
            var hash = AiSaveIdempotency.Hash(request);
            var gate = AiSaveIdempotency.Gate(currentUserId, id);
            await gate.WaitAsync();
            try
            {
                var replay = await AiSaveIdempotency.Replay(_context, currentUserId, id, hash);
                if (replay != null) return replay;
                try
                {
                    return await SaveCoreAsync(request, currentUserId, new AiSaveOperation {
                        UserId = currentUserId, RequestId = id, RequestHash = hash, CreatedAt = DateTimeOffset.UtcNow
                    });
                }
                catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && sql.Number is 2601 or 2627)
                {
                    // Another API instance committed this key. SaveCore rolled back its transaction.
                    _context.ChangeTracker.Clear();
                    var committed = await AiSaveIdempotency.Replay(_context, currentUserId, id, hash);
                    if (committed != null) return committed;
                    throw;
                }
            }
            finally { gate.Release(); }
        }

        private async Task<object> SaveCoreAsync(AiSaveRequest request, int currentUserId, AiSaveOperation? operation)
        {
            ValidateGeneratedData(request);
            var provinceCode = request.GeneratedData.PlanningInput?.ProvinceCode;
            if (!TripProvinces.IsValid(provinceCode))
                throw new ArgumentException("Vui lòng chọn tỉnh/thành phố và tạo lại lịch trình trước khi lưu.");
            if(AiGeneratedScheduleQuality.NeedsPlaceReview(request.GeneratedData!))
                throw new ArgumentException("Chưa đủ địa điểm để hoàn tất lịch; cần bổ sung danh mục và tạo lại trước khi lưu.");
            request.GeneratedData.SchedulerObservations.Clear();
            foreach(var item in request.GeneratedData.Days.SelectMany(d=>d.Destinations)) item.PlaceCandidates=null;
            if (currentUserId <= 0 || !await _context.Users.AnyAsync(u => u.UserId == currentUserId))
                throw new UnauthorizedAccessException("Không tìm thấy tài khoản đăng nhập.");
            var generationSnapshot=_snapshots?.Verify(request.GeneratedData.GenerationReceipt,currentUserId);
            if(generationSnapshot!=null && request.GeneratedData.PlanningInput==null)
                throw new ArgumentException("Phương án có biên nhận cần giữ dữ liệu đầu vào để kiểm tra lại khi lưu.");
            var originalReplan=generationSnapshot?.Input.Deserialize<AiItineraryRequest>()?.ReplanFromTripId;
            if(request.GeneratedData.PlanningInput?.ReplanFromTripId!=originalReplan)
                throw new ArgumentException("Liên kết chuyến gốc đã thay đổi; hãy tạo lại phương án.");
            if(originalReplan.HasValue && _snapshots!=null)await _snapshots.ValidateReplan(request.GeneratedData.PlanningInput!);
            if(generationSnapshot!=null && await _context.PlanSnapshots.AnyAsync(s=>s.Id==generationSnapshot.Id))
                throw new ArgumentException("Phương án này đã được lưu; hãy mở chuyến đã lưu hoặc tạo phương án mới.");
            if (request.GeneratedData.PlanningInput is { } savedInput)
            {
                savedInput.StartDate = DateOnly.FromDateTime(request.StartDate ?? DateTime.UtcNow);
                savedInput.NumberOfDays = request.GeneratedData.Days.Count;
                TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation.ValidateInput(savedInput);
            }
            foreach(var item in request.GeneratedData.Days.SelectMany(d=>d.Destinations))_candidateChanges?.ValidateForSave(item,currentUserId);
            await new PlannerPlaceBinding(_context, _supplements).Apply(request.GeneratedData.PlanningInput, request.GeneratedData);
            foreach(var item in request.GeneratedData.Days.SelectMany(d=>d.Destinations))_candidateChanges?.ValidateForSave(item,currentUserId,true);
            await new AiPlaceQuality(_context).Apply(request.GeneratedData.PlanningInput?.Destination, request.GeneratedData);
            if (request.GeneratedData.PlaceValidation?.Conflicts > 0)
                throw new ArgumentException("Có địa điểm mâu thuẫn với tỉnh/thành của chuyến đi. Hãy sửa hoặc bỏ địa điểm trước khi lưu.");
            if(request.GeneratedData.PlanningInput is {} regionalInput && !CuratedDalatPlanner.Supports(regionalInput.Destination)) {
                var selectedIds=request.GeneratedData.Days.SelectMany(d=>d.Destinations).Where(d=>d.PlaceValidation?.CatalogId!=null).Select(d=>d.PlaceValidation!.CatalogId!.Value).Distinct().ToArray();
                if(LocationCatalogService.Key(regionalInput.Destination)=="nhatrang") {
                    var currentPoints=await _context.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Where(e=>selectedIds.Contains(e.Id) && e.Kind=="attraction").ToArrayAsync();
                    if(currentPoints.Any(e=>!PlannerPlaceSelection.Located(new(e.CityKey,e.Kind,e.Location.Name,e.Location.Address??"",e.Location.Latitude,e.Location.Longitude))))
                        throw new ArgumentException("Địa điểm tham quan hiện thiếu tọa độ hợp lệ; cần bổ sung dữ liệu hoặc tạo lại lịch trước khi lưu.");
                }
                if(_knowledge!=null && selectedIds.Length>0) {
                    var identity=await _knowledge.CandidateIdentityRisks(selectedIds);var operationRisks=await _knowledge.CandidateOperationRisks(selectedIds);
                    if(identity==null || operationRisks==null)throw new ArgumentException("Chưa đọc được trạng thái mâu thuẫn/hoạt động hiện tại; hãy thử kiểm tra lại trước khi lưu.");
                    if(selectedIds.Any(id=>identity.Contains(id)||operationRisks.Contains(id)))throw new ArgumentException("Địa điểm hiện có cảnh báo mâu thuẫn hoặc hoạt động; cần đối chiếu hoặc tạo lại lịch trước khi lưu.");
                }
            }
            if(_knowledge!=null && request.GeneratedData.PlanningInput is {} planning)
            {
                var validated=await _knowledge.Apply(planning,request.GeneratedData);
                if(validated.KnowledgeCheck?.RemovedActivities>0) throw new ArgumentException("Dữ liệu KG hiện không còn phù hợp lịch này. Hãy tạo lại lịch trước khi lưu.");
            }
            request.GeneratedData.Estimation = null;
            request.GeneratedData.KnowledgeSelection = null; // Client explanations/provenance are never trusted.
            if (request.GeneratedData.PlanningInput is { } estimateInput)
                await new TripEstimateService(_context).Apply(estimateInput, request.GeneratedData, allowVerifiedPrices: _knowledge != null, saving: true);
            PlannerKnowledgeSelection? snapshotSelection=null;
            if(_candidates!=null && request.GeneratedData.PlanningInput is {} candidateInput && CuratedDalatPlanner.Supports(candidateInput.Destination))
            {
                snapshotSelection=await _candidates.Retrieve(candidateInput);
                request.GeneratedData.KnowledgeSelection=TravelPlannerAPI.KnowledgeGraph.KgPlannerCandidates.Explain(
                    snapshotSelection,request.GeneratedData,"server_revalidated");
                snapshotSelection=request.GeneratedData.KnowledgeSelection;
            }
            var strategy = _context.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                if (operation != null)
                {
                    // Covers an ambiguous commit followed by an EF execution-strategy retry.
                    var replay = await AiSaveIdempotency.Replay(_context, currentUserId, operation.RequestId, operation.RequestHash);
                    if (replay != null) return replay;
                }
                using var transaction = await _context.Database.BeginTransactionAsync();
                try
                {
                    if (operation != null)
                    {
                        operation.ItineraryId = null;
                        _context.AiSaveOperations.Add(operation);
                        await _context.SaveChangesAsync();
                    }
                    var itinerary = new Itinerary
                    {
                        Title = string.IsNullOrEmpty(request.GeneratedData!.Title) ? "AI Generated Trip" : request.GeneratedData.Title,
                        ProvinceCode = provinceCode,
                        OwnerId = currentUserId,
                        StartDate = request.StartDate.HasValue ? DateOnly.FromDateTime(request.StartDate.Value) : DateOnly.FromDateTime(DateTime.UtcNow),
                        EndDate = request.StartDate.HasValue
                            ? DateOnly.FromDateTime(request.StartDate.Value.AddDays(request.GeneratedData.Days.Count - 1))
                            : DateOnly.FromDateTime(DateTime.UtcNow.AddDays(request.GeneratedData.Days.Count - 1)),
                        CreatedAt = DateTime.UtcNow,
                        TotalFund = 0,
                        IsPublic = false
                    };
                    if (request.GeneratedData.PlanningInput is { } input)
                        itinerary.AiPlanningInputJson = System.Text.Json.JsonSerializer.Serialize(
                            new AiPlanningContext(input, request.GeneratedData.SelectedPlaces, request.GeneratedData.Estimation,request.GeneratedData.KnowledgeSelection));

                    _context.Itineraries.Add(itinerary);
                    await _context.SaveChangesAsync();

                    _context.ItineraryMembers.Add(new ItineraryMember
                    {
                        ItineraryId = itinerary.ItineraryId, UserId = currentUserId,
                        Role = "Owner", Status = "Accepted", JoinedAt = DateTime.UtcNow
                });

                foreach (var dayData in request.GeneratedData.Days)
                {
                    var day = new ItineraryDay
                    {
                        ItineraryId = itinerary.ItineraryId,
                        DayNumber = dayData.DayNumber,
                        Date = itinerary.StartDate.Value.AddDays(dayData.DayNumber - 1)
                    };
                    _context.ItineraryDays.Add(day);
                    await _context.SaveChangesAsync();

                    int visitOrder = 1;
                    foreach (var destData in dayData.Destinations)
                    {
                        // Resolve canonical IDs before saving; a same-name branch is not interchangeable.
                        var location = destData.LocationId.HasValue
                            ? await _context.Locations.SingleAsync(l => l.LocationId == destData.LocationId.Value)
                            : null;
                        if (location == null)
                        {
                            location = new Location
                            {
                                Name = destData.LocationName,
                                Address = destData.Address,
                                Latitude = destData.Latitude,
                                Longitude = destData.Longitude,
                                CreatedAt = DateTime.UtcNow,
                                Description = destData.Notes
                            };
                            _context.Locations.Add(location);
                            await _context.SaveChangesAsync();
                        }

                        TimeOnly? arrivalTime = null;
                        if (TimeOnly.TryParse(destData.ExpectedArrivalTime, out var parsedTime))
                        {
                            arrivalTime = parsedTime;
                        }

                        var destination = new ItineraryDestination
                        {
                            DayId = day.DayId,
                            LocationId = location.LocationId,
                            VisitOrder = visitOrder++,
                            ExpectedArrivalTime = arrivalTime,
                            DurationMinutes = destData.DurationMinutes,
                            ActivityType = destData.ActivityType ?? "visit",
                            OpeningHoursStatus = destData.ActivityType is null or "visit"
                                ? (_knowledge != null && request.GeneratedData.PlanningInput != null
                                    ? destData.KnowledgeCheck?.Hours ?? "unknown" : "unknown") : null,
                            Notes = destData.Notes +
                                (!string.IsNullOrWhiteSpace(destData.UserNote)
                                    ? "\nLưu ý của bạn: " + string.Join(" ", destData.UserNote.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : "") +
                                (destData.PlaceValidation is {} placeCheck ? "\nĐối chiếu địa điểm: " + (placeCheck.Status == "catalog_matched" ? "Khớp tên và địa chỉ trong danh mục. " : "Chưa xác minh. ") + string.Join(" ",placeCheck.Reasons) : "") +
                                (_knowledge!=null && request.GeneratedData.PlanningInput!=null ? "\nKiểm tra KG khi lưu: " + TravelPlannerAPI.KnowledgeGraph.KgPlannerValidation.SavedNote(destData.KnowledgeCheck) : "") +
                                (!string.IsNullOrWhiteSpace(destData.Condition) ? $"\nĐiều kiện thực hiện: {destData.Condition}" : "") +
                                (!string.IsNullOrWhiteSpace(destData.AlternativeSuggestion) ? $"\nGợi ý tùy chọn: {destData.AlternativeSuggestion}" : "") +
                                (destData.SourceUrl != null ? $"\nNguồn địa danh: {destData.SourceUrl}" : "") +
                                (destData.CostEstimation == null ? request.GeneratedData.Estimation != null
                                    ? "\nGiá áp dụng: chưa xác định; xem khoảng dự trù riêng của chuyến đi." : "\nChi phí hoạt động: chưa có dữ liệu giá." : "") +
                                (visitOrder == 2 && dayData.TransportEstimate.HasValue
                                    ? $"\nDi chuyển ngày {dayData.DayNumber}: {dayData.TransportEstimate.Value.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"))}đ (dự trù riêng, không nằm trong chi phí bữa ăn). {dayData.TransportNote}" : ""),
                            CostEstimation = destData.CostEstimation
                        };
                        _context.ItineraryDestinations.Add(destination);
                    }
                }

                await _context.SaveChangesAsync();
                if(_snapshots!=null)
                {
                    var stored=await _context.Itineraries.Include(t=>t.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location)
                        .SingleAsync(t=>t.ItineraryId==itinerary.ItineraryId);
                    _snapshots.Append(itinerary.ItineraryId,currentUserId,generationSnapshot,request.GeneratedData,
                        snapshotSelection==null?null:snapshotSelection with{SelectionMethod="server_revalidated"},TripEstimateService.SavedScheduleKey(stored));
                    await _context.SaveChangesAsync();
                }
                if (operation != null)
                {
                    operation.ItineraryId = itinerary.ItineraryId;
                    await _context.SaveChangesAsync();
                }
                await transaction.CommitAsync();

                return (object)new { ItineraryId = itinerary.ItineraryId, Message = "Saved successfully" };
            }
            catch (Exception)
            {
                try { await transaction.RollbackAsync(); } catch { /* Keep the original commit/connection error for EF retries. */ }
                _context.ChangeTracker.Clear();
                throw;
            }
            });
        }

        internal static void ValidateGeneratedData(AiSaveRequest request)
        {
            var days = request.GeneratedData?.Days;
            if (days == null || days.Count == 0 || days.Count > 30)
                throw new ArgumentException("Lịch trình phải có từ 1 đến 30 ngày.");
            if ((request.GeneratedData!.Title?.Length ?? 0) > 200)
                throw new ArgumentException("Tên lịch trình quá dài.");
            var start = request.StartDate ?? DateTime.UtcNow;
            if (start.Date > DateTime.MaxValue.Date.AddDays(-(days.Count - 1)))
                throw new ArgumentException("Ngày bắt đầu không hợp lệ.");
            for (var index = 0; index < days.Count; index++)
            {
                var day = days[index];
                if (day?.TransportEstimate < 0) throw new ArgumentException("Dự trù di chuyển không được âm.");
                if (day == null || day.DayNumber != index + 1 || day.Destinations == null || day.Destinations.Count > 50)
                    throw new ArgumentException("Ngày lịch trình phải liên tiếp và có tối đa 50 điểm đến.");
                foreach (var destination in day.Destinations)
                {
                    if (destination == null || string.IsNullOrWhiteSpace(destination.LocationName) ||
                        destination.LocationName.Length > 200 || (destination.Address?.Length ?? 0) > 500 ||
                        destination.CostEstimation < 0 ||
                        destination.DurationMinutes is < 1 or > 1440 || destination.ActivityType?.Length > 32 ||
                        (!string.IsNullOrWhiteSpace(destination.ExpectedArrivalTime) &&
                         !TimeOnly.TryParseExact(destination.ExpectedArrivalTime, "HH:mm", out _)))
                        throw new ArgumentException("Thông tin điểm đến hoặc giờ đến không hợp lệ.");
                    if (destination.Latitude.HasValue != destination.Longitude.HasValue ||
                        destination.Latitude.HasValue && (!double.IsFinite(destination.Latitude.Value) || Math.Abs(destination.Latitude.Value) > 90) ||
                        destination.Longitude.HasValue && (!double.IsFinite(destination.Longitude.Value) || Math.Abs(destination.Longitude.Value) > 180))
                        throw new ArgumentException("Tọa độ điểm đến không hợp lệ.");
                }
            }
        }
    }
}
