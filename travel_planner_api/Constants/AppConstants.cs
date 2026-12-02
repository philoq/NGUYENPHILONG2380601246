namespace TravelPlannerAPI.Constants
{
    public static class AppConstants
    {
        public static class ErrorMessages
        {
            public const string PropertyNotFound = "Property not found.";
            public const string InvalidDates = "Invalid dates.";
            public const string InvalidOrderInfo = "Invalid order info.";
            public const string BookingNotPending = "Booking is not pending.";
            public const string BookingAlreadyCancelled = "Booking is already cancelled.";
            public const string BookingNotFound = "Không tìm thấy đơn đặt phòng.";
            public const string NotBookingOwner = "Chỉ người đặt phòng mới có quyền thao tác.";
            public const string RoomNotPaid = "Chỉ có thể thêm phòng đã hoàn tất thanh toán.";
            public const string ItineraryNotFound = "Không tìm thấy chuyến đi.";
            public const string NotItineraryLeaderToAdd = "Bạn không phải là Trưởng nhóm của chuyến đi này nên không có quyền thêm.";
            public const string NoDaysInItinerary = "Chuyến đi chưa có ngày nào. Vui lòng vào lịch trình tạo ít nhất 1 ngày trước khi thêm khách sạn.";
            public const string PropertyAlreadyAddedToItinerary = "Khách sạn này đã được thêm vào chuyến đi từ trước.";
            public const string ExpenseNotFound = "Không tìm thấy chi phí";
            public const string NotAuthorizedToEditExpense = "Bạn không có quyền sửa chi phí này!";
            public const string ItineraryDoesNotExist = "Chuyến đi không tồn tại!";
            public const string NotInItineraryCannotAddExpense = "Cảnh báo: Bạn không tham gia chuyến đi này, không được phép thêm chi phí!";
            public const string NotAuthorizedToDeleteExpense = "Bạn không có quyền xóa chi phí này!";
            public const string GeminiApiKeyNotFound = "Gemini ApiKey not found in configuration.";
            public const string ItineraryNotFoundEx = "Không tìm thấy chuyến đi này!";
            public const string NotAuthorizedToAddDay = "Bạn không có quyền thêm ngày!";
            public const string DayAlreadyExists = "Đã có ngày này rồi.";
            public const string InvalidNumberOfDays = "Số ngày du lịch phải từ 1 đến 30 ngày!";
            public const string NotAuthorizedToEditDay = "Bạn không có quyền sửa ngày!";
            public const string NotAuthorizedToDeleteDay = "Bạn không có quyền xóa ngày!";
            public const string LocationNotFound = "Không tìm thấy địa điểm này!";
            public const string NotAuthorizedToEditLocation = "Bạn không có quyền sửa địa điểm này!";
            public const string DayNotFound = "Không tìm thấy ngày này!";
            public const string NotAuthorizedToAddLocation = "Bạn không có quyền thêm địa điểm!";
            public const string LocationNotFoundForDeletion = "Không tìm thấy địa điểm này để xóa.";
            public const string NotAuthorizedToDeleteLocation = "Bạn không có quyền xóa địa điểm này!";
            public const string CannotInviteSelf = "Bạn không thể tự mời chính mình!";
            public const string OnlyLeadersCanInvite = "Chỉ Trưởng nhóm và Phó nhóm mới có quyền mời thành viên!";
            public const string UserDoesNotExist = "Người dùng này không tồn tại!";
            public const string UserAlreadyInvited = "Người này đã được mời và đang chờ xác nhận.";
            public const string UserAlreadyMember = "Người này đã là thành viên của chuyến đi.";
            public const string InvitationNotFound = "Không tìm thấy lời mời nào!";
            public const string AlreadyJoinedItinerary = "Bạn đã tham gia chuyến đi này rồi!";
            public const string NotAuthorizedToRemoveMember = "Bạn không có quyền xóa thành viên!";
            public const string DeputyCannotRemoveLeaders = "Phó nhóm không thể xóa Trưởng nhóm hoặc Phó nhóm khác!";
            public const string OnlyLeaderCanPromote = "Chỉ Trưởng nhóm mới có quyền thăng chức!";
            public const string MaxDeputiesReached = "Chuyến đi đã đạt tối đa 2 Phó nhóm!";
            public const string MemberNotFound = "Không tìm thấy thành viên này!";
            public const string AlreadyDeputy = "Người này đã là Phó nhóm rồi!";
            public const string OnlyLeaderCanDemote = "Chỉ Trưởng nhóm mới có quyền giáng chức!";
            public const string NotAuthorizedToViewItinerary = "Bạn không có quyền xem thông tin chuyến đi này!";
            public const string ItineraryNotFoundEx2 = "Không tìm thấy chuyến đi!";
            public const string OnlyLeaderCanDeleteItinerary = "Chỉ Trưởng nhóm mới có quyền xóa chuyến đi!";
            public const string OriginalItineraryNotFound = "Không tìm thấy chuyến đi gốc.";
            public const string AiOptimizationError = "Lỗi khi gọi AI tối ưu hóa lịch trình.";
            public const string InvalidGoogleMapLink = "Link Google Map không hợp lệ";
            public const string UserIsNotHost = "User is not a host.";
            public const string NotPropertyHost = "You are not the host of this property.";
            public const string UsernameAlreadyExists = "Tên tài khoản này đã có người sử dụng!";
            public const string MissingCredentials = "Thiếu tài khoản hoặc mật khẩu từ Flutter gửi lên!";
            public const string WrongUsername = "Sai tài khoản!";
            public const string WrongPassword = "Sai mật khẩu!";
            public const string InvalidUsernameFormat = "Tên người dùng chỉ được chứa chữ cái, số, dấu chấm, dấu gạch dưới và dài 1-30 ký tự.";
            public const string UsernameAlreadyInUse = "Tên người dùng này đã có người sử dụng!";
            public const string NoImageFile = "Không có file ảnh.";
            public const string IncorrectOldPassword = "Mật khẩu cũ không chính xác!";
        }
    }
}
