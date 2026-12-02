# Travel Planner KG Worker

Tiến trình .NET 8 độc lập, không mở cổng HTTP. Chạy hai vòng xử lý hiện có: thu thập Wikidata/job đã tạo và lịch tìm bằng chứng/bổ sung thành phần địa chỉ. Ollama và tạo lịch người dùng vẫn được API điều phối, chưa chuyển sang Worker.

### Tìm nguồn giờ mở cửa

Áp dụng `scripts/sql/20261202-opening-hours-discovery.sql` sau script danh mục và loại tham quan. Worker dùng khóa `Gemini__ApiKey` từ cấu hình máy chủ. Chế độ thí điểm mặc định gồm Thiền viện Trúc Lâm (#8) và Bảo tàng Lâm Đồng (#57), có thể đổi bằng `KnowledgeGraph:OpeningHoursDiscovery:CatalogIds`.

Chạy một lượt bằng `dotnet run --project travel_planner_worker/TravelPlannerWorker.csproj --launch-profile local -- --opening-hours-once`. Để chạy định kỳ, đặt `KnowledgeGraph__OpeningHoursDiscovery__Enabled=true` cho tiến trình Worker. Lịch quét mỗi 15 phút, mỗi hồ sơ tra cứu lại sau một ngày hoặc sau một giờ nếu gặp lỗi.

Xem kết quả trong **Admin → Kho tri thức → Vận hành dữ liệu → Tìm nguồn giờ mở cửa**. Đề xuất có nguồn được giữ để đối chiếu. Luồng tạo lịch tiếp tục đọc dữ liệu đã duyệt và không gọi bước tìm nguồn.

## Chạy tự động trên Windows

Task Scheduler chạy tác vụ `TravelPlanner-KG-Worker` khi tài khoản Windows đã đăng ký đăng nhập. Tác vụ dùng quyền thông thường của tài khoản đó để kết nối SQL. Script của tác vụ thử chạy lại Worker tối đa ba lần liên tiếp khi tiến trình thoát lỗi, cách nhau một phút. Sau một lần chạy ổn định ít nhất năm phút, số lượt thử được tính lại.

Để cài lần đầu trên một máy khác, chạy từ thư mục repository:

```powershell
dotnet publish travel_planner_worker/TravelPlannerWorker.csproj -c Worker -o travel_planner_worker/runtime
& .\travel_planner_worker\Register-WindowsWorker.ps1
Start-ScheduledTask -TaskName 'TravelPlanner-KG-Worker'
```

Kiểm tra tác vụ và log:

```powershell
Get-ScheduledTask -TaskName 'TravelPlanner-KG-Worker'
Get-Content .\travel_planner_worker\runtime\worker.log -Tail 30
Get-Content .\travel_planner_worker\runtime\launcher.log -Tail 15
```

Để tạm dừng tự khởi động, chọn **Disable** rồi **End** trong Task Scheduler. Khi cần chạy lại, chọn **Enable** rồi **Run**. Trước khi cập nhật gói trong `runtime`, dừng tác vụ và kiểm tra tiến trình Worker đã thoát. Sau khi publish, bật và chạy lại tác vụ. Cấu hình này yêu cầu phiên đăng nhập Windows và dùng cấu hình Development của dự án.

## Chạy thủ công

API phiên bản mới không đăng ký hai hosted worker nữa. Khi chuyển từ phiên bản cũ, cần khởi động lại API một lần trước khi khởi động Worker. Sau đó hai tiến trình chạy độc lập.

Từ C:\DoAn_ChuyenNganh, trong terminal riêng:

```powershell
dotnet run --project travel_planner_worker/TravelPlannerWorker.csproj -c Worker --launch-profile local
```

Dùng cấu hình build `Worker` để tránh khóa thư mục Debug của API. Giữ terminal mở và dùng Ctrl+C để dừng. Khi dùng Task Scheduler, chọn một cách chạy tại một thời điểm.

Chỉ kiểm tra SQL/schema/cấu hình, không khởi động vòng xử lý:

```powershell
dotnet run --project travel_planner_worker/TravelPlannerWorker.csproj -c Worker --launch-profile local -- --check
```

Worker không tự chạy migration, không mở/duyệt/công bố địa điểm mới và không tẩy dữ liệu retention tự động. Những guard, quyền nguồn, số lượt thử, giới hạn lô và biên bản cũ tiếp tục được dùng.

## Cấu hình

Local đọc trực tiếp appsettings.json và appsettings.Development.json tại thư mục API, rồi worker-settings.json và biến môi trường/dòng lệnh. Launch profile local đặt DOTNET_ENVIRONMENT=Development. Không tạo bản cấu hình nguồn/SQL khác trong mã Worker. Không đưa mật khẩu hoặc chuỗi SQL vào dòng lệnh.

Thứ tự ưu tiên: shared base → shared environment → worker-settings.json → environment variables → command-line. Trên máy triển khai, đặt `TRAVEL_PLANNER_SHARED_CONFIG_DIR` tới thư mục cấu hình được quản lý và cấp quyền đọc phù hợp. Mặc định chỉ dò thư mục dự án khi chạy trong repository; không tự dùng một thư mục khác khi đường dẫn chỉ định bị sai.

- `KnowledgeGraph:Workers:Enabled=false`: không đăng ký các vòng xử lý khi khởi động Worker; đổi công tắc này cần restart Worker.
- `KnowledgeGraph:IngestionEnabled`: công tắc vòng thu thập hiện có.
- `KnowledgeGraph:AddressDiscovery:Schedule:Enabled`: công tắc lịch địa chỉ hiện có.
- Thay đổi cấu hình nguồn JSON được nạp lại theo cơ chế hiện có; các fingerprint/revision vẫn quyết định bằng chứng có thể tái sử dụng hay không.

Worker vẫn cần kết nối SQL và Internet tới các nguồn đã cấu hình, nhưng không cần kết nối HTTP tới API. Dừng API thì không mở được các web hoặc đọc trạng thái qua web; Worker vẫn tiếp tục và ghi SQL. Mở lại API để xem kết quả. Tắt máy hoặc dừng Worker thì các vòng này dừng, checkpoint vẫn lưu trong SQL.

## Theo dõi

Admin → Kho tri thức → Lịch bổ sung dữ liệu → Kiểm tra lịch chạy. Sau khi mở, màn hình làm mới khoảng 5 giây một lần. Màn hình hiển thị trạng thái Worker, mốc thử lại, lỗi tiến trình gần nhất và kết quả lượt bổ sung địa chỉ gần nhất.

Script Task Scheduler ghi trạng thái vào `runtime/launcher-status.json`. API Development tìm tệp trong thư mục Worker cạnh project API. Nếu đặt Worker ở đường dẫn khác, đặt `KnowledgeGraph:Workers:LauncherStatusPath` ở cấu hình API và cấp quyền đọc tệp cho tài khoản chạy API. Trên máy chỉ chạy Worker thủ công, Admin xác định hoạt động qua heartbeat SQL. Nếu thiếu tệp trạng thái và heartbeat đã quá hạn, Admin báo chưa xác định.

Admin → Kho tri thức → Lịch bổ sung dữ liệu → Kiểm tra lịch chạy: heartbeat `address-scheduler`, timestamp và kết quả gần nhất. Vận hành dữ liệu giữ heartbeat `wikidata-collector`. Có heartbeat không xác nhận nguồn ngoài hoạt động tốt hoặc dữ liệu du lịch đã chính xác.

## Publish

```powershell
dotnet publish travel_planner_worker/TravelPlannerWorker.csproj -c Release -o publish/worker
$env:DOTNET_ENVIRONMENT='Development'
$env:TRAVEL_PLANNER_SHARED_CONFIG_DIR='C:\DoAn_ChuyenNganh\travel_planner_api'
dotnet publish/worker/TravelPlannerWorker.dll
```

Đổi môi trường và thư mục shared theo máy triển khai thực tế. Gói Worker chứa worker-settings.json. Cung cấp cấu hình shared qua thư mục đã chỉ định.

## Giới hạn cấu trúc đợt này

Worker tham chiếu assembly API để dùng cùng DbContext và nghiệp vụ KG. Đã tách đăng ký dịch vụ KG khỏi User/Host/SignalR; Worker không cần IWebHostEnvironment. Chưa tách toàn bộ KG sang class library hoặc API riêng. Đây là tách tiến trình chạy nền; không sao chép thuật toán vào một codebase thứ hai.
