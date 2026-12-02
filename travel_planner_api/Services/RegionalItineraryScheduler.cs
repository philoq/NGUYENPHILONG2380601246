using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

public sealed record RegionalScheduleProfile(string Key,string Label,int MaxDays,int VisitMinutes,int CafeMinutes,int MealMinutes,
    int DinnerMinutes,int TransferMinutes,int VisitsPerDay,int RelaxedVisitsPerDay,int CafesPerDay,
    int BreakfastStart,int LunchStart,int DinnerStart,int FirstVisitStart,int SecondVisitStart,int CafeStart,int SightseeingEnd,
    double ClusterRadiusKm=2.5,double MaxInterVisitKm=12);

// Consumes regional configuration and an approved pool, without provincial place names.
public static class RegionalItineraryScheduler
{
    public static bool Apply(AiItineraryRequest input,AiItineraryResponse plan,IReadOnlyList<ModelCatalogChoice> choices,RegionalScheduleProfile profile)
    {
        if(LocationCatalogService.Key(input.Destination)!=profile.Key || input.NumberOfDays<1 || input.NumberOfDays>profile.MaxDays)return false;
        if(profile.VisitMinutes<=0 || profile.CafeMinutes<=0 || profile.MealMinutes<=0 || profile.DinnerMinutes<=0 || profile.TransferMinutes<0 || !double.IsFinite(profile.MaxInterVisitKm) || profile.MaxInterVisitKm<=0)
            throw new InvalidOperationException("Cấu hình thời lượng điểm đến không hợp lệ.");
        var arrival=ItineraryTimePolicy.Minute(input.ArrivalTime);var departure=ItineraryTimePolicy.Minute(input.DepartureTime);
        var checkIn=ItineraryTimePolicy.HotelTime(input.CheckInTime);var checkOut=ItineraryTimePolicy.HotelTime(input.CheckOutTime);
        if(input.NumberOfDays==1 && departure-arrival<ItineraryTimePolicy.ArrivalBuffer+ItineraryTimePolicy.DepartureBuffer+60)
            throw new ArgumentException("Khung giờ chuyến một ngày không đủ thời gian di chuyển, chuẩn bị và bữa ăn.");
        var preferred=plan.Days.SelectMany(d=>d.Destinations).Select(d=>d.PlaceId).Where(id=>id!=null).Distinct().ToList();
        var holds=choices.Select(c=>(Choice:c,Reason:PlannerPlaceSelection.HoldReason(c,profile.Key,input.Preferences))).Where(p=>p.Reason!=null).ToArray();
        foreach(var day in plan.Days)foreach(var item in day.Destinations.Where(d=>holds.Any(h=>h.Choice.PlaceId==d.PlaceId)).ToArray()) {
            day.Destinations.Remove(item);
            plan.UnscheduledSuggestions.Add(new(day.DayNumber,item,"Ứng viên bị giữ lại bởi kiểm tra dữ liệu chọn điểm; chưa đưa vào lịch tự động."));
        }
        var eligible=choices.Where(c=>!holds.Any(h=>h.Choice.PlaceId==c.PlaceId)).DistinctBy(c=>c.PlaceId).ToArray();
        var groups=PlannerPlaceSelection.Groups(eligible,profile.ClusterRadiusKm);
        var attractions=eligible.Where(c=>c.Kind=="attraction").ToArray();
        var fullDays=arrival<=420 && departure>=1200 && checkIn==null && checkOut==null;
        if(attractions.Length==0 || fullDays && attractions.Length<input.NumberOfDays*profile.VisitsPerDay) {
            if(holds.Length>0)plan.Warnings.Add("Một số địa điểm bị giữ lại do mâu thuẫn hoặc thiếu dữ liệu vị trí; chưa tự xếp lại các điểm này.");
            plan.Warnings.Add("Chưa đủ điểm tham quan đã duyệt để cân bằng lịch; chưa tự thay bằng nhiều quán cà phê.");return false;
        }
        var cafes=eligible.Where(c=>c.Kind=="cafe").ToArray();
        var restaurants=eligible.Where(c=>c.Kind=="restaurant").ToArray();
        var used=new HashSet<string>();var days=new List<AiItineraryDay>();
        for(var dayNumber=1;dayNumber<=input.NumberOfDays;dayNumber++) {
            var window=ItineraryTimePolicy.Window(input,dayNumber);
            if(window.End<=window.Start)throw new ArgumentException($"Ngày {dayNumber} không còn thời gian sau dự phòng đến/về; cần điều chỉnh giờ chuyến đi.");
            var day=new AiItineraryDay{DayNumber=dayNumber};days.Add(day);
            ModelCatalogChoice? previousPlace=null;
            var dayAnchor=eligible.FirstOrDefault(p=>p.PlaceId=="catalog:"+input.AccommodationCatalogId)?.Planning;
            IEnumerable<ModelCatalogChoice> Ordered(IEnumerable<ModelCatalogChoice> candidates)=>PlannerPlaceSelection.Rank(candidates,input.Preferences,preferred,
                previousPlace?.Planning??dayAnchor,groups,previousPlace?.PlaceId);
            int Start(AiItineraryDestination d)=>ItineraryTimePolicy.Minute(d.ExpectedArrivalTime);
            void Add(string name,string type,int start,int duration,string notes,ModelCatalogChoice? place=null) {
                if(start<0 || start+duration>1440)throw new ArgumentException("Mốc nhận/trả phòng hoặc di chuyển vượt ngày; cần xác nhận phương án qua đêm.");
                day.Destinations.Add(new(){LocationName=name,Address=place?.Address??"",PlaceId=place?.PlaceId,ActivityType=type,
                    ExpectedArrivalTime=TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(start)).ToString("HH:mm"),DurationMinutes=duration,
                    Notes=place?.GroundedNotes??notes});
            }
            if(dayNumber==1)Add("Di chuyển từ điểm đến","logistics",arrival,ItineraryTimePolicy.ArrivalBuffer,
                $"Đến {profile.Label}. Nơi đến: {input.ArrivalPlace??"chưa xác định"}. Dự phòng 60 phút di chuyển và chuẩn bị; chưa phải thời gian đường đi đã xác minh.");
            int? roomEnd=null,checkoutStart=null;
            if(dayNumber==1 && input.NumberOfDays>1 && checkIn.HasValue) {
                var start=Math.Max(arrival+ItineraryTimePolicy.ArrivalBuffer,checkIn.Value);roomEnd=start+30;
                Add("Nhận phòng","logistics",start,30,"Giờ được nhận phòng do bạn cung cấp; dành 30 phút thủ tục. Liên hệ nơi ở nếu nhận muộn.");
            }
            var lunch=ItineraryTimePolicy.LunchSlot(input,dayNumber,window.Start,window.End,roomEnd-30,profile.LunchStart,profile.MealMinutes);
            if(dayNumber==input.NumberOfDays && ItineraryTimePolicy.RequiresCheckout(input)) {
                checkoutStart=ItineraryTimePolicy.CheckoutSlot(window.Start,window.End,lunch,checkOut,departure);
                if(checkoutStart-30<window.Start)throw new ArgumentException("Không đủ thời gian thu xếp hành lý và trả phòng trước giờ về. Cần điều chỉnh giờ hoặc xác nhận phương án riêng.");
                Add("Thu xếp hành lý","logistics",checkoutStart.Value-30,30,"Dành riêng thời gian tại nơi ở để thu xếp hành lý; không coi đây là thời gian di chuyển về nơi ở.");
                Add("Trả phòng","logistics",checkoutStart.Value,30,checkOut.HasValue?"Trả trước hạn do bạn nhập; có thể làm sớm để kịp chuyến về.":"Đây là giờ đề xuất, chưa biết hạn trả phòng thực tế; cần xác nhận với nơi ở.");
            }
            if(dayNumber==input.NumberOfDays)Add("Di chuyển ra điểm khởi hành","logistics",departure-ItineraryTimePolicy.DepartureBuffer,ItineraryTimePolicy.DepartureBuffer,
                $"Nơi khởi hành: {input.DeparturePlace??"chưa xác định"}. Chừa 90 phút di chuyển và thủ tục; cần kiểm tra theo sân bay/bến xe thực tế, không bảo đảm kịp chuyến.");
            void Meal(string name,int preferredTime,int latestEnd,int minutes,ModelCatalogChoice? restaurant=null) {
                var start=ItineraryTimePolicy.MealStart(window.Start,preferredTime,minutes,day.Destinations.Select(d=>(Start(d),Start(d)+d.DurationMinutes!.Value)));
                if(start+minutes<=Math.Min(window.End,latestEnd))Add(restaurant?.Name??name,"meal",start,minutes,
                    "Chọn bữa ăn gần khu vực đang ở, phù hợp khẩu vị và nhu cầu ăn kiêng; chưa xác định vị trí quán hoặc thời gian phục vụ.",restaurant);
            }
            var breakfast=checkoutStart.HasValue && checkoutStart.Value-30-window.Start is >=30 and <45?checkoutStart.Value-30-window.Start:profile.MealMinutes;
            Meal("Ăn sáng",profile.BreakfastStart,600,breakfast);
            Meal("Ăn trưa",lunch.Start,900,lunch.Minutes);
            Meal("Ăn tối",profile.DinnerStart,1200,profile.DinnerMinutes,Ordered(restaurants).Skip((dayNumber-1)%Math.Max(1,restaurants.Length)).FirstOrDefault());
            bool TryPlace(ModelCatalogChoice place,int preferredTime,int duration) {
                if(PlannerPlaceSelection.AlreadySelected(place.PlaceId,used))return false;
                if(PlannerPlaceSelection.Distance(previousPlace?.Planning,place.Planning)>profile.MaxInterVisitKm)return false;
                var startBound=window.Start;var endBound=Math.Min(window.End,profile.SightseeingEnd);
                if(input.CanStoreLuggage!=true) {
                    if(roomEnd.HasValue)startBound=Math.Max(startBound,roomEnd.Value);
                    if(checkoutStart.HasValue)endBound=Math.Min(endBound,checkoutStart.Value-30);
                }
                foreach(var gap in ItineraryTimePolicy.Gaps(startBound,endBound,day.Destinations.Select(d=>(Start(d),Start(d)+d.DurationMinutes!.Value)))) {
                    var start=Math.Max(preferredTime,gap.Start+profile.TransferMinutes);
                    if(!ItineraryTimePolicy.FitsVisit(start,duration,profile.TransferMinutes,gap.End))continue;
                    Add(place.Name,"visit",start,duration,ApprovedActivityContent.Fallback,place);used.Add(place.PlaceId);previousPlace=place;return true;
                }
                return false;
            }
            var count=input.Pace=="relaxed"?profile.RelaxedVisitsPerDay:profile.VisitsPerDay;
            for(var i=0;i<count;i++) {
                var preferredTime=i==0?profile.FirstVisitStart:profile.SecondVisitStart;
                if(!Ordered(attractions).Any(p=>TryPlace(p,preferredTime,p.Planning?.SuggestedMinutes is >=15 and <=240? p.Planning.SuggestedMinutes.Value:profile.VisitMinutes)))break;
            }
            for(var i=0;i<profile.CafesPerDay;i++)if(!Ordered(cafes).Any(p=>TryPlace(p,profile.CafeStart,profile.CafeMinutes)))break;
            day.Destinations=day.Destinations.OrderBy(Start).ToList();
            if(!day.Destinations.Any(d=>d.ActivityType=="visit"))plan.Warnings.Add($"Ngày {dayNumber}: không xếp tham quan vì phải giữ bữa ăn, mốc phòng và dự phòng đến/về; không ép đủ số điểm.");
        }
        plan.Days=days;plan.UnscheduledSuggestions.Clear();plan.RequiresPlaceReview=false;
        plan.Title=$"{profile.Label} {input.NumberOfDays} ngày · {input.NumberOfPeople} người";
        plan.Estimation=null;plan.EstimatedActivityTotal=null;
        plan.PlanningMethod=$"{profile.Label} · lịch theo khung thời gian dùng chung";
        if(holds.Length>0)plan.Warnings.Add($"Giữ lại {holds.Length} ứng viên chưa đủ điều kiện xếp tự động: "+string.Join("; ",holds.Select(h=>$"{h.Choice.Name} ({PlannerPlaceSelection.HoldLabel(h.Reason)})"))+".");
        plan.Warnings.Add("Ưu tiên điểm gần nhau bằng tọa độ đại diện và nhóm có giới hạn khoảng cách; không phải tuyến đường hoặc đơn vị hành chính. Điểm ăn uống thiếu tọa độ chưa được đối chiếu khoảng cách.");
        plan.Warnings.Add("Dùng quy tắc chung: giữ giờ đến/về, mốc nhận/trả phòng, dành bữa ăn trước khi xếp tham quan; giảm điểm khi không vừa. Dự phòng 30 phút trước/sau mỗi điểm là giả định, không xác minh đường đi hoặc giờ mở cửa.");
        if(ItineraryTimePolicy.RequiresCheckout(input) && !checkIn.HasValue)plan.Warnings.Add("Giờ nhận phòng chưa xác định; cần tự thu xếp hành lý trước khi tham quan. Không mặc định được nhận phòng sớm.");
        if(input.CanStoreLuggage!=true && (checkIn.HasValue || checkOut.HasValue))plan.Warnings.Add("Chưa xác nhận gửi hành lý: không xếp tham quan trước nhận phòng hoặc sau phần thu xếp hành lý/trả phòng.");
        if(arrival<360)plan.Warnings.Add("Đến trước 06:00: chưa xác nhận nơi tiếp nhận/nghỉ ban đêm; cần thu xếp riêng, chi phí lưu trú ngoài ngân sách.");
        AiGeneratedScheduleQuality.Validate(plan);ItineraryTimePolicy.ValidateWindow(input,plan);return true;
    }
}
