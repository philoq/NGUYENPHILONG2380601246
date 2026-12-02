using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

internal static class CuratedPlannerChecks
{
    public static void Run()
    {
        var coffeeInput=new AiItineraryRequest { Destination="Đà Lạt",NumberOfDays=1,Preferences="La Viet Coffee",ArrivalTime="07:00",DepartureTime="20:00" };
        var coffeePlan=CuratedDalatPlanner.Plan(coffeeInput,identityRiskNames:new[]{"La Viet Coffee"});
        var firstCoffee=coffeePlan.Days[0].Destinations.First(d=>d.PlaceId is "cafe-tung" or "la-viet");
        if(firstCoffee.PlaceId!="cafe-tung") throw new Exception("Conflicted branch overrides a suitable same-area alternative");
        using var seed=typeof(CuratedDalatPlanner).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-places.json")!;
        using var seedJson=System.Text.Json.JsonDocument.Parse(seed);
        var riskNames=seedJson.RootElement.GetProperty("places").EnumerateArray().Select(p=>p.GetProperty("name").GetString()!).ToArray();
        var regional=CuratedDalatPlanner.Plan(new(){Destination="Đà Lạt",NumberOfDays=1,ArrivalTime="06:00",DepartureTime="22:00",NumberOfPeople=1},
            published:new[]{new CuratedDalatPlanner.PublishedPlace(901,"Thiền viện kiểm thử phía bắc","Đà Lạt","attraction",11.97226111,108.4419722,"https://example.org/source","2026-11-11",60),
                new CuratedDalatPlanner.PublishedPlace(902,"Nhà thờ kiểm thử phía tây","Đà Lạt","attraction",11.93360309,108.41841402,"https://example.org/source","2026-11-11",60)},operationRiskNames:riskNames);
        if(!new[]{"catalog:901","catalog:902"}.All(id=>regional.Days.SelectMany(d=>d.Destinations).Any(p=>p.PlaceId==id)))throw new Exception("Supported north/west published POIs cannot be scheduled");
        var fallback=CuratedDalatPlanner.Plan(coffeeInput,identityRiskNames:riskNames);
        if(!fallback.Warnings.Any(w=>w.Contains("mâu thuẫn danh tính/chi nhánh"))) throw new Exception("Conflicted fallback lacks explicit warning");
        foreach (var destination in new[] { "Đà Lạt", "Da Lat", "DALAT", " Thành phố Đà Lạt " })
            if (!CuratedDalatPlanner.Supports(destination)) throw new Exception("Destination alias not recognized");
        if (CuratedDalatPlanner.Supports("Đà Nẵng")) throw new Exception("Wrong city routed to curated planner");
        var scenarios = 0;
        var earlyHotel=CuratedDalatPlanner.Plan(new AiItineraryRequest {NumberOfDays=3,ArrivalTime="06:00",DepartureTime="14:00",CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=true});
        foreach(var day in earlyHotel.Days)
        foreach(var appointment in day.Destinations.Where(d=>d.LocationName is "Nhận phòng" or "Trả phòng"))
        {
            var prior=day.Destinations.LastOrDefault(d=>d.ActivityType=="visit" && string.CompareOrdinal(d.ExpectedArrivalTime,appointment.ExpectedArrivalTime)<0);
            if(prior!=null && (!(prior.Condition??"").Contains("lúc "+appointment.ExpectedArrivalTime) || prior.Condition!.Contains("trong khoảng")))
                throw new Exception("Hotel return condition must name the appointment, not equate all free time with driving");
        }
        if(earlyHotel.Days[0].Destinations.Single(d=>d.LocationName=="Ăn trưa").Notes.Contains("trước khi đi tham quan"))
            throw new Exception("Lunch after a morning visit must not claim to precede sightseeing");
        foreach (var days in new[] { 1, 2, 3 })
        foreach (var people in new[] { 1, 4 })
        foreach (var pace in new[] { "balanced", "relaxed" })
        foreach (var transport in new[] { "taxi", "motorbike" })
        foreach (var preference in new[] { "thiên nhiên", "văn hóa", "ẩm thực" })
        {
            var trip = CuratedDalatPlanner.Plan(new AiItineraryRequest
            {
                Destination = "Đà Lạt", NumberOfDays = days, NumberOfPeople = people,
                Pace = pace, Transport = transport, Preferences = preference, Budget = 1
            });
            var visits = trip.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit").ToList();
            if (visits.Count != days * (pace == "relaxed" ? 2 : 3) || visits.Select(v => v.PlaceId).Distinct().Count() != visits.Count)
                throw new Exception("Repeated or missing attraction");
            if (visits.Any(v => string.IsNullOrEmpty(v.SourceUrl) || v.Latitude.HasValue || v.Longitude.HasValue))
                throw new Exception("Unreferenced attraction or invented coordinate");
            foreach (var day in trip.Days)
            {
                if (day.Destinations.Count(d => d.PlaceId is "cafe-tung" or "la-viet") > 1)
                    throw new Exception("Too many cafes without explicit coffee preference");
                if (day.Destinations.Single(d => d.LocationName == "Ăn sáng").CostEstimation != 50000 * people)
                    throw new Exception("Transport incorrectly included in breakfast");
                if (day.Destinations.Any(d => d.ActivityType == "visit" && d.CostEstimation != null))
                    throw new Exception("Unknown attraction price must remain unknown");
                if (day.TransportEstimate != null)
                    throw new Exception("Separate transport estimate incorrect");
                if (day.Destinations.Count(d => d.ActivityType == "meal") != 3) throw new Exception("Missing meal");
                var end = TimeSpan.Zero;
                foreach (var activity in day.Destinations)
                {
                    var start = TimeSpan.Parse(activity.ExpectedArrivalTime);
                    if (start < end) throw new Exception("Activity overlaps previous activity");
                    end = start.Add(TimeSpan.FromMinutes(activity.DurationMinutes ?? 0));
                    if (activity.ActivityType != "logistics" && end > TimeSpan.FromHours(20)) throw new Exception("Day ends too late");
                }
            }
            if (trip.EstimatedActivityTotal != trip.Days.Sum(d => d.Destinations.Sum(a => a.CostEstimation ?? 0) + (d.TransportEstimate ?? 0)) ||
                !trip.Warnings.Any(w => w.Contains("vượt ngân sách"))) throw new Exception("Budget accounting incorrect");
            scenarios++;
        }
        try { CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 4 }); throw new Exception("Unsupported trip silently generated"); }
        catch (ArgumentException) { }
        foreach (var times in new[] { ("13:00", "14:00", 3), ("09:00", "18:00", 1), ("22:00", "06:00", 2) })
        {
            var bounded = CuratedDalatPlanner.Plan(new AiItineraryRequest
            {
                NumberOfDays = times.Item3, ArrivalTime = times.Item1, DepartureTime = times.Item2, StayArea = "south"
            });
            foreach (var day in bounded.Days)
            {
                var lower = day.DayNumber == 1 ? TimeSpan.Parse(times.Item1).TotalMinutes + 60 : 420;
                var upper = day.DayNumber == times.Item3 ? TimeSpan.Parse(times.Item2).TotalMinutes - 90 : 1140;
                double previousEnd = lower;
                foreach (var item in day.Destinations.Where(d => d.ActivityType != "logistics"))
                {
                    var start = TimeSpan.Parse(item.ExpectedArrivalTime).TotalMinutes;
                    var end = start + (item.DurationMinutes ?? 0);
                    if (start < previousEnd || end > upper) throw new Exception("Activity outside travel window or overlaps");
                    previousEnd = end;
                }
            }
        }
        var full = CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 3 });
        var noon = CuratedDalatPlanner.Plan(new AiItineraryRequest
        {
            NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "12:00", DepartureTime = "11:00", Preferences = "thiên nhiên"
        });
        var lunch = noon.Days[0].Destinations.Single(d => d.LocationName == "Ăn trưa");
        if (lunch.ExpectedArrivalTime != "13:00") throw new Exception("Midday arrival must reschedule lunch at 13:00");
        if (noon.Days[0].Destinations.Any(d => d.ActivityType == "visit" && TimeSpan.Parse(d.ExpectedArrivalTime) < TimeSpan.FromHours(14)))
            throw new Exception("Sightseeing scheduled before essential lunch");
        if (!noon.Days[2].Destinations.Any(d => d.ActivityType == "logistics" && d.ExpectedArrivalTime == "09:30" && d.DurationMinutes == 90))
            throw new Exception("Departure transfer missing");
        foreach (var day in noon.Days)
        {
            var lastEnd = TimeSpan.Zero;
            foreach (var activity in day.Destinations)
            {
                var start = TimeSpan.Parse(activity.ExpectedArrivalTime);
                if (start < lastEnd) throw new Exception("Essentials overlap another activity");
                lastEnd = start.Add(TimeSpan.FromMinutes(activity.DurationMinutes ?? 0));
            }
        }
        if (noon.Days.SelectMany(d => d.Destinations).Any(d => d.ActivityType == "rest" && d.CostEstimation != null))
            throw new Exception("Free time must not claim zero spend");
        if (!full.Days.SelectMany(d => d.Destinations).Any(d => d.ActivityType == "rest")) throw new Exception("Long gaps not explained");
        var east = CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 1, StayArea = "east" });
        if (east.Days[0].Destinations.First(d => d.ActivityType == "visit").PlaceId is not ("station" or "linh-phuoc"))
            throw new Exception("Stay area did not affect selection");
        try { CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 1, ArrivalTime = "17:00", DepartureTime = "18:00" }); throw new Exception("Impossible window accepted"); }
        catch (ArgumentException) { }
        try { CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 1, ArrivalTime = "invalid" }); throw new Exception("Invalid time accepted"); }
        catch (ArgumentException) { }
        Console.WriteLine("PASS: Arrival/departure bounds, overnight travel days, short windows, stay-area priority and explicit rest periods.");
        foreach (var storage in new bool?[] { true, false, null })
        {
            var hotel = CuratedDalatPlanner.Plan(new AiItineraryRequest
            {
                NumberOfDays = 3, ArrivalTime = "12:00", DepartureTime = "20:00", CheckInTime = "14:00",
                CheckOutTime = "12:00", CanStoreLuggage = storage, ArrivalPlace = "Sân bay", DeparturePlace = "Bến xe"
            });
            var checkin = hotel.Days[0].Destinations.Single(d => d.LocationName == "Nhận phòng");
            var checkout = hotel.Days[2].Destinations.Single(d => d.LocationName == "Trả phòng");
            if (checkin.ExpectedArrivalTime != "14:00" || checkout.ExpectedArrivalTime != "11:30") throw new Exception("Room time semantics incorrect");
            foreach (var day in hotel.Days)
            {
                var end = TimeSpan.Zero;
                foreach (var item in day.Destinations)
                {
                    var start = TimeSpan.Parse(item.ExpectedArrivalTime);
                    if (start < end) throw new Exception("Room appointment overlaps itinerary");
                    end = start.Add(TimeSpan.FromMinutes(item.DurationMinutes ?? 0));
                }
            }
            if (storage != true && (hotel.Days[0].Destinations.Any(d => d.ActivityType == "visit" && TimeSpan.Parse(d.ExpectedArrivalTime) < TimeSpan.FromHours(14.5)) ||
                hotel.Days[2].Destinations.Any(d => d.ActivityType == "visit" && TimeSpan.Parse(d.ExpectedArrivalTime).TotalMinutes + d.DurationMinutes > 690)))
                throw new Exception("Sightseeing assumes unconfirmed luggage storage");
        }
        var earlyDeparture = CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 2, DepartureTime = "10:00", CheckOutTime = "12:00" });
        if (earlyDeparture.Days[1].Destinations.Single(d => d.LocationName == "Trả phòng").ExpectedArrivalTime != "08:00")
            throw new Exception("Checkout must happen before early departure transfer");
        Console.WriteLine("PASS: Separate room times, early checkout, luggage storage states and non-overlapping hotel appointments.");
        var partialHotel = CuratedDalatPlanner.Plan(new AiItineraryRequest
        {
            NumberOfDays = 3, ArrivalTime = "12:00", DepartureTime = "12:00", CheckOutTime = "12:00", Preferences = "thiên nhiên"
        });
        if (!partialHotel.Warnings.Any(w => w.StartsWith("Chưa biết giờ được nhận phòng")) ||
            partialHotel.Warnings.Any(w => w.StartsWith("Chưa biết hạn trả phòng"))) throw new Exception("Missing room information must be specific");
        if (partialHotel.Days[0].Destinations.Any(d => d.ActivityType == "visit" && !string.IsNullOrEmpty(d.Condition)))
            throw new Exception("Unknown check-in should use a shared warning when there is no hotel appointment");
        if (partialHotel.Days[1].Destinations.Single(d => d.LocationName == "Ăn trưa").Notes.Contains("sau khi đến"))
            throw new Exception("Arrival-only wording repeated on later days");
        var optionalCenterDay = CuratedDalatPlanner.Plan(new AiItineraryRequest { NumberOfDays = 1 });
        if (!optionalCenterDay.Days.SelectMany(d => d.Destinations).Any(d => d.ActivityType == "rest" && d.AlternativeSuggestion != null))
            throw new Exception("Balanced day should offer a feasible catalog alternative when available");
        var checkoutDay = partialHotel.Days[2].Destinations;
        var lastVisit = checkoutDay.LastOrDefault(d => d.ActivityType == "visit");
        if (lastVisit != null && (!(lastVisit.Condition ?? "").Contains("trả phòng") ||
            checkoutDay.Any(d => d.ActivityType == "visit" && d != lastVisit && d.Condition != null)))
            throw new Exception("The return condition should attach only to the last visit before checkout");
        var noHotel = CuratedDalatPlanner.Plan(new() { NumberOfDays = 2, Preferences = "thiên nhiên" });
        var noHotelItems = noHotel.Days.SelectMany(d => d.Destinations).ToArray();
        if (noHotelItems.Any(d => d.ActivityType == "visit" && d.Condition != null) ||
            noHotelItems.Count(d => d.Notes.Contains("chỗ giữ hành lý trước khi chốt")) != 1 ||
            noHotelItems.Any(d => d.Notes.Contains("Giữ hành lý bên mình")))
            throw new Exception("A trip without hotel details should have one arrival reminder and ordinary rest periods");
        Console.WriteLine("PASS: Specific missing hotel info, activity conditions, contextual meal notes and optional catalog alternatives.");
        foreach (var stay in new[] { "center", "south", "east" })
        foreach (var storage in new bool?[] { true, false, null })
        {
            var allocated = CuratedDalatPlanner.Plan(new AiItineraryRequest
            {
                NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "10:00", DepartureTime = "11:00",
                CheckInTime = "14:00", CheckOutTime = "12:00", StayArea = stay,
                CanStoreLuggage = storage, Preferences = "thiên nhiên"
            });
            var localIds = stay == "center" ? new[] { "cafe-tung", "la-viet", "market", "xuan-huong", "linh-son", "domaine" }
                : stay == "south" ? new[] { "truc-lam", "tuyen-lam" } : new[] { "station", "linh-phuoc" };
            var visits = allocated.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit").ToList();
            if (visits.Select(d => d.PlaceId).Distinct().Count() != visits.Count)
                throw new Exception("Whole-trip allocation repeats places");
            foreach (var day in allocated.Days)
            {
                var end = TimeSpan.Zero;
                foreach (var point in day.Destinations)
                {
                    var start = TimeSpan.Parse(point.ExpectedArrivalTime);
                    if (start < end) throw new Exception("Whole-trip allocation overlaps appointments");
                    end = start.Add(TimeSpan.FromMinutes(point.DurationMinutes ?? 0));
                }
            }
            if (allocated.EstimatedActivityTotal != 920000) throw new Exception("Allocation changed reserved meals");
            if (allocated.Days[2].Destinations.Any(d => d.ActivityType == "visit" && !localIds.Contains(d.PlaceId)))
                throw new Exception("Short departure day sends traveler to a distant area");
            if (allocated.Days[0].Destinations.Any(d => d.ActivityType == "visit" && (!localIds.Contains(d.PlaceId) || d.DurationMinutes > 90)))
                throw new Exception("Short arrival day must keep brief local visits even with confirmed luggage storage");
            if (stay == "center" && !allocated.Days[1].Destinations.Any(d => d.PlaceId == "datanla"))
                throw new Exception("Long nature excursion must move to the full day");
        }
        Console.WriteLine("PASS: Whole-trip area allocation across three stay areas and luggage states; short local days, full-day excursions, meals and appointments preserved.");
        var explained = CuratedDalatPlanner.Plan(new AiItineraryRequest
        {
            NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "10:00", DepartureTime = "11:00",
            CheckInTime = "14:00", CheckOutTime = "12:00", ArrivalPlace = "bến xe",
            DeparturePlace = "bến xe", Accommodation = "khách sạn", CanStoreLuggage = false
        });
        foreach (var time in new[] { "11:00", "13:00" })
        {
            var waiting = explained.Days[0].Destinations.Single(d => d.ExpectedArrivalTime == time);
            if (waiting.ActivityType != "logistics" || waiting.DurationMinutes != 60 ||
                !waiting.Notes.Contains("Giữ hành lý") || waiting.AlternativeSuggestion != null)
                throw new Exception("Waiting before check-in must explain luggage without extra excursions");
        }
        var afternoon = explained.Days[0].Destinations.Single(d => d.ExpectedArrivalTime == "16:00");
        if (afternoon.ActivityType != "rest" || afternoon.DurationMinutes != 120)
            throw new Exception("Afternoon gap must include transfer and free time");
        if (!explained.Days[1].Destinations.Any(d => d.ExpectedArrivalTime == "10:30" && d.DurationMinutes == 60 && d.ActivityType == "rest"))
            throw new Exception("Gap before lunch must be explained");
        if (explained.Days[1].Destinations.Single(d => d.LocationName == "Ăn trưa").ExpectedArrivalTime != "11:30" ||
            explained.EstimatedActivityTotal != 920000)
            throw new Exception("Earlier lunch must keep its full duration and budget");
        if (afternoon.LocationName != "Nghỉ ngơi trước bữa tối" || afternoon.AlternativeSuggestion == null)
            throw new Exception("Two-hour afternoon rest should offer an optional local visit with return time");
        if (!explained.Warnings.Any(w => w.Contains("Cần bổ sung tên cụ thể")))
            throw new Exception("Generic locations need actionable clarification");
        foreach (var rest in explained.Days.SelectMany(d => d.Destinations).Where(d => d.AlternativeSuggestion != null))
            if (rest.DurationMinutes < 120 || TimeSpan.Parse(rest.ExpectedArrivalTime).TotalMinutes + 90 > 1050)
                throw new Exception("Suggested visit cannot fit daylight and transfer buffers");
        Console.WriteLine("PASS: Waiting/luggage details, transfer-inclusive gaps and generic location guidance.");
        var storedLuggage = CuratedDalatPlanner.Plan(new AiItineraryRequest
        {
            NumberOfDays = 3, NumberOfPeople = 2, ArrivalTime = "10:00", DepartureTime = "11:00",
            CheckInTime = "14:00", CheckOutTime = "12:00", CanStoreLuggage = true,
            ArrivalPlace = "nhà xe Phương Trang", DeparturePlace = "nhà xe Phương Trang"
        });
        if (storedLuggage.Days[0].Destinations.Any(d => d.PlaceId == "datanla") ||
            !storedLuggage.Days[1].Destinations.Any(d => d.PlaceId == "datanla"))
            throw new Exception("Fragmented arrival time must not displace the full-day excursion");
        if (!storedLuggage.Days[2].Destinations.Any(d => d.ExpectedArrivalTime == "08:30" &&
            d.LocationName == "Thu xếp hành lý" && d.DurationMinutes == 30 && d.AlternativeSuggestion == null))
            throw new Exception("Pre-checkout slot must be reserved for packing");
        if (storedLuggage.Days[0].Destinations.Single(d => d.ExpectedArrivalTime == "11:00").LocationName!="Ăn trưa" ||
            !storedLuggage.Days[0].Destinations.Any(d=>d.ActivityType=="visit" && TimeSpan.Parse(d.ExpectedArrivalTime).TotalMinutes<840))
            throw new Exception("Confirmed storage should unlock a feasible pre-check-in visit through an earlier lunch");
        if (!storedLuggage.Warnings.Any(w => w.Contains("Tên nhà xe không đủ")))
            throw new Exception("Operator name must not imply a verified boarding location");
        var earlyStored = CuratedDalatPlanner.Plan(new AiItineraryRequest
        {
            NumberOfDays = 3, ArrivalTime = "06:00", CheckInTime = "14:00",
            CanStoreLuggage = true, Preferences = "thiên nhiên"
        });
        if (!earlyStored.Days[0].Destinations.Any(d => d.PlaceId == "datanla"))
            throw new Exception("A genuinely usable arrival morning should still allow a longer excursion");
        Console.WriteLine("PASS: Fragmented arrival with confirmed storage, usable early arrival, contextual waiting and bus operator guidance.");
        foreach(var transport in new[]{"taxi","motorbike"})
        foreach(var storage in new bool?[]{true,false,null})
        foreach(var leave in new[]{"11:00","13:00","14:00","18:00","22:00"})
        {
            var optimized=CuratedDalatPlanner.Plan(new(){NumberOfDays=3,NumberOfPeople=2,ArrivalTime="10:00",DepartureTime=leave,
                CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=storage,Transport=transport,ArrivalPlace="nhà xe Phương Trang",DeparturePlace="nhà xe Phương Trang"});
            var last=optimized.Days[^1]; var depart=last.Destinations.Single(d=>d.LocationName=="Di chuyển ra điểm khởi hành");
            var lastLunch=last.Destinations.SingleOrDefault(d=>d.LocationName=="Ăn trưa");
            int At(AiItineraryDestination point)=>(int)TimeSpan.Parse(point.ExpectedArrivalTime).TotalMinutes;
            if(leave is "13:00" or "14:00" or "18:00" or "22:00")
            {
                if(lastLunch==null || At(lastLunch)+lastLunch.DurationMinutes>At(depart)) throw new Exception("Departure lunch must fit before departure buffer");
                if(lastLunch.DurationMinutes!=(leave=="13:00"?30:60)) throw new Exception("Quick lunch is only used when a full meal cannot fit");
                if(lastLunch.CostEstimation!=160000) throw new Exception("Lunch estimate must remain group-scoped");
            }
            else if(lastLunch!=null) throw new Exception("Early departure must not invent a lunch slot");
            if(leave=="14:00" && optimized.EstimatedActivityTotal!=1080000) throw new Exception("Reported example must include last-day lunch in its meal total");
            if(depart.Condition==null) throw new Exception("Unresolved hotel and boarding office must expose transfer uncertainty");
            foreach(var day in optimized.Days)
            {
                var previousEnd=0;
                foreach(var point in day.Destinations)
                {
                    if(At(point)<previousEnd) throw new Exception("Optimized meals must not overlap check-in/out, visits or transfers");
                    previousEnd=At(point)+(point.DurationMinutes??0);
                }
            }
            var visits=optimized.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit").ToArray();
            if(visits.Select(d=>d.PlaceId).Distinct().Count()!=visits.Length) throw new Exception("Meal optimization repeated a visit");
        }
        Console.WriteLine("PASS: Departure lunches, earlier checkout deadlines, confirmed storage, full transfer buffers, totals, uncertainty and no overlaps across transport/luggage/time combinations.");
        var outside=CuratedDalatPlanner.Plan(new(){NumberOfDays=3,ArrivalTime="10:00",DepartureTime="14:00",CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=true},published:new[]{
            new CuratedDalatPlanner.PublishedPlace(99991,"Fixture northern site","Synthetic","attraction",12.04,108.44,"https://example.org/north","2026-10-28",null),
            new CuratedDalatPlanner.PublishedPlace(99992,"Fixture western site","Synthetic","attraction",11.94,108.40,"https://example.org/west","2026-10-28",null)});
        if(outside.Days.SelectMany(d=>d.Destinations).Any(d=>d.PlaceId is "catalog:99991" or "catalog:99992")) throw new Exception("Outlying published coordinates must not silently become downtown 60-minute visits");
        var night=CuratedDalatPlanner.Plan(new(){NumberOfDays=3,NumberOfPeople=2,ArrivalTime="00:00",DepartureTime="14:00",
            CheckInTime="14:00",CheckOutTime="12:00",CanStoreLuggage=true,Preferences="thiên nhiên"});
        var overnight=night.Days[0].Destinations.Single(d=>d.LocationName.StartsWith("Chờ qua đêm"));
        if(overnight.ExpectedArrivalTime!="01:00" || overnight.DurationMinutes!=360 || overnight.ActivityType!="logistics" ||
            !overnight.Notes.Contains("không mặc định") || !night.Warnings.Any(w=>w.Contains("tiếp nhận/nghỉ ban đêm")))
            throw new Exception("Midnight arrival must preserve unresolved overnight logistics rather than promise a place to sleep");
        if(night.Days[0].Destinations.Any(d=>d.PlaceId is "datanla" or "tuyen-lam" or "truc-lam") ||
            !night.Days[1].Destinations.Any(d=>d.PlaceId=="datanla"))
            throw new Exception("Night arrival/check-in day must stay local and reserve the southern excursion for the full day");
        var earlySplit=CuratedDalatPlanner.Plan(new(){NumberOfDays=3,ArrivalTime="06:00",CheckInTime="14:00",CanStoreLuggage=true,Preferences="thiên nhiên"});
        if(!earlySplit.Days[0].Destinations.Any(d=>d.PlaceId=="datanla") ||
            earlySplit.Days[0].Destinations.Any(d=>string.CompareOrdinal(d.ExpectedArrivalTime,"14:30")>=0 && d.PlaceId is "datanla" or "tuyen-lam" or "truc-lam"))
            throw new Exception("An early usable morning may visit the south, but must not start a second southern trip after check-in");
        var operational=CuratedDalatPlanner.Plan(new(){NumberOfDays=3,Preferences="Dinh 1",CanStoreLuggage=true},published:new[]{
            new CuratedDalatPlanner.PublishedPlace(31,"Dinh I","Synthetic","attraction",11.944,108.47,"https://example.org/dinh","2026-11-10",60)},
            candidatePriority:new[]{"Dinh I"},operationRiskNames:new[]{"Dinh I"});
        if(operational.Days.SelectMany(d=>d.Destinations).Any(d=>d.LocationName=="Dinh I" || d.AlternativeSuggestion?.Contains("Dinh I")==true) ||
            !operational.Warnings.Any(w=>w.Contains("Dinh I") && w.Contains("sau khi xác nhận")))
            throw new Exception("An operation caution must not become a scheduled or ordinary alternative visit even when explicitly preferred");
        Console.WriteLine("PASS: midnight reception uncertainty, local check-in day, no second southern excursion and operation-cautioned candidate hold.");
        Console.WriteLine($"PASS: {scenarios} curated Da Lat scenarios: unique sourced attractions, meals, no overlap, budget totals and explicit limits.");
    }
}
