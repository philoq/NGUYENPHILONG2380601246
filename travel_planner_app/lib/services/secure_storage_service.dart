// pubspec.yaml cần thêm:
//   flutter_secure_storage: ^9.0.0
//
// Android: android/app/build.gradle cần minSdkVersion 18+
// iOS: tự động, không cần cấu hình thêm

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

class SecureStorageService {
  SecureStorageService._();

  static const _storage = FlutterSecureStorage(
    aOptions: AndroidOptions(encryptedSharedPreferences: true),
    iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock),
  );

  static const _keyToken  = 'jwt_token';
  static const _keyUserId = 'user_id';
  static const _keyUsername = 'username';
  static const _keyIsHost = 'is_host';

  // ── Token ──────────────────────────────────────────────────
  static Future<void> saveToken(String token) =>
      _storage.write(key: _keyToken, value: token);

  static Future<String?> getToken() =>
      _storage.read(key: _keyToken);

  // ── User ID ────────────────────────────────────────────────
  static Future<void> saveUserId(String id) =>
      _storage.write(key: _keyUserId, value: id);

  static Future<String?> getUserId() =>
      _storage.read(key: _keyUserId);

  static Future<int> getUserIdAsInt() async {
    final raw = await _storage.read(key: _keyUserId);
    return int.tryParse(raw ?? '0') ?? 0;
  }

  // ── Username ───────────────────────────────────────────────
  static Future<void> saveUsername(String name) =>
      _storage.write(key: _keyUsername, value: name);

  static Future<String?> getUsername() =>
      _storage.read(key: _keyUsername);

  // ── IsHost ───────────────────────────────────────────────
  static Future<void> saveIsHost(bool isHost) =>
      _storage.write(key: _keyIsHost, value: isHost.toString());

  static Future<bool> getIsHost() async {
    final raw = await _storage.read(key: _keyIsHost);
    return raw == 'true';
  }

  // ── Auth Headers ───────────────────────────────────────────
  static Future<Map<String, String>> buildHeaders() async {
    final token = await getToken();
    return {
      'Content-Type': 'application/json',
      if (token != null && token.isNotEmpty)
        'Authorization': 'Bearer $token',
    };
  }

  // ── Logout: xóa tất cả ────────────────────────────────────
  static Future<void> clearAll() => _storage.deleteAll();

  // ── Kiểm tra đã đăng nhập chưa ────────────────────────────
  static Future<bool> isLoggedIn() async {
    final token = await getToken();
    return token != null && token.isNotEmpty;
  }
}