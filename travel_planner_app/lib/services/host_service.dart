import 'dart:convert';
import 'package:http/http.dart' as http;
import '../core/api_config.dart';
import 'secure_storage_service.dart';
import 'package:flutter/foundation.dart';

class HostService {
  // ── Lấy danh sách khách sạn của Host ───────────────────────
  Future<List<dynamic>> getMyProperties() async {
    try {
      final headers = await SecureStorageService.buildHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Properties/Host'),
        headers: headers,
      );
      if (response.statusCode == 200) {
        return jsonDecode(response.body) as List<dynamic>;
      }
      return [];
    } catch (e) {
      debugPrint('[HostService.getMyProperties] $e');
      return [];
    }
  }

  // ── Thêm khách sạn mới ─────────────────────────────────────
  Future<bool> createProperty(Map<String, dynamic> data) async {
    try {
      final headers = await SecureStorageService.buildHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Properties'),
        headers: headers,
        body: jsonEncode(data),
      );
      return response.statusCode == 200 || response.statusCode == 201;
    } catch (e) {
      debugPrint('[HostService.createProperty] $e');
      return false;
    }
  }

  // ── Lấy lịch sử giao dịch ──────────────────────────────────
  Future<List<dynamic>> getTransactions() async {
    try {
      final headers = await SecureStorageService.buildHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Bookings/Host/Transactions'),
        headers: headers,
      );
      if (response.statusCode == 200) {
        return jsonDecode(response.body) as List<dynamic>;
      }
      return [];
    } catch (e) {
      debugPrint('[HostService.getTransactions] $e');
      return [];
    }
  }

  // ── Lấy báo cáo doanh thu ──────────────────────────────────
  Future<Map<String, dynamic>?> getRevenue() async {
    try {
      final headers = await SecureStorageService.buildHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Bookings/Host/Revenue'),
        headers: headers,
      );
      if (response.statusCode == 200) {
        return jsonDecode(response.body) as Map<String, dynamic>;
      }
      return null;
    } catch (e) {
      debugPrint('[HostService.getRevenue] $e');
      return null;
    }
  }
}
