import 'package:flutter/foundation.dart';
import 'package:signalr_netcore/signalr_client.dart';
import '../services/secure_storage_service.dart';

HubConnection authenticatedHub(String url, String joinMethod, String groupId) {
  final connection = HubConnectionBuilder()
      .withUrl(url,
          options: HttpConnectionOptions(
            accessTokenFactory: () async =>
                await SecureStorageService.getToken() ?? '',
          ))
      .withAutomaticReconnect()
      .build();
  connection.onreconnected(({String? connectionId}) {
    connection.invoke(joinMethod, args: [groupId]).catchError((Object error) {
      debugPrint('Không thể tham gia lại nhóm realtime: $error');
      return null;
    });
  });
  return connection;
}
