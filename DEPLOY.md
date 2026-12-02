# Triển khai Travel Planner

## Azure SQL và API

1. Tạo database demo riêng. Thử nhập BACPAC đã lọc dữ liệu cá nhân hoặc tạo schema bằng migration và các script SQL còn thiếu. Kiểm tra cả dữ liệu ứng dụng và kho tri thức vì hai context dùng chung chuỗi kết nối.
2. Tạo Azure App Service cho .NET 8, bật HTTPS và cấp quyền cho App Service kết nối Azure SQL. Publish `travel_planner_api/TravelPlannerAPI.csproj`.
3. Cấu hình các biến sau trong App Service.

| Biến | Giá trị |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__DefaultConnection` | Chuỗi kết nối Azure SQL của database demo |
| `Jwt__Key` | Khóa riêng của môi trường demo |
| `Gemini__ApiKey`, `Gemini__Model` | Khóa mới và model đã kiểm thử |
| `Cors__AllowedOrigins__0` | URL HTTPS gốc của web User |
| `Cors__AllowedOrigins__1` | URL HTTPS gốc của web Host |
| `Cors__AllowedOrigins__2` | URL HTTPS gốc của web Admin |

Nhập các URL CORS không có đường dẫn hoặc dấu gạch chéo cuối. Bật WebSocket nếu kiểm thử SignalR. Chuẩn bị chỗ lưu ảnh bền vững và xác nhận ảnh còn đọc được sau khi khởi động lại và triển khai lại API.

Để dùng OpenRouter xếp hạng địa điểm Đà Lạt, đặt `AI__RankingProvider=OpenRouter` và lưu `OpenRouter__ApiKey` trong cấu hình riêng của API. Mặc định dùng `openrouter/free`. Có thể đặt `OpenRouter__Model` thành một mã kết thúc bằng `:free`. Bộ xếp lịch theo quy tắc tiếp tục chạy khi mô hình không khả dụng.

## Vercel

Tạo ba dự án Next.js từ cùng repository. Cấu hình `NEXT_PUBLIC_API_URL` trên cả ba với URL HTTPS của API, kết thúc bằng `/api`.

| Web | Root Directory | Biến liên kết bổ sung |
| --- | --- | --- |
| User | `travel_planner_web` | |
| Host | `travel_planner_host_web` | |
| Admin | `travel_planner_admin_web` | `NEXT_PUBLIC_USER_WEB_URL` |

Sau khi có tên miền chính thức, cập nhật CORS và các biến liên kết rồi triển khai lại web có biến thay đổi. Trước khi đẩy lên GitHub, rà các tệp cấu hình, lịch sử Git và tệp đã theo dõi như APIKEY.txt để xử lý thông tin bí mật. Khóa đã chia sẻ cần được thu hồi và thay mới.

## Nghiệm thu

- User đăng nhập, tạo lịch bằng Gemini, lưu chuyến và mở lại.
- Host thấy đơn khi User đặt chỗ ở. Dùng thanh toán thử nghiệm cho luồng tiền cọc.
- Admin duyệt địa điểm mẫu và User tra cứu được. Thử quyền bằng tài khoản User thường.
- Ảnh mở được qua HTTPS. Thử thông báo qua SignalR nếu nằm trong phạm vi chấm.
- Chạy nghiệm thu từ ngoài mạng nội bộ và bàn giao ba URL cùng tài khoản demo theo vai trò.
