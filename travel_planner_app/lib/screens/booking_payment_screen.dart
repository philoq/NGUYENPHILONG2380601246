import 'package:flutter/material.dart';
import '../services/property_service.dart';

class BookingPaymentScreen extends StatefulWidget {
  final int bookingId;
  final PropertyService? service;

  const BookingPaymentScreen({Key? key, required this.bookingId, this.service})
      : super(key: key);

  @override
  State<BookingPaymentScreen> createState() => _BookingPaymentScreenState();
}

class _BookingPaymentScreenState extends State<BookingPaymentScreen> {
  late final PropertyService _service;
  Map<String, dynamic>? _booking;
  String? _error;
  bool _loading = true;
  bool _confirming = false;

  @override
  void initState() {
    super.initState();
    _service = widget.service ?? PropertyService();
    _loadBooking();
  }

  @override
  void dispose() {
    if (widget.service == null) _service.dispose();
    super.dispose();
  }

  Future<void> _loadBooking() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final booking = await _service.getBooking(widget.bookingId);
      if (!mounted) return;
      setState(() => _booking = booking);
    } catch (e) {
      if (!mounted) return;
      setState(() => _error = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _confirmPayment() async {
    setState(() => _confirming = true);
    try {
      await _service.confirmPayment(widget.bookingId);
      if (!mounted) return;
      // The confirmation succeeded even if the subsequent detail refresh fails.
      setState(() => _booking!['status'] = 'Confirmed');
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
            content: Text('Đã xác nhận đặt phòng bằng thanh toán mô phỏng.')),
      );
      await _loadBooking();
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(
        content: Text(e.toString().replaceFirst('Exception: ', '')),
      ));
    } finally {
      if (mounted) setState(() => _confirming = false);
    }
  }

  String _money(dynamic value) => '${(value as num).toStringAsFixed(0)} VND';
  String _date(dynamic value) => value.toString().split('T').first;

  @override
  Widget build(BuildContext context) {
    final booking = _booking;
    return Scaffold(
      appBar: AppBar(title: Text('Đơn đặt phòng #${widget.bookingId}')),
      body: _loading
          ? const Center(child: CircularProgressIndicator())
          : _error != null
              ? Center(
                  child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Column(mainAxisSize: MainAxisSize.min, children: [
                    const Text('Đơn đã được tạo. Chưa tải được thông tin đơn.'),
                    const SizedBox(height: 12),
                    Text(_error!, textAlign: TextAlign.center),
                    TextButton(
                        onPressed: _loadBooking, child: const Text('Thử lại')),
                  ]),
                ))
              : booking == null
                  ? const Center(
                      child: Text('Không có thông tin đơn đặt phòng.'))
                  : ListView(padding: const EdgeInsets.all(24), children: [
                      Text(booking['propertyName'] ?? '',
                          style: Theme.of(context).textTheme.titleLarge),
                      const SizedBox(height: 16),
                      Text('Khách hàng: ${booking['customerName'] ?? ''}'),
                      Text('Nhận phòng: ${_date(booking['checkInDate'])}'),
                      Text('Trả phòng: ${_date(booking['checkOutDate'])}'),
                      Text('Tổng tiền: ${_money(booking['totalPrice'])}'),
                      Text('Tiền cọc: ${_money(booking['depositAmount'])}'),
                      Text(
                          'Trạng thái: ${booking['status'] == 'Confirmed' ? 'Đã xác nhận' : booking['status'] == 'Pending' ? 'Chờ thanh toán' : 'Đã hủy'}'),
                      if (booking['status'] == 'Pending') ...[
                        const SizedBox(height: 24),
                        const Text(
                            'Thanh toán hiện dùng mô phỏng, không thu tiền thực tế.'),
                        const SizedBox(height: 12),
                        ElevatedButton(
                          onPressed: _confirming ? null : _confirmPayment,
                          child: Text(_confirming
                              ? 'Đang xác nhận...'
                              : 'Xác nhận thanh toán mô phỏng'),
                        ),
                      ],
                    ]),
    );
  }
}
