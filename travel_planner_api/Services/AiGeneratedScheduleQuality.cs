using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Applies to fresh model output, not legacy saved trips or the curated scheduler.
public static class AiGeneratedScheduleQuality
{
    private static readonly HashSet<string> NonPlaceNames=new(new[]{"Ăn sáng","Ăn trưa","Ăn tối","Nghỉ ngơi","Nghỉ ngơi / thời gian tự do","Thời gian tự do","Nhận phòng","Trả phòng","Di chuyển","Di chuyển từ điểm đến","Di chuyển ra điểm khởi hành","Thu xếp hành lý"}.Select(LocationCatalogService.Key));
    internal static bool IsNonPlace(AiItineraryDestination item)=>NonPlaceNames.Contains(LocationCatalogService.Key(item.LocationName));
    public static bool NeedsPlaceReview(AiItineraryResponse plan)=>plan.RequiresPlaceReview || plan.Days.Any(day=>
        plan.UnscheduledSuggestions.Any(s=>s.DayNumber==day.DayNumber && s.Place.ActivityType=="visit") &&
        !day.Destinations.Any(p=>p.ActivityType=="visit"));
    public static void Validate(AiItineraryResponse plan,bool allowMissingDuration=false)
    {
        AiItineraryService.ValidateGeneratedData(new(){GeneratedData=plan});
        var visits=new HashSet<string>();var missing=false;
        foreach(var day in plan.Days) {
            int end=-1;
            foreach(var item in day.Destinations) {
                if(item.ActivityType is not("visit" or "meal" or "rest" or "transfer" or "logistics"))
                    throw new ArgumentException("Mỗi hoạt động cần activityType hợp lệ.");
                var start=ActivityScheduleGuard.ParseTime(item.ExpectedArrivalTime);var minute=start.Hour*60+start.Minute;
                if(minute<end)throw new ArgumentException("Thời lượng hoạt động gây chồng giờ hoặc sai thứ tự; hãy chừa khoảng di chuyển.");
                if(item.DurationMinutes==null) {
                    if(!allowMissingDuration)throw new ArgumentException("Thiếu durationMinutes dạng số nguyên riêng cho từng hoạt động; không chỉ ghi thời lượng trong notes.");
                    missing=true;end=minute+1;
                } else {
                    end=minute+item.DurationMinutes.Value;
                    if(end>1440)throw new ArgumentException("Hoạt động vượt cuối ngày; cần rút ngắn hoặc chuyển sang ngày khác.");
                }
                if(item.ActivityType=="visit" && !IsNonPlace(item) && !visits.Add(PlaceNameSearch.Key(item.LocationName)))
                    throw new ArgumentException($"Điểm tham quan '{item.LocationName}' bị lặp tại ngày {day.DayNumber}, {item.ExpectedArrivalTime}; hãy chọn điểm khác.");
            }
        }
        if(missing)plan.Warnings.Add("Model vẫn thiếu thời lượng sau một lượt sửa. Các mục đó có giờ kết thúc chưa xác định; chưa kiểm tra đầy đủ chồng giờ hoặc di chuyển.");
        plan.Warnings.Add("Khoảng trống giữa các hoạt động chưa xác nhận đủ thời gian di chuyển; không dùng thời gian đường đi do AI mô tả làm bằng chứng.");
    }
    public static void SeparateUnverified(AiItineraryResponse plan)
    {
        plan.RequiresPlaceReview=false;
        foreach(var day in plan.Days) {
            var excluded=day.Destinations.Where(p=>!IsNonPlace(p) && p.PlaceValidation?.Status!="catalog_matched").ToArray();
            foreach(var item in excluded) {
                plan.UnscheduledSuggestions.Add(new(day.DayNumber,item,
                    "Chưa đối chiếu được duy nhất tên và địa chỉ với danh mục đã duyệt; chỉ là gợi ý ngoài lịch, không kết luận địa điểm không tồn tại."));
                day.Destinations.Remove(item);
            }
            if(day.Destinations.Count==0 || excluded.Any(p=>p.ActivityType=="visit") && !day.Destinations.Any(p=>p.ActivityType=="visit"))
                plan.RequiresPlaceReview=true;
        }
        if(plan.UnscheduledSuggestions.Count>0)plan.Warnings.Add($"Đã giữ {plan.UnscheduledSuggestions.Count} gợi ý địa điểm ngoài lịch chính vì chưa đủ bằng chứng. Chưa có lịch tham quan hoàn chỉnh cho các khoảng này.");
        if(plan.Days.Any(d=>d.Destinations.Count==0))plan.Warnings.Add("Có ngày chưa có hoạt động đủ điều kiện xếp lịch. Chưa thể lưu phương án này; cần bổ sung hoặc duyệt địa điểm trước khi tạo lại.");
        else if(plan.RequiresPlaceReview)plan.Warnings.Add("Có ngày chỉ còn ăn/nghỉ hoặc hậu cần sau khi tách các điểm tham quan chưa đối chiếu. Chưa đủ địa điểm để hoàn tất và lưu lịch; cần bổ sung danh mục rồi tạo lại.");
    }
}
