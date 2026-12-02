import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:travel_planner_app/core/api_config.dart';
import 'package:travel_planner_app/services/property_service.dart';
import 'package:travel_planner_app/screens/booking_payment_screen.dart';

void main() {
  Future<Map<String, String>> headers() async => {
        'Content-Type': 'application/json',
        'Authorization': 'Bearer test-token',
      };

  test(
      'Create booking uses configured API and returns bookingId without paymentUrl',
      () async {
    final service = PropertyService(
        getHeaders: headers,
        client: MockClient((request) async {
          expect(request.url.toString(), '${ApiConfig.baseUrl}/bookings');
          expect(request.headers['Authorization'], 'Bearer test-token');
          expect(jsonDecode(request.body)['customerName'], 'Nguyen An');
          return http.Response('{"bookingId":42}', 200);
        }));
    addTearDown(service.dispose);
    expect(
        await service
            .createBooking({'propertyId': 1, 'customerName': 'Nguyen An'}),
        42);
  });

  test('Create booking propagates the API validation error', () async {
    final service = PropertyService(
        getHeaders: headers,
        client: MockClient((_) async => http.Response(
            jsonEncode({'message': 'Ngày trả phòng không hợp lệ'}), 400,
            headers: {'content-type': 'application/json; charset=utf-8'})));
    addTearDown(service.dispose);
    await expectLater(
        service.createBooking({}),
        throwsA(predicate(
            (e) => e.toString().contains('Ngày trả phòng không hợp lệ'))));
  });

  test('Missing bookingId is rejected', () async {
    final service = PropertyService(
        getHeaders: headers,
        client: MockClient(
            (_) async => http.Response('{"paymentUrl":"legacy"}', 200)));
    addTearDown(service.dispose);
    await expectLater(service.createBooking({}), throwsException);
  });

  testWidgets(
      'Payment displays deposit and confirms existing booking exactly once',
      (tester) async {
    var confirmed = false;
    var confirmations = 0;
    final service = PropertyService(
        getHeaders: headers,
        client: MockClient((request) async {
          if (request.method == 'POST') {
            expect(request.url.path, '/api/bookings/42/confirm');
            confirmed = true;
            confirmations++;
            return http.Response('{"message":"ok"}', 200);
          }
          expect(request.url.path, '/api/bookings/42');
          return http.Response(
              jsonEncode({
                'bookingId': 42,
                'propertyName': 'Hotel',
                'customerName': 'An',
                'checkInDate': '2026-10-15T00:00:00',
                'checkOutDate': '2026-10-17T00:00:00',
                'totalPrice': 1000000,
                'depositAmount': 300000,
                'status': confirmed ? 'Confirmed' : 'Pending',
              }),
              200);
        }));
    addTearDown(service.dispose);
    await tester.pumpWidget(MaterialApp(
        home: BookingPaymentScreen(bookingId: 42, service: service)));
    await tester.pumpAndSettle();
    expect(find.text('Tiền cọc: 300000 VND'), findsOneWidget);
    await tester.tap(find.text('Xác nhận thanh toán mô phỏng'));
    await tester.pumpAndSettle();
    expect(confirmations, 1);
    expect(find.text('Trạng thái: Đã xác nhận'), findsOneWidget);
    expect(find.text('Xác nhận thanh toán mô phỏng'), findsNothing);
  });

  testWidgets('Detail loading failure retries without creating another booking',
      (tester) async {
    var reads = 0;
    final service = PropertyService(
        getHeaders: headers,
        client: MockClient((request) async {
          expect(request.method, 'GET');
          reads++;
          return http.Response('{"message":"Temporary error"}', 500);
        }));
    addTearDown(service.dispose);
    await tester.pumpWidget(MaterialApp(
        home: BookingPaymentScreen(bookingId: 42, service: service)));
    await tester.pumpAndSettle();
    expect(find.text('Đơn đã được tạo. Chưa tải được thông tin đơn.'),
        findsOneWidget);
    await tester.tap(find.text('Thử lại'));
    await tester.pumpAndSettle();
    expect(reads, 2);
  });
}
