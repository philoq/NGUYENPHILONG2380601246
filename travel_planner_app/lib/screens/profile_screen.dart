import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'package:http/http.dart' as http;
import '../core/api_config.dart';
import '../core/constants.dart';
import '../services/auth_service.dart';
import '../services/secure_storage_service.dart';
import 'login_screen.dart';
import 'edit_profile_screen.dart';

/// ProfileScreen dùng được cho cả 2 trường hợp:
///   - userId == null  → Trang cá nhân của chính mình
///   - userId != null  → Trang của người khác (có Follow / Unfollow)
class ProfileScreen extends StatefulWidget {
  final int? userId;
  const ProfileScreen({Key? key, this.userId}) : super(key: key);
  @override
  State<ProfileScreen> createState() => _ProfileScreenState();
}

class _ProfileScreenState extends State<ProfileScreen>
    with SingleTickerProviderStateMixin {
  Map<String, dynamic>? _profileData;
  bool _isLoading   = true;
  bool _isFollowing = false;
  int  _currentUserId = 0;
  late TabController _tabCtrl;

  @override
  void initState() {
    super.initState();
    _tabCtrl = TabController(length: 2, vsync: this);
    _init();
  }

  @override
  void dispose() {
    _tabCtrl.dispose();
    super.dispose();
  }

  bool get _isMyProfile =>
      widget.userId == null || widget.userId == _currentUserId;

  Future<void> _init() async {
    _currentUserId = await SecureStorageService.getUserIdAsInt();
    await _fetchProfile();
  }

  Future<void> _fetchProfile() async {
    final targetId = widget.userId ?? _currentUserId;
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(
          Uri.parse('${ApiConfig.baseUrl}/Users/$targetId/profile'),
          headers: headers);
      if (res.statusCode == 200 && mounted) {
        final data = jsonDecode(res.body);
        setState(() {
          _profileData = data;
          _isFollowing = data['isFollowing'] ?? false;
          _isLoading   = false;
        });
      } else {
        if (mounted) setState(() => _isLoading = false);
      }
    } catch (e) {
      debugPrint('[ProfileScreen._fetchProfile] $e');
      if (mounted) setState(() => _isLoading = false);
    }
  }

  // ── Follow / Unfollow (Optimistic UI) ──────────────────────
  Future<void> _toggleFollow() async {
    final prev = _isFollowing;
    setState(() {
      _isFollowing = !prev;
      if (_isFollowing) {
        _profileData!['followerCount'] =
            ((_profileData!['followerCount'] ?? 0) as int) + 1;
      } else {
        _profileData!['followerCount'] =
            ((_profileData!['followerCount'] ?? 1) as int) - 1;
      }
    });

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Posts/${widget.userId}/toggle-follow'),
        headers: headers,
      );
      if (res.statusCode == 200 && mounted) {
        final data = jsonDecode(res.body);
        setState(() {
          _isFollowing = data['isFollowing'] ?? _isFollowing;
        });
      } else if (mounted) {
        // Rollback
        setState(() {
          _isFollowing = prev;
          _profileData!['followerCount'] =
              ((_profileData!['followerCount'] ?? 0) as int) + (prev ? 1 : -1);
        });
      }
    } catch (e) {
      debugPrint('[ProfileScreen._toggleFollow] $e');
      if (mounted) {
        setState(() {
          _isFollowing = prev;
          _profileData!['followerCount'] =
              ((_profileData!['followerCount'] ?? 0) as int) + (prev ? 1 : -1);
        });
      }
    }
  }

  // ── Đăng xuất ────────────────────────────────────────────────
  Future<void> _logout() async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (_) => AlertDialog(
        shape: RoundedRectangleBorder(
            borderRadius: BorderRadius.circular(radiusL)),
        title: Text('Đăng xuất',
            style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        content: const Text('Bạn có chắc muốn đăng xuất không?'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Huỷ'),
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(
                backgroundColor: dangerColor, foregroundColor: Colors.white),
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Đăng xuất'),
          ),
        ],
      ),
    );

    if (ok == true) {
      await AuthService().logout();
      if (!mounted) return;
      Navigator.pushAndRemoveUntil(
        context,
        MaterialPageRoute(builder: (_) => const LoginScreen()),
        (_) => false,
      );
    }
  }

  // ── Settings bottom sheet ────────────────────────────────────
  void _showSettings() {
    showModalBottomSheet(
      context: context,
      backgroundColor: Colors.transparent,
      builder: (_) => Container(
        decoration: const BoxDecoration(
          color: surfaceColor,
          borderRadius:
              BorderRadius.vertical(top: Radius.circular(radiusXL)),
        ),
        child: SafeArea(
          top: false,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Container(
                margin: const EdgeInsets.symmetric(vertical: spaceM),
                width: 40, height: 4,
                decoration: BoxDecoration(
                    color: borderColor,
                    borderRadius: BorderRadius.circular(radiusFull)),
              ),
              ListTile(
                leading: Container(
                  width: 40, height: 40,
                  decoration: BoxDecoration(
                      color: bgColor,
                      borderRadius: BorderRadius.circular(radiusS)),
                  child: const Icon(Icons.lock_outline_rounded,
                      color: textPrimary),
                ),
                title: Text('Đổi mật khẩu',
                    style: GoogleFonts.nunito(fontWeight: FontWeight.w700)),
                trailing: const Icon(Icons.chevron_right_rounded,
                    color: textSecondary),
                onTap: () {
                  Navigator.pop(context);
                  // TODO: mở màn hình đổi mật khẩu
                },
              ),
              ListTile(
                leading: Container(
                  width: 40, height: 40,
                  decoration: BoxDecoration(
                      color: dangerColor.withValues(alpha: 0.1),
                      borderRadius: BorderRadius.circular(radiusS)),
                  child: const Icon(Icons.logout_rounded, color: dangerColor),
                ),
                title: Text('Đăng xuất',
                    style: GoogleFonts.nunito(
                        fontWeight: FontWeight.w700, color: dangerColor)),
                onTap: () {
                  Navigator.pop(context);
                  _logout();
                },
              ),
              const SizedBox(height: spaceM),
            ],
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    if (_isLoading) {
      return const Scaffold(
          body: Center(child: CircularProgressIndicator()));
    }
    if (_profileData == null) {
      return Scaffold(
        appBar: AppBar(title: const Text('Trang cá nhân')),
        body: Center(
            child: Text('Không tải được dữ liệu',
                style: GoogleFonts.nunito(color: textSecondary))),
      );
    }

    final username = _profileData!['username'] ?? 'Người dùng';
    final posts    = (_profileData!['posts'] as List<dynamic>?) ?? [];

    return Scaffold(
      backgroundColor: bgColor,
      body: NestedScrollView(
        headerSliverBuilder: (_, __) => [
          _buildSliverHeader(username),
        ],
        body: TabBarView(
          controller: _tabCtrl,
          children: [
            _buildPostGrid(posts),
            _buildTripsTab(),
          ],
        ),
      ),
    );
  }

  // ── Sliver header: AppBar + Profile info + Tabs ──────────────
  Widget _buildSliverHeader(String username) {
    return SliverAppBar(
      expandedHeight: 0,
      floating: true,
      snap: true,
      backgroundColor: surfaceColor,
      foregroundColor: textPrimary,
      title: Text(username,
          style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
      actions: [
        if (_isMyProfile)
          IconButton(
            icon: const Icon(Icons.menu_rounded),
            onPressed: _showSettings,
          )
        else
          const SizedBox.shrink(),
        const SizedBox(width: spaceS),
      ],
      bottom: PreferredSize(
        preferredSize: const Size.fromHeight(260),
        child: _buildProfileInfo(),
      ),
    );
  }

  Widget _buildProfileInfo() {
    final username = _profileData!['username'] ?? 'U';
    final email    = _profileData!['email'] ?? '';
    final color    = avatarColorFor(username);

    return Container(
      color: surfaceColor,
      padding: const EdgeInsets.fromLTRB(spaceL, 0, spaceL, 0),
      child: Column(
        children: [
          Row(
            children: [
              // Avatar
              Container(
                width: 86, height: 86,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: color.withValues(alpha: 0.15),
                  border: Border.all(color: color.withValues(alpha: 0.4), width: 2.5),
                ),
                child: Center(
                  child: Text(
                    username[0].toUpperCase(),
                    style: GoogleFonts.nunito(
                      fontSize: 36,
                      fontWeight: FontWeight.w900,
                      color: color,
                    ),
                  ),
                ),
              ),
              const SizedBox(width: spaceL),
              // Stats
              Expanded(
                child: Row(
                  mainAxisAlignment: MainAxisAlignment.spaceEvenly,
                  children: [
                    _StatCol('Bài viết',
                        _profileData!['postCount'] ?? 0),
                    _StatCol('Theo dõi',
                        _profileData!['followerCount'] ?? 0),
                    _StatCol('Đang theo',
                        _profileData!['followingCount'] ?? 0),
                  ],
                ),
              ),
            ],
          ),
          const SizedBox(height: spaceM),
          // Name + bio
          Align(
            alignment: Alignment.centerLeft,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                // Hiển thị FullName nếu có, không thì hiện Username
                Text(
                  (_profileData!['fullName'] != null && _profileData!['fullName'].toString().isNotEmpty) 
                      ? _profileData!['fullName'] 
                      : username,
                  style: GoogleFonts.nunito(fontWeight: FontWeight.w800, fontSize: 16)
                ),
                
                if (email.isNotEmpty)
                  Text(email, style: GoogleFonts.nunito(color: textSecondary, fontSize: 13)),
                  
                const SizedBox(height: 4),
                
                // Hiển thị Bio
                Text(
                  (_profileData!['bio'] != null && _profileData!['bio'].toString().isNotEmpty)
                      ? _profileData!['bio']
                      : 'Chưa có tiểu sử',
                  style: GoogleFonts.nunito(fontSize: 14, fontStyle: FontStyle.italic),
                ),
              ],
            ),
          ),
          const SizedBox(height: spaceM),
          // CTA button
          SizedBox(
            width: double.infinity,
            height: 40,
            child: _isMyProfile
                ? OutlinedButton(
                    style: OutlinedButton.styleFrom(
                      side: const BorderSide(color: borderColor, width: 1.5),
                      foregroundColor: textPrimary,
                      minimumSize: Size.zero,
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusS)),
                    ),
                    onPressed: () async {
                      // 🌟 Gửi cả 3 biến qua trang Chỉnh sửa
                      final fullName = _profileData!['fullName'] ?? '';
                      final emailInfo = _profileData!['email'] ?? '';
                      final bioInfo = _profileData!['bio'] ?? '';
                      
                      final bool? isUpdated = await Navigator.push(
                        context,
                        MaterialPageRoute(
                          builder: (_) => EditProfileScreen(
                            currentFullName: fullName,
                            currentEmail: emailInfo,
                            currentBio: bioInfo,
                            currentUsername: _profileData!['username'] ?? '',
                            currentGender: _profileData!['gender'] ?? '',
                            currentAvatar: _profileData!['avatarUrl'] ?? '',
                          ),
                        ),
                      );
                      
                      // Cập nhật lại UI nếu có thay đổi
                      if (isUpdated == true) {
                        setState(() => _isLoading = true);
                        _fetchProfile();
                      }
                    },
                    child: Text('Chỉnh sửa trang cá nhân', style: GoogleFonts.nunito(fontWeight: FontWeight.w700)),
                  )
                : ElevatedButton(
                    style: ElevatedButton.styleFrom(
                      backgroundColor:
                          _isFollowing ? bgColor : primaryColor,
                      foregroundColor:
                          _isFollowing ? textPrimary : Colors.white,
                      elevation: 0,
                      minimumSize: Size.zero,
                      side: BorderSide(
                        color: _isFollowing ? borderColor : primaryColor,
                        width: 1.5,
                      ),
                      shape: RoundedRectangleBorder(
                          borderRadius: BorderRadius.circular(radiusS)),
                    ),
                    onPressed: _toggleFollow,
                    child: Text(
                      _isFollowing ? '✓ Đang theo dõi' : 'Theo dõi',
                      style: GoogleFonts.nunito(fontWeight: FontWeight.w700),
                    ),
                  ),
          ),
          const SizedBox(height: spaceM),
          // Tab bar
          TabBar(
            controller: _tabCtrl,
            indicatorColor: primaryColor,
            indicatorWeight: 2.5,
            labelColor: primaryColor,
            unselectedLabelColor: textSecondary,
            tabs: const [
              Tab(icon: Icon(Icons.grid_on_rounded, size: 22)),
              Tab(icon: Icon(Icons.map_outlined, size: 22)),
            ],
          ),
        ],
      ),
    );
  }

  // ── Tab 1: Post grid ──────────────────────────────────────────
  Widget _buildPostGrid(List<dynamic> posts) {
    if (posts.isEmpty) {
      return Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(Icons.photo_library_outlined,
                size: 56,
                color: textSecondary.withValues(alpha: 0.4)),
            const SizedBox(height: spaceM),
            Text('Chưa có bài đăng nào',
                style: GoogleFonts.nunito(
                    fontSize: 16,
                    fontWeight: FontWeight.w700,
                    color: textSecondary)),
          ],
        ),
      );
    }

    return GridView.builder(
      padding: const EdgeInsets.all(2),
      gridDelegate: const SliverGridDelegateWithFixedCrossAxisCount(
        crossAxisCount: 3,
        crossAxisSpacing: 2,
        mainAxisSpacing: 2,
      ),
      itemCount: posts.length,
      itemBuilder: (ctx, i) {
        final post = posts[i];
        final imgUrl = post['imageUrl'] ?? '';
        return Stack(
          fit: StackFit.expand,
          children: [
            imgUrl.isNotEmpty
                ? Image.network(
                    '${ApiConfig.baseUrl}$imgUrl',
                    fit: BoxFit.cover,
                    errorBuilder: (_, __, ___) => Container(
                          color: bgColor,
                          child: const Icon(Icons.broken_image_outlined,
                              color: textSecondary),
                        ))
                : Container(
                    color: bgColor,
                    child: Center(
                      child: Text(
                        (post['content'] ?? '').toString().length > 40
                            ? '${(post['content'] ?? '').toString().substring(0, 40)}...'
                            : (post['content'] ?? ''),
                        style: GoogleFonts.nunito(
                            fontSize: 11, color: textSecondary),
                        textAlign: TextAlign.center,
                      ),
                    ),
                  ),
          ],
        );
      },
    );
  }

  // ── Tab 2: Trips ──────────────────────────────────────────────
  Widget _buildTripsTab() {
    return Center(
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Icon(Icons.map_outlined, size: 56,
              color: textSecondary.withValues(alpha: 0.4)),
          const SizedBox(height: spaceM),
          Text('Chưa có chuyến đi nổi bật',
              style: GoogleFonts.nunito(
                  fontSize: 16,
                  fontWeight: FontWeight.w700,
                  color: textSecondary)),
        ],
      ),
    );
  }
}

// ── Stat column widget ─────────────────────────────────────────
class _StatCol extends StatelessWidget {
  final String label;
  final int count;
  const _StatCol(this.label, this.count);

  @override
  Widget build(BuildContext context) {
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Text(
          count.toString(),
          style: GoogleFonts.nunito(
              fontSize: 20, fontWeight: FontWeight.w900, color: textPrimary),
        ),
        const SizedBox(height: 2),
        Text(label,
            style: GoogleFonts.nunito(fontSize: 12, color: textSecondary)),
      ],
    );
  }
}