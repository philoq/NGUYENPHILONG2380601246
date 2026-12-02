import 'dart:convert';
import 'package:http/http.dart' as http;
import 'package:flutter/foundation.dart';
import '../core/api_config.dart';

class PropertyService {
  final http.Client _client;
  final Future<Map<String, String>> Function() _getHeaders;

  PropertyService({
    http.Client? client,
    Future<Map<String, String>> Function()? getHeaders,
  })  : _client = client ?? http.Client(),
        _getHeaders = getHeaders ?? ApiConfig.getHeaders;

  void dispose() => _client.close();

  Future<List<dynamic>> searchProperties(String? search) async {
    try {
      final url = Uri.parse('${ApiConfig.baseUrl}/properties').replace(
        queryParameters:
            search != null && search.isNotEmpty ? {'search': search} : null,
      );
      final response = await _client.get(url, headers: await _getHeaders());
      if (response.statusCode == 200) return json.decode(response.body);
      return [];
    } catch (e) {
      debugPrint('Exception during searchProperties: $e');
      return [];
    }
  }

  Future<int> createBooking(Map<String, dynamic> bookingData) async {
    final response = await _client.post(
      Uri.parse('${ApiConfig.baseUrl}/bookings'),
      headers: await _getHeaders(),
      body: json.encode(bookingData),
    );
    final result = _readResponse(response);
    final id = result['bookingId'];
    if (id is! int || id <= 0) {
      throw Exception('Phản hồi đặt phòng không có mã đơn hợp lệ.');
    }
    return id;
  }

  Future<Map<String, dynamic>> getBooking(int bookingId) async {
    final response = await _client.get(
      Uri.parse('${ApiConfig.baseUrl}/bookings/$bookingId'),
      headers: await _getHeaders(),
    );
    return _readResponse(response);
  }

  Future<void> confirmPayment(int bookingId) async {
    final response = await _client.post(
      Uri.parse('${ApiConfig.baseUrl}/bookings/$bookingId/confirm'),
      headers: await _getHeaders(),
    );
    _readResponse(response);
  }

  Map<String, dynamic> _readResponse(http.Response response) {
    Map<String, dynamic>? data;
    try {
      final decoded = json.decode(response.body);
      if (decoded is Map<String, dynamic>) data = decoded;
    } on FormatException {
      // Non-JSON errors still need a readable message.
    }
    if (response.statusCode < 200 || response.statusCode >= 300) {
      throw Exception(data?['message'] ??
          data?['title'] ??
          'Không thể xử lý yêu cầu (${response.statusCode}). Vui lòng thử lại.');
    }
    if (data == null) throw Exception('Phản hồi từ máy chủ không hợp lệ.');
    return data;
  }
}
