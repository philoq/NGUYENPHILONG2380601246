namespace TravelPlannerAPI.Services;
public sealed class AiBusyException() : Exception("AI đang xử lý yêu cầu khác. Vui lòng thử lại sau 5 giây.");
