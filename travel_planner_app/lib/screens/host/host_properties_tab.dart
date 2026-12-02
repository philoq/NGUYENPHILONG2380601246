import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import '../../core/constants.dart';
import '../../services/host_service.dart';

class HostPropertiesTab extends StatefulWidget {
  const HostPropertiesTab({Key? key}) : super(key: key);

  @override
  State<HostPropertiesTab> createState() => _HostPropertiesTabState();
}

class _HostPropertiesTabState extends State<HostPropertiesTab> {
  final _hostService = HostService();
  bool _isLoading = true;
  List<dynamic> _properties = [];

  @override
  void initState() {
    super.initState();
    _loadProperties();
  }

  Future<void> _loadProperties() async {
    setState(() => _isLoading = true);
    final data = await _hostService.getMyProperties();
    if (!mounted) return;
    setState(() {
      _properties = data;
      _isLoading = false;
    });
  }

  void _showAddPropertySheet() {
    showModalBottomSheet(
      context: context,
      isScrollControlled: true,
      backgroundColor: Colors.transparent,
      builder: (_) => const _AddPropertyForm(),
    ).then((val) {
      if (val == true) {
        _loadProperties();
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: bgColor,
      appBar: AppBar(
        title: Text('Khách sạn của tôi', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, color: textPrimary)),
        backgroundColor: Colors.white,
        elevation: 0,
        centerTitle: false,
      ),
      body: _isLoading
          ? const Center(child: CircularProgressIndicator())
          : _properties.isEmpty
              ? const Center(child: Text('Chưa có khách sạn nào.'))
              : ListView.builder(
                  padding: const EdgeInsets.all(spaceM),
                  itemCount: _properties.length,
                  itemBuilder: (context, index) {
                    final item = _properties[index];
                    return Card(
                      margin: const EdgeInsets.only(bottom: spaceM),
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
                      child: ListTile(
                        contentPadding: const EdgeInsets.all(spaceM),
                        title: Text(item['name'] ?? '', style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 16)),
                        subtitle: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const SizedBox(height: spaceS),
                            Text(item['address'] ?? '', style: const TextStyle(color: textSecondary)),
                            const SizedBox(height: spaceS),
                            Text('${item['pricePerNight']} VNĐ / đêm', style: const TextStyle(color: primaryColor, fontWeight: FontWeight.bold)),
                          ],
                        ),
                      ),
                    );
                  },
                ),
      floatingActionButton: FloatingActionButton(
        onPressed: _showAddPropertySheet,
        backgroundColor: primaryColor,
        child: const Icon(Icons.add, color: Colors.white),
      ),
    );
  }
}

class _AddPropertyForm extends StatefulWidget {
  const _AddPropertyForm({Key? key}) : super(key: key);

  @override
  State<_AddPropertyForm> createState() => _AddPropertyFormState();
}

class _AddPropertyFormState extends State<_AddPropertyForm> {
  final _formKey = GlobalKey<FormState>();
  final _nameCtrl = TextEditingController();
  final _addressCtrl = TextEditingController();
  final _priceCtrl = TextEditingController();
  final _descCtrl = TextEditingController();
  final _amenitiesCtrl = TextEditingController();

  final _hostService = HostService();
  bool _isSaving = false;

  Future<void> _save() async {
    if (!_formKey.currentState!.validate()) return;
    setState(() => _isSaving = true);
    final ok = await _hostService.createProperty({
      'name': _nameCtrl.text,
      'address': _addressCtrl.text,
      'pricePerNight': double.tryParse(_priceCtrl.text) ?? 0.0,
      'description': _descCtrl.text,
      'amenities': _amenitiesCtrl.text,
      'latitude': 10.0, // Mock
      'longitude': 106.0 // Mock
    });
    if (!mounted) return;
    setState(() => _isSaving = false);
    if (ok) {
      Navigator.pop(context, true);
    } else {
      ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Lỗi khi thêm khách sạn')));
    }
  }

  @override
  Widget build(BuildContext context) {
    return Container(
      decoration: const BoxDecoration(color: Colors.white, borderRadius: BorderRadius.vertical(top: Radius.circular(radiusXL))),
      padding: EdgeInsets.only(left: spaceL, right: spaceL, top: spaceL, bottom: MediaQuery.of(context).viewInsets.bottom + spaceL),
      child: Form(
        key: _formKey,
        child: SingleChildScrollView(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            mainAxisSize: MainAxisSize.min,
            children: [
              Text('Đăng khách sạn mới', style: GoogleFonts.nunito(fontSize: 20, fontWeight: FontWeight.w800)),
              const SizedBox(height: spaceL),
              TextFormField(
                controller: _nameCtrl,
                decoration: const InputDecoration(labelText: 'Tên khách sạn / phòng'),
                validator: (v) => v!.isEmpty ? 'Vui lòng nhập tên' : null,
              ),
              const SizedBox(height: spaceM),
              TextFormField(
                controller: _addressCtrl,
                decoration: const InputDecoration(labelText: 'Địa chỉ'),
                validator: (v) => v!.isEmpty ? 'Vui lòng nhập địa chỉ' : null,
              ),
              const SizedBox(height: spaceM),
              TextFormField(
                controller: _priceCtrl,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(labelText: 'Giá mỗi đêm (VNĐ)'),
                validator: (v) => v!.isEmpty ? 'Vui lòng nhập giá' : null,
              ),
              const SizedBox(height: spaceM),
              TextFormField(
                controller: _descCtrl,
                decoration: const InputDecoration(labelText: 'Mô tả chung'),
              ),
              const SizedBox(height: spaceM),
              TextFormField(
                controller: _amenitiesCtrl,
                decoration: const InputDecoration(labelText: 'Tiện ích (phẩy để ngăn cách)'),
              ),
              const SizedBox(height: spaceXL),
              SizedBox(
                width: double.infinity,
                height: 50,
                child: ElevatedButton(
                  onPressed: _isSaving ? null : _save,
                  style: ElevatedButton.styleFrom(backgroundColor: primaryColor, shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM))),
                  child: _isSaving ? const CircularProgressIndicator(color: Colors.white) : const Text('Đăng lên sàn', style: TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 16)),
                ),
              )
            ],
          ),
        ),
      ),
    );
  }
}
