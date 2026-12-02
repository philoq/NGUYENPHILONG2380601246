import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import '../../core/constants.dart';
import '../../services/host_service.dart';

class HostRevenueTab extends StatefulWidget {
  const HostRevenueTab({Key? key}) : super(key: key);

  @override
  State<HostRevenueTab> createState() => _HostRevenueTabState();
}

class _HostRevenueTabState extends State<HostRevenueTab> {
  final _hostService = HostService();
  bool _isLoading = true;
  Map<String, dynamic>? _revenueData;

  @override
  void initState() {
    super.initState();
    _loadData();
  }

  Future<void> _loadData() async {
    final data = await _hostService.getRevenue();
    if (!mounted) return;
    setState(() {
      _revenueData = data;
      _isLoading = false;
    });
  }

  @override
  Widget build(BuildContext context) {
    if (_isLoading) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }

    final totalRevenue = _revenueData?['totalRevenue'] ?? 0;
    final List<dynamic> monthly = _revenueData?['monthlyRevenue'] ?? [];

    return Scaffold(
      backgroundColor: bgColor,
      appBar: AppBar(
        title: Text('Báo cáo doanh thu', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, color: textPrimary)),
        backgroundColor: Colors.white,
        elevation: 0,
        centerTitle: false,
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(spaceL),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            // Tổng doanh thu
            Container(
              padding: const EdgeInsets.all(spaceL),
              decoration: BoxDecoration(
                gradient: const LinearGradient(colors: [primaryColor, primaryDarkColor]),
                borderRadius: BorderRadius.circular(radiusL),
              ),
              child: Column(
                children: [
                  const Text('Tổng doanh thu (Confirmed)', style: TextStyle(color: Colors.white70, fontSize: 16)),
                  const SizedBox(height: spaceS),
                  Text('$totalRevenue VNĐ', style: GoogleFonts.nunito(fontSize: 32, fontWeight: FontWeight.bold, color: Colors.white)),
                ],
              ),
            ),
            const SizedBox(height: spaceXL),
            Text('Doanh thu theo tháng', style: GoogleFonts.nunito(fontSize: 18, fontWeight: FontWeight.bold, color: textPrimary)),
            const SizedBox(height: spaceM),
            if (monthly.isEmpty)
              const Padding(
                padding: EdgeInsets.all(spaceM),
                child: Text('Chưa có dữ liệu.'),
              )
            else
              ...monthly.map((m) {
                return Card(
                  margin: const EdgeInsets.only(bottom: spaceS),
                  child: ListTile(
                    leading: const Icon(Icons.calendar_month, color: primaryColor),
                    title: Text('Tháng ${m['month']}/${m['year']}'),
                    trailing: Text('${m['revenue']} VNĐ', style: const TextStyle(fontWeight: FontWeight.bold, color: successColor, fontSize: 16)),
                  ),
                );
              }),
          ],
        ),
      ),
    );
  }
}
