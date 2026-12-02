import 'package:travel_planner_app/services/secure_storage_service.dart';

class ApiConfig {
  ApiConfig._();

  // ── Base URL ────────────────────────────────────────────────
  // Đổi sang URL thực tế của backend C# của bạn
  static const String baseUrl = 'http://10.0.2.2:5004/api';

  // ── Headers (dùng SecureStorage thay vì SharedPreferences) ──
  static Future<Map<String, String>> getHeaders() =>
      SecureStorageService.buildHeaders();

  // ── Multipart headers (không có Content-Type) ───────────────
  static Future<Map<String, String>> getMultipartHeaders() async {
    final token = await SecureStorageService.getToken();
    return {
      if (token != null && token.isNotEmpty)
        'Authorization': 'Bearer $token',
    };
  }
}