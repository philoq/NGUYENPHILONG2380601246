# Travel Planner

Đồ án lập kế hoạch du lịch. Người dùng có thể tạo và chia sẻ lịch trình, đặt chỗ ở và theo dõi chi tiêu. Chủ chỗ ở quản lý phòng và đơn đặt. Quản trị viên quản lý danh mục và kho tri thức.

| Thành phần | Thư mục |
| --- | --- |
| API ASP.NET Core 8, Entity Framework Core và SQL Server | `travel_planner_api` |
| Web User, Host, Admin dùng Next.js | `travel_planner_web`, `travel_planner_host_web`, `travel_planner_admin_web` |
| Worker kho tri thức | `travel_planner_worker` |
| Ứng dụng Flutter | `travel_planner_app` |
| Script SQL và kiểm thử | `scripts/sql`, `tests/Phase1.Regression` |

## Chạy cục bộ

1. Chuẩn bị .NET 8 SDK, SQL Server và Node.js. Tạo database riêng cho môi trường phát triển. Nạp schema API và kho tri thức theo [hướng dẫn triển khai](DEPLOY.md).
2. Cấu hình `ConnectionStrings__DefaultConnection` và `Jwt__Key` cho API. Dùng khóa JWT ngẫu nhiên tối thiểu 32 byte. Khởi động API bằng `dotnet run --project travel_planner_api --launch-profile http`.
3. Tại mỗi thư mục web, chạy `npm ci`. Đặt `NEXT_PUBLIC_API_URL=http://localhost:5004/api`. Chạy `npm run dev` cho User, `npm run dev -- --port 3001` cho Host và `npm run dev -- --port 3002` cho Admin.
4. Nếu cần Ollama để xếp hạng địa điểm, đặt `AI__RankingProvider=Ollama`, `Ollama__BaseUrl` và `Ollama__Model` trên API. Đà Lạt sử dụng bộ xếp lịch theo quy tắc khi mô hình không khả dụng.

Xem [DEPLOY.md](DEPLOY.md) để cấu hình triển khai và nghiệm thu ba web. Mật khẩu demo và khóa API được cung cấp qua cấu hình riêng.

## Bản demo trực tuyến

- [Web người dùng](https://travel-planner-demo-coral.vercel.app)
- [Web chủ chỗ ở](https://travel-planner-host.vercel.app)
- [Web quản trị](https://travel-planner-admin.vercel.app)

Bản nộp tương ứng với mã demo `a749bf7`. Giữ dữ liệu cần cho build API và kiểm thử lịch Nha Trang. Một số bài kiểm thử chuyên biệt cần bộ fixtures bổ sung.
