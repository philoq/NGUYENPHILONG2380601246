import 'dart:convert';
import 'package:http/http.dart' as http;
import 'package:flutter/foundation.dart';
import 'secure_storage_service.dart';

class WeatherService {
  // Update with your actual API URL or use an environment variable
  final String baseUrl = 'http://10.0.2.2:5000/api/weather';

  Future<Map<String, dynamic>?> getForecast(double lat, double lon, String date) async {
    try {
      final String? token = await SecureStorageService.getToken();
      final response = await http.get(
        Uri.parse('$baseUrl/forecast?lat=$lat&lon=$lon&date=$date'),
        headers: {
          'Content-Type': 'application/json',
          'Authorization': 'Bearer $token',
        },
      );

      if (response.statusCode == 200) {
        return json.decode(response.body);
      } else {
        debugPrint('Failed to load weather data: ${response.statusCode}');
        return null;
      }
    } catch (e) {
      debugPrint('Exception during getForecast: $e');
      return null;
    }
  }
}
