using System.Globalization;
using System.Text;
using System.Text.Json;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Services;

public static class CuratedDalatPlanner
{
    public sealed record PublishedPlace(int CatalogId, string Name, string Address, string Kind, double Latitude,
        double Longitude, string SourceUrl, string ReviewedOn, int? SuggestedMinutes);
    private sealed record Place(string Id, string Name, string Area, string Cluster, string Category,
        int Minutes, string Activity, string Advice, string? Source, PublishedPlace? Published = null, TravelExperienceProfile? Experience = null);
    private sealed record Catalog(string ReviewedOn, string Source, string VerificationScope, List<Place> Places);
    private static readonly Lazy<Catalog> Data = new(() =>
    {
        using var stream = typeof(CuratedDalatPlanner).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-places.json")
            ?? throw new InvalidOperationException("Thiếu danh mục địa điểm Đà Lạt.");
        return JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    });

    private static string Normalize(string value) => new string(value.ToLowerInvariant().Replace('đ', 'd')
        .Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    public static bool Supports(string destination) => new[] { "da lat", "dalat", "thanh pho da lat" }.Contains(Normalize(destination.Trim()));
    internal static bool RequiresCheckout(AiItineraryRequest request) => ItineraryTimePolicy.RequiresCheckout(request);

    public static AiItineraryResponse Plan(AiItineraryRequest request, DalatRouteContext? routing = null, IReadOnlyList<PublishedPlace>? published = null,
        IReadOnlyList<string>? identityRiskNames=null,IReadOnlyList<string>? candidatePriority=null,IReadOnlyList<string>? operationRiskNames=null,bool recordDecisions=true,IReadOnlyDictionary<int,TravelExperienceProfile>? experienceProfiles=null,IReadOnlyCollection<string>? estimateExcludedNames=null)
    {
        var arrivalBuffer = routing?.ArrivalBuffer ?? ItineraryTimePolicy.ArrivalBuffer;
        var departureBuffer = routing?.DepartureBuffer ?? ItineraryTimePolicy.DepartureBuffer;
        if (request.NumberOfDays is < 1 or > 3)
            throw new ArgumentException("Bộ xếp lịch Đà Lạt hiện hỗ trợ 1–3 ngày. Hãy chọn trong phạm vi này để tránh lặp địa điểm.");
        if (request.NumberOfPeople is < 1 or > 100 || request.Budget < 0)
            throw new ArgumentException("Số người phải từ 1 đến 100 và ngân sách không âm.");
        if (request.Transport is not ("taxi" or "motorbike") || request.Pace is not ("balanced" or "relaxed"))
            throw new ArgumentException("Chọn taxi hoặc xe máy; nhịp độ cân bằng hoặc thư thả.");
        if (!TimeOnly.TryParseExact(request.ArrivalTime, "HH:mm", out var arrival) ||
            !TimeOnly.TryParseExact(request.DepartureTime, "HH:mm", out var departure) ||
            request.StayArea is not ("center" or "south" or "east") || request.Accommodation?.Length > 200)
            throw new ArgumentException("Giờ đến/về phải có dạng HH:mm; chọn khu lưu trú hợp lệ và tên nơi ở tối đa 200 ký tự.");
        if (request.NumberOfDays == 1 && departure.ToTimeSpan().TotalMinutes - arrival.ToTimeSpan().TotalMinutes < arrivalBuffer + departureBuffer + 60)
            throw new ArgumentException("Khung giờ chuyến một ngày không đủ thời gian di chuyển, chuẩn bị và bữa ăn. Hãy điều chỉnh giờ đến/về.");
        var data = Data.Value;
        var placesForTrip = data.Places.ToList();
        foreach (var p in published ?? Array.Empty<PublishedPlace>())
        {
            if (p.Kind is not ("attraction" or "cafe") || !double.IsFinite(p.Latitude) || !double.IsFinite(p.Longitude) ||
                p.Latitude is < 11.75 or > 12.1 || p.Longitude is < 108.25 or > 108.65 ||
                placesForTrip.Any(e => PlaceNameSearch.Matches(p.Name, e.Name, true))) continue;
            // "Not south/east" does not imply downtown (e.g. northern mountain sites).
            // These are planning bounds, not verified road/access boundaries.
            var cluster = DalatPlanningIdentity.Cluster(p.Latitude,p.Longitude);
            placesForTrip.Add(new("catalog:" + p.CatalogId, p.Name, "Đà Lạt", cluster, p.Kind == "cafe" ? "food" : "general",
                p.SuggestedMinutes ?? 60, p.Kind == "cafe" ? "Nghỉ uống cà phê." : "Tham quan địa điểm trong danh mục đã duyệt.",
                "Thời lượng là dự trù xếp lịch; cần kiểm tra giờ mở cửa, điều kiện tham quan và cổng vào trước khi đi.", p.SourceUrl, p));
        }
        // Enrich only a unique name matched to the actual approved catalog ID.
        foreach (var profile in experienceProfiles?.Values ?? Enumerable.Empty<TravelExperienceProfile>())
        {
            var binding=(published??Array.Empty<PublishedPlace>()).SingleOrDefault(p=>p.CatalogId==profile.CatalogId);
            if(binding==null || !DalatPlanningIdentity.SameName(binding.Name,profile.Name))continue;
            var matches=placesForTrip.Where(p=>DalatPlanningIdentity.SameName(p.Name,binding.Name)).ToArray();
            if(matches.Length!=1)continue;
            var index=placesForTrip.IndexOf(matches[0]);
            placesForTrip[index]=matches[0] with {Minutes=profile.DefaultMinutes,Activity=profile.Activity,Advice=profile.Advice,Experience=profile};
        }
        var checkIn = ItineraryTimePolicy.HotelTime(request.CheckInTime);
        var checkOut = ItineraryTimePolicy.HotelTime(request.CheckOutTime);
        var hasRoomPlan = RequiresCheckout(request);
        var nightArrival = arrival.Hour < 6;
        var localArrivalDay = request.NumberOfDays > 1 && checkIn.HasValue && (nightArrival || arrival.Hour >= 9);
        (int Start,int Minutes) LunchSlot(int day,int start,int end,int? roomStart) => ItineraryTimePolicy.LunchSlot(request,day,start,end,roomStart);
        int CheckoutSlot(int start,int end,(int Start,int Minutes) lunch) => ItineraryTimePolicy.CheckoutSlot(start,end,lunch,checkOut,(int)departure.ToTimeSpan().TotalMinutes,departureBuffer);
        if (request.ArrivalPlace?.Length > 200 || request.DeparturePlace?.Length > 200)
            throw new ArgumentException("Tên nơi đến/khởi hành tối đa 200 ký tự.");
        var preferences = Normalize(request.Preferences ?? "");
        var nature = preferences.Contains("thien nhien") || preferences.Contains("nature");
        var culture = preferences.Contains("van hoa") || preferences.Contains("kien truc") || preferences.Contains("culture");
        var food = preferences.Contains("am thuc") || preferences.Contains("ca phe") || preferences.Contains("food");
        var lightWalk = KgTravelProfiles.RequestsLightWalk(request.Preferences);
        var preferredOrdinal=PlaceNameSearch.DinhOrdinal(request.Preferences??"");
        var priorities=(candidatePriority??Array.Empty<string>()).Select((name,index)=>(Key:PlaceNameSearch.Key(name),index))
            .GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.Min(p=>p.index));
        var selectedIds = new HashSet<string>();
        bool IdentityRisk(Place p)=>identityRiskNames?.Any(name=>PlaceNameSearch.Matches(name,p.Name,true))==true;
        bool OperationRisk(Place p)=>operationRiskNames?.Any(name=>PlaceNameSearch.Matches(name,p.Name,true))==true;
        string? HoldReason(Place place)
        {
            if (place.Cluster == "outlying") return "outside_scope";
            if (PlannerPlaceSelection.HoldReason(operationRisk:OperationRisk(place)) is {} sharedHold) return sharedHold;
            var ordinal = PlaceNameSearch.DinhOrdinal(place.Name);
            return candidatePriority != null && preferredOrdinal.HasValue && ordinal.HasValue && ordinal != preferredOrdinal
                ? "ordinal_mismatch" : null;
        }
        var result = new AiItineraryResponse
        {
            Title = $"Đà Lạt {request.NumberOfDays} ngày · {request.NumberOfPeople} người",
            PlanningMethod = "Lịch trình gợi ý theo khu vực",
            PlannerPool = placesForTrip.Select(p => new PlannerPoolPlace(p.Id, p.Name, HoldReason(p))).ToArray(),
            Warnings = new()
            {
                $"Đến lúc {request.ArrivalTime} ngày đầu, về lúc {request.DepartureTime} ngày cuối. Chừa {arrivalBuffer} phút sau khi đến và {departureBuffer} phút trước khi về; cần điều chỉnh theo sân bay/bến xe thực tế.",
                "Giá hiển thị là khoản dự trù cho cả nhóm, không phải báo giá vé. Chưa gồm lưu trú, đi đến Đà Lạt và hoạt động mua thêm.",
                routing == null ? "Giờ trong lịch là giờ đề xuất, chưa đối chiếu giờ mở cửa. Dự phòng di chuyển theo khu vực, chưa có tuyến đường hoặc giao thông thực tế."
                    : "Lịch tự kiểm tra các chặng có đủ tọa độ; chặng thiếu dữ liệu giữ dự phòng. Chỉ áp dụng giờ mở cửa có dữ liệu hỗ trợ; chưa xác nhận ngoại lệ ngày lễ hoặc vận hành thực tế.",
                "Nguồn xác nhận địa danh, không xác nhận tình trạng hoạt động hôm đi. Cần kiểm tra lại giờ mở cửa, giá và thời tiết."
            }
        };
        if (routing != null) result.Warnings.AddRange(routing.Warnings);
        if(nightArrival) result.Warnings.Add("Đến trước 06:00: chưa xác định nơi tiếp nhận/nghỉ ban đêm. Quyền gửi hành lý không xác nhận tiếp nhận lúc này; cần liên hệ nơi ở hoặc thu xếp chỗ nghỉ riêng, chi phí lưu trú ngoài ngân sách.");
        foreach(var p in placesForTrip.Where(OperationRisk))
            result.Warnings.Add($"{p.Name}: có cảnh báo nguồn về tình trạng tiếp đón chưa được giải quyết. Chưa tự xếp vào lịch; chỉ chọn sau khi xác nhận hoạt động ngày đi. Đây không phải kết luận địa điểm đang đóng cửa.");
        if (placesForTrip.Any(p => p.Published != null)) result.Warnings.Add("Danh mục đã duyệt được bổ sung vào tập chọn địa điểm. Khu vực được gợi ý theo tọa độ; thời lượng mặc định 60 phút là dự trù, không phải giờ phục vụ. Các điểm mới chưa có tuyến đường hoặc giờ mở cửa đã kiểm tra.");
        if(placesForTrip.Any(p=>p.Cluster=="outlying")) result.Warnings.Add("Các địa điểm ngoài phạm vi cụm tham quan chưa được xếp tự động. Cần phương án riêng về thời lượng và di chuyển; không coi mọi điểm ngoài phía nam/phía đông là trung tâm.");
        // Prefer a coherent area per day; center can fill spare slots without repeating visits.
        var areas = nature ? new[] { "south", "center", "east" } : new[] { "center", "south", "east" };
        if (request.StayArea != "center")
            areas = new[] { request.StayArea }.Concat(areas.Where(a => a != request.StayArea)).ToArray();
        // Allocate areas for the whole trip before selecting individual places.
        // A short arrival/departure day stays near the accommodation; preserve
        // longer excursions for days with more usable daylight.
        var shortDays = Enumerable.Range(1, request.NumberOfDays).ToDictionary(day => day, day =>
        {
            var (start,end) = ItineraryTimePolicy.Window(request,day,arrivalBuffer,departureBuffer);
            var reserved = new List<(int Start, int End)>();
            int? roomEnd = null, checkoutStart = null;
            if (request.NumberOfDays > 1 && day == 1 && checkIn.HasValue)
            {
                var roomStart = Math.Max((int)arrival.ToTimeSpan().TotalMinutes + arrivalBuffer, checkIn.Value);
                roomEnd = roomStart + 30;
                reserved.Add((roomStart, roomEnd.Value));
            }
            if (hasRoomPlan && day == request.NumberOfDays)
            {
                checkoutStart = CheckoutSlot(start,end,LunchSlot(day,start,end,roomEnd-30));
                reserved.Add((checkoutStart.Value - 30, checkoutStart.Value + 30));
            }
            var lunchSlot=LunchSlot(day,start,end,roomEnd-30);
            foreach (var meal in new[] { (Start: 420, End: 600, Minutes:60), (Start:lunchSlot.Start, End:900, Minutes:lunchSlot.Minutes), (Start:1080, End:1200, Minutes:60) })
            {
                var mealStart = Math.Max(start, meal.Start);
                foreach (var occupied in reserved.OrderBy(r => r.Start))
                    if (mealStart < occupied.End && mealStart + meal.Minutes > occupied.Start) mealStart = occupied.End;
                if (mealStart + meal.Minutes <= Math.Min(end, meal.End)) reserved.Add((mealStart, mealStart + meal.Minutes));
            }
            end = Math.Min(end, 1050);
            if (request.NumberOfDays > 1 && request.CanStoreLuggage != true)
            {
                if (roomEnd.HasValue) start = Math.Max(start, roomEnd.Value);
                if (checkoutStart.HasValue) end = Math.Min(end, checkoutStart.Value);
            }
            // Count only contiguous gaps that can hold a 60-minute visit plus
            // 30-minute transfers on both ends. Scattered waiting is not tour time.
            var cursor = start;
            var usableMinutes = 0;
            foreach (var occupied in reserved.OrderBy(r => r.Start))
            {
                var gapMinutes = Math.Min(end, occupied.Start) - cursor;
                if (gapMinutes >= 120) usableMinutes += gapMinutes - 60;
                cursor = Math.Max(cursor, occupied.End);
            }
            if (end - cursor >= 120) usableMinutes += end - cursor - 60;
            return day == 1 && localArrivalDay || usableMinutes < 240;
        });
        var dayAreas = new Dictionary<int, string>();
        var fullDayAreas = new Queue<string>(shortDays.Values.Any(shortDay => shortDay)
            ? areas.Where(area => area != request.StayArea).Concat(new[] { request.StayArea })
            : areas);
        foreach (var day in Enumerable.Range(1, request.NumberOfDays))
            dayAreas[day] = shortDays[day] ? request.StayArea : fullDayAreas.Dequeue();
        var stayLabel = request.StayArea == "south" ? "Tuyền Lâm / phía nam" : request.StayArea == "east" ? "Trại Mát / phía đông" : "trung tâm";
        bool IsGenericPlace(string? value) => string.IsNullOrWhiteSpace(value) ||
            new[] { "khach san", "homestay", "ben xe", "ben xe.", "san bay", "diem hen", "hotel" }.Contains(Normalize(value.Trim()));
        var missingPlaces = new List<string>();
        if (IsGenericPlace(request.ArrivalPlace)) missingPlaces.Add("nơi đến");
        if (IsGenericPlace(request.DeparturePlace)) missingPlaces.Add("nơi khởi hành");
        if (hasRoomPlan && IsGenericPlace(request.Accommodation)) missingPlaces.Add("nơi lưu trú");
        if (missingPlaces.Count > 0)
            result.Warnings.Add($"Cần bổ sung tên cụ thể và địa chỉ cho: {string.Join(", ", missingPlaces)}. Thông tin hiện tại chưa đủ để xác định điểm trên bản đồ.");
        if (new[] { request.ArrivalPlace, request.DeparturePlace }.Any(value =>
            !string.IsNullOrWhiteSpace(value) && (Normalize(value).Contains("nha xe") || Normalize(value).Contains("phuong trang"))))
            result.Warnings.Add("Với nơi đến/khởi hành bằng xe khách, hãy xác nhận đúng bến hoặc văn phòng, địa chỉ đón/trả trên vé. Tên nhà xe không đủ xác định điểm đón/trả; địa chỉ nhập chưa được đối chiếu bản đồ.");
        result.Warnings.Add($"Ưu tiên khu vực lưu trú {stayLabel}" +
            (string.IsNullOrWhiteSpace(request.Accommodation) ? "." : $" ({request.Accommodation.Trim()}).") +
            (request.AccommodationCatalogId.HasValue ? " Đã chọn nơi ở theo ID danh mục; tọa độ nếu có là vị trí đại diện, chưa xác minh tuyến hoặc cổng vào."
                : routing?.Points.ContainsKey("hotel") == true ? " Đã tìm được vị trí bản đồ khớp tên nơi ở trong khu vực Đà Lạt; cần đối chiếu đúng cơ sở." : " Lịch chưa gắn nơi ở với tọa độ để kiểm tra tuyến đi từ khách sạn."));
        if (hasRoomPlan)
        {
            if (!checkIn.HasValue)
                result.Warnings.Add("Chưa biết giờ được nhận phòng: cần xác nhận với nơi ở trước khi chốt hoạt động ngày đầu.");
            if (!checkOut.HasValue)
                result.Warnings.Add("Chưa biết hạn trả phòng: cần xác nhận với nơi ở trước khi chốt hoạt động ngày cuối.");
            result.Warnings.Add(request.CanStoreLuggage == true
                ? "Theo thông tin bạn nhập, nơi ở cho gửi hành lý. Có thể tham quan trước nhận phòng hoặc sau trả phòng."
                : "Chưa xác nhận gửi hành lý: không xếp tham quan trước giờ nhận phòng hoặc sau giờ trả phòng đã nhập; cần tự thu xếp hành lý khi thiếu giờ phòng.");
        }
        for (var dayNumber = 1; dayNumber <= request.NumberOfDays; dayNumber++)
        {
            var day = new AiItineraryDay { DayNumber = dayNumber };
            var area = dayAreas[dayNumber];
            var count = request.Pace == "relaxed" ? 2 : 3;
            void Record(Place p,string stage,string code,string reason)
            {
                if(recordDecisions && !result.SchedulerObservations.Any(o=>o.PlaceKey==p.Id && o.Step.DayNumber==dayNumber && o.Step.Stage==stage && o.Step.Code==code))
                    result.SchedulerObservations.Add(new(p.Id,p.Name,new(dayNumber,stage,code,reason)));
            }
            bool Eligible(Place p)
            {
                if(estimateExcludedNames?.Any(n=>DalatPlanningIdentity.SameName(n,p.Name))==true)
                {Record(p,"recovery","excluded_estimate","Không thử lại điểm đã bị loại trong lượt kiểm tra thời gian/điều kiện trước của phương án này.");return false;}
                if(PlannerPlaceSelection.AlreadySelected(p.Id,selectedIds)){Record(p,"filter","already_selected","Đã chọn ở ngày trước; không lặp lại địa điểm.");return false;}
                if (HoldReason(p) is { } hold)
                {
                    Record(p, "filter", hold, hold switch
                    {
                        "outside_scope" => "Ngoài cụm tham quan đang hỗ trợ.",
                        "held_operation" => "Có cảnh báo hoạt động chưa giải quyết.",
                        _ => "Số thứ tự địa điểm khác yêu cầu, không thay Dinh I bằng Dinh II."
                    });
                    return false;
                }
                if(shortDays[dayNumber] && (p.Cluster!=request.StayArea || p.Minutes>90))
                {Record(p,"filter",p.Cluster!=request.StayArea?"short_day_area":"short_day_duration",p.Cluster!=request.StayArea?"Ngày ngắn chỉ xét điểm cùng khu vực lưu trú.":"Thời lượng vượt giới hạn điểm tham quan ngày ngắn.");return false;}
                return true;
            }
            var places = placesForTrip.Where(Eligible)
                .OrderByDescending(p => p.Cluster == area)
                .ThenBy(p=>IdentityRisk(p))
                .ThenByDescending(p => lightWalk && preferences.Contains(Normalize(p.Name)))
                .ThenByDescending(p => lightWalk && KgTravelProfiles.SupportsLightWalk(p.Experience))
                .ThenBy(p=>priorities.GetValueOrDefault(PlaceNameSearch.Key(p.Name),int.MaxValue))
                .ThenByDescending(p => preferences.Contains(Normalize(p.Name)) ||
                    PlaceNameSearch.DinhOrdinal(request.Preferences ?? "").HasValue && PlaceNameSearch.Matches(request.Preferences!, p.Name))
                .ThenByDescending(p => p.Experience!=null && KgTravelProfiles.MatchesPreferences(p.Experience.Tags,request.Preferences??""))
                .ThenByDescending(p => (nature && p.Category == "nature") || (culture && p.Category == "culture") || (food && p.Category == "food"))
                .ThenBy(p => p.Id).ToList();
            var (windowStart,windowEnd) = ItineraryTimePolicy.Window(request,dayNumber,arrivalBuffer,departureBuffer);
            int Start(AiItineraryDestination point) => (int)TimeOnly.ParseExact(point.ExpectedArrivalTime, "HH:mm").ToTimeSpan().TotalMinutes;
            void Add(string name, string type, int start, int minutes, string note, decimal? cost = null)
            {
                if (minutes <= 0 || start < 0 || start >= 1440 || start + minutes > 1440) return;
                day.Destinations.Add(new AiItineraryDestination
                {
                    LocationName = name, ActivityType = type,
                    ExpectedArrivalTime = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(start)).ToString("HH:mm"),
                    DurationMinutes = minutes, CostEstimation = cost, Notes = note
                });
            }
            int? roomStart = null, roomEnd = null, checkoutStart = null;
            var lunchSlot=LunchSlot(dayNumber,windowStart,windowEnd,request.NumberOfDays>1 && dayNumber==1 && checkIn.HasValue?Math.Max(windowStart,checkIn.Value):null);
            if (request.NumberOfDays > 1 && dayNumber == 1 && checkIn.HasValue)
            {
                roomStart = Math.Max((int)arrival.ToTimeSpan().TotalMinutes + arrivalBuffer, checkIn.Value);
                if (roomStart + 30 > 1440) throw new ArgumentException("Giờ đến quá muộn để nhận phòng trong ngày. Hãy xác nhận phương án nhận phòng qua đêm.");
                roomEnd = roomStart + 30;
                Add("Nhận phòng", "logistics", roomStart.Value, 30, "Giờ nhận phòng dự kiến theo mốc được nhận phòng bạn nhập. Liên hệ nơi ở nếu nhận muộn.");
            }
            if (hasRoomPlan && dayNumber == request.NumberOfDays)
            {
                checkoutStart = CheckoutSlot(windowStart,windowEnd,lunchSlot);
                Add("Thu xếp hành lý", "logistics", checkoutStart.Value - 30, 30,
                    "Dành riêng 30 phút tại nơi ở để thu xếp hành lý và kiểm tra đồ cá nhân; thời gian quay về nơi ở được tính riêng trước hoạt động này.");
                Add("Trả phòng", "logistics", checkoutStart.Value, 30, checkOut.HasValue
                    ? "Trả phòng trước hạn đã nhập; có thể làm sớm để dành thời gian ăn trưa và ra điểm khởi hành. Không cần đợi tới hạn cuối."
                    : "Giờ trả phòng chưa xác định. Đây là khung làm thủ tục đề xuất để kịp lịch về, không phải hạn trả phòng của khách sạn; cần xác nhận với nơi ở và điều chỉnh nếu cần.");
            }
            // Reserve essentials first; meals move around room appointments.
            void Meal(string name, int preferred, int latestEnd, decimal perPerson, string note,int minutes=60)
            {
                var start = ItineraryTimePolicy.MealStart(windowStart,preferred,minutes,day.Destinations.Select(d=>(Start(d),Start(d)+d.DurationMinutes!.Value)));
                if (start + minutes <= Math.Min(windowEnd, latestEnd))
                    Add(name, "meal", start, minutes, note, perPerson * request.NumberOfPeople);
            }
            var breakfastMinutes = checkoutStart.HasValue && checkoutStart.Value - 30 - 420 is >=30 and <60
                ? checkoutStart.Value - 30 - 420 : 60;
            Meal("Ăn sáng", 420, 600, 50000, breakfastMinutes < 60
                ? $"Bữa sáng gọn {breakfastMinutes} phút gần nơi ở trước khi thu xếp hành lý; cần chọn món phục vụ nhanh hoặc chuẩn bị mang theo. Không rút ngắn thủ tục trả phòng và thời gian ra điểm khởi hành."
                : "Gợi ý bánh mì hoặc món nóng gần nơi ở; chọn món phù hợp khẩu vị và nhu cầu ăn kiêng.", breakfastMinutes);
            Meal("Ăn trưa", lunchSlot.Start, 900, 80000, lunchSlot.Minutes==30
                ? "Bữa trưa gọn hoặc đồ ăn mang theo, dự kiến 30 phút gồm chuẩn bị và ăn. Cần xác nhận phục vụ kịp; không rút ngắn thời gian ra điểm khởi hành."
                : dayNumber==request.NumberOfDays && lunchSlot.Start<720
                    ? "Ăn trưa trước khi ra điểm khởi hành; ưu tiên quán gần nơi lấy hành lý. Cần chốt vị trí và thời gian phục vụ trước khi đi."
                    : dayNumber==1 && lunchSlot.Start<720
                        ? "Ăn trưa sớm sau khi gửi hành lý theo thông tin bạn cung cấp, để dành khoảng tham quan trước nhận phòng. Ưu tiên quán gần nơi ở; chưa mặc định được sử dụng phòng."
                        : dayNumber == 1 ? "Gợi ý cơm hoặc bún; ưu tiên ăn sau khi đến, trước khi đi tham quan."
                        : "Gợi ý cơm hoặc bún gần khu vực đang tham quan; dành thời gian nghỉ sau bữa ăn.",lunchSlot.Minutes);
            Meal("Ăn tối", 1080, 1200, 100000, $"Gợi ý cơm gia đình hoặc lẩu chia sẻ; chọn quán gần nơi lưu trú ở {stayLabel}.");

            var essentials = day.Destinations.Where(d => Start(d) < windowEnd && Start(d) + d.DurationMinutes > windowStart).OrderBy(Start).ToList();
            var gaps = ItineraryTimePolicy.Gaps(windowStart,windowEnd,essentials.Select(d=>(Start(d),Start(d)+(d.DurationMinutes??0))));
            var coffeeCount = 0;
            var visitCount = 0;
            var examined=new HashSet<string>();
            string? previousArea = null;
            string? previousPlace = routing?.Points.ContainsKey("hotel") == true ? "hotel" : null;
            foreach (var gap in gaps)
            {
                if (roomEnd.HasValue && gap.Start == roomEnd.Value) previousPlace = routing?.Points.ContainsKey("hotel") == true ? "hotel" : null;
                var available = gap.Start;
                if (request.CanStoreLuggage != true && roomEnd.HasValue) available = Math.Max(available, roomEnd.Value);
                // Daylight planning window, independent of the meal/departure time.
                var sightseeingEnd = Math.Min(gap.End, 1050);
                if (request.CanStoreLuggage != true && checkoutStart.HasValue) sightseeingEnd = Math.Min(sightseeingEnd, checkoutStart.Value);
                while (visitCount < count)
                {
                    int TravelTo(Place p) => routing?.Travel(previousPlace, p.Id, previousArea == null || previousArea == p.Cluster ? 30 : 60)
                        ?? (previousArea == null || previousArea == p.Cluster ? 30 : 60);
                    int VisitStart(Place p) => routing?.StartWithinHours(p.Id, available + TravelTo(p), p.Minutes) ?? available + TravelTo(p);
                    var returnToHotel = checkoutStart == gap.End || essentials.Any(e => Start(e) == gap.End && (e.LocationName == "Nhận phòng" || e.LocationName == "Thu xếp hành lý" || e.LocationName == "Ăn tối"));
                    int ReturnTime(Place p) => returnToHotel ? routing?.Travel(p.Id, "hotel", 30) ?? 30 : 30;
                    bool Fits(Place p)
                    {
                        if(selectedIds.Contains(p.Id)){Record(p,"selection","already_selected","Đã chọn trong lịch; không chọn lặp.");return false;}
                        examined.Add(p.Id);
                        if(dayNumber==1 && roomEnd.HasValue && gap.Start>=roomEnd.Value && p.Cluster!=request.StayArea)
                        {Record(p,"selection","after_checkin_area","Sau nhận phòng ngày đầu chỉ xét điểm cùng khu vực lưu trú.");return false;}
                        if(p.Category=="food" && coffeeCount>=1 && !preferences.Contains("ca phe"))
                        {Record(p,"selection","coffee_limit","Đã có một điểm cà phê/ăn uống; yêu cầu không ưu tiên thêm cà phê.");return false;}
                        if(!ItineraryTimePolicy.FitsVisit(VisitStart(p),p.Minutes,ReturnTime(p),sightseeingEnd))
                        {Record(p,"selection","window_insufficient",returnToHotel?"Không vừa khung trống sau khi chừa di chuyển và quay về nơi ở cho mốc tiếp theo.":"Không vừa khung trống sau khi chừa thời lượng tham quan và di chuyển.");return false;}
                        Record(p,"selection","fits_window","Vừa khung trống đang xét theo dự phòng của bộ xếp lịch.");return true;
                    }
                    var place = places.FirstOrDefault(Fits);
                    if (place == null) break;
                    var travel = TravelTo(place);
                    var start = VisitStart(place);
                    var routeKnown = previousPlace != null && routing?.Minutes.ContainsKey((previousPlace, place.Id)) == true;
                    var crossedMeal = day.Destinations.Any(d => d.ActivityType == "meal" && Start(d) <= available &&
                        Start(d) > day.Destinations.Where(v => v.ActivityType == "visit").Select(Start).DefaultIfEmpty(-1).Max());
                    var mapPoint = routing?.Points.GetValueOrDefault(place.Id);
                    var catalogPoint = routing?.Catalog.GetValueOrDefault(place.Id);
                    var displayPoint = catalogPoint?.DisplayPoint ?? mapPoint;
                    var evidence = routing?.Evidence(previousPlace, place.Id);
                    var travelNote = routing == null ? "" : routeKnown
                        ? $" Tuyến tham chiếu từ {routing!.Points[previousPlace!].Name}: dự trù {travel} phút theo OSRM ô tô (đã cộng dự phòng, không có giao thông trực tiếp)." +
                            (crossedMeal ? " Giả định ăn gần điểm xuất phát này; chưa tính tuyến từ quán ăn cụ thể." : "")
                        : $" Di chuyển trước điểm này: dự phòng {travel} phút, chưa đủ dữ liệu tuyến đường.";
                    var hoursNote = routing?.Hours.ContainsKey(place.Id) == true ? " Giờ tham quan nằm trong khung giờ mở cửa trên OpenStreetMap; cần xác nhận ngoại lệ ngày đi." : routing == null ? "" : " Chưa có giờ mở cửa phù hợp để kiểm tra tự động.";
                    day.Destinations.Add(new AiItineraryDestination
                    {
                        PlaceId = place.Id, LocationName = place.Name, Address = place.Published?.Address ?? place.Area, ActivityType = "visit",
                        DurationMinutes = place.Minutes, SourceUrl = place.Source ?? data.Source, SourceReviewedOn = place.Published?.ReviewedOn ?? data.ReviewedOn,
                        ExpectedArrivalTime = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(start)).ToString("HH:mm"),
                        Latitude = displayPoint?.Latitude ?? place.Published?.Latitude, Longitude = displayPoint?.Longitude ?? place.Published?.Longitude,
                        ActivitySummary = routing == null ? null : $"{place.Activity} {place.Advice}",
                        RouteChecked = routing == null ? null : routeKnown,
                        RouteEvidence = evidence,
                        AccessStatus = catalogPoint?.HasVerifiedCarAccess == true ? "verified" : "unverified",
                        OpeningHoursChecked = routing == null ? null : routing.Hours.ContainsKey(place.Id),
                        CostEstimation = null, Notes = $"{place.Activity} {place.Advice}" +
                            (place.Experience is {} xp ? $"\nThời lượng gợi ý: {xp.MinMinutes}–{xp.MaxMinutes} phút; xếp lịch {xp.DefaultMinutes} phút. Trải nghiệm: {string.Join(", ",xp.Tags.Select(KgTravelProfiles.TagLabel))}. {KgTravelProfiles.Assumption} Nguồn đặc điểm: {xp.SourceUrl} (đối chiếu {xp.CheckedAt:yyyy-MM-dd}).\n" : "") + travelNote + hoursNote +
                            (evidence == null ? "" : $" Kiểm tra tuyến: {evidence.Reason} Phiên bản dữ liệu đường: {evidence.DataVersion ?? "chưa rõ"}.") +
                            (evidence?.Status != "routed" ? "" : $" Chạy xe {evidence.DrivingMinutes} phút, dự phòng {evidence.BufferMinutes} phút; khoảng cách {evidence.Kilometers} km. Độ lệch tới đường: {evidence.FromSnapMeters:0} m / {evidence.ToSnapMeters:0} m. Kiểm tra: {evidence.CheckedAtUtc:O}.") +
                            (catalogPoint?.HasVerifiedCarAccess == true ? " Điểm tiếp cận ô tô đã có nguồn xác minh." : " Chưa xác minh cổng vào/bãi đỗ xe.") +
                            (mapPoint == null ? "" : $" Nguồn vị trí: https://www.openstreetmap.org/{mapPoint.OsmType}/{mapPoint.OsmId}.")
                    });
                    selectedIds.Add(place.Id);
                    Record(place,"selection","selected_initially","Được chọn ban đầu theo thứ tự ưu tiên và khung thời gian đang xét.");
                    if(IdentityRisk(place))
                        result.Warnings.Add($"{place.Name}: còn mâu thuẫn danh tính/chi nhánh đã ghi nhận. Đã hạ ưu tiên; điểm vẫn được chọn theo khu vực và khoảng thời gian còn lại. Cần chọn đúng cơ sở trước khi chốt chuyến đi.");
                    visitCount++;
                    if (place.Category == "food") coffeeCount++;
                    available = start + place.Minutes;
                    previousArea = place.Cluster;
                    previousPlace = place.Id;
                }
            }
            foreach(var remaining in places.Where(p=>!selectedIds.Contains(p.Id) && !examined.Contains(p.Id)))
            {
                if(visitCount>=count)Record(remaining,"capacity","not_considered_capacity","Chưa xét vì đã đủ số điểm tham quan của ngày.");
                else if(gaps.Count==0)Record(remaining,"capacity","no_available_window","Không có khung tham quan trống sau các mốc cố định, bữa ăn và nhận/trả phòng.");
            }
            // Bring lunch forward only when the morning visit has finished and
            // a full meal plus transfer fits without moving any fixed appointment.
            var lunch = day.Destinations.FirstOrDefault(d => d.LocationName == "Ăn trưa");
            if(dayNumber==1 && lunch!=null && Start(lunch)>=720 && day.Destinations.Any(d=>d.ActivityType=="visit" && Start(d)<Start(lunch)))
                lunch.Notes="Ăn trưa sau buổi tham quan, chọn quán gần khu vực đang ở; dành thời gian nghỉ và quay về nhận phòng nếu có lịch hẹn.";
            if (dayNumber > 1 && lunch != null && Start(lunch) == 720)
            {
                var morningVisit = day.Destinations.Where(d => d.ActivityType == "visit" && Start(d) < 720)
                    .OrderBy(Start).LastOrDefault();
                if (morningVisit != null && Start(morningVisit) + morningVisit.DurationMinutes <= 660 &&
                    !day.Destinations.Any(d => d != lunch && Start(d) < 750 && Start(d) + d.DurationMinutes > 690))
                {
                    lunch.ExpectedArrivalTime = "11:30";
                    lunch.Notes = "Ăn trưa sớm sau buổi tham quan, chọn quán gần khu vực đang ở. Dành thời gian nghỉ sau bữa ăn; cần xác nhận quán phục vụ vào giờ này.";
                }
            }
            if (visitCount < count)
                result.Warnings.Add($"Ngày {dayNumber}: xếp {visitCount} điểm tham quan sau khi dành thời gian cho bữa ăn và di chuyển; không ép đủ số điểm của ngày trọn vẹn.");
            if (dayNumber == 1)
            {
                var start = (int)arrival.ToTimeSpan().TotalMinutes;
                Add("Đến Đà Lạt · di chuyển từ điểm đến",
                    "logistics", start, Math.Min(arrivalBuffer, 1440 - start),
                    $"Nơi đến: {request.ArrivalPlace ?? "chưa xác định"}. Dự phòng di chuyển và chuẩn bị {arrivalBuffer} phút. " +
                    (nightArrival ? "Chưa xác nhận nơi ở tiếp nhận hoặc giữ hành lý vào ban đêm; chặng này chỉ dự trù di chuyển, không bảo đảm được vào nơi nghỉ."
                        : request.CanStoreLuggage == true && request.NumberOfDays > 1 ? "Có thể gửi hành lý tại nơi ở theo thông tin đã xác nhận."
                        : !hasRoomPlan && request.NumberOfDays > 1 ? "Nếu ở qua đêm, hãy xác nhận giờ nhận/trả phòng và chỗ giữ hành lý trước khi chốt các chặng."
                        : ""));
                var nightEnd=Math.Min(420,windowStart);
                var nightStart=start+arrivalBuffer;
                if(nightArrival && nightEnd>nightStart)
                    Add("Chờ qua đêm · chưa xác định nơi nghỉ","logistics",nightStart,nightEnd-nightStart,
                        "Chưa xác định nơi nghỉ hoặc tiếp nhận trong khoảng này. Cần xác nhận dịch vụ tiếp nhận ban đêm hoặc đặt thêm đêm trước; không mặc định được sử dụng phòng hay ngủ tại sảnh. Quyền gửi hành lý thông thường chưa đủ xác nhận. Chi phí lưu trú không nằm trong ngân sách dự trù.");
            }
            if (dayNumber == request.NumberOfDays)
            {
                var end = (int)departure.ToTimeSpan().TotalMinutes;
                Add("Di chuyển ra điểm khởi hành",
                    "logistics", Math.Max(0, end - departureBuffer), Math.Min(departureBuffer, end),
                    $"Nơi khởi hành: {request.DeparturePlace ?? "chưa xác định"}. Dự phòng {departureBuffer} phút cho di chuyển, lấy hành lý và thủ tục. Cần điều chỉnh theo chuyến bay/xe thực tế; đây không phải thời gian được bảo đảm.");
            }
            day.TransportEstimate = null;
            day.TransportNote = (request.Transport == "motorbike" ? "Xe máy" : "Taxi") + " · chưa có giá theo tuyến";
            // Explain substantial gaps after all fixed events are known. These slots
            // include transfer buffers; alternatives must reserve their own transfers.
            var scheduled = day.Destinations.OrderBy(Start).ToList();
            for (var index = 0; index + 1 < scheduled.Count; index++)
            {
                var gapStart = Math.Max(windowStart, Start(scheduled[index]) + (scheduled[index].DurationMinutes ?? 0));
                var gapEnd = Math.Min(windowEnd, Start(scheduled[index + 1]));
                if (gapEnd - gapStart < 60 && !(gapEnd - gapStart >= 30 && scheduled[index].ActivityType == "meal" && scheduled[index + 1].ActivityType == "visit")) continue;
                var waitingForRoom = request.NumberOfDays > 1 && dayNumber == 1 &&
                    roomStart.HasValue && gapEnd <= roomStart.Value && (request.CanStoreLuggage!=true || scheduled[index+1].LocationName=="Nhận phòng");
                var baggageUnresolved = request.CanStoreLuggage != true &&
                    (waitingForRoom || checkoutStart.HasValue && gapStart >= checkoutStart.Value + 30);
                var beforeCheckout = scheduled[index + 1].LocationName == "Trả phòng";
                var nextName = scheduled[index + 1].LocationName;
                var restTitle = nextName == "Ăn tối" ? "Nghỉ ngơi trước bữa tối"
                    : nextName == "Ăn trưa" ? "Nghỉ ngơi trước bữa trưa"
                    : nextName == "Ăn sáng" ? "Nghỉ ngơi trước bữa sáng"
                    : $"Nghỉ / chuẩn bị cho {nextName}";
                var requiredWait=waitingForRoom && request.CanStoreLuggage!=true;
                var transferOnly=gapEnd-gapStart<60 && scheduled[index+1].ActivityType=="visit";
                Add(beforeCheckout ? "Thu xếp hành lý / nghỉ trước trả phòng" : waitingForRoom ? requiredWait?"Chờ nhận phòng / nghỉ gần nơi ở":"Thời gian tự do trước nhận phòng" : transferOnly?$"Dự phòng di chuyển đến {nextName}":restTitle,
                    baggageUnresolved || requiredWait || beforeCheckout || transferOnly ? "logistics" : "rest", gapStart, gapEnd - gapStart,
                    beforeCheckout ? "Thu xếp hành lý, kiểm tra đồ cá nhân và chuẩn bị làm thủ tục trả phòng đúng giờ."
                    : baggageUnresolved
                        ? waitingForRoom
                            ? "Nghỉ gần nơi ở trước giờ nhận phòng. Giữ hành lý bên mình nếu nơi ở chưa xác nhận nhận giữ."
                            : "Giữ hành lý bên mình sau khi trả phòng và chuẩn bị cho chặng tiếp theo."
                        : waitingForRoom ? $"Theo thông tin bạn cung cấp, có thể gửi hành lý; khoảng này là thời gian tự do gần nơi ở trước {nextName.ToLowerInvariant()}, không bắt buộc ngồi chờ. Chưa sử dụng phòng trước giờ nhận."
                        : transferOnly ? $"Dự phòng {gapEnd-gapStart} phút để di chuyển và chuẩn bị trước {nextName}. Chưa xác minh tuyến hoặc thời gian đường đi thực tế."
                        : $"Dành thời gian nghỉ và di chuyển để kịp {nextName.ToLowerInvariant()} lúc {scheduled[index + 1].ExpectedArrivalTime}. Thời gian đường đi chưa được xác minh.");
            }
            day.Destinations = day.Destinations.OrderBy(Start).ToList();
            foreach (var appointment in day.Destinations.Where(d => d.LocationName is "Trả phòng" or "Nhận phòng"))
            {
                var previous = day.Destinations.LastOrDefault(d => d.ActivityType == "visit" && Start(d) < Start(appointment));
                if (previous != null)
                {
                    var task=appointment.LocationName=="Trả phòng"?"trả phòng":"nhận phòng";
                    previous.Condition = $"Cần có mặt tại nơi ở lúc {appointment.ExpectedArrivalTime} để {task}. Xác nhận chặng quay về và giữ đủ thời gian cho các hoạt động xen giữa; khoảng trống trước mốc này không phải thời gian đường đi. Nếu không kịp, bỏ điểm tham quan để ưu tiên {task}.";
                }
            }
            foreach(var logistics in day.Destinations.Where(d=>d.ActivityType=="logistics" && d.LocationName=="Di chuyển ra điểm khởi hành"))
                if(routing?.Points.ContainsKey("departure")!=true || routing?.Points.ContainsKey("hotel")!=true)
                    logistics.Condition="Chưa đối chiếu đủ vị trí nơi ở và đúng bến/văn phòng trên vé. Khoảng di chuyển là dự phòng, không bảo đảm kịp chuyến; cần chốt địa chỉ đón/trả thực tế.";
            result.Days.Add(day);
        }
        // Suggest alternatives after all mandatory visits are selected, avoiding later-day duplicates.
        if (request.Pace == "balanced")
        {
            var suggestedIds = new HashSet<string>(selectedIds);
            foreach (var day in result.Days)
            foreach (var rest in day.Destinations.Where(d => d.ActivityType == "rest"))
            {
                // Do not encourage extra travel while room/luggage constraints are unresolved.
                if (request.NumberOfDays > 1 && request.CanStoreLuggage != true &&
                    ((day.DayNumber == 1 && !checkIn.HasValue) || day.DayNumber == request.NumberOfDays)) continue;
                var area = dayAreas[day.DayNumber];
                var alternative = placesForTrip.FirstOrDefault(p => p.Cluster == area && !suggestedIds.Contains(p.Id) &&
                    !OperationRisk(p) &&
                    (day.DayNumber!=1 || !checkIn.HasValue || TimeSpan.Parse(rest.ExpectedArrivalTime).TotalMinutes<checkIn.Value+30 || p.Cluster==request.StayArea) &&
                    (!shortDays[day.DayNumber] || p.Minutes <= 90) &&
                    p.Minutes + 60 <= rest.DurationMinutes &&
                    // Finish sightseeing by 17:30; the return transfer may follow.
                    TimeSpan.Parse(rest.ExpectedArrivalTime).TotalMinutes + 30 + p.Minutes <= 1050 &&
                    (p.Category != "food" || !day.Destinations.Any(d => placesForTrip.Any(x => x.Id == d.PlaceId && x.Category == "food"))));
                if (alternative == null) continue;
                suggestedIds.Add(alternative.Id);
                rest.AlternativeSuggestion = $"Có thể thay khoảng nghỉ bằng {alternative.Name} ({alternative.Minutes} phút), " +
                    "chừa thêm 60 phút đi–về. Đây chỉ là gợi ý chưa xếp vào lịch; cần kiểm tra đường đi, giờ mở cửa và giá trước khi chọn. " +
                    $"Nguồn: {alternative.Source ?? data.Source}";
            }
        }
        result.EstimatedActivityTotal = result.Days.Sum(d => d.Destinations.Sum(p => p.CostEstimation ?? 0) + (d.TransportEstimate ?? 0));
        if (routing != null)
        {
            var visits = result.Days.SelectMany(d => d.Destinations).Where(d => d.ActivityType == "visit").ToList();
            var checkedRoutes = visits.Count(d => d.Notes.Contains("theo OSRM ô tô"));
            result.PlanningMethod = checkedRoutes > 0 ? "Lịch trình có kiểm tra tuyến ô tô tự động" : "Lịch trình theo khu vực · di chuyển còn dùng dự phòng";
            result.Warnings.Add($"Đã dùng thời gian OSRM cho {checkedRoutes}/{visits.Count} chặng tới điểm tham quan. Các bữa ăn chưa có quán cụ thể, giả định ăn gần điểm trước đó; chưa kiểm chứng toàn bộ hành trình từ cửa đến cửa.");
        }
        if (request.Budget.HasValue && result.EstimatedActivityTotal > request.Budget.Value)
            result.Warnings.Add($"Riêng ăn uống đã vượt ngân sách {request.Budget.Value.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))}đ. Cần điều chỉnh trước khi chốt.");
        else if (request.Budget.HasValue)
            result.Warnings.Add("Chưa đủ giá tham quan và lưu trú để kết luận chuyến đi nằm trong ngân sách.");
        AiItineraryService.ValidateGeneratedData(new AiSaveRequest { GeneratedData = result });
        return result;
    }
}
