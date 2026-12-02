using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services;

// Destination-independent time rules. Place selection, routes and prices belong to regional data.
public static class ItineraryTimePolicy
{
    public const int ArrivalBuffer = 60;
    public const int DepartureBuffer = 90;
    public static int Minute(string value) => TimeOnly.TryParseExact(value,"HH:mm",out var t)
        ? t.Hour*60+t.Minute : throw new ArgumentException("Giờ phải có dạng HH:mm.");
    public static int? HotelTime(string? value) => string.IsNullOrWhiteSpace(value) ? null : Minute(value);
    public static bool RequiresCheckout(AiItineraryRequest request) => request.NumberOfDays>1 &&
        (request.AccommodationCatalogId.HasValue || !string.IsNullOrWhiteSpace(request.AccommodationGooglePlaceId) ||
         !string.IsNullOrWhiteSpace(request.Accommodation) || !string.IsNullOrWhiteSpace(request.CheckInTime) || !string.IsNullOrWhiteSpace(request.CheckOutTime));
    public static (int Start,int End) Window(AiItineraryRequest request,int day,int arrivalBuffer=ArrivalBuffer,int departureBuffer=DepartureBuffer) =>
        (day==1?Math.Max(420,Minute(request.ArrivalTime)+arrivalBuffer):420,
         day==request.NumberOfDays?Math.Min(1140,Minute(request.DepartureTime)-departureBuffer):1140);
    public static (int Start,int Minutes) LunchSlot(AiItineraryRequest request,int day,int start,int end,int? roomStart,int standardStart=720,int minutes=60)
    {
        if(day==request.NumberOfDays && end<780) {
            if(end>=720)return(end-60,60);
            if(end>=690)return(end-30,30);
        }
        var early=Math.Max(660,start);
        if(day==1 && request.Pace=="balanced" && request.CanStoreLuggage==true && start>=600 && early<720 &&
            roomStart.HasValue && roomStart.Value-early>=180)return(early,60);
        return(standardStart,minutes);
    }
    public static int CheckoutSlot(int start,int end,(int Start,int Minutes) lunch,int? checkOut,int departure,int departureBuffer=DepartureBuffer)
    {
        var original=Math.Max(30,Math.Min(checkOut??end,departure-departureBuffer)-30);
        if(!checkOut.HasValue && lunch.Start+lunch.Minutes<=end && lunch.Start-60>=start)original=Math.Min(original,lunch.Start-30);
        if(lunch.Start is >=660 and <720 && lunch.Start+lunch.Minutes<=end && lunch.Start-30>=start)original=Math.Min(original,Math.Max(30,lunch.Start-30));
        return original;
    }
    public static int MealStart(int windowStart,int preferred,int duration,IEnumerable<(int Start,int End)> occupied)
    {
        var start=Math.Max(windowStart,preferred);
        foreach(var slot in occupied.OrderBy(s=>s.Start))if(start<slot.End && start+duration>slot.Start)start=slot.End;
        return start;
    }
    public static List<(int Start,int End)> Gaps(int start,int end,IEnumerable<(int Start,int End)> occupied)
    {
        var result=new List<(int Start,int End)>();var cursor=start;
        foreach(var slot in occupied.Where(s=>s.Start<end && s.End>start).OrderBy(s=>s.Start)) {
            if(slot.Start>cursor)result.Add((cursor,Math.Min(end,slot.Start)));
            cursor=Math.Max(cursor,slot.End);
        }
        if(cursor<end)result.Add((cursor,end));return result;
    }
    public static bool FitsVisit(int start,int duration,int returnMinutes,int end) => start+duration+returnMinutes<=end;
    public static void ValidateWindow(AiItineraryRequest input,AiItineraryResponse plan)
    {
        var checkIn=HotelTime(input.CheckInTime);var checkOut=HotelTime(input.CheckOutTime);
        static AiItineraryDestination? Find(AiItineraryDay day,string name) {
            var rows=day.Destinations.Where(d=>d.LocationName==name && d.ActivityType=="logistics").Take(2).ToArray();
            return rows.Length==1?rows[0]:null;
        }
        AiItineraryDestination? room=null,checkout=null,packing=null;
        if(input.NumberOfDays>1 && checkIn.HasValue) {
            room=Find(plan.Days.First(),"Nhận phòng");
            if(room==null || Minute(room.ExpectedArrivalTime)!=Math.Max(Minute(input.ArrivalTime)+ArrivalBuffer,checkIn.Value) || room.DurationMinutes!=30)
                throw new ArgumentException("Mốc nhận phòng đã thiếu hoặc thay đổi; hãy tạo lại lịch theo giờ phòng.");
        }
        if(RequiresCheckout(input)) {
            var final=plan.Days.Last();
            checkout=Find(final,"Trả phòng");
            packing=Find(final,"Thu xếp hành lý");
            if(checkout==null || packing==null || checkout.DurationMinutes!=30 || packing.DurationMinutes!=30 ||
                Minute(packing.ExpectedArrivalTime)+30!=Minute(checkout.ExpectedArrivalTime) ||
                Minute(checkout.ExpectedArrivalTime)+30>Math.Min(checkOut??1440,Minute(input.DepartureTime)-DepartureBuffer))
                throw new ArgumentException("Thiếu thời gian thu xếp hành lý hoặc trả phòng trước hạn và giờ về; hãy tạo lại lịch.");
        }
        foreach(var day in plan.Days) {
            var previousEnd=-1;
            foreach(var d in day.Destinations) {
                var start=Minute(d.ExpectedArrivalTime);var end=start+(d.DurationMinutes??1);
                if(start<previousEnd || end>1440)throw new ArgumentException("Các hoạt động chồng giờ hoặc vượt ngày; hãy điều chỉnh lịch.");
                previousEnd=end;
            }
            var window=Window(input,day.DayNumber);
            foreach(var d in day.Destinations.Where(d=>d.ActivityType!="logistics"))
                if(Minute(d.ExpectedArrivalTime)<window.Start || d.DurationMinutes is int duration && Minute(d.ExpectedArrivalTime)+duration>window.End)
                    throw new ArgumentException("Hoạt động ngoài khung giờ đến/về sau khi chừa thời gian chuẩn bị. Hãy tạo lại lịch.");
            if(input.CanStoreLuggage!=true)foreach(var d in day.Destinations.Where(d=>d.ActivityType=="visit"))
                if(day.DayNumber==1 && room!=null && Minute(d.ExpectedArrivalTime)<Minute(room.ExpectedArrivalTime)+30 ||
                    day.DayNumber==input.NumberOfDays && packing!=null && Minute(d.ExpectedArrivalTime)+(d.DurationMinutes??0)>Minute(packing.ExpectedArrivalTime))
                    throw new ArgumentException("Chưa xác nhận gửi hành lý; hoạt động tham quan vượt khung nhận/trả phòng.");
        }
    }
}
