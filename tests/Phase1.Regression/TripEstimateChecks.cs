using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class TripEstimateChecks
{
    public static async Task Run(string? fixturePath = null)
    {
        var leg = TripEstimateService.EstimateLeg("A",0,0,"B",0,.1,"taxi",1,180);
        Check(Math.Abs(leg.StraightKm!.Value-11.1195)<.001 && leg.LowerMinutes==27 && leg.UpperMinutes==123 && leg.BufferMinutes==10,
            "known geographic distance, speed interval and buffer computed independently");
        Check(leg.Timing=="fits_assumptions" && leg.SpareMinutes==47,"upper time plus buffer allocated once");
        var fleet=TripEstimateService.EstimateLeg("A",0,0,"B",0,.1,"taxi",5,120);
        Check(fleet.Cost!.Lower>leg.Cost!.Lower*1.99m && fleet.Assumption.Contains("2 xe"),"taxi cost uses vehicle count rather than charging every person a taxi");
        Check(TripEstimateService.EstimateLeg("A",null,null,"B",0,1,"taxi",1,30).Cost==null &&
            TripEstimateService.EstimateLeg("A",double.NaN,0,"B",0,1,"taxi",1,30).Status=="unknown","missing/bad coordinates do not become free zero-minute routes");
        Check(TripEstimateService.EstimateLeg("A",0,0,"B",0,10,"taxi",1,30).Status=="unknown","out-of-region distances do not produce plausible local quotes");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        db.Users.Add(new(){UserId=1,Username="estimate-fixture",Email="fixture@example.org",PasswordHash="unused"});
        void Seed(int id,string name,string kind,double lat,double lon)
        {
            db.Locations.Add(new(){LocationId=id,Name=name,Address="Synthetic address "+id,Latitude=lat,Longitude=lon});
            db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,City="Đà Lạt",CityKey="dalat",Kind=kind,Status="approved",IsActive=true,
                SourceUrl="https://example.org/estimate-fixture",Revision="synthetic",SuggestedMinutes=60});
        }
        Seed(23,"Dalat Palace Hotel","hotel",11.937626,108.440385);
        Seed(25,"Marigold Hotel Dalat","hotel",11.945856,108.439572);
        Seed(32,"Bến xe mô phỏng","transport",11.93,108.444);
        Seed(5,"Café Tùng","cafe",11.9443,108.43583);
        Seed(1,"Hồ Xuân Hương","attraction",11.94508,108.44872);
        Seed(7,"Thác Datanla","attraction",11.901177,108.448844);
        Seed(9,"Hồ Tuyền Lâm","attraction",11.89955,108.43729);
        Seed(15,"Đường hầm điêu khắc Đà Lạt","attraction",11.88257,108.411257);
        Seed(10,"Thiền viện Trúc Lâm","attraction",11.909,108.4367);
        Seed(4,"Chợ Đà Lạt","attraction",11.94352,108.43721);
        Seed(6,"Nhà thờ Domaine de Marie","attraction",11.952,108.429);
        Seed(19,"Quảng trường Lâm Viên","attraction",11.93937,108.445284);
        await db.SaveChangesAsync();
        var input=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=3,NumberOfPeople=2,
            AccommodationCatalogId=23,ArrivalCatalogId=32,DepartureCatalogId=32,ArrivalTime="09:00",DepartureTime="14:00",
            CheckInTime="14:00",CheckOutTime="11:00",CanStoreLuggage=true,NumberOfRooms=1,Budget=100000000};
        using var http=new HttpClient(); var config=new ConfigurationBuilder().Build(); var service=new AiItineraryService(db,new GeminiService(http,config));
        var originalAppointments=CuratedDalatPlanner.Plan(input).Days.SelectMany(d=>d.Destinations)
            .Where(d=>d.LocationName is "Nhận phòng" or "Trả phòng").ToDictionary(d=>d.LocationName,d=>d.ExpectedArrivalTime);
        var generated=(await service.GenerateItineraryAsync(input))!;
        var estimate=generated.Estimation!;
        var datanlaCost=estimate.Days.SelectMany(d=>d.Costs).Single(c=>c.Name=="Thác Datanla");
        Check(datanlaCost.Amount==new AiMoneyRange(160000,200000) && datanlaCost.Basis=="estimated" &&
            datanlaCost.Sources!.Contains("https://dalattourist.com.vn/dat-ve/buoc1") && datanlaCost.Assumption.Contains("Không gồm xe trượt"),
            "Datanla base admission has a sourced planning range, per-person quantity and explicit excluded add-ons, never verified status");
        Check(estimate.References.Any(r=>r.Id=="clay-old" && r.Use=="context_only") &&
            estimate.Days.SelectMany(d=>d.Costs).Where(c=>c.Name.Contains("Đường hầm")).All(c=>c.UnitPrice==new AiMoneyRange(60000,250000)),
            "undated ambiguous clay-tunnel price is retained as context rather than silently applied");
        Check(estimate.Days.Count==3 && estimate.Total.Upper>estimate.Total.Lower && estimate.Total.Lower>0,"real generation returns region estimate ranges");
        Check(estimate.TripCosts.Count==0 && estimate.BudgetScope=="excluding_accommodation" &&
            !estimate.Missing.Any(m=>m.Contains("số phòng")),"lodging excluded even when legacy room count is provided; no missing-room warning");
        Check(estimate.BudgetStatus=="partial_within" && estimate.Missing.Count>0,"partial sum never guarantees whole-trip budget");
        Check(estimate.CoreTotal!.Lower+estimate.OptionalTotal!.Lower==estimate.Total.Lower &&
            estimate.CoreTotal.Upper+estimate.OptionalTotal.Upper==estimate.Total.Upper && estimate.OptionalTotal.Upper>0,
            "core and optional amounts reconcile without treating optional spending as admission");
        Check(generated.Days.SelectMany(d=>d.Destinations).Any(d=>d.EstimateSlot=="travel" && d.ActivityType=="transfer"),
            "estimated journeys appear as timed travel activities rather than old fixed 30-minute placeholders");
        var noOverlap=true;
        foreach(var day in generated.Days)
        {
            var sorted=day.Destinations.OrderBy(d=>TimeOnly.Parse(d.ExpectedArrivalTime)).ToArray();
            for(var i=0;i+1<sorted.Length;i++) noOverlap &= TimeOnly.Parse(sorted[i].ExpectedArrivalTime).ToTimeSpan().TotalMinutes+sorted[i].DurationMinutes<=TimeOnly.Parse(sorted[i+1].ExpectedArrivalTime).ToTimeSpan().TotalMinutes;
        }
        Check(noOverlap,"normalized travel/rest rows do not overlap");
        Check(generated.Days.All(day=>day.Destinations.Where(d=>d.EstimateSlot=="spare" && d.DurationMinutes<15).All(d=>
            !estimate.Days.Single(e=>e.DayNumber==day.DayNumber).Legs.Any(l=>l.Status=="estimated" && l.WindowStart!=null && l.WindowEnd!=null &&
                TimeOnly.Parse(l.WindowStart)<=TimeOnly.Parse(d.ExpectedArrivalTime) && TimeOnly.Parse(l.WindowEnd)>=TimeOnly.Parse(d.ExpectedArrivalTime).AddMinutes(d.DurationMinutes!.Value)))),
            "short transition slack inside estimated journeys is folded into travel; unrelated fixed-logistics gaps stay separate");
        Check(estimate.Days.SelectMany(d=>d.Legs).Where(l=>l.RoundingMinutes>0).All(l=>l.RoundingMinutes>=0 && l.SpareMinutes>=0 &&
            l.WindowMinutes==l.UpperMinutes+l.BufferMinutes+l.RoundingMinutes+l.RecoveryMinutes+l.SpareMinutes),
            "rounded travel slack is allocated explicitly and not reported as unallocated rest");
        Check(estimate.Days.SelectMany(d=>d.Legs).Any(l=>l.Status=="estimated") && !estimate.Days.SelectMany(d=>d.Legs).Any(l=>l.Timing=="insufficient"),
            "estimated travel fits after bounded adjustment, without claiming verified routes");
        Check(generated.Days.SelectMany(d=>d.Destinations).Where(d=>originalAppointments.ContainsKey(d.LocationName))
            .All(d=>d.ExpectedArrivalTime==originalAppointments[d.LocationName]),"hotel appointments preserved, including early checkout already selected by planner");
        var packingSlot=generated.Days[2].Destinations.Single(d=>d.LocationName=="Thu xếp hành lý");
        var beforePacking=generated.Days[2].Destinations.Any(d=>d.ActivityType=="visit" && string.CompareOrdinal(d.ExpectedArrivalTime,packingSlot.ExpectedArrivalTime)<0);
        Check(packingSlot.DurationMinutes==30 && (!beforePacking || estimate.Days[2].Legs.Any(l=>l.To=="Dalat Palace Hotel" && l.WindowEnd==packingSlot.ExpectedArrivalTime)),
            "return to hotel ends before separate packing, or an unfit morning visit is removed");
        Check(generated.Days.SelectMany(d=>d.Destinations).All(d=>d.RouteChecked!=true),"distance estimate does not certify car access or KG route");
        var expectedTotal=estimate.Total;
        generated.Estimation!.Total=new(-999,-999);
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=generated,StartDate=new(2026,12,1)},1);
        db.ChangeTracker.Clear();
        var trip=await db.Itineraries.Include(i=>i.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location).SingleAsync();
        var saved=TripEstimateService.ReadSavedContext(trip)!;
        Check(saved.Estimation?.ScheduleStatus=="current" && saved.Estimation.Total==expectedTotal,"save recomputes forged client totals and preserves range/method/assumptions");
        if(fixturePath!=null)
        {
            var full=await new ItineraryService(db,config,new GeminiService(http,config),new WeatherService(http)).GetFullItineraryAsync(trip.ItineraryId,1);
            await File.WriteAllTextAsync(Path.ChangeExtension(fixturePath,"saved.json"),JsonSerializer.Serialize(full,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));
        }
        trip.ItineraryDays.First().ItineraryDestinations.First().DurationMinutes++;
        Check(TripEstimateService.ReadSavedContext(trip)!.Estimation!.ScheduleStatus=="outdated","manual schedule change invalidates old estimate display");
        trip.ItineraryDays.First().ItineraryDestinations.First().DurationMinutes--;
        trip.ItineraryDays.First().Date=trip.ItineraryDays.First().Date!.Value.AddDays(1);
        Check(TripEstimateService.ReadSavedContext(trip)!.Estimation!.ScheduleStatus=="outdated","moving an individual day also invalidates estimate display");
        if(fixturePath!=null) await File.WriteAllTextAsync(fixturePath,JsonSerializer.Serialize(generated,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));
        var bikeInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=1,NumberOfPeople=3,Transport="motorbike",AccommodationCatalogId=23};
        AiItineraryResponse Simple()=>new(){PlanningInput=bikeInput,Days=new(){new(){DayNumber=1,Destinations=new(){
            new(){LocationName="Ăn sáng",ActivityType="meal",ExpectedArrivalTime="07:00",DurationMinutes=60},
            new(){LocationName="Café Tùng",ActivityType="visit",LocationId=5,Latitude=11.9443,Longitude=108.43583,ExpectedArrivalTime="09:00",DurationMinutes=60,
                CostEstimation=1,KnowledgeCheck=new("valid","unknown","unknown","unknown","valid","unknown",[],VerifiedBaseCost:1)} }}}};
        var simple=Simple(); simple.SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(bikeInput);
        await new TripEstimateService(db).Apply(bikeInput,simple);
        Check(simple.Estimation!.Days[0].Costs.Single(c=>c.Category=="transport_rental").Amount==new AiMoneyRange(200000,360000),"three people rent two bikes once per day with source-calibrated range");
        Check(simple.Estimation.Days[0].Costs.Single(c=>c.Category=="cafe").Amount==new AiMoneyRange(90000,270000),"regional cafe estimate uses per-person quantity, ignores forged exact price");
        var totals=simple.Estimation.Total; await new TripEstimateService(db).Apply(bikeInput,simple);
        Check(simple.Estimation.Total==totals,"reapplying estimate does not double-count rentals, buffers or costs");
        bikeInput.Budget=totals.Lower+1; await new TripEstimateService(db).Apply(bikeInput,simple);
        Check(simple.Estimation.BudgetStatus=="partial_risk","range straddling budget reports risk rather than guaranteed fit");
        bikeInput.Budget=1; await new TripEstimateService(db).Apply(bikeInput,simple);
        Check(simple.Estimation.BudgetStatus=="partial_over","lower range over budget is reported");
        var movable=Simple(); movable.SelectedPlaces=simple.SelectedPlaces; movable.Days[0].Destinations[1].ExpectedArrivalTime="08:00";
        movable.Days[0].Destinations.Add(new(){LocationName="Nghỉ",ActivityType="rest",ExpectedArrivalTime="09:00",DurationMinutes=60});
        movable.Days[0].Destinations.Add(new(){LocationName="Trả phòng",ActivityType="logistics",ExpectedArrivalTime="11:00",DurationMinutes=30});
        await new TripEstimateService(db).Apply(bikeInput,movable);
        Check(movable.Estimation!.ShiftedVisits>0 && movable.Days[0].Destinations.Any(d=>d.ActivityType=="visit") &&
            movable.Days[0].Destinations.Single(d=>d.LocationName=="Trả phòng").ExpectedArrivalTime=="11:00","flexible rest is shortened to fit travel without moving checkout");
        var conflict=Simple(); conflict.SelectedPlaces=simple.SelectedPlaces;
        conflict.Days[0].Destinations[1].KnowledgeCheck=conflict.Days[0].Destinations[1].KnowledgeCheck! with {
            ReferenceHints=[new("identity","Synthetic branch conflict","https://example.org/identity",DateTimeOffset.UtcNow)] };
        await new TripEstimateService(db).Apply(bikeInput,conflict);
        Check(conflict.Estimation!.Days.SelectMany(d=>d.Legs).All(l=>l.Status=="unknown"),"branch conflict cannot masquerade as a located transfer");
        var priced=Simple(); priced.SelectedPlaces=simple.SelectedPlaces;
        await new TripEstimateService(db).Apply(bikeInput,priced,allowVerifiedPrices:true);
        Check(priced.Estimation!.Days[0].Costs.Single(c=>c.Category=="activity").Amount==new AiMoneyRange(1,1) &&
            priced.Estimation.Days[0].Costs.Single(c=>c.Category=="activity").Unit=="group","applicable server-verified group price wins without multiplying by people again");
        var tight=Simple(); tight.Days[0].Destinations[1].ExpectedArrivalTime="08:00";
        tight.Days[0].Destinations.Add(new(){LocationName="Trả phòng",ActivityType="logistics",ExpectedArrivalTime="09:00",DurationMinutes=30});
        tight.SelectedPlaces=simple.SelectedPlaces;
        await new TripEstimateService(db).Apply(bikeInput,tight);
        Check(tight.Estimation!.RemovedVisits==1 && tight.Days[0].Destinations.Single(d=>d.LocationName=="Trả phòng").ExpectedArrivalTime=="09:00", "unfit visit removed instead of moving fixed checkout");
        Check(!tight.Warnings.Any(w=>w.StartsWith("Đã dời Café Tùng")) && tight.Estimation.ShiftedVisits==0,
            "removed activity has no contradictory shifted message or counter");
        var afternoonInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=1,NumberOfPeople=2,AccommodationCatalogId=25};
        AiItineraryDestination A(string name,string type,string time,int duration,int? id=null,double? lat=null,double? lon=null)=>new()
            {LocationName=name,ActivityType=type,ExpectedArrivalTime=time,DurationMinutes=duration,LocationId=id,Latitude=lat,Longitude=lon};
        var waitingInput=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2,AccommodationCatalogId=23,StartDate=new(2026,12,1)};
        async Task<AiItineraryResponse> Waiting(bool fixedHours=false,bool deliberateRest=false)
        {
            var visit=A("Hồ Tuyền Lâm","visit","10:00",90,9,11.89955,108.43729);visit.OpeningHoursChecked=fixedHours;
            return new(){Title="Waiting fixture",PlanningInput=waitingInput,SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(waitingInput),Days=new(){new(){DayNumber=1,Destinations=new(){
                A("Ăn sáng","meal","07:00",60),A(deliberateRest?"Nghỉ chủ động":"Nghỉ / chuẩn bị cho Hồ Tuyền Lâm","rest","08:00",120),visit,A("Nghỉ ngơi trước bữa trưa","rest","11:30",30),
                A("Ăn trưa","meal","12:00",60),A("Ăn tối","meal","18:00",60)}}}};
        }
        var unoptimized=await Waiting();await new TripEstimateService(db).Apply(waitingInput,unoptimized,saving:true);
        var compact=await Waiting();await new TripEstimateService(db).Apply(waitingInput,compact);
        Check(compact.Days[0].Destinations.Single(d=>d.ActivityType=="visit").ExpectedArrivalTime=="09:15" &&
            compact.Days[0].Destinations.Any(d=>d.EstimateSlot=="recovery" && d.DurationMinutes==15) &&
            compact.Days[0].Destinations.Single(d=>d.LocationName=="Ăn trưa").ExpectedArrivalTime=="12:00" && compact.Estimation!.Total==unoptimized.Estimation!.Total,
            "trip-60-style waiting advances unknown-hours visit to 09:15 while preserving recovery, lunch and costs");
        Check(unoptimized.Days[0].Destinations.Single(d=>d.ActivityType=="visit").ExpectedArrivalTime=="10:00","save does not compact user activity times");
        var postRemoval=await Waiting();
        postRemoval.Days[0].Destinations.RemoveAll(d=>d.LocationName.StartsWith("Nghỉ / chuẩn bị"));
        postRemoval.Days[0].Destinations.Add(A("Dự phòng di chuyển đến Thác Prenn","logistics","08:00",30));
        postRemoval.Days[0].Destinations.Add(A("Thác Prenn","visit","08:30",60,987654,11.87665,108.47025));
        postRemoval.Days[0].Destinations=postRemoval.Days[0].Destinations.OrderBy(d=>TimeOnly.Parse(d.ExpectedArrivalTime)).ToList();
        await new TripEstimateService(db).Apply(waitingInput,postRemoval);
        Check(postRemoval.Estimation!.RemovedVisits==1 && postRemoval.Days[0].Destinations.Single(d=>d.ActivityType=="visit").ExpectedArrivalTime=="09:15" &&
            postRemoval.Warnings.Any(w=>w.Contains("Đã bỏ Thác Prenn")) && postRemoval.Days[0].Destinations.Single(d=>d.LocationName=="Ăn trưa").ExpectedArrivalTime=="12:00",
            "trip-61 regression: removed Prenn placeholder does not block earlier lake visit or lose removal warning");
        var timed=await Waiting(fixedHours:true);await new TripEstimateService(db).Apply(waitingInput,timed);
        var deliberate=await Waiting(deliberateRest:true);await new TripEstimateService(db).Apply(waitingInput,deliberate);
        Check(new[]{timed,deliberate}.All(p=>p.Days[0].Destinations.Single(d=>d.ActivityType=="visit").ExpectedArrivalTime=="10:00"),"verified time and deliberate rest are preserved by proactive compaction");
        waitingInput.Pace="relaxed";var relaxedWaiting=await Waiting();await new TripEstimateService(db).Apply(waitingInput,relaxedWaiting);waitingInput.Pace="balanced";
        Check(relaxedWaiting.Days[0].Destinations.Single(d=>d.ActivityType=="visit").ExpectedArrivalTime=="10:00","relaxed pace does not automatically compact intentional waiting");
        var compactKey=compact.Estimation!.ScheduleKey;await new TripEstimateService(db).Apply(waitingInput,compact);
        Check(compact.Estimation!.ScheduleKey==compactKey,"compaction and short transition padding are idempotent");
        var afternoon=new AiItineraryResponse{Title="Synthetic afternoon",PlanningInput=afternoonInput,SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(afternoonInput),Days=new(){new(){DayNumber=1,Destinations=new(){
            A("Ăn sáng","meal","07:00",60),A("Thác Datanla","visit","09:00",120,7,11.901177,108.448844),
            A("Ăn trưa","meal","11:30",60),A("Nghỉ","rest","12:30",60),A("Hồ Tuyền Lâm","visit","13:30",90,9,11.89955,108.43729),
            A("Đường hầm điêu khắc Đà Lạt","visit","15:30",60,15,11.88257,108.411257),A("Nghỉ","rest","16:30",90),A("Ăn tối","meal","18:00",60)}}}};
        await new TripEstimateService(db).Apply(afternoonInput,afternoon);
        // The calibrated lake detour and return to Marigold now exceed this fixed afternoon window.
        // Preserve dinner and reduce stops instead of keeping the old test's three-stop requirement.
        Check(afternoon.Estimation!.RemovedVisits>0 && afternoon.Days[0].Destinations.Count(d=>d.ActivityType=="visit")<3 &&
            !afternoon.Estimation.Days.SelectMany(d=>d.Legs).Any(l=>l.Timing=="insufficient") &&
            afternoon.Days[0].Destinations.Single(d=>d.LocationName=="Ăn tối").ExpectedArrivalTime=="18:00",
            "larger evidence-backed detour reduces a tight Marigold afternoon rather than moving fixed dinner or compressing travel");
        // Exercise save/reopen for the two failure boundaries, not only standalone leg arithmetic.
        async Task SaveScenario(AiItineraryResponse scenario,string suffix)
        {
            var range=scenario.Estimation!.Total;
            await service.SaveGeneratedItineraryAsync(new(){GeneratedData=scenario,StartDate=new(2026,12,1)},1);
            var id=await db.Itineraries.MaxAsync(i=>i.ItineraryId);
            var entity=await db.Itineraries.Include(i=>i.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location).SingleAsync(i=>i.ItineraryId==id);
            var context=TripEstimateService.ReadSavedContext(entity)!;
            Check(context.Estimation!.ScheduleStatus=="current" && context.Estimation.Total==range,
                suffix+": save/reopen retains current schedule and recomputed cost range "+JsonSerializer.Serialize(new{expected=range,actual=context.Estimation.Total,status=context.Estimation.ScheduleStatus}));
            if(fixturePath!=null)
            {
                var full=await new ItineraryService(db,config,new GeminiService(http,config),new WeatherService(http)).GetFullItineraryAsync(id,1);
                await File.WriteAllTextAsync(Path.ChangeExtension(fixturePath,suffix+".saved.json"),JsonSerializer.Serialize(full,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true}));
            }
        }
        tight.Title="Synthetic tight departure";
        await SaveScenario(tight,"tight");
        var unknownInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=3,NumberOfPeople=2,
            AccommodationCatalogId=25,ArrivalCatalogId=32,DepartureCatalogId=32,ArrivalTime="09:00",DepartureTime="14:00",
            CheckInTime="14:00",CheckOutTime="11:00",CanStoreLuggage=true};
        var unknownHotel=await db.Locations.FindAsync(25);unknownHotel!.Latitude=null;unknownHotel.Longitude=null;await db.SaveChangesAsync();
        var unknownPlan=(await service.GenerateItineraryAsync(unknownInput))!;
        Check(unknownPlan.Estimation!.Days.SelectMany(d=>d.Legs).Where(l=>l.From==unknownHotel.Name||l.To==unknownHotel.Name)
            .All(l=>l.Status=="unknown" && l.Cost==null && l.UpperMinutes==null),
            "missing hotel coordinates never create a zero-cost or fabricated journey");
        await SaveScenario(unknownPlan,"unknown");
        var unsupported=Simple(); await new TripEstimateService(db).Apply(new(){Destination="Hà Nội",NumberOfDays=1,NumberOfPeople=1},unsupported);
        Check(unsupported.Estimation==null,"Dalat price table never silently applied to another region");
        var lake=TripEstimateService.EstimateLeg("Hồ Tuyền Lâm",11.8995542,108.4372983,"Đường hầm điêu khắc Đà Lạt",11.88257,108.411257,"taxi",2,120,
            travelDate:new(2026,12,1));
        Check(lake.LowerKm<9.8184 && lake.UpperKm>9.8184 && lake.Assumption.Contains("osrm-lake-clay") && lake.Status=="estimated",
            "lake detour reference broadens this directional coordinate-bound estimate without certifying a route");
        var wrongShore=TripEstimateService.EstimateLeg("Hồ Tuyền Lâm",11.92,108.44,"Đường hầm điêu khắc Đà Lạt",11.88257,108.411257,"taxi",2,120,travelDate:new(2026,12,1));
        var expired=TripEstimateService.EstimateLeg("Hồ Tuyền Lâm",11.8995542,108.4372983,"Đường hầm điêu khắc Đà Lạt",11.88257,108.411257,"taxi",2,120,travelDate:new(2027,6,1));
        Check(!wrongShore.Assumption.Contains("osrm-lake-clay")&&!expired.Assumption.Contains("osrm-lake-clay"),
            "wrong shore or expired review window cannot reuse a directional distance calibration");
        var futureInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2027,6,1),NumberOfDays=1,NumberOfPeople=1,AccommodationCatalogId=23};
        AiItineraryResponse Admission()=>new(){PlanningInput=futureInput,SelectedPlaces=new(),Days=new(){new(){DayNumber=1,Destinations=new(){
            A("Ăn sáng","meal","07:00",60),A("Thác Datanla","visit","09:00",60,7,11.901177,108.448844)}}}};
        var future=Admission();future.SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(futureInput);
        await new TripEstimateService(db).Apply(futureInput,future);
        Check(future.Estimation!.Days[0].Costs.Single(c=>c.Name=="Thác Datanla").UnitPrice==new AiMoneyRange(60000,250000) && future.Estimation.Missing.Any(m=>m.Contains("90 ngày")),
            "expired place-price reference falls back to an explicit generic estimate with a review warning");
        futureInput.StartDate=new(2026,12,1);var ambiguous=Admission();ambiguous.SelectedPlaces=future.SelectedPlaces;
        ambiguous.Days[0].Destinations.Single(d=>d.LocationName=="Thác Datanla").KnowledgeCheck=new("unknown","unknown","unknown","unknown","unknown","unknown",[],
            ReferenceHints:[new("identity","Synthetic duplicate branch","https://example.org/identity",DateTimeOffset.UtcNow)]);
        await new TripEstimateService(db).Apply(futureInput,ambiguous);
        Check(ambiguous.Estimation!.Days[0].Costs.Single(c=>c.Name=="Thác Datanla").UnitPrice==new AiMoneyRange(60000,250000),
            "branch identity conflict blocks the venue-specific price range");
        var matrix=0;
        foreach(var days in new[]{1,2,3}) foreach(var people in new[]{1,5}) foreach(var budget in new[]{500000m,5000000m})
        {
            var scenario=await service.GenerateItineraryAsync(new(){Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=days,NumberOfPeople=people,
                Budget=budget,AccommodationCatalogId=23,ArrivalCatalogId=32,DepartureCatalogId=32,ArrivalTime="09:00",DepartureTime="14:00",
                CheckInTime=days>1?"14:00":null,CheckOutTime=days>1?"11:00":null,CanStoreLuggage=true});
            var e=scenario!.Estimation!;
            Check(scenario.Days.Count==days && e.Total.Lower>=0 && e.Total.Upper>=e.Total.Lower && e.CoreTotal!.Lower+e.OptionalTotal!.Lower==e.Total.Lower,
                $"calibration matrix {days} day(s), {people} people, budget {budget}: coherent days and totals");matrix++;
        }
        Check(matrix==12,"12 calibrated generation scenarios cover 1–3 days, multiple vehicles and low/high budgets");
        var comfortInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=1,NumberOfPeople=2,AccommodationCatalogId=23};
        async Task<AiItineraryResponse> Comfort(bool tightDeparture=false,bool fixedMeal=false)
        {
            var result=new AiItineraryResponse{Title="Synthetic comfort window",PlanningInput=comfortInput,
                SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(comfortInput),Days=new(){new(){DayNumber=1,Destinations=new(){
                    A("Ăn sáng","meal","07:00",60),A("Ăn trưa","meal",tightDeparture?"14:00":"12:00",60),
                    A("Đường hầm điêu khắc Đà Lạt","visit","15:30",60,15,11.88257,108.411257),A("Ăn tối","meal","18:00",60)}}}};
            result.Days[0].Destinations.Single(d=>d.ActivityType=="visit").PlaceId="catalog:15";
            if(tightDeparture)result.Days[0].Destinations.Add(A("Di chuyển ra điểm khởi hành","logistics","19:00",90));
            if(fixedMeal)
            {
                result.Days[0].Destinations.Single(d=>d.LocationName=="Ăn tối").OpeningHoursChecked=true;
                result.Days[0].Destinations.Single(d=>d.ActivityType=="visit").OpeningHoursChecked=true;
            }
            return result;
        }
        var comfort=await Comfort();await new TripEstimateService(db).Apply(comfortInput,comfort);
        var dinner=comfort.Days[0].Destinations.Single(d=>d.LocationName=="Ăn tối");
        Check(dinner.ExpectedArrivalTime=="18:15" && dinner.DurationMinutes==60 && comfort.Estimation!.RemovedVisits==0,
            "trip-47-style long return shifts proposed dinner to 18:15 without dropping the visit or shortening dinner");
        var returnLeg=comfort.Estimation!.Days[0].Legs.Last(l=>l.RecoveryMinutes>0);
        var recovery=comfort.Days[0].Destinations.Where(d=>d.EstimateSlot=="recovery").OrderBy(d=>TimeOnly.Parse(d.ExpectedArrivalTime)).Last();
        Check(returnLeg.RecoveryMinutes==15 && returnLeg.BufferMinutes==10 && recovery.DurationMinutes==15 &&
            TimeOnly.Parse(recovery.ExpectedArrivalTime).AddMinutes(15)<=TimeOnly.Parse(dinner.ExpectedArrivalTime),
            "mandatory post-drive rest is separate from ten-minute travel buffer and ends before dinner");
        var mealTime=dinner.ExpectedArrivalTime;var comfortTotal=comfort.Estimation.Total;
        await new TripEstimateService(db).Apply(comfortInput,comfort);
        Check(comfort.Estimation!.Total==comfortTotal && dinner.ExpectedArrivalTime==mealTime &&
            comfort.Days[0].Destinations.Count(d=>d.EstimateSlot=="recovery")==2,
            "reapplying comfort policy does not double-count rest, delay meals repeatedly or change prices");
        await SaveScenario(comfort,"comfort");
        var constrained=await Comfort(tightDeparture:true);await new TripEstimateService(db).Apply(comfortInput,constrained);
        Check(constrained.Estimation!.RemovedVisits>0 && !constrained.Estimation.NeedsAdjustment &&
            constrained.Days[0].Destinations.Single(d=>d.LocationName=="Di chuyển ra điểm khởi hành").ExpectedArrivalTime=="19:00" &&
            constrained.Days[0].Destinations.Single(d=>d.LocationName=="Ăn tối").ExpectedArrivalTime=="18:00",
            "tight fixed departure prevents delaying dinner and removes an unfit visit instead");
        var booked=await Comfort(fixedMeal:true);await new TripEstimateService(db).Apply(comfortInput,booked);
        Check(booked.Days[0].Destinations.Single(d=>d.LocationName=="Ăn tối").ExpectedArrivalTime=="18:00" && booked.Estimation!.RemovedVisits>0,
            "a time-constrained meal/visit is not silently moved for comfort");
        var unsafeSave=await Comfort();var rejected=false;
        try { await new TripEstimateService(db).Apply(comfortInput,unsafeSave,saving:true); }
        catch(ArgumentException){ rejected=true; }
        Check(rejected,"save rejects newly incompatible comfort windows rather than silently moving activities");
        var lunch=new AiItineraryResponse{PlanningInput=comfortInput,SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(comfortInput),Days=new(){new(){DayNumber=1,Destinations=new(){
            A("Ăn sáng","meal","07:00",60),A("Café Tùng","visit","11:00",90,5,11.9443,108.43583),A("Ăn trưa","meal","12:00",60),
            A("Nhận phòng","logistics","14:00",30)}}}};
        await new TripEstimateService(db).Apply(comfortInput,lunch);
        Check(lunch.Days[0].Destinations.Single(d=>d.LocationName=="Ăn trưa").ExpectedArrivalTime=="12:30" && lunch.Estimation!.RemovedVisits==0 &&
            lunch.Days[0].Destinations.Single(d=>d.LocationName=="Nhận phòng").ExpectedArrivalTime=="14:00" &&
            !lunch.Estimation.Missing.Any(m=>m.Contains("chồng giờ")),
            "lunch can move thirty minutes after a visit while check-in remains fixed");
        // Trip 50: unknown checkout time must not delete the hotel return/packing/checkout chain.
        var midnightInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=3,NumberOfPeople=2,
            AccommodationCatalogId=23,ArrivalCatalogId=32,DepartureCatalogId=32,ArrivalTime="00:00",DepartureTime="14:00",
            CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=true,Preferences="thiên nhiên"};
        var midnightPlan=(await service.GenerateItineraryAsync(midnightInput))!;
        var overnightSlot=midnightPlan.Days[0].Destinations.Single(d=>d.LocationName.StartsWith("Chờ qua đêm"));
        Check(overnightSlot.ActivityType=="logistics" && overnightSlot.ExpectedArrivalTime=="01:00" && overnightSlot.DurationMinutes==360 &&
            overnightSlot.Notes.Contains("không mặc định") && !midnightPlan.Days[0].Destinations.Any(d=>d.LocationName is "Thác Datanla" or "Hồ Tuyền Lâm"),
            "trip-51-style midnight arrival preserves unresolved overnight reception and keeps check-in day local after estimates");
        await SaveScenario(midnightPlan,"midnight");
        var checkoutInput=new AiItineraryRequest{Destination="Đà Lạt",StartDate=new(2026,12,1),NumberOfDays=3,NumberOfPeople=2,
            AccommodationCatalogId=23,ArrivalCatalogId=32,DepartureCatalogId=32,ArrivalTime="09:00",DepartureTime="14:00",
            CheckInTime="14:00",CheckOutTime=null,CanStoreLuggage=true};
        var checkoutPlan=(await service.GenerateItineraryAsync(checkoutInput))!;
        var final=checkoutPlan.Days.Single(d=>d.DayNumber==3);
        var proposal=final.Destinations.Single(d=>d.LocationName=="Trả phòng");
        var packing=final.Destinations.Single(d=>d.LocationName=="Thu xếp hành lý");
        Check(checkoutPlan.PlanningInput!.CheckOutTime==null && proposal.Notes.Contains("chưa xác định") && proposal.DurationMinutes==30 &&
            packing.DurationMinutes==30 && string.CompareOrdinal(packing.ExpectedArrivalTime,proposal.ExpectedArrivalTime)<0,
            "unknown hotel deadline retains proposed checkout and separate packing without inventing confirmed input");
        Check(checkoutPlan.Estimation!.Days[2].Legs.Any(l=>l.To=="Dalat Palace Hotel" && l.WindowEnd==packing.ExpectedArrivalTime) &&
            checkoutPlan.Estimation.Days[2].Legs.All(l=>l.Timing!="insufficient"),
            "trip-50-style hotel return fits before packing rather than bypassing the hotel on departure");
        await SaveScenario(checkoutPlan,"unknown-checkout");
        var reopened=await db.Itineraries.Include(i=>i.ItineraryDays).ThenInclude(d=>d.ItineraryDestinations).ThenInclude(d=>d.Location)
            .OrderByDescending(i=>i.ItineraryId).FirstAsync();
        Check(reopened.ItineraryDays.SelectMany(d=>d.ItineraryDestinations).Count(d=>d.Location?.Name=="Trả phòng")==1 &&
            reopened.ItineraryDays.SelectMany(d=>d.ItineraryDestinations).Count(d=>d.Location?.Name=="Thu xếp hành lý")==1,
            "save/reopen preserves both explicit hotel logistics activities");
        final.Destinations.Remove(proposal);var missingCheckoutRejected=false;
        try{await new TripEstimateService(db).Apply(checkoutInput,checkoutPlan,saving:true);}catch(ArgumentException){missingCheckoutRejected=true;}
        Check(missingCheckoutRejected,"save rejects a removed checkout instead of silently accepting incomplete hotel logistics");
        var plazaInput=new AiItineraryRequest{Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=2,StartDate=new(2026,12,1),AccommodationCatalogId=23};
        var plazaPlan=new AiItineraryResponse{PlanningInput=plazaInput,SelectedPlaces=await new PlannerPlaceBinding(db).ResolveInput(plazaInput),
            Days=new(){new(){DayNumber=1,Destinations=new(){A("Ăn sáng","meal","07:00",60),A("Quảng trường Lâm Viên","visit","10:00",60,19,11.93937,108.445284)}}}};
        await new TripEstimateService(db).Apply(plazaInput,plazaPlan);
        var plazaCost=plazaPlan.Estimation!.Days[0].Costs.Single(c=>c.Name=="Quảng trường Lâm Viên");
        Check(plazaCost.Category=="outdoor" && plazaCost.Spending=="optional" && plazaCost.Amount==new AiMoneyRange(0,160000) &&
            plazaCost.Assumption.Contains("không có nghĩa đã xác minh miễn phí"),
            "Lam Vien square uses optional outdoor spending, never a generic mandatory admission or verified-free claim");
        Check(plazaPlan.Estimation.CoreTotal!.Upper<plazaPlan.Estimation.Total.Upper && plazaPlan.Estimation.OptionalTotal==plazaCost.Amount,
            "plaza optional spending reconciles separately from core transport costs");
        Console.WriteLine("PASS: phase 2 geographic estimates, group units, regional prices, hotel returns, conservative timing, persistence and stale detection.");
    }
    private static void Check(bool condition,string message){if(!condition)throw new Exception(message);Console.WriteLine("PASS: "+message);}
}
