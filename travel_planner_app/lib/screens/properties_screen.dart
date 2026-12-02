import 'package:flutter/material.dart';
import '../services/property_service.dart';
import 'booking_payment_screen.dart';

class PropertiesScreen extends StatefulWidget {
  const PropertiesScreen({Key? key}) : super(key: key);

  @override
  State<PropertiesScreen> createState() => _PropertiesScreenState();
}

class _PropertiesScreenState extends State<PropertiesScreen> {
  final PropertyService _propertyService = PropertyService();
  List<dynamic> _properties = [];
  bool _isLoading = true;
  bool _isBooking = false;
  String _searchQuery = '';

  @override
  void initState() {
    super.initState();
    _fetchProperties();
  }

  Future<void> _fetchProperties() async {
    setState(() => _isLoading = true);
    final results = await _propertyService.searchProperties(_searchQuery);
    if (!mounted) return;
    setState(() {
      _properties = results;
      _isLoading = false;
    });
  }

  @override
  void dispose() {
    _propertyService.dispose();
    super.dispose();
  }

  void _bookProperty(dynamic property) async {
    if (_isBooking) return;
    setState(() => _isBooking = true);
    try {
      // Show a simple date picker and call createBooking
      final DateTime? checkIn = await showDatePicker(
        context: context,
        initialDate: DateTime.now(),
        firstDate: DateTime.now(),
        lastDate: DateTime.now().add(const Duration(days: 365)),
        helpText: 'Chọn ngày nhận phòng',
      );
      if (checkIn == null) return;
      if (!mounted) return;

      final DateTime? checkOut = await showDatePicker(
        context: context,
        initialDate: checkIn.add(const Duration(days: 1)),
        firstDate: checkIn.add(const Duration(days: 1)),
        lastDate: DateTime.now().add(const Duration(days: 365)),
        helpText: 'Chọn ngày trả phòng',
      );
      if (checkOut == null) return;
      if (!mounted) return;

      final customer = await showDialog<Map<String, String>>(
        context: context,
        builder: (_) => const _CustomerDetailsDialog(),
      );
      if (customer == null || !mounted) return;

      ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Đang tạo đơn đặt phòng...')));

      final bookingData = {
        'propertyId': property['propertyId'],
        'checkInDate': checkIn.toIso8601String(),
        'checkOutDate': checkOut.toIso8601String(),
        ...customer,
      };

      try {
        final bookingId = await _propertyService.createBooking(bookingData);
        if (!mounted) return;
        ScaffoldMessenger.of(context).hideCurrentSnackBar();
        await Navigator.of(context).push(MaterialPageRoute(
          builder: (_) => BookingPaymentScreen(bookingId: bookingId),
        ));
      } catch (e) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).hideCurrentSnackBar();
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(
          content: Text(e.toString().replaceFirst('Exception: ', '')),
        ));
      }
    } finally {
      if (mounted) setState(() => _isBooking = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Sàn Khách sạn'),
      ),
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.all(8.0),
            child: TextField(
              decoration: InputDecoration(
                hintText: 'Tìm kiếm khách sạn, địa chỉ...',
                prefixIcon: const Icon(Icons.search),
                border:
                    OutlineInputBorder(borderRadius: BorderRadius.circular(12)),
              ),
              onSubmitted: (value) {
                _searchQuery = value;
                _fetchProperties();
              },
            ),
          ),
          Expanded(
            child: _isLoading
                ? const Center(child: CircularProgressIndicator())
                : _properties.isEmpty
                    ? const Center(child: Text('Không tìm thấy khách sạn nào.'))
                    : ListView.builder(
                        itemCount: _properties.length,
                        itemBuilder: (context, index) {
                          final property = _properties[index];
                          return Card(
                            margin: const EdgeInsets.all(8.0),
                            child: ListTile(
                              title: Text(property['name'] ?? 'Unknown'),
                              subtitle: Text(
                                  '${property['address']}\nGiá: \$${property['pricePerNight']}/đêm'),
                              isThreeLine: true,
                              trailing: ElevatedButton(
                                onPressed: _isBooking
                                    ? null
                                    : () => _bookProperty(property),
                                child: const Text('Đặt phòng'),
                              ),
                            ),
                          );
                        },
                      ),
          ),
        ],
      ),
    );
  }
}

class _CustomerDetailsDialog extends StatefulWidget {
  const _CustomerDetailsDialog();

  @override
  State<_CustomerDetailsDialog> createState() => _CustomerDetailsDialogState();
}

class _CustomerDetailsDialogState extends State<_CustomerDetailsDialog> {
  final _formKey = GlobalKey<FormState>();
  final _name = TextEditingController();
  final _phone = TextEditingController();
  final _email = TextEditingController();

  @override
  void dispose() {
    _name.dispose();
    _phone.dispose();
    _email.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return AlertDialog(
      title: const Text('Thông tin khách đặt phòng'),
      content: SingleChildScrollView(
        child: Form(
          key: _formKey,
          child: Column(mainAxisSize: MainAxisSize.min, children: [
            TextFormField(
              controller: _name,
              decoration: const InputDecoration(labelText: 'Họ và tên'),
              validator: (value) => value == null || value.trim().isEmpty
                  ? 'Vui lòng nhập họ tên.'
                  : null,
            ),
            TextFormField(
              controller: _phone,
              keyboardType: TextInputType.phone,
              decoration: const InputDecoration(labelText: 'Số điện thoại'),
              validator: (value) =>
                  !RegExp(r'^\+?[0-9 ()-]{8,20}$').hasMatch(value?.trim() ?? '')
                      ? 'Vui lòng nhập số điện thoại hợp lệ.'
                      : null,
            ),
            TextFormField(
              controller: _email,
              keyboardType: TextInputType.emailAddress,
              decoration: const InputDecoration(labelText: 'Email'),
              validator: (value) => !RegExp(r'^[^\s@]+@[^\s@]+\.[^\s@]+$')
                      .hasMatch(value?.trim() ?? '')
                  ? 'Vui lòng nhập email hợp lệ.'
                  : null,
            ),
          ]),
        ),
      ),
      actions: [
        TextButton(
            onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
        ElevatedButton(
          onPressed: () {
            if (!_formKey.currentState!.validate()) return;
            Navigator.pop(context, {
              'customerName': _name.text.trim(),
              'customerPhone': _phone.text.trim(),
              'customerEmail': _email.text.trim(),
            });
          },
          child: const Text('Tạo đơn đặt phòng'),
        ),
      ],
    );
  }
}
