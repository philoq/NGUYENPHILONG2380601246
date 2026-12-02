import 'dart:convert';
import 'package:http/http.dart' as http;
import '../core/api_config.dart';
import 'secure_storage_service.dart';
// Tạm import để dùng debugPrint
import 'package:flutter/foundation.dart';

class AuthService {
  // ── Đăng nhập ────────────────────────────────────────────────
  Future<bool> login(String username, String password) async {
    try {
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Users/login'),
        headers: {'Content-Type': 'application/json'},
        body: jsonEncode({'username': username, 'PasswordHash': password}),
      );

      if (response.statusCode == 200) {
        final data = jsonDecode(response.body);
        final token = data['token']?.toString() ?? '';
        final userId = (data['userId'] ?? data['UserId'] ?? data['id'] ?? 0).toString();
        final uname = data['username']?.toString() ?? username;
        final isHost = data['isHost'] == true;

        // Lưu vào SecureStorage (mã hóa AES) thay vì SharedPreferences
        await SecureStorageService.saveToken(token);
        await SecureStorageService.saveUserId(userId);
        await SecureStorageService.saveUsername(uname);
        await SecureStorageService.saveIsHost(isHost);
        return true;
      }
      return false;
    } catch (e) {
      debugPrint('[AuthService.login] $e');
      return false;
    }
  }

  // ── Đăng ký ──────────────────────────────────────────────────
  Future<String?> register(String username, String email, String password, {bool isHost = false}) async {
    try {
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Users/register'),
        headers: {'Content-Type': 'application/json'},
        body: jsonEncode({
          'username': username,
          'PasswordHash': password,
          'email': email,
          'isHost': isHost,
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 201) {
        return null; // null = thành công
      }

      // Trả về message lỗi từ backend
      try {
        final err = jsonDecode(response.body);
        return err['message']?.toString() ?? 'Đăng ký thất bại (${response.statusCode})';
      } catch (_) {
        return 'Đăng ký thất bại (${response.statusCode})';
      }
    } catch (e) {
      debugPrint('[AuthService.register] $e');
      return 'Lỗi kết nối: $e';
    }
  }

  // ── Đăng xuất ────────────────────────────────────────────────
  Future<void> logout() => SecureStorageService.clearAll();
}

