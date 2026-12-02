# Chạy AI cục bộ

Development được cấu hình dùng Ollama tại `http://127.0.0.1:11434`, model `qwen2.5:7b`.
Mở Ollama, kiểm tra `ollama list`, rồi khởi động lại API:

```powershell
dotnet run --project travel_planner_api/TravelPlannerAPI.csproj --launch-profile http
```

Đăng nhập web, dùng chức năng tạo lịch trình AI. Thử 1 ngày tại Đà Nẵng trước,
sau đó kiểm tra nội dung và lưu. Chat trong chuyến đi dùng `@chatbot`.
Tạo lịch trình, tối ưu và chatbot dùng provider được chọn trong `AI:Provider`.
Đổi thành `Gemini` để dùng cấu hình Gemini hiện có. Không tự chuyển sang cloud khi Ollama lỗi.
Tên model, địa chỉ và thời gian chờ nằm trong `appsettings.Development.json`.
Production cần tự đặt `AI__Provider=Ollama`, `Ollama__BaseUrl`, `Ollama__Model`.

Lần gọi đầu có thể chậm vì nạp model. Mặc định chờ tối đa 300 giây.
Giá, địa điểm và tọa độ do model sinh cần được người dùng kiểm tra.
Tối ưu thời tiết vẫn sử dụng WeatherService hiện có (dữ liệu mô phỏng), chưa phải dự báo thực tế.
Đây là tích hợp inference, chưa có fine-tuning hoặc RAG.

Kiểm tra hồi quy:
```powershell
dotnet run --project tests/Phase1.Regression/Phase1.Regression.csproj
```
