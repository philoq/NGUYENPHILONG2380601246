// ignore_for_file: use_build_context_synchronously, deprecated_member_use, curly_braces_in_flow_control_structures
import 'dart:convert';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'package:http/http.dart' as http;
import 'package:image_picker/image_picker.dart';
import '../core/api_config.dart';
import '../core/constants.dart';

class EditProfileScreen extends StatefulWidget {
  final String currentFullName;
  final String currentEmail;
  final String currentBio;
  final String currentUsername;
  final String currentGender;
  final String currentAvatar;

  const EditProfileScreen({
    Key? key,
    required this.currentFullName,
    required this.currentEmail,
    required this.currentBio,
    required this.currentUsername,
    required this.currentGender,
    required this.currentAvatar,
  }) : super(key: key);

  @override
  State<EditProfileScreen> createState() => _EditProfileScreenState();
}

class _EditProfileScreenState extends State<EditProfileScreen> {
  late String _fullName;
  late String _email;
  late String _bio;
  late String _username;
  late String _gender;
  late String _avatarUrl;
  File? _avatarFile;
  
  bool _isLoading = false;
  bool _hasChanged = false; 

  @override
  void initState() {
    super.initState();
    _fullName = widget.currentFullName;
    _email = widget.currentEmail;
    _bio = widget.currentBio;
    _username = widget.currentUsername;
    _gender = widget.currentGender;
    _avatarUrl = widget.currentAvatar;
  }

  Future<void> _pickAvatar() async {
    final ImagePicker picker = ImagePicker();
    final XFile? image = await picker.pickImage(source: ImageSource.gallery);
    if (image != null) {
      setState(() {
        _avatarFile = File(image.path);
        _hasChanged = true;
      });
    }
  }

  Future<void> _updateProfileInfo({String? newFullName, String? newEmail, String? newBio, String? newUsername, String? newGender}) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      
      // Upload Avatar if changed
      if (_avatarFile != null) {
        var req = http.MultipartRequest('POST', Uri.parse('${ApiConfig.baseUrl}/Users/upload-avatar'));
        req.headers.addAll(headers);
        req.files.add(await http.MultipartFile.fromPath('imageFile', _avatarFile!.path));
        var res = await req.send();
        if (res.statusCode == 200) {
          final resData = await res.stream.bytesToString();
          final parsed = jsonDecode(resData);
          if (parsed['avatarUrl'] != null) {
            _avatarUrl = parsed['avatarUrl'];
          }
        }
      }

      // Update Info
      final body = {
        if (newFullName != null) "FullName": newFullName,
        if (newEmail != null) "Email": newEmail,
        if (newBio != null) "Bio": newBio,
        if (newUsername != null) "Username": newUsername,
        if (newGender != null) "Gender": newGender,
      };

      if (body.isNotEmpty) {
        final res = await http.put(
          Uri.parse('${ApiConfig.baseUrl}/Users/profile'),
          headers: headers,
          body: jsonEncode(body),
        );

        if (res.statusCode == 200) {
          setState(() {
            if (newFullName != null) _fullName = newFullName;
            if (newEmail != null) _email = newEmail;
            if (newBio != null) _bio = newBio;
            if (newUsername != null) _username = newUsername;
            if (newGender != null) _gender = newGender;
            _hasChanged = true;
          });
          if (!mounted) return;
          ScaffoldMessenger.of(context).showSnackBar(
            const SnackBar(content: Text('Cập nhật thành công!'), backgroundColor: successColor),
          );
        } else {
          if (!mounted) return;
          final errorMsg = jsonDecode(res.body)['message'] ?? 'Lỗi';
          ScaffoldMessenger.of(context).showSnackBar(
            SnackBar(content: Text(errorMsg), backgroundColor: dangerColor),
          );
        }
      } else if (_avatarFile != null) {
         if (!mounted) return;
          ScaffoldMessenger.of(context).showSnackBar(
            const SnackBar(content: Text('Cập nhật ảnh đại diện thành công!'), backgroundColor: successColor),
          );
      }
    } catch (e) {
      debugPrint('[EditProfile] Lỗi update info: $e');
    } finally {
      if (mounted) setState(() => _isLoading = false);
    }
  }

  void _showEditInfoDialog(String title, String currentValue, String fieldType) {
    final ctrl = TextEditingController(text: currentValue);
    showDialog(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('Chỉnh sửa $title', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 18)),
        content: TextField(
          controller: ctrl,
          maxLines: fieldType == 'bio' ? 3 : 1, 
          decoration: InputDecoration(
            hintText: 'Nhập $title mới',
            border: OutlineInputBorder(borderRadius: BorderRadius.circular(radiusS)),
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Hủy', style: TextStyle(color: Colors.grey))),
          ElevatedButton(
            onPressed: () {
              if (ctrl.text.trim() != currentValue) {
                Navigator.pop(ctx);
                if (fieldType == 'email') _updateProfileInfo(newEmail: ctrl.text.trim());
                else if (fieldType == 'name') _updateProfileInfo(newFullName: ctrl.text.trim());
                else if (fieldType == 'bio') _updateProfileInfo(newBio: ctrl.text.trim());
                else if (fieldType == 'username') _updateProfileInfo(newUsername: ctrl.text.trim());
              } else {
                Navigator.pop(ctx);
              }
            },
            style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
            child: const Text('Lưu'),
          ),
        ],
      ),
    );
  }

  void _showGenderDialog() {
    String selectedGender = _gender;
    showDialog(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (context, setStateDialog) => AlertDialog(
          title: Text('Chọn giới tính', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 18)),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: ['Nam', 'Nữ', 'Khác'].map((g) => RadioListTile<String>(
              title: Text(g),
              value: g,
              groupValue: selectedGender.isEmpty ? null : selectedGender,
              onChanged: (val) {
                setStateDialog(() => selectedGender = val!);
              },
            )).toList(),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Hủy')),
            ElevatedButton(
              onPressed: () {
                Navigator.pop(ctx);
                if (selectedGender != _gender) {
                  _updateProfileInfo(newGender: selectedGender);
                }
              },
              style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
              child: const Text('Lưu'),
            ),
          ],
        )
      )
    );
  }

  // ── HỘP THOẠI ĐỔI MẬT KHẨU ──────────────────────────────────────
  void _showChangePasswordDialog() {
    final oldPassCtrl = TextEditingController();
    final newPassCtrl = TextEditingController();
    final confirmPassCtrl = TextEditingController();
    bool obsOld = true, obsNew = true, obsConf = true;
    bool isSubmitting = false;

    showDialog(
      context: context,
      builder: (ctx) => StatefulBuilder( 
        builder: (context, setStateDialog) {
          return AlertDialog(
            title: Text('Đổi mật khẩu', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 18)),
            content: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  _buildPassField('Mật khẩu hiện tại', oldPassCtrl, obsOld, () => setStateDialog(() => obsOld = !obsOld)),
                  const SizedBox(height: spaceS),
                  _buildPassField('Mật khẩu mới', newPassCtrl, obsNew, () => setStateDialog(() => obsNew = !obsNew)),
                  const SizedBox(height: spaceS),
                  _buildPassField('Xác nhận mật khẩu mới', confirmPassCtrl, obsConf, () => setStateDialog(() => obsConf = !obsConf)),
                ],
              ),
            ),
            actions: [
              TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('Hủy', style: TextStyle(color: Colors.grey))),
              ElevatedButton(
                onPressed: isSubmitting
                    ? null
                    : () async {
                        final oldP = oldPassCtrl.text;
                        final newP = newPassCtrl.text;
                        final confP = confirmPassCtrl.text;

                        if (oldP.isEmpty || newP.isEmpty) {
                          ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Vui lòng nhập đủ mật khẩu!'), backgroundColor: dangerColor));
                          return;
                        }
                        if (newP != confP) {
                          ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Mật khẩu xác nhận không khớp!'), backgroundColor: dangerColor));
                          return;
                        }
                        if (newP.length < 8 || newP.length > 128) {
                          ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Mật khẩu mới phải có từ 8 đến 128 ký tự.')));
                          return;
                        }

                        setStateDialog(() => isSubmitting = true);
                        try {
                          final headers = await ApiConfig.getHeaders();
                          final res = await http.put(
                            Uri.parse('${ApiConfig.baseUrl}/Users/change-password'),
                            headers: headers,
                            body: jsonEncode({"OldPassword": oldP, "NewPassword": newP}),
                          );

                          if (res.statusCode == 200) {
                            if (!mounted) return;
                            Navigator.pop(ctx);
                            ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đổi mật khẩu thành công!'), backgroundColor: successColor));
                          } else {
                            final err = jsonDecode(res.body);
                            ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(err['message'] ?? 'Lỗi'), backgroundColor: dangerColor));
                          }
                        } catch (e) {
                          ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Lỗi kết nối máy chủ'), backgroundColor: dangerColor));
                        } finally {
                          setStateDialog(() => isSubmitting = false);
                        }
                      },
                style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
                child: isSubmitting ? const SizedBox(width: 16, height: 16, child: CircularProgressIndicator(color: Colors.white, strokeWidth: 2)) : const Text('Lưu mật khẩu'),
              ),
            ],
          );
        },
      ),
    );
  }

  Widget _buildPassField(String label, TextEditingController ctrl, bool obs, VoidCallback toggle) {
    return TextField(
      controller: ctrl,
      obscureText: obs,
      decoration: InputDecoration(
        labelText: label,
        border: OutlineInputBorder(borderRadius: BorderRadius.circular(radiusS)),
        suffixIcon: IconButton(icon: Icon(obs ? Icons.visibility_off : Icons.visibility, color: Colors.grey, size: 20), onPressed: toggle),
      ),
    );
  }

  // ── UI CHÍNH TẠI MÀN HÌNH CHỈNH SỬA ──────────────────────────────
  @override
  Widget build(BuildContext context) {
    return WillPopScope(
      onWillPop: () async {
        Navigator.pop(context, _hasChanged);
        return false;
      },
      child: Scaffold(
        backgroundColor: bgColor,
        appBar: AppBar(
          title: Text('Chỉnh sửa cá nhân', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 18)),
          backgroundColor: surfaceColor,
          foregroundColor: textPrimary,
          elevation: 0,
          centerTitle: true,
          leading: IconButton(
            icon: const Icon(Icons.arrow_back),
            onPressed: () => Navigator.pop(context, _hasChanged),
          ),
          actions: [
            if (_avatarFile != null && !_hasChanged) // If they picked image but haven't saved
              TextButton(
                onPressed: () => _updateProfileInfo(),
                child: const Text('Lưu ảnh', style: TextStyle(color: primaryColor, fontWeight: FontWeight.bold)),
              )
          ],
        ),
        body: _isLoading
            ? const Center(child: CircularProgressIndicator())
            : SingleChildScrollView(
                padding: const EdgeInsets.all(spaceL),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.center,
                  children: [
                    GestureDetector(
                      onTap: _pickAvatar,
                      child: Stack(
                        children: [
                          CircleAvatar(
                            radius: 50,
                            backgroundColor: Colors.grey[300],
                            backgroundImage: _avatarFile != null 
                              ? FileImage(_avatarFile!) 
                              : (_avatarUrl.isNotEmpty 
                                ? NetworkImage('${ApiConfig.baseUrl.replaceAll('/api', '')}$_avatarUrl') 
                                : null) as ImageProvider?,
                            child: (_avatarFile == null && _avatarUrl.isEmpty)
                                ? const Icon(Icons.person, size: 50, color: Colors.grey)
                                : null,
                          ),
                          Positioned(
                            bottom: 0, right: 0,
                            child: Container(
                              padding: const EdgeInsets.all(8),
                              decoration: const BoxDecoration(color: primaryColor, shape: BoxShape.circle),
                              child: const Icon(Icons.camera_alt, color: Colors.white, size: 20),
                            ),
                          )
                        ],
                      ),
                    ),
                    const SizedBox(height: spaceXL),
                    Align(
                      alignment: Alignment.centerLeft,
                      child: Text('THÔNG TIN CÁ NHÂN', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 14, color: textSecondary)),
                    ),
                    const SizedBox(height: spaceS),
                    Container(
                      padding: const EdgeInsets.all(spaceM),
                      decoration: BoxDecoration(color: surfaceColor, borderRadius: BorderRadius.circular(radiusM)),
                      child: Column(
                        children: [
                          _buildInfoRow('Tên hiển thị', _fullName.isEmpty ? 'Chưa thiết lập' : _fullName, () => _showEditInfoDialog('Tên hiển thị', _fullName, 'name')),
                          const Divider(height: 24),
                          _buildInfoRow('Tên người dùng', _username.isEmpty ? 'Chưa thiết lập' : _username, () => _showEditInfoDialog('Tên người dùng', _username, 'username')),
                          const Divider(height: 24),
                          _buildInfoRow('Giới tính', _gender.isEmpty ? 'Chưa thiết lập' : _gender, _showGenderDialog),
                          const Divider(height: 24),
                          _buildInfoRow('Tiểu sử', _bio.isEmpty ? 'Chưa thiết lập' : _bio, () => _showEditInfoDialog('Tiểu sử', _bio, 'bio')),
                        ],
                      ),
                    ),
                    
                    const SizedBox(height: spaceXL),
                    
                    Align(
                      alignment: Alignment.centerLeft,
                      child: Text('THÔNG TIN LIÊN HỆ', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 14, color: textSecondary)),
                    ),
                    const SizedBox(height: spaceS),
                    Container(
                      padding: const EdgeInsets.all(spaceM),
                      decoration: BoxDecoration(color: surfaceColor, borderRadius: BorderRadius.circular(radiusM)),
                      child: _buildInfoRow('Địa chỉ Email', _email.isEmpty ? 'Chưa thiết lập' : _email, () => _showEditInfoDialog('Email', _email, 'email')),
                    ),

                    const SizedBox(height: spaceXL),
                    
                    Align(
                      alignment: Alignment.centerLeft,
                      child: Text('BẢO MẬT', style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 14, color: textSecondary)),
                    ),
                    const SizedBox(height: spaceS),
                    Container(
                      decoration: BoxDecoration(color: surfaceColor, borderRadius: BorderRadius.circular(radiusM)),
                      child: ListTile(
                        leading: Container(
                          padding: const EdgeInsets.all(8),
                          decoration: BoxDecoration(color: primaryColor.withValues(alpha: 0.1), borderRadius: BorderRadius.circular(8)),
                          child: const Icon(Icons.lock_outline, color: primaryColor),
                        ),
                        title: Text('Đổi mật khẩu', style: GoogleFonts.nunito(fontWeight: FontWeight.w700, fontSize: 16)),
                        trailing: const Icon(Icons.chevron_right, color: Colors.grey),
                        onTap: _showChangePasswordDialog,
                      ),
                    ),
                  ],
                ),
              ),
      ),
    );
  }

  Widget _buildInfoRow(String label, String value, VoidCallback onEdit) {
    return Row(
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(label, style: GoogleFonts.nunito(fontSize: 13, color: Colors.grey)),
              const SizedBox(height: 4),
              Text(value, style: GoogleFonts.nunito(fontSize: 16, fontWeight: FontWeight.w600, color: textPrimary)),
            ],
          ),
        ),
        TextButton(
          onPressed: onEdit,
          style: TextButton.styleFrom(foregroundColor: primaryColor),
          child: const Text('Chỉnh sửa'),
        ),
      ],
    );
  }
}
