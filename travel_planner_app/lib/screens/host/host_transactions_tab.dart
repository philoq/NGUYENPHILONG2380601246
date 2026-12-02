import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import '../../core/constants.dart';
import '../../services/host_service.dart';

class HostTransactionsTab extends StatefulWidget {
  const HostTransactionsTab({Key? key}) : super(key: key);

  @override
  State<HostTransactionsTab> createState() => _HostTransactionsTabState();
}

class _HostTransactionsTabState extends State<HostTransactionsTab> {
  final _hostService = HostService();
  bool _isLoading = true;
  List<dynamic> _transactions = [];

  @override
  void initState() {
    super.initState();
    _loadData();
  }

  Future<void> _loadData() async {
    final data = await _hostService.getTransactions();
    if (!mounted) return;
    setState(() {
      _transactions = data;
      _isLoading = false;
    });
  }

  String _formatDate(String? isoString) {
    if (isoString == null) return '';
    try {
      final d = DateTime.parse(isoString).toLocal();
      return '${d.day.toString().padLeft(2, '0')}/${d.month.toString().padLeft(2, '0')}/${d.year} ${d.hour.toString().padLeft(2, '0')}:${d.minute.toString().padLeft(2, '0')}';
    } catch (_) {
      return '';
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: bgColor,
      appBar: AppBar(
        title: Text('Lịch sử giao dịch', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, color: textPrimary)),
        backgroundColor: Colors.white,
        elevation: 0,
        centerTitle: false,
      ),
      body: _isLoading
          ? const Center(child: CircularProgressIndicator())
          : _transactions.isEmpty
              ? const Center(child: Text('Chưa có khách đặt phòng.'))
              : ListView.builder(
                  padding: const EdgeInsets.all(spaceM),
                  itemCount: _transactions.length,
                  itemBuilder: (context, index) {
                    final item = _transactions[index];
                    final dateStr = _formatDate(item['createdAt']);
                    return Card(
                      margin: const EdgeInsets.only(bottom: spaceM),
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
                      child: ListTile(
                        contentPadding: const EdgeInsets.all(spaceM),
                        leading: CircleAvatar(
                          backgroundColor: primaryColor.withValues(alpha: 0.1),
                          child: const Icon(Icons.person, color: primaryColor),
                        ),
                        title: Text('${item['customerName']} - ${item['propertyName']}', style: const TextStyle(fontWeight: FontWeight.bold)),
                        subtitle: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const SizedBox(height: 4),
                            Text('Ngày tạo: $dateStr'),
                            Text('Tổng tiền: ${item['totalPrice']} VNĐ', style: const TextStyle(color: dangerColor, fontWeight: FontWeight.bold)),
                          ],
                        ),
                        trailing: Container(
                          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
                          decoration: BoxDecoration(
                            color: item['status'] == 'Confirmed' ? successColor : (item['status'] == 'Cancelled' ? dangerColor : accentColor),
                            borderRadius: BorderRadius.circular(8),
                          ),
                          child: Text(item['status'] ?? 'Pending', style: const TextStyle(color: Colors.white, fontSize: 12)),
                        ),
                      ),
                    );
                  },
                ),
    );
  }
}
