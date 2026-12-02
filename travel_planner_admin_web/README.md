# Travel Planner Admin

Portal quản trị riêng tại **http://localhost:3002**. User dùng cổng 3000, Host cổng 3001. Cả ba dùng chung API cổng 5004 và SQL hiện tại.

## Khởi động

API cần khởi động lại một lần để nạp CORS cổng 3002 và endpoint đọc cấu hình AI mới. Dừng API cũ bằng Ctrl+C tại terminal của nó; từ thư mục gốc:

```powershell
dotnet run --project travel_planner_api/TravelPlannerAPI.csproj --launch-profile http
```

Trong terminal khác:

```powershell
cd C:\DoAn_ChuyenNganh\travel_planner_admin_web
npm ci
npm run dev
```

Các terminal khác tiếp tục chạy User/Host như trước. `npm run dev` dùng thư mục `.next-dev`. `npm run build` và `npm start` dùng `.next` cho bản production tại cổng 3002. Nếu đặt `NEXT_BUILD_DIR` cho bản production, dùng cùng giá trị khi build và khi chạy.

Sao chép `.env.example` thành `.env.local` khi cần đổi địa chỉ API hoặc web User, rồi khởi động lại Next.js. CORS trên API cần được cấu hình khớp origin triển khai thực tế; không dùng wildcard cho quản trị. Không đặt mật khẩu, khóa API mô hình hoặc chuỗi SQL trong biến NEXT_PUBLIC.

## Đăng nhập và quyền

Dùng tài khoản có sẵn được cấp Catalog:EditorUserIds, hiện là longnqq. Portal không tạo tài khoản hoặc cấp thêm quyền. Cookie `tp_admin_token` tách với mc_token của User/Host, không chuyển token qua URL. Đăng xuất Admin không xóa phiên User. Quyền thực sự được backend kiểm tra trên từng endpoint quản trị; không dựa vào việc ẩn menu.

## Màn hình

- `/catalog`: tra cứu, nhập, chỉnh sửa, duyệt/lưu trữ và lịch sử danh mục; tiếp tục hỗ trợ liên kết `?addressProposal=...` từ kho tri thức.
- `/knowledge`: nguồn, KG, Wikidata/Photon, đối chiếu/duyệt trường, hàng chờ chất lượng, lịch chạy nền và retention. Các panel được chuyển nguyên nghiệp vụ; không có thao tác tự ghi dữ liệu chỉ vì mở portal.
- `/ai`: chỉ đọc cấu hình provider/model/timeout. Không hiển thị API key hoặc địa chỉ máy chủ nội bộ, không xác nhận kết nối Ollama đang tốt và chưa cung cấp chỉnh model từ UI.

Web User giữ tìm kiếm danh mục, gửi đề xuất và tạo/lưu chuyến bằng AI. Đường dẫn `/knowledge` cũ chỉ còn hướng dẫn mở Admin. Worker đã được tách sang `travel_planner_worker`; đóng Admin hoặc tắt API không dừng tiến trình Worker đang chạy. Khi API tắt, web chưa đọc được trạng thái, nhưng Worker vẫn ghi SQL. Xem `../travel_planner_worker/README.md` để khởi động riêng. Chưa tách database hoặc dịch vụ AI.
