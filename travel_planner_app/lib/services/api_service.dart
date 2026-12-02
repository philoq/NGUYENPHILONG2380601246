import 'package:flutter/foundation.dart';
import 'dart:convert';
import 'package:http/http.dart' as http;
import '../core/api_config.dart';

class ApiService {
  // Lấy danh sách chuyến đi
  Future<List<dynamic>> fetchItineraries() async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries'),
        headers: headers,
      );

      if (response.statusCode == 200) {
        return jsonDecode(response.body);
      }
      debugPrint('Lỗi server trả về: ${response.statusCode}');
      return [];
    } catch (e) {
      debugPrint('Lỗi fetchItineraries: $e');
      return [];
    }
  }

  // Tạo chuyến đi mới (Trả về null nếu thành công, trả về chuỗi lỗi nếu thất bại)
  Future<String?> createItinerary(String title) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries'),
        headers: headers,
        body: jsonEncode({
          'Title': title,
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 201) {
        return null; // Trả về null nghĩa là không có lỗi -> Thành công
      }
      
      // Nếu có lỗi, gom thông báo lỗi trả về cho UI
      final bodyText = response.body.isEmpty ? "Server không nói gì thêm" : response.body;
      return 'Lỗi ${response.statusCode}: $bodyText';
    } catch (e) {
      return 'Lỗi hệ thống/mạng: $e';
    }
  }

  // Cập nhật tên chuyến đi
  Future<String?> updateItinerary(int id, String title) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/$id'),
        headers: headers,
        body: jsonEncode({
          'ItineraryId': id,
          'Title': title,
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 204) {
        return null; 
      }
      return 'Lỗi cập nhật: ${response.statusCode} - ${response.body}';
    } catch (e) {
      return 'Lỗi hệ thống/mạng: $e';
    }
  }

  // Xóa chuyến đi
  Future<String?> deleteItinerary(int id) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.delete(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/$id'),
        headers: headers,
      );

      if (response.statusCode == 200 || response.statusCode == 204) {
        return null;
      }
      return 'Lỗi xóa: ${response.statusCode} - ${response.body}';
    } catch (e) {
      return 'Lỗi hệ thống/mạng: $e';
    }
  }

  // ── Thống kê Nợ (Smart Split) ─────────────────────────────────
  Future<List<dynamic>> getSplitsSummary(int itineraryId) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Expenses/Itinerary/$itineraryId/splits/summary'),
        headers: headers,
      );
      if (response.statusCode == 200) {
        return jsonDecode(response.body);
      }
      return [];
    } catch (e) {
      debugPrint('Lỗi getSplitsSummary: $e');
      return [];
    }
  }

  // ── Gợi ý AI (Tối ưu lịch trình) ───────────────────────────────
  Future<Map<String, dynamic>?> optimizeItinerary(int itineraryId, {double lat = 16.0594, double lon = 108.2166}) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/$itineraryId/optimize?lat=$lat&lon=$lon'),
        headers: headers,
      );
      if (response.statusCode == 200) {
        return jsonDecode(response.body);
      }
      return null;
    } catch (e) {
      debugPrint('Lỗi optimizeItinerary: $e');
      return null;
    }
  }

  // ── Lưu Lịch trình AI gợi ý ───────────────────────────────────
  Future<bool> applyOptimized(int itineraryId, Map<String, dynamic> data) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/$itineraryId/apply-optimized'),
        headers: headers,
        body: jsonEncode({'OptimizedData': data}),
      );
      return response.statusCode == 200;
    } catch (e) {
      debugPrint('Lỗi applyOptimized: $e');
      return false;
    }
  }
}