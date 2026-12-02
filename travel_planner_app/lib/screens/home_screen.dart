import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'package:http/http.dart' as http;
import '../core/api_config.dart';
import '../core/constants.dart';
import 'detail_screen.dart';
import 'profile_screen.dart';

class HomeScreen extends StatefulWidget {
  const HomeScreen({Key? key}) : super(key: key);
  @override
  State<HomeScreen> createState() => _HomeScreenState();
}

class _HomeScreenState extends State<HomeScreen> {
  List<dynamic> _itineraries = [];
  bool _isLoading        = true;
  bool _isViewingShared  = false;

  @override
  void initState() {
    super.initState();
    _fetchItineraries();
    _checkInvitations();
  }

  // ── Lấy danh sách chuyến đi ──────────────────────────────────
  Future<void> _fetchItineraries() async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final url = _isViewingShared
          ? '${ApiConfig.baseUrl}/Itineraries?isTemplate=true'
          : '${ApiConfig.baseUrl}/Itineraries';
      final res = await http.get(Uri.parse(url), headers: headers);
      if (res.statusCode == 200 && mounted) {
        setState(() {
          _itineraries = jsonDecode(res.body);
          _isLoading   = false;
        });
      } else {
        if (mounted) setState(() => _isLoading = false);
      }
    } catch (e) {
      debugPrint('[HomeScreen._fetchItineraries] $e');
      if (mounted) setState(() => _isLoading = false);
    }
  }

  // ── FIX #4: 1 dialog duy nhất chứa tất cả lời mời ───────────
  Future<void> _checkInvitations() async {
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(
          Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/my-invitations'),
          headers: headers);

      if (res.statusCode == 200) {
        final List<dynamic> invitations = jsonDecode(res.body);
        if (invitations.isEmpty || !mounted) return;

        showDialog(
          context: context,
          barrierDismissible: false,
          builder: (_) => _InvitationDialog(
            invitations: invitations,
            onAccept: _acceptInvitation,
            onDecline: _declineInvitation,
          ),
        );
      }
    } catch (e) {
      debugPrint('[HomeScreen._checkInvitations] $e');
    }
  }

  Future<void> _acceptInvitation(int itineraryId) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/accept/$itineraryId'),
        headers: headers,
      );
      if (res.statusCode != 200) {
        throw Exception('Không thể chấp nhận lời mời. Vui lòng thử lại.');
      }
      _fetchItineraries();
    } catch (e) {
      debugPrint('[HomeScreen._acceptInvitation] $e');
      rethrow;
    }
  }

  Future<void> _declineInvitation(int itineraryId) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/decline/$itineraryId'),
        headers: headers,
      );
      if (res.statusCode != 200) {
        throw Exception('Không thể từ chối lời mời. Vui lòng thử lại.');
      }
    } catch (e) {
      debugPrint('[HomeScreen._declineInvitation] $e');
      rethrow;
    }
  }

  // ── Tạo chuyến đi mới ────────────────────────────────────────
  void _showCreateDialog() {
    final ctrl = TextEditingController();
    showDialog(
      context: context,
      builder: (_) => AlertDialog(
        shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(radiusL)),
        title: Text('Chuyến đi mới',
            style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        content: TextField(
          controller: ctrl,
          autofocus: true,
          decoration: const InputDecoration(
            labelText: 'Tên chuyến đi',
            hintText: 'VD: Khám phá trung tâm TP.HCM',
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Huỷ'),
          ),
          ElevatedButton(
            onPressed: () {
              Navigator.pop(context);
              _createItinerary(ctrl.text.trim());
            },
            child: const Text('Tạo'),
          ),
        ],
      ),
    );
  }

  Future<void> _createItinerary(String title) async {
    if (title.isEmpty) return;
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries'),
        headers: headers,
        body: jsonEncode({'Title': title}),
      );
      if ((res.statusCode == 200 || res.statusCode == 201) && mounted) {
        _fetchItineraries();
      }
    } catch (e) {
      debugPrint('[HomeScreen._createItinerary] $e');
    }
  }

  Future<void> _deleteItinerary(dynamic id) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (_) => AlertDialog(
        shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(radiusL)),
        title: Text('Xoá chuyến đi',
            style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        content: const Text('Xoá vĩnh viễn chuyến đi này?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Huỷ'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
                backgroundColor: dangerColor, foregroundColor: Colors.white),
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Xoá'),
          ),
        ],
      ),
    );
    if (ok != true) return;
    try {
      final headers = await ApiConfig.getHeaders();
      await http.delete(
          Uri.parse('${ApiConfig.baseUrl}/Itineraries/$id'), headers: headers);
      _fetchItineraries();
    } catch (e) {
      debugPrint('[HomeScreen._deleteItinerary] $e');
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: bgColor,
      appBar: _buildAppBar(),
      body: Column(
        children: [
          // ── Toggle: Của tôi / Được chia sẻ ──────────────────
          Padding(
            padding: const EdgeInsets.fromLTRB(spaceM, spaceM, spaceM, 0),
            child: _SegmentedToggle(
              selected: _isViewingShared ? 1 : 0,
              labels: const ['Của tôi', 'Được chia sẻ'],
              onChanged: (i) {
                setState(() => _isViewingShared = i == 1);
                _fetchItineraries();
              },
            ),
          ),
          const SizedBox(height: spaceS),

          // ── List ─────────────────────────────────────────────
          Expanded(
            child: _isLoading
                ? const Center(child: CircularProgressIndicator())
                : _itineraries.isEmpty
                    ? _buildEmpty()
                    : RefreshIndicator(
                        onRefresh: _fetchItineraries,
                        color: primaryColor,
                        child: ListView.builder(
                          padding: const EdgeInsets.fromLTRB(
                              spaceM, spaceS, spaceM, 100),
                          itemCount: _itineraries.length,
                          itemBuilder: (_, i) =>
                              _ItineraryCard(
                            item: _itineraries[i],
                            onTap: () async {
                              final item = _itineraries[i];
                              final id = item['itineraryId'] ??
                                  item['ItineraryId'];
                              final isTemplate =
                                  item['isTemplate'] ?? false;
                              await Navigator.push(
                                context,
                                MaterialPageRoute(
                                  builder: (_) => DetailScreen(
                                    itineraryId: id,
                                    isTemplate: isTemplate,
                                  ),
                                ),
                              );
                              _fetchItineraries();
                            },
                            onDelete: () => _deleteItinerary(
                                _itineraries[i]['itineraryId'] ??
                                    _itineraries[i]['ItineraryId']),
                          ),
                        ),
                      ),
          ),
        ],
      ),
      floatingActionButton: _isViewingShared
          ? null
          : FloatingActionButton.extended(
              onPressed: _showCreateDialog,
              icon: const Icon(Icons.add_rounded),
              label: Text('Chuyến đi mới',
                  style: GoogleFonts.nunito(fontWeight: FontWeight.w700)),
            ),
    );
  }

  AppBar _buildAppBar() {
    return AppBar(
      titleSpacing: spaceM,
      title: Text(
        _isViewingShared ? 'Đã lưu' : 'Chuyến đi',
        style: GoogleFonts.nunito(fontWeight: FontWeight.w900, fontSize: 24),
      ),
      actions: [
        IconButton(
          icon: const Icon(Icons.person_outline_rounded),
          onPressed: () => Navigator.push(
            context,
            MaterialPageRoute(builder: (_) => const ProfileScreen()),
          ).then((_) => _fetchItineraries()),
        ),
        const SizedBox(width: spaceS),
      ],
    );
  }

  Widget _buildEmpty() {
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(Icons.luggage_outlined,
              size: 72, color: textSecondary.withValues(alpha: 0.4)),
          const SizedBox(height: spaceM),
          Text(
            _isViewingShared
                ? 'Chưa lưu chuyến đi nào'
                : 'Bạn chưa có chuyến đi nào',
            style: GoogleFonts.nunito(
                fontSize: 18,
                fontWeight: FontWeight.w700,
                color: textSecondary),
          ),
          const SizedBox(height: spaceS),
          Text(
            _isViewingShared
                ? 'Lưu lịch trình từ bảng tin của bạn bè'
                : 'Nhấn + để tạo chuyến đi đầu tiên!',
            style: GoogleFonts.nunito(color: textSecondary),
          ),
        ],
      ),
    );
  }
}

// ── Itinerary Card ─────────────────────────────────────────────
class _ItineraryCard extends StatelessWidget {
  final Map<String, dynamic> item;
  final VoidCallback onTap;
  final VoidCallback onDelete;
  const _ItineraryCard(
      {required this.item, required this.onTap, required this.onDelete});

  @override
  Widget build(BuildContext context) {
    final title = item['title'] ?? item['Title'] ?? 'Chuyến đi';
    final days  = item['totalDays'] ?? 0;
    final members = (item['memberCount'] ?? 1) as int;

    return Container(
      margin: const EdgeInsets.only(bottom: spaceM),
      decoration: BoxDecoration(
        color: surfaceColor,
        borderRadius: BorderRadius.circular(radiusL),
        boxShadow: cardShadow,
      ),
      child: InkWell(
        borderRadius: BorderRadius.circular(radiusL),
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.all(spaceM),
          child: Row(
            children: [
              // Icon
              Container(
                width: 52, height: 52,
                decoration: BoxDecoration(
                  color: primaryColor.withValues(alpha: 0.1),
                  borderRadius: BorderRadius.circular(radiusM),
                ),
                child: const Icon(Icons.flight_takeoff_rounded,
                    color: primaryColor, size: 26),
              ),
              const SizedBox(width: spaceM),

              // Info
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      title,
                      style: GoogleFonts.nunito(
                          fontWeight: FontWeight.w800, fontSize: 16),
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                    const SizedBox(height: 4),
                    Row(
                      children: [
                        if (days > 0) ...[
                          _Chip(
                            icon: Icons.calendar_today_outlined,
                            label: '$days ngày',
                          ),
                          const SizedBox(width: spaceS),
                        ],
                        _Chip(
                          icon: Icons.people_outline_rounded,
                          label: '$members thành viên',
                        ),
                      ],
                    ),
                  ],
                ),
              ),

              // More menu
              PopupMenuButton<String>(
                icon: const Icon(Icons.more_vert_rounded,
                    color: textSecondary, size: 20),
                shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(radiusM)),
                onSelected: (v) {
                  if (v == 'delete') onDelete();
                },
                itemBuilder: (_) => [
                  PopupMenuItem(
                    value: 'delete',
                    child: Row(children: [
                      const Icon(Icons.delete_outline_rounded,
                          size: 18, color: dangerColor),
                      const SizedBox(width: 10),
                      Text('Xoá',
                          style: GoogleFonts.nunito(
                              fontWeight: FontWeight.w600,
                              color: dangerColor)),
                    ]),
                  ),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _Chip extends StatelessWidget {
  final IconData icon;
  final String label;
  const _Chip({required this.icon, required this.label});

  @override
  Widget build(BuildContext context) {
    return Row(
      mainAxisSize: MainAxisSize.min,
      children: [
        Icon(icon, size: 13, color: textSecondary),
        const SizedBox(width: 3),
        Text(label,
            style: GoogleFonts.nunito(fontSize: 12, color: textSecondary)),
      ],
    );
  }
}

// ── Segmented Toggle ───────────────────────────────────────────
class _SegmentedToggle extends StatelessWidget {
  final int selected;
  final List<String> labels;
  final ValueChanged<int> onChanged;
  const _SegmentedToggle(
      {required this.selected,
      required this.labels,
      required this.onChanged});

  @override
  Widget build(BuildContext context) {
    return Container(
      height: 44,
      decoration: BoxDecoration(
        color: borderColor,
        borderRadius: BorderRadius.circular(radiusFull),
      ),
      padding: const EdgeInsets.all(3),
      child: Row(
        children: List.generate(labels.length, (i) {
          final active = i == selected;
          return Expanded(
            child: GestureDetector(
              onTap: () => onChanged(i),
              child: AnimatedContainer(
                duration: const Duration(milliseconds: 200),
                curve: Curves.easeOutCubic,
                decoration: BoxDecoration(
                  color: active ? surfaceColor : Colors.transparent,
                  borderRadius: BorderRadius.circular(radiusFull),
                  boxShadow: active
                      ? [
                          BoxShadow(
                              color: Colors.black.withValues(alpha: 0.08),
                              blurRadius: 8,
                              offset: const Offset(0, 2))
                        ]
                      : [],
                ),
                child: Center(
                  child: Text(
                    labels[i],
                    style: GoogleFonts.nunito(
                      fontSize: 14,
                      fontWeight: FontWeight.w700,
                      color: active ? textPrimary : textSecondary,
                    ),
                  ),
                ),
              ),
            ),
          );
        }),
      ),
    );
  }
}

// ================================================================
// FIX #4: Invitation Dialog — 1 dialog cho tất cả lời mời
// ================================================================
class _InvitationDialog extends StatefulWidget {
  final List<dynamic> invitations;
  final Future<void> Function(int) onAccept;
  final Future<void> Function(int) onDecline;

  const _InvitationDialog({
    required this.invitations,
    required this.onAccept,
    required this.onDecline,
  });

  @override
  State<_InvitationDialog> createState() => _InvitationDialogState();
}

class _InvitationDialogState extends State<_InvitationDialog> {
  // Theo dõi các lời mời đang xử lý / đã xử lý
  final Set<int> _processed = {};
  final Set<int> _loading   = {};

  List<dynamic> get _pending => widget.invitations.where((inv) {
        final id = (inv['itineraryId'] ?? inv['ItineraryId']) as int;
        return !_processed.contains(id);
      }).toList();

  Future<void> _handle(int id, bool accept) async {
    setState(() => _loading.add(id));
    try {
      if (accept) {
        await widget.onAccept(id);
      } else {
        await widget.onDecline(id);
      }
      if (mounted) {
        setState(() {
          _loading.remove(id);
          _processed.add(id);
        });
        // Nếu đã xử lý hết → tự đóng dialog
        if (_pending.isEmpty) Navigator.pop(context);
      }
    } catch (e) {
      if (!mounted) return;
      setState(() => _loading.remove(id));
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(e.toString().replaceFirst('Exception: ', ''))),
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final pending = _pending;

    return Dialog(
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusXL)),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 400, maxHeight: 500),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            // Header
            Padding(
              padding: const EdgeInsets.fromLTRB(spaceL, spaceL, spaceL, spaceS),
              child: Row(
                children: [
                  Container(
                    padding: const EdgeInsets.all(spaceS),
                    decoration: BoxDecoration(
                      color: accentColor.withValues(alpha: 0.15),
                      borderRadius: BorderRadius.circular(radiusS),
                    ),
                    child: const Icon(Icons.notifications_active_rounded,
                        color: accentColor, size: 22),
                  ),
                  const SizedBox(width: spaceM),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text('Lời mời tham gia',
                            style: GoogleFonts.nunito(
                                fontWeight: FontWeight.w800, fontSize: 17)),
                        Text('${pending.length} lời mời đang chờ',
                            style: GoogleFonts.nunito(
                                color: textSecondary, fontSize: 13)),
                      ],
                    ),
                  ),
                ],
              ),
            ),
            const Divider(height: 1),

            // List lời mời
            Flexible(
              child: ListView.separated(
                shrinkWrap: true,
                padding: const EdgeInsets.symmetric(vertical: spaceS),
                itemCount: pending.length,
                separatorBuilder: (_, __) =>
                    const Divider(height: 1, indent: spaceL, endIndent: spaceL),
                itemBuilder: (_, i) {
                  final inv = pending[i];
                  final id = (inv['itineraryId'] ?? inv['ItineraryId']) as int;
                  final title = inv['itineraryTitle'] ?? 'Chuyến đi';
                  final inviter = inv['inviterName'] ?? 'Ai đó';
                  final isLoading = _loading.contains(id);

                  return Padding(
                    padding: const EdgeInsets.symmetric(
                        horizontal: spaceL, vertical: spaceS),
                    child: Row(
                      children: [
                        Container(
                          width: 44, height: 44,
                          decoration: BoxDecoration(
                            color: primaryColor.withValues(alpha: 0.1),
                            borderRadius: BorderRadius.circular(radiusM),
                          ),
                          child: const Icon(Icons.flight_takeoff_rounded,
                              color: primaryColor, size: 22),
                        ),
                        const SizedBox(width: spaceM),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(title,
                                  style: GoogleFonts.nunito(
                                      fontWeight: FontWeight.w700,
                                      fontSize: 14)),
                              Text('Mời bởi $inviter',
                                  style: GoogleFonts.nunito(
                                      fontSize: 12, color: textSecondary)),
                            ],
                          ),
                        ),
                        if (isLoading)
                          const SizedBox(
                            width: 24, height: 24,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          )
                        else
                          Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              // Từ chối
                              SizedBox(
                                width: 36, height: 36,
                                child: OutlinedButton(
                                  style: OutlinedButton.styleFrom(
                                    padding: EdgeInsets.zero,
                                    side: const BorderSide(
                                        color: borderColor, width: 1.5),
                                    shape: RoundedRectangleBorder(
                                        borderRadius: BorderRadius.circular(
                                            radiusS)),
                                    minimumSize: Size.zero,
                                  ),
                                  onPressed: () => _handle(id, false),
                                  child: const Icon(Icons.close_rounded,
                                      size: 16, color: textSecondary),
                                ),
                              ),
                              const SizedBox(width: spaceS),
                              // Đồng ý
                              SizedBox(
                                width: 36, height: 36,
                                child: ElevatedButton(
                                  style: ElevatedButton.styleFrom(
                                    padding: EdgeInsets.zero,
                                    backgroundColor: successColor,
                                    foregroundColor: Colors.white,
                                    minimumSize: Size.zero,
                                    elevation: 0,
                                    shape: RoundedRectangleBorder(
                                        borderRadius: BorderRadius.circular(
                                            radiusS)),
                                  ),
                                  onPressed: () => _handle(id, true),
                                  child: const Icon(Icons.check_rounded,
                                      size: 16),
                                ),
                              ),
                            ],
                          ),
                      ],
                    ),
                  );
                },
              ),
            ),

            const Divider(height: 1),
            Padding(
              padding: const EdgeInsets.symmetric(
                  horizontal: spaceL, vertical: spaceM),
              child: SizedBox(
                width: double.infinity,
                height: 44,
                child: TextButton(
                  onPressed: () => Navigator.pop(context),
                  child: Text('Để sau',
                      style: GoogleFonts.nunito(
                          fontWeight: FontWeight.w700, color: textSecondary)),
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}
