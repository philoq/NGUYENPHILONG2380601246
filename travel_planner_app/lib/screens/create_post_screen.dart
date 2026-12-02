import 'dart:convert';
import 'dart:io';
import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'package:http/http.dart' as http;
import 'package:image_picker/image_picker.dart';
import '../core/api_config.dart';
import '../core/constants.dart';

class CreatePostScreen extends StatefulWidget {
  const CreatePostScreen({Key? key}) : super(key: key);
  @override
  State<CreatePostScreen> createState() => _CreatePostScreenState();
}

class _CreatePostScreenState extends State<CreatePostScreen> {
  final _contentCtrl = TextEditingController();
  final _picker      = ImagePicker();

  bool _isLoading            = false;
  bool _isLoadingItineraries = true;
  final List<File> _selectedImages = [];
  List<dynamic> _itineraries = [];
  int? _selectedItineraryId;
  int? _selectedLocationId;

  @override
  void initState() {
    super.initState();
    _fetchItineraries();
  }

  @override
  void dispose() {
    _contentCtrl.dispose();
    super.dispose();
  }

  Future<void> _fetchItineraries() async {
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(
          Uri.parse('${ApiConfig.baseUrl}/Itineraries'), headers: headers);
      if (res.statusCode == 200 && mounted) {
        setState(() {
          _itineraries          = jsonDecode(res.body);
          _isLoadingItineraries = false;
        });
      } else {
        if (mounted) setState(() => _isLoadingItineraries = false);
      }
    } catch (e) {
      debugPrint('[CreatePostScreen._fetchItineraries] $e');
      if (mounted) setState(() => _isLoadingItineraries = false);
    }
  }

  Future<void> _pickImages() async {
    final files = await _picker.pickMultiImage(imageQuality: 85);
    if (files.isNotEmpty && mounted) {
      setState(() => _selectedImages.addAll(files.map((f) => File(f.path))));
    }
  }

  Future<List<Map<String, dynamic>>> _searchLocations(String query) async {
    if (query.isEmpty) return [];
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(Uri.parse('${ApiConfig.baseUrl}/Locations/search?query=$query'), headers: headers);
      if (res.statusCode == 200) {
        final List<dynamic> data = jsonDecode(res.body);
        return data.cast<Map<String, dynamic>>();
      }
    } catch (_) {}
    return [];
  }

  Future<void> _createPost() async {
    if (_contentCtrl.text.trim().isEmpty && _selectedImages.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(const SnackBar(
          content: Text('Vui lòng nhập nội dung hoặc chọn ảnh!')));
      return;
    }

    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getMultipartHeaders();
      final request = http.MultipartRequest(
          'POST', Uri.parse('${ApiConfig.baseUrl}/Posts'));
      request.headers.addAll(headers);
      request.fields['Content'] = _contentCtrl.text;

      if (_selectedItineraryId != null) {
        request.fields['ItineraryId'] = _selectedItineraryId.toString();
      }
      if (_selectedLocationId != null) {
        request.fields['LocationId'] = _selectedLocationId.toString();
      }
      for (var img in _selectedImages) {
        request.files.add(
            await http.MultipartFile.fromPath('ImageFiles', img.path));
      }

      final res = await request.send();
      if (!mounted) return;

      if (res.statusCode == 200 || res.statusCode == 201) {
        Navigator.pop(context, true);
      } else {
        ScaffoldMessenger.of(context).showSnackBar(
            const SnackBar(content: Text('Đăng bài thất bại, thử lại nhé!')));
      }
    } catch (e) {
      debugPrint('[CreatePostScreen._createPost] $e');
    } finally {
      if (mounted) setState(() => _isLoading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: surfaceColor,
      appBar: AppBar(
        backgroundColor: surfaceColor,
        leading: IconButton(
          icon: const Icon(Icons.close_rounded),
          onPressed: () => Navigator.pop(context),
        ),
        title: Text('Bài viết mới',
            style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        actions: [
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: 10),
            child: ElevatedButton(
              style: ElevatedButton.styleFrom(
                backgroundColor: primaryColor,
                foregroundColor: Colors.white,
                minimumSize: const Size(72, 36),
                elevation: 0,
                shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(radiusFull)),
                textStyle: GoogleFonts.nunito(fontWeight: FontWeight.w700),
              ),
              onPressed: _isLoading ? null : _createPost,
              child: _isLoading
                  ? const SizedBox(
                      width: 18, height: 18,
                      child: CircularProgressIndicator(
                          color: Colors.white, strokeWidth: 2))
                  : const Text('Đăng'),
            ),
          ),
        ],
        bottom: PreferredSize(
          preferredSize: const Size.fromHeight(1),
          child: Container(height: 1, color: borderColor),
        ),
      ),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(spaceM),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            // ── Đang ở đâu? (Location) ─────────────────────────
            Text(
              'Bạn đang ở đâu?',
              style: GoogleFonts.nunito(
                  fontWeight: FontWeight.w700, fontSize: 14, color: textPrimary),
            ),
            const SizedBox(height: spaceS),
            Autocomplete<Map<String, dynamic>>(
              optionsBuilder: (TextEditingValue textEditingValue) {
                return _searchLocations(textEditingValue.text);
              },
              displayStringForOption: (option) => option['name'],
              onSelected: (option) {
                setState(() => _selectedLocationId = option['locationId'] ?? option['LocationId']);
              },
              fieldViewBuilder: (context, textEditingController, focusNode, onFieldSubmitted) {
                return TextField(
                  controller: textEditingController,
                  focusNode: focusNode,
                  decoration: InputDecoration(
                    hintText: 'Tìm địa điểm...',
                    prefixIcon: const Icon(Icons.location_on, color: Colors.redAccent, size: 20),
                    border: OutlineInputBorder(borderRadius: BorderRadius.circular(radiusM)),
                    contentPadding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: 0),
                  ),
                );
              },
            ),
            
            const SizedBox(height: spaceM),

            // ── Đính kèm lịch trình ────────────────────────────
            Text(
              'Đính kèm lịch trình',
              style: GoogleFonts.nunito(
                  fontWeight: FontWeight.w700, fontSize: 14, color: textPrimary),
            ),
            const SizedBox(height: spaceS),

            if (_isLoadingItineraries)
              const Center(
                  child: Padding(
                padding: EdgeInsets.all(spaceM),
                child: CircularProgressIndicator(strokeWidth: 2),
              ))
            else
              Container(
                padding:
                    const EdgeInsets.symmetric(horizontal: spaceM, vertical: 4),
                decoration: BoxDecoration(
                  color: bgColor,
                  borderRadius: BorderRadius.circular(radiusM),
                  border: Border.all(color: borderColor),
                ),
                child: DropdownButtonHideUnderline(
                  child: DropdownButton<int>(
                    isExpanded: true,
                    value: _selectedItineraryId,
                    hint: Text('Không đính kèm',
                        style: GoogleFonts.nunito(
                            color: textSecondary, fontSize: 14)),
                    icon: const Icon(Icons.keyboard_arrow_down_rounded,
                        color: textSecondary),
                    items: [
                      DropdownMenuItem<int>(
                        value: null,
                        child: Text('Không đính kèm',
                            style: GoogleFonts.nunito(
                                color: textSecondary,
                                fontStyle: FontStyle.italic,
                                fontSize: 14)),
                      ),
                      ..._itineraries.map((it) {
                        final id = it['itineraryId'] ?? it['ItineraryId'];
                        final title = it['title'] ?? it['Title'] ?? 'Chuyến đi';
                        return DropdownMenuItem<int>(
                          value: id,
                          child: Row(
                            children: [
                              const Icon(Icons.flight_takeoff_rounded,
                                  size: 16, color: primaryColor),
                              const SizedBox(width: spaceS),
                              Expanded(
                                child: Text(title,
                                    overflow: TextOverflow.ellipsis,
                                    style: GoogleFonts.nunito(
                                        fontWeight: FontWeight.w600,
                                        fontSize: 14)),
                              ),
                            ],
                          ),
                        );
                      }).toList(),
                    ],
                    onChanged: (v) => setState(() => _selectedItineraryId = v),
                  ),
                ),
              ),

            // Preview lịch trình đã chọn
            if (_selectedItineraryId != null) ...[
              const SizedBox(height: spaceM),
              Container(
                padding: const EdgeInsets.all(spaceM),
                decoration: BoxDecoration(
                  color: primaryLightColor,
                  borderRadius: BorderRadius.circular(radiusM),
                  border: Border.all(color: primaryColor.withValues(alpha: 0.2)),
                ),
                child: Row(
                  children: [
                    const Icon(Icons.check_circle_rounded,
                        color: primaryColor, size: 18),
                    const SizedBox(width: spaceS),
                    Expanded(
                      child: Text(
                        () {
                          final it = _itineraries.firstWhere(
                            (i) =>
                                (i['itineraryId'] ?? i['ItineraryId']) ==
                                _selectedItineraryId,
                            orElse: () => {'title': 'Chuyến đi'},
                          );
                          return it['title'] ?? it['Title'] ?? 'Chuyến đi';
                        }(),
                        style: GoogleFonts.nunito(
                            fontWeight: FontWeight.w700,
                            color: primaryColor,
                            fontSize: 13),
                      ),
                    ),
                  ],
                ),
              ),
            ],

            const SizedBox(height: spaceM),
            const Divider(),
            const SizedBox(height: spaceS),

            // ── Text input area ────────────────────────────────
            TextField(
              controller: _contentCtrl,
              maxLines: null,
              minLines: 4,
              style: GoogleFonts.nunito(fontSize: 16, height: 1.6),
              decoration: InputDecoration(
                hintText: 'Bạn muốn chia sẻ điều gì về chuyến đi?',
                hintStyle: GoogleFonts.nunito(
                    color: textSecondary.withValues(alpha: 0.6), fontSize: 16),
                border: InputBorder.none,
                enabledBorder: InputBorder.none,
                focusedBorder: InputBorder.none,
                filled: false,
                contentPadding: EdgeInsets.zero,
              ),
            ),

            // ── Preview ảnh đã chọn ────────────────────────────
            if (_selectedImages.isNotEmpty) ...[
              const SizedBox(height: spaceM),
              _buildPreviewGrid(),
            ],

            const SizedBox(height: spaceM),
            const Divider(),
            const SizedBox(height: spaceS),

            // ── Thêm ảnh ─────────────────────────────────────────
            _ToolbarButton(
              icon: Icons.image_outlined,
              label: 'Thêm ảnh',
              iconColor: successColor,
              onTap: _pickImages,
            ),

            const SizedBox(height: spaceM),
            const Divider(),
            const SizedBox(height: spaceM),

          ],
        ),
      ),
    );
  }

  Widget _buildPreviewGrid() {
    if (_selectedImages.length == 1) {
      return Stack(
        children: [
          ClipRRect(
            borderRadius: BorderRadius.circular(radiusL),
            child: Image.file(
              _selectedImages[0],
              width: double.infinity,
              height: 300,
              fit: BoxFit.cover,
            ),
          ),
          Positioned(
            top: spaceS, right: spaceS,
            child: GestureDetector(
              onTap: () => setState(() => _selectedImages.removeAt(0)),
              child: Container(
                padding: const EdgeInsets.all(6),
                decoration: BoxDecoration(
                  color: Colors.black.withValues(alpha: 0.5),
                  shape: BoxShape.circle,
                ),
                child: const Icon(Icons.close_rounded, color: Colors.white, size: 18),
              ),
            ),
          ),
        ],
      );
    }

    int crossAxisCount = (_selectedImages.length == 2 || _selectedImages.length == 4) ? 2 : 3;
    final displayImages = _selectedImages.take(6).toList();
    final extraCount = _selectedImages.length - 6;

    return ClipRRect(
      borderRadius: BorderRadius.circular(radiusM),
      child: GridView.builder(
        shrinkWrap: true,
        physics: const NeverScrollableScrollPhysics(),
        gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
          crossAxisCount: crossAxisCount,
          crossAxisSpacing: 2,
          mainAxisSpacing: 2,
          childAspectRatio: 1,
        ),
        itemCount: displayImages.length,
        itemBuilder: (context, index) {
          final isLast = index == 5;
          return Stack(
            fit: StackFit.expand,
            children: [
              Image.file(
                displayImages[index],
                fit: BoxFit.cover,
              ),
              if (isLast && extraCount > 0)
                Container(
                  color: Colors.black54,
                  alignment: Alignment.center,
                  child: Text(
                    '+$extraCount',
                    style: GoogleFonts.nunito(
                      color: Colors.white,
                      fontSize: 24,
                      fontWeight: FontWeight.w800,
                    ),
                  ),
                ),
              Positioned(
                top: 4, right: 4,
                child: GestureDetector(
                  onTap: () => setState(() => _selectedImages.removeAt(index)),
                  child: Container(
                    padding: const EdgeInsets.all(4),
                    decoration: BoxDecoration(
                      color: Colors.black.withValues(alpha: 0.5),
                      shape: BoxShape.circle,
                    ),
                    child: const Icon(Icons.close_rounded, color: Colors.white, size: 14),
                  ),
                ),
              ),
            ],
          );
        },
      ),
    );
  }
}

class _ToolbarButton extends StatelessWidget {
  final IconData icon;
  final String label;
  final Color iconColor;
  final VoidCallback onTap;
  const _ToolbarButton({
    required this.icon, required this.label,
    required this.iconColor, required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return InkWell(
      borderRadius: BorderRadius.circular(radiusS),
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 6),
        child: Row(
          children: [
            Icon(icon, color: iconColor, size: 22),
            const SizedBox(width: 10),
            Text(label,
                style: GoogleFonts.nunito(
                    fontWeight: FontWeight.w700, color: textPrimary)),
          ],
        ),
      ),
    );
  }
}