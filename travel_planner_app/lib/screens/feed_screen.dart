import 'dart:convert';
import 'package:flutter/gestures.dart';
import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';
import 'package:http/http.dart' as http;
import 'package:signalr_netcore/signalr_client.dart';
import '../core/api_config.dart';
import '../core/realtime.dart';
import '../core/constants.dart';
import '../services/secure_storage_service.dart';
import 'create_post_screen.dart';
import 'profile_screen.dart';

class FeedScreen extends StatefulWidget {
  const FeedScreen({Key? key}) : super(key: key);
  @override
  State<FeedScreen> createState() => _FeedScreenState();
}

class _FeedScreenState extends State<FeedScreen> {
  List<dynamic> _posts = [];
  bool _isLoading = true;
  int _currentUserId = 0;
  int _page = 1;
  bool _hasMore = true;
  final ScrollController _scrollController = ScrollController();

  @override
  void initState() {
    super.initState();
    _init();
    _scrollController.addListener(() {
      if (_scrollController.position.pixels >= _scrollController.position.maxScrollExtent - 200) {
        _fetchFeed(loadMore: true);
      }
    });
  }

  Future<void> _init() async {
    _currentUserId = await SecureStorageService.getUserIdAsInt();
    await _fetchFeed();
  }

  Future<void> _fetchFeed({bool loadMore = false}) async {
    if (_isLoading && loadMore) return;
    if (!loadMore) {
      _page = 1;
      _hasMore = true;
      setState(() => _isLoading = true);
    }
    if (!_hasMore) return;

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(
          Uri.parse('${ApiConfig.baseUrl}/Posts/feed?page=$_page&pageSize=10'), headers: headers);
      if (res.statusCode == 200 && mounted) {
        final List<dynamic> newPosts = jsonDecode(res.body);
        setState(() {
          if (loadMore) {
            _posts.addAll(newPosts);
          } else {
            _posts = newPosts;
          }
          if (newPosts.length < 10) _hasMore = false;
          _page++;
          _isLoading = false;
        });
      } else {
        if (mounted) setState(() => _isLoading = false);
      }
    } catch (e) {
      debugPrint('[FeedScreen._fetchFeed] $e');
      if (mounted) setState(() => _isLoading = false);
    }
  }

  // ── Like (Optimistic UI) ─────────────────────────────────────
  Future<void> _toggleLike(dynamic postId, int index) async {
    final wasLiked = _posts[index]['isLikedByMe'] ?? false;
    setState(() {
      _posts[index]['isLikedByMe'] = !wasLiked;
      _posts[index]['likeCount']   =
          ((_posts[index]['likeCount'] ?? 0) as int) + (wasLiked ? -1 : 1);
    });

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
          Uri.parse('${ApiConfig.baseUrl}/Posts/$postId/like'),
          headers: headers);
      if (res.statusCode != 200 && mounted) {
        // Rollback
        setState(() {
          _posts[index]['isLikedByMe'] = wasLiked;
          _posts[index]['likeCount']   =
              ((_posts[index]['likeCount'] ?? 0) as int) + (wasLiked ? 1 : -1);
        });
      }
    } catch (e) {
      debugPrint('[FeedScreen._toggleLike] $e');
    }
  }

  // ── Xoá bài ─────────────────────────────────────────────────
  Future<void> _deletePost(dynamic postId) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (_) => AlertDialog(
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusL)),
        title: Text('Xoá bài viết', style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        content: const Text('Bài viết sẽ bị xoá vĩnh viễn. Bạn có chắc không?'),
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
      final res = await http.delete(
          Uri.parse('${ApiConfig.baseUrl}/Posts/$postId'), headers: headers);
      if ((res.statusCode == 200 || res.statusCode == 204) && mounted) {
        setState(() => _posts.removeWhere(
            (p) => (p['postId'] ?? p['PostId']).toString() == postId.toString()));
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(
            content: Text('Đã xoá bài viết')));
      }
    } catch (e) {
      debugPrint('[FeedScreen._deletePost] $e');
    }
  }

  // ── Sửa bài ─────────────────────────────────────────────────
  void _showEditDialog(Map<String, dynamic> post) {
    final ctrl = TextEditingController(text: post['content'] ?? '');
    showDialog(
      context: context,
      builder: (_) => AlertDialog(
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusL)),
        title: Text('Chỉnh sửa bài viết',
            style: GoogleFonts.nunito(fontWeight: FontWeight.w800)),
        content: TextField(
          controller: ctrl,
          maxLines: 5,
          decoration: const InputDecoration(
            hintText: 'Nội dung bài viết...',
            border: OutlineInputBorder(),
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context),
            child: const Text('Huỷ'),
          ),
          ElevatedButton(
            onPressed: () async {
              Navigator.pop(context);
              try {
                final headers = await ApiConfig.getHeaders();
                await http.put(
                  Uri.parse('${ApiConfig.baseUrl}/Posts/${post['postId'] ?? post['PostId']}'),
                  headers: headers,
                  body: jsonEncode({'Content': ctrl.text}),
                );
                _fetchFeed();
              } catch (e) {
                debugPrint('[FeedScreen._showEditDialog] $e');
              }
            },
            child: const Text('Lưu'),
          ),
        ],
      ),
    );
  }

  // ── Clone lịch trình ─────────────────────────────────────────
  Future<void> _cloneItinerary(dynamic itineraryId) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/$itineraryId/clone'),
        headers: headers,
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(
        content: Text(res.statusCode == 200 || res.statusCode == 201
            ? '✅ Đã lưu vào chuyến đi của bạn!'
            : 'Lỗi khi lưu chuyến đi'),
        backgroundColor:
            res.statusCode == 200 || res.statusCode == 201 ? successColor : dangerColor,
      ));
    } catch (e) {
      debugPrint('[FeedScreen._cloneItinerary] $e');
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: bgColor,
      appBar: _buildAppBar(),
      body: _isLoading
          ? const Center(child: CircularProgressIndicator())
          : _posts.isEmpty
              ? _buildEmpty()
              : RefreshIndicator(
                  onRefresh: () => _fetchFeed(loadMore: false),
                  color: primaryColor,
                  child: ListView.builder(
                    controller: _scrollController,
                    padding: const EdgeInsets.only(top: spaceS),
                    itemCount: _posts.length + (_hasMore ? 1 : 0),
                    itemBuilder: (ctx, i) {
                      if (i == _posts.length) {
                        return const Padding(
                          padding: EdgeInsets.symmetric(vertical: 20),
                          child: Center(child: CircularProgressIndicator()),
                        );
                      }
                      return _PostCard(
                        post: _posts[i],
                        currentUserId: _currentUserId,
                        onLike: () => _toggleLike(
                            _posts[i]['postId'] ?? _posts[i]['PostId'], i),
                        onDelete: () =>
                            _deletePost(_posts[i]['postId'] ?? _posts[i]['PostId']),
                        onEdit: () => _showEditDialog(_posts[i]),
                        onClone: (id) => _cloneItinerary(id),
                        onRefeed: () => _fetchFeed(loadMore: false),
                      );
                    },
                  ),
                ),
    );
  }

  AppBar _buildAppBar() {
    return AppBar(
      titleSpacing: spaceM,
      title: Row(
        children: [
          Container(
            width: 32, height: 32,
            decoration: BoxDecoration(
              color: primaryColor,
              borderRadius: BorderRadius.circular(8),
            ),
            child: const Icon(Icons.train_rounded, color: Colors.white, size: 18),
          ),
          const SizedBox(width: spaceS),
          Text(
            'Travel Planner',
            style: GoogleFonts.nunito(
              fontWeight: FontWeight.w900,
              fontSize: 20,
              color: textPrimary,
            ),
          ),
        ],
      ),
      actions: [
        IconButton(
          icon: const Icon(Icons.add_box_outlined),
          tooltip: 'Đăng bài',
          onPressed: () async {
            final result = await Navigator.push(
              context,
              MaterialPageRoute(builder: (_) => const CreatePostScreen()),
            );
            if (result == true) _fetchFeed();
          },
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
          Icon(Icons.explore_outlined, size: 72, color: textSecondary.withValues(alpha: 0.4)),
          const SizedBox(height: spaceM),
          Text('Chưa có bài viết nào',
              style: GoogleFonts.nunito(
                  fontSize: 18, fontWeight: FontWeight.w700, color: textSecondary)),
          const SizedBox(height: spaceS),
          Text('Hãy là người đầu tiên chia sẻ!',
              style: GoogleFonts.nunito(color: textSecondary)),
        ],
      ),
    );
  }
}

// ================================================================
// WIDGET: PostCard
// ================================================================
class _PostCard extends StatelessWidget {
  final Map<String, dynamic> post;
  final int currentUserId;
  final VoidCallback onLike;
  final VoidCallback onDelete;
  final VoidCallback onEdit;
  final void Function(dynamic) onClone;
  final VoidCallback onRefeed;

  const _PostCard({
    required this.post,
    required this.currentUserId,
    required this.onLike,
    required this.onDelete,
    required this.onEdit,
    required this.onClone,
    required this.onRefeed,
  });

  String get _authorId =>
      (post['authorId'] ?? post['userId'] ?? post['UserId'] ?? 0).toString();
  bool get _isMyPost => _authorId == currentUserId.toString();
  bool get _isLiked  => post['isLikedByMe'] ?? false;

  @override
  Widget build(BuildContext context) {
    return Container(
      margin: const EdgeInsets.symmetric(horizontal: spaceM, vertical: spaceS),
      decoration: BoxDecoration(
        color: surfaceColor,
        borderRadius: BorderRadius.circular(radiusL),
        boxShadow: cardShadow,
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // ── Header ────────────────────────────────────────────
          Padding(
            padding: const EdgeInsets.fromLTRB(spaceM, spaceM, spaceS, 0),
            child: Row(
              children: [
                // Avatar + name → đi đến profile
                Expanded(
                  child: InkWell(
                    borderRadius: BorderRadius.circular(radiusL),
                    onTap: _isMyPost
                        ? null
                        : () => Navigator.push(
                              context,
                              MaterialPageRoute(
                                builder: (_) => ProfileScreen(
                                  userId: int.tryParse(_authorId)),
                              ),
                            ).then((_) => onRefeed()),
                    child: Row(
                      children: [
                        _Avatar(name: post['authorName'] ?? 'U'),
                        const SizedBox(width: 10),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                post['authorName'] ?? 'Người dùng',
                                style: GoogleFonts.nunito(
                                    fontWeight: FontWeight.w700, fontSize: 15),
                              ),
                              if (post['locationName'] != null)
                                Text(
                                  'đang ở ${post['locationName']}',
                                  style: GoogleFonts.nunito(
                                      fontSize: 13, color: primaryColor, fontWeight: FontWeight.w600),
                                ),
                              Text(
                                _formatDate(post['createdAt']),
                                style: GoogleFonts.nunito(
                                    fontSize: 12, color: textSecondary),
                              ),
                            ],
                          ),
                        ),
                      ],
                    ),
                  ),
                ),

                // Follow button (nếu không phải bài của mình)
                if (!_isMyPost)
                  Padding(
                    padding: const EdgeInsets.only(right: spaceS),
                    child: _FollowButton(
                        targetUserId: int.tryParse(_authorId) ?? 0),
                  ),

                // More menu
                _MoreMenu(
                  isMyPost: _isMyPost,
                  onEdit: onEdit,
                  onDelete: onDelete,
                ),
              ],
            ),
          ),

          // ── Content ────────────────────────────────────────────
          if ((post['content'] ?? '').toString().isNotEmpty)
            Padding(
              padding: const EdgeInsets.fromLTRB(spaceM, spaceM, spaceM, 0),
              child: MentionText(
                content: post['content'],
                fontSize: 15,
              ),
            ),

          // ── Image ──────────────────────────────────────────────
          if (post['images'] != null && (post['images'] as List).isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: spaceM),
              child: _buildImageGrid(post['images'] as List),
            )
          else if ((post['imageUrl'] ?? '').toString().isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: spaceM),
              child: ClipRRect(
                borderRadius: const BorderRadius.only(
                  bottomLeft: Radius.circular(0),
                  bottomRight: Radius.circular(0),
                ),
                child: Image.network(
                  '${ApiConfig.baseUrl}${post['imageUrl']}',
                  width: double.infinity,
                  fit: BoxFit.cover,
                  errorBuilder: (_, __, ___) => const SizedBox.shrink(),
                ),
              ),
            ),

          // ── Itinerary card ─────────────────────────────────────
          if (post['itinerarySnapshot'] != null)
            Padding(
              padding: const EdgeInsets.fromLTRB(spaceM, spaceM, spaceM, 0),
              child: _ItinerarySnapshotCard(
                itinerary: post['itinerarySnapshot'],
                isMyPost: _isMyPost,
                onClone: onClone,
              ),
            ),

          // ── Deleted itinerary notice ───────────────────────────
          if (post['isItineraryDeleted'] == true)
            Padding(
              padding: const EdgeInsets.fromLTRB(spaceM, spaceM, spaceM, 0),
              child: Container(
                padding: const EdgeInsets.all(spaceM),
                decoration: BoxDecoration(
                  color: bgColor,
                  borderRadius: BorderRadius.circular(radiusM),
                  border: Border.all(color: borderColor),
                ),
                child: Row(
                  children: [
                    const Icon(Icons.link_off_rounded,
                        color: textSecondary, size: 18),
                    const SizedBox(width: spaceS),
                    Expanded(
                      child: Text(
                        'Chuyến đi đính kèm đã bị xoá',
                        style: GoogleFonts.nunito(
                            color: textSecondary,
                            fontStyle: FontStyle.italic,
                            fontSize: 13),
                      ),
                    ),
                  ],
                ),
              ),
            ),

          // ── Action buttons ─────────────────────────────────────
          Padding(
            padding: const EdgeInsets.fromLTRB(spaceS, spaceS, spaceS, spaceS),
            child: Row(
              children: [
                _ActionButton(
                  icon: _isLiked
                      ? Icons.favorite_rounded
                      : Icons.favorite_outline_rounded,
                  label: '${post['likeCount'] ?? 0}',
                  color: _isLiked ? dangerColor : textSecondary,
                  onTap: onLike,
                ),
                const SizedBox(width: spaceS),
                _ActionButton(
                  icon: Icons.chat_bubble_outline_rounded,
                  label: '${post['commentCount'] ?? 0}',
                  color: textSecondary,
                  onTap: () => _showCommentSheet(context),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildImageGrid(List<dynamic> images) {
    if (images.isEmpty) return const SizedBox.shrink();
    if (images.length == 1) {
      return Image.network(
        '${ApiConfig.baseUrl}${images[0]}',
        width: double.infinity,
        fit: BoxFit.cover,
        errorBuilder: (_, __, ___) => const SizedBox.shrink(),
      );
    }
    
    int crossAxisCount = (images.length == 2 || images.length == 4) ? 2 : 3;
    final displayImages = images.take(6).toList();
    final extraCount = images.length - 6;

    return GridView.builder(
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
            Image.network(
              '${ApiConfig.baseUrl}${displayImages[index]}',
              fit: BoxFit.cover,
              errorBuilder: (_, __, ___) => const SizedBox.shrink(),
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
          ],
        );
      },
    );
  }

  void _showCommentSheet(BuildContext context) {
    showModalBottomSheet(
      context: context,
      isScrollControlled: true,
      backgroundColor: Colors.transparent,
      builder: (_) => _CommentSheet(
        postId: post['postId'] ?? post['PostId'],
        currentUserId: currentUserId,
      ),
    );
  }

  String _formatDate(dynamic raw) {
    if (raw == null) return '';
    try {
      final dt = DateTime.parse(raw.toString());
      final now = DateTime.now();
      final diff = now.difference(dt);
      if (diff.inMinutes < 1)  return 'Vừa xong';
      if (diff.inMinutes < 60) return '${diff.inMinutes} phút trước';
      if (diff.inHours < 24)   return '${diff.inHours} giờ trước';
      if (diff.inDays < 7)     return '${diff.inDays} ngày trước';
      return '${dt.day}/${dt.month}/${dt.year}';
    } catch (_) {
      return raw.toString().length >= 10 ? raw.toString().substring(0, 10) : '';
    }
  }
}

// ── Avatar ─────────────────────────────────────────────────────
class _Avatar extends StatelessWidget {
  final String name;
  final double radius;
  const _Avatar({required this.name, this.radius = 20});

  @override
  Widget build(BuildContext context) {
    final color = avatarColorFor(name);
    return CircleAvatar(
      radius: radius,
      backgroundColor: color.withValues(alpha: 0.18),
      child: Text(
        name.isEmpty ? 'U' : name[0].toUpperCase(),
        style: GoogleFonts.nunito(
          fontSize: radius * 0.9,
          fontWeight: FontWeight.w800,
          color: color,
        ),
      ),
    );
  }
}

// ── Action Button (Like / Comment) ─────────────────────────────
class _ActionButton extends StatelessWidget {
  final IconData icon;
  final String label;
  final Color color;
  final VoidCallback onTap;
  const _ActionButton({
    required this.icon, required this.label,
    required this.color, required this.onTap,
  });

  @override
  Widget build(BuildContext context) {
    return InkWell(
      borderRadius: BorderRadius.circular(radiusFull),
      onTap: onTap,
      child: Padding(
        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
        child: Row(
          children: [
            Icon(icon, size: 20, color: color),
            const SizedBox(width: 4),
            Text(
              label,
              style: GoogleFonts.nunito(
                  fontSize: 13, fontWeight: FontWeight.w600, color: textSecondary),
            ),
          ],
        ),
      ),
    );
  }
}

// ── More Menu ──────────────────────────────────────────────────
class _MoreMenu extends StatelessWidget {
  final bool isMyPost;
  final VoidCallback onEdit;
  final VoidCallback onDelete;
  const _MoreMenu({required this.isMyPost, required this.onEdit, required this.onDelete});

  @override
  Widget build(BuildContext context) {
    return PopupMenuButton<String>(
      icon: const Icon(Icons.more_horiz_rounded, color: textSecondary),
      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusM)),
      onSelected: (v) {
        if (v == 'edit')   onEdit();
        if (v == 'delete') onDelete();
        if (v == 'report') {
          ScaffoldMessenger.of(context).showSnackBar(
            const SnackBar(content: Text('Đã gửi báo cáo!')),
          );
        }
      },
      itemBuilder: (_) => isMyPost
          ? [
              PopupMenuItem(
                value: 'edit',
                child: Row(children: [
                  const Icon(Icons.edit_outlined, size: 18, color: primaryColor),
                  const SizedBox(width: 10),
                  Text('Chỉnh sửa', style: GoogleFonts.nunito(fontWeight: FontWeight.w600)),
                ]),
              ),
              PopupMenuItem(
                value: 'delete',
                child: Row(children: [
                  const Icon(Icons.delete_outline_rounded, size: 18, color: dangerColor),
                  const SizedBox(width: 10),
                  Text('Xoá bài', style: GoogleFonts.nunito(
                      fontWeight: FontWeight.w600, color: dangerColor)),
                ]),
              ),
            ]
          : [
              PopupMenuItem(
                value: 'report',
                child: Row(children: [
                  const Icon(Icons.flag_outlined, size: 18, color: accentColor),
                  const SizedBox(width: 10),
                  Text('Báo cáo', style: GoogleFonts.nunito(fontWeight: FontWeight.w600)),
                ]),
              ),
            ],
    );
  }
}

// ── Itinerary Snapshot Card ────────────────────────────────────
class _ItinerarySnapshotCard extends StatelessWidget {
  final Map<String, dynamic> itinerary;
  final bool isMyPost;
  final void Function(dynamic) onClone;
  const _ItinerarySnapshotCard({
    required this.itinerary, required this.isMyPost, required this.onClone,
  });

  @override
  Widget build(BuildContext context) {
    final title = itinerary['title'] ?? itinerary['Title'] ?? 'Chuyến đi';
    final days  = itinerary['totalDays'] ?? 0;
    final id    = itinerary['itineraryId'] ?? itinerary['ItineraryId'];

    return Container(
      padding: const EdgeInsets.all(spaceM),
      decoration: BoxDecoration(
        gradient: LinearGradient(
          colors: [primaryColor.withValues(alpha: 0.07), primaryLightColor],
          begin: Alignment.topLeft,
          end: Alignment.bottomRight,
        ),
        borderRadius: BorderRadius.circular(radiusM),
        border: Border.all(color: primaryColor.withValues(alpha: 0.2)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              const Icon(Icons.flight_takeoff_rounded, size: 16, color: primaryColor),
              const SizedBox(width: spaceS),
              Text(
                'Lịch trình đính kèm',
                style: GoogleFonts.nunito(
                    fontSize: 12, fontWeight: FontWeight.w700, color: primaryColor),
              ),
            ],
          ),
          const SizedBox(height: spaceS),
          Text(
            title,
            style: GoogleFonts.nunito(
                fontWeight: FontWeight.w800, fontSize: 15, color: textPrimary),
          ),
          if (days > 0) ...[
            const SizedBox(height: 2),
            Text('$days ngày',
                style: GoogleFonts.nunito(fontSize: 13, color: textSecondary)),
          ],
          if (!isMyPost) ...[
            const SizedBox(height: spaceM),
            SizedBox(
              width: double.infinity,
              height: 38,
              child: ElevatedButton.icon(
                style: ElevatedButton.styleFrom(
                  backgroundColor: primaryColor,
                  foregroundColor: Colors.white,
                  elevation: 0,
                  minimumSize: Size.zero,
                  shape: RoundedRectangleBorder(
                      borderRadius: BorderRadius.circular(radiusS)),
                ),
                icon: const Icon(Icons.bookmark_add_outlined, size: 16),
                label: Text('Lưu lịch trình',
                    style: GoogleFonts.nunito(fontWeight: FontWeight.w700, fontSize: 13)),
                onPressed: () => onClone(id),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

// ── Follow Button ──────────────────────────────────────────────
class _FollowButton extends StatefulWidget {
  final int targetUserId;
  const _FollowButton({required this.targetUserId});
  @override
  State<_FollowButton> createState() => _FollowButtonState();
}

class _FollowButtonState extends State<_FollowButton> {
  bool _isFollowing = false;
  bool _isLoading   = false;

  Future<void> _toggle() async {
    if (_isLoading) return;
    setState(() {
      _isLoading   = true;
      _isFollowing = !_isFollowing; // optimistic
    });

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Posts/${widget.targetUserId}/toggle-follow'),
        headers: headers,
      );
      if (res.statusCode == 200 && mounted) {
        final data = jsonDecode(res.body);
        setState(() => _isFollowing = data['isFollowing'] ?? _isFollowing);
      } else if (mounted) {
        setState(() => _isFollowing = !_isFollowing); // rollback
      }
    } catch (e) {
      debugPrint('[FollowButton] $e');
      if (mounted) setState(() => _isFollowing = !_isFollowing);
    } finally {
      if (mounted) setState(() => _isLoading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return AnimatedContainer(
      duration: const Duration(milliseconds: 200),
      child: OutlinedButton(
        onPressed: _isLoading ? null : _toggle,
        style: OutlinedButton.styleFrom(
          foregroundColor: _isFollowing ? textSecondary : primaryColor,
          side: BorderSide(
            color: _isFollowing ? borderColor : primaryColor,
            width: 1.5,
          ),
          minimumSize: Size.zero,
          padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 6),
          shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(radiusFull)),
          tapTargetSize: MaterialTapTargetSize.shrinkWrap,
        ),
        child: _isLoading
            ? const SizedBox(
                width: 14, height: 14,
                child: CircularProgressIndicator(strokeWidth: 2))
            : Text(
                _isFollowing ? 'Đang theo dõi' : 'Theo dõi',
                style: GoogleFonts.nunito(
                    fontSize: 12, fontWeight: FontWeight.w700),
              ),
      ),
    );
  }
}

// ================================================================
// WIDGET: Comment Bottom Sheet
// ================================================================
class _CommentSheet extends StatefulWidget {
  final dynamic postId;
  final int currentUserId;
  const _CommentSheet({required this.postId, required this.currentUserId});
  @override
  State<_CommentSheet> createState() => _CommentSheetState();
}

class _CommentSheetState extends State<_CommentSheet> {
  final _ctrl = TextEditingController();
  List<dynamic> _comments = [];
  bool _isLoading = true;
  bool _isSending = false;
  int _page = 1;
  bool _hasMore = true;
  bool _isLoadingMore = false;
  Map<String, dynamic>? _replyTo;
  String? _editingId;
  String _editContent = '';
  HubConnection? _hubConnection;

  @override
  void initState() {
    super.initState();
    _fetchComments();
    _initSignalR();
  }

  @override
  void dispose() {
    _hubConnection?.invoke('LeavePostGroup', args: [widget.postId.toString()]);
    _hubConnection?.stop();
    _ctrl.dispose();
    super.dispose();
  }

  Future<void> _initSignalR() async {
    final serverUrl = '${ApiConfig.baseUrl.replaceAll('/api', '')}/postHub';
    _hubConnection = authenticatedHub(serverUrl, 'JoinPostGroup', widget.postId.toString());

    _hubConnection?.on('ReceiveNewComment', (arguments) {
      if (!mounted || arguments == null || arguments.isEmpty) return;
      final dynamic newCmt = arguments[0];
      if (newCmt == null) return;
      setState(() {
        if (!_comments.any((c) => c['commentId'] == newCmt['commentId'] || c['CommentId'] == newCmt['commentId'])) {
          _comments.add(newCmt);
        }
      });
    });

    _hubConnection?.on('ReceiveCommentLikeUpdate', (arguments) {
      if (!mounted || arguments == null || arguments.isEmpty) return;
      final dynamic update = arguments[0];
      if (update == null) return;
      final commentId = update['commentId'];
      final likeCount = update['likeCount'];
      setState(() {
        for (var c in _comments) {
          if (c['commentId'] == commentId || c['CommentId'] == commentId) {
            c['likeCount'] = likeCount;
          }
        }
      });
    });

    try {
      await _hubConnection?.start();
      await _hubConnection?.invoke('JoinPostGroup', args: [widget.postId.toString()]);
    } catch (e) {
      debugPrint('[CommentSheet SignalR] $e');
    }
  }

  Future<void> _fetchComments({bool loadMore = false}) async {
    if (_isLoadingMore) return;
    if (loadMore) {
      if (!_hasMore) return;
      setState(() => _isLoadingMore = true);
    } else {
      _page = 1;
      _hasMore = true;
      if (mounted) setState(() => _isLoading = true);
    }

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.get(
          Uri.parse('${ApiConfig.baseUrl}/Posts/${widget.postId}/comments?page=$_page&pageSize=10'),
          headers: headers);
      if (res.statusCode == 200 && mounted) {
        final List<dynamic> data = jsonDecode(res.body);
        setState(() {
          if (loadMore) {
            final newMap = { for (var c in _comments) (c['commentId'] ?? c['CommentId']).toString(): c };
            for (var d in data) {
              newMap[(d['commentId'] ?? d['CommentId']).toString()] = d;
            }
            _comments = newMap.values.toList();
          } else {
            _comments = data;
          }
          if (data.length < 10) _hasMore = false;
          _page++;
          _isLoading = false;
          _isLoadingMore = false;
        });
      } else {
        if (mounted) setState(() { _isLoading = false; _isLoadingMore = false; });
      }
    } catch (e) {
      debugPrint('[CommentSheet._fetchComments] $e');
      if (mounted) setState(() { _isLoading = false; _isLoadingMore = false; });
    }
  }

  Future<void> _sendComment() async {
    final text = _ctrl.text.trim();
    if (text.isEmpty) return;
    setState(() => _isSending = true);
    try {
      final headers = await ApiConfig.getHeaders();
      
      if (_editingId != null) {
        final body = <String, dynamic>{'Content': text};
        final res = await http.put(
          Uri.parse('${ApiConfig.baseUrl}/Posts/comments/$_editingId'),
          headers: headers,
          body: jsonEncode(body),
        );
        if (res.statusCode == 200 || res.statusCode == 204) {
          setState(() {
            for (var c in _comments) {
              if (c['commentId'].toString() == _editingId || c['CommentId'].toString() == _editingId) {
                c['content'] = text;
                c['Content'] = text;
              }
            }
            _editingId = null;
            _editContent = '';
          });
          _ctrl.clear();
        }
      } else {
        final body = <String, dynamic>{'Content': text};
        if (_replyTo != null) {
          body['ParentCommentId'] = _replyTo!['commentId'] ?? _replyTo!['CommentId'];
        }
        final res = await http.post(
          Uri.parse('${ApiConfig.baseUrl}/Posts/${widget.postId}/comments'),
          headers: headers,
          body: jsonEncode(body),
        );
        if (res.statusCode == 200 || res.statusCode == 201) {
          final newCmt = jsonDecode(res.body);
          setState(() {
            if (!_comments.any((c) => c['commentId'] == newCmt['commentId'] || c['CommentId'] == newCmt['commentId'])) {
              _comments.add(newCmt);
            }
            _replyTo = null;
          });
          _ctrl.clear();
        }
      }
    } catch (e) {
      debugPrint('[CommentSheet._sendComment] $e');
    } finally {
      if (mounted) setState(() => _isSending = false);
    }
  }

  Future<void> _deleteComment(dynamic commentId) async {
    try {
      final headers = await ApiConfig.getHeaders();
      await http.delete(
          Uri.parse('${ApiConfig.baseUrl}/Posts/comments/$commentId'),
          headers: headers);
      setState(() {
        _comments.removeWhere((c) => c['commentId'] == commentId || c['CommentId'] == commentId || c['parentCommentId'] == commentId || c['ParentCommentId'] == commentId);
      });
    } catch (e) {
      debugPrint('[CommentSheet._deleteComment] $e');
    }
  }

  Future<void> _toggleLike(dynamic commentId) async {
    final idx = _comments.indexWhere((c) => c['commentId'] == commentId || c['CommentId'] == commentId);
    if (idx == -1) return;
    
    final wasLiked = _comments[idx]['isLikedByMe'] ?? false;
    setState(() {
      _comments[idx]['isLikedByMe'] = !wasLiked;
      _comments[idx]['likeCount'] = (_comments[idx]['likeCount'] ?? 0) + (wasLiked ? -1 : 1);
    });

    try {
      final headers = await ApiConfig.getHeaders();
      final res = await http.post(
          Uri.parse('${ApiConfig.baseUrl}/Posts/comments/$commentId/like'),
          headers: headers);
      if (res.statusCode != 200) {
        setState(() {
          _comments[idx]['isLikedByMe'] = wasLiked;
          _comments[idx]['likeCount'] = (_comments[idx]['likeCount'] ?? 0) + (wasLiked ? 1 : -1);
        });
      }
    } catch (e) {
      debugPrint('[CommentSheet._toggleLike] $e');
    }
  }

  @override
  Widget build(BuildContext context) {
    final rootComments = _comments.where((c) => c['parentCommentId'] == null && c['ParentCommentId'] == null).toList();

    return DraggableScrollableSheet(
      initialChildSize: 0.65,
      minChildSize: 0.4,
      maxChildSize: 0.95,
      builder: (_, scrollCtrl) => Container(
        decoration: const BoxDecoration(
          color: surfaceColor,
          borderRadius: BorderRadius.vertical(top: Radius.circular(radiusXL)),
        ),
        child: Column(
          children: [
            // Handle
            Container(
              margin: const EdgeInsets.only(top: spaceM),
              width: 40, height: 4,
              decoration: BoxDecoration(
                color: borderColor,
                borderRadius: BorderRadius.circular(radiusFull),
              ),
            ),
            Padding(
              padding: const EdgeInsets.all(spaceM),
              child: Text(
                'Bình luận',
                style: GoogleFonts.nunito(
                    fontSize: 17, fontWeight: FontWeight.w800),
              ),
            ),
            const Divider(height: 1),
            Expanded(
              child: _isLoading
                  ? const Center(child: CircularProgressIndicator())
                  : rootComments.isEmpty
                      ? Center(
                          child: Text('Chưa có bình luận nào',
                              style: GoogleFonts.nunito(color: textSecondary)))
                      : NotificationListener<ScrollNotification>(
                          onNotification: (ScrollNotification scrollInfo) {
                            if (scrollInfo.metrics.pixels >= scrollInfo.metrics.maxScrollExtent - 200) {
                              _fetchComments(loadMore: true);
                            }
                            return false;
                          },
                          child: ListView.builder(
                            controller: scrollCtrl,
                            padding: const EdgeInsets.symmetric(vertical: spaceS),
                            itemCount: rootComments.length + (_hasMore ? 1 : 0),
                            itemBuilder: (_, i) {
                              if (i == rootComments.length) {
                                return const Center(child: Padding(padding: EdgeInsets.all(16.0), child: CircularProgressIndicator()));
                              }
                              final c = rootComments[i];
                              final commentId = c['commentId'] ?? c['CommentId'];
                              final replies = _comments.where((r) => r['parentCommentId'] == commentId || r['ParentCommentId'] == commentId).toList();
                              return Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  _buildCommentItem(c),
                                  if (replies.isNotEmpty)
                                    Padding(
                                      padding: const EdgeInsets.only(left: 48),
                                      child: Column(
                                        children: replies.map((r) => _buildCommentItem(r)).toList(),
                                      ),
                                    )
                                ],
                              );
                            },
                          ),
                        ),
            ),
            const Divider(height: 1),
            // Input
            if (_replyTo != null || _editingId != null)
              Container(
                width: double.infinity,
                padding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: 8),
                color: bgColor,
                child: Row(
                  children: [
                    Text(_editingId != null ? 'Đang chỉnh sửa bình luận' : 'Đang trả lời ', style: GoogleFonts.nunito(color: textSecondary, fontSize: 13)),
                    if (_editingId == null)
                      Text('${_replyTo!['username']}', style: GoogleFonts.nunito(fontWeight: FontWeight.bold, fontSize: 13)),
                    const Spacer(),
                    InkWell(
                      onTap: () {
                        setState(() {
                          _replyTo = null;
                          _editingId = null;
                          _editContent = '';
                        });
                        _ctrl.clear();
                      },
                      child: const Icon(Icons.close, size: 16, color: textSecondary),
                    )
                  ],
                ),
              ),
            Padding(
              padding: EdgeInsets.fromLTRB(
                spaceM, spaceS, spaceM,
                spaceS + MediaQuery.of(context).viewInsets.bottom,
              ),
              child: Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: _ctrl,
                      decoration: InputDecoration(
                        hintText: _replyTo != null ? 'Viết câu trả lời...' : 'Viết bình luận...',
                        contentPadding: const EdgeInsets.symmetric(
                            horizontal: spaceM, vertical: spaceS),
                        border: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(radiusFull),
                          borderSide: const BorderSide(color: borderColor),
                        ),
                        enabledBorder: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(radiusFull),
                          borderSide: const BorderSide(color: borderColor),
                        ),
                        focusedBorder: OutlineInputBorder(
                          borderRadius: BorderRadius.circular(radiusFull),
                          borderSide: const BorderSide(color: primaryColor, width: 1.5),
                        ),
                      ),
                    ),
                  ),
                  const SizedBox(width: spaceS),
                  SizedBox(
                    width: 44, height: 44,
                    child: ElevatedButton(
                      style: ElevatedButton.styleFrom(
                        backgroundColor: primaryColor,
                        foregroundColor: Colors.white,
                        padding: EdgeInsets.zero,
                        minimumSize: Size.zero,
                        elevation: 0,
                        shape: const CircleBorder(),
                      ),
                      onPressed: _isSending ? null : _sendComment,
                      child: _isSending
                          ? const SizedBox(
                              width: 18, height: 18,
                              child: CircularProgressIndicator(
                                  color: Colors.white, strokeWidth: 2))
                          : const Icon(Icons.send_rounded, size: 18),
                    ),
                  ),
                ],
              ),
            ),
          ],
        ),
      ),
    );
  }

  void _handleReply(dynamic c) {
    setState(() {
      _editingId = null;
      if (c['parentCommentId'] != null || c['ParentCommentId'] != null) {
        final rootId = c['parentCommentId'] ?? c['ParentCommentId'];
        _replyTo = _comments.firstWhere((rc) => rc['commentId'] == rootId || rc['CommentId'] == rootId, orElse: () => c);
      } else {
        _replyTo = c;
      }
      _ctrl.text = '@${c['username']} ';
    });
  }

  void _handleEdit(dynamic c) {
    setState(() {
      _replyTo = null;
      _editingId = (c['commentId'] ?? c['CommentId']).toString();
      _editContent = c['content'] ?? c['Content'] ?? '';
      _ctrl.text = _editContent;
    });
  }

  Widget _buildCommentItem(dynamic c) {
    final isMe = (c['userId'] ?? c['UserId'] ?? 0).toString() == widget.currentUserId.toString();
    final isLiked = c['isLikedByMe'] ?? false;
    final likeCount = c['likeCount'] ?? 0;
    
    return Padding(
      padding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _Avatar(name: c['username'] ?? 'U', radius: 16),
          const SizedBox(width: spaceS),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Container(
                  padding: const EdgeInsets.symmetric(horizontal: spaceM, vertical: spaceS),
                  decoration: BoxDecoration(
                    color: bgColor,
                    borderRadius: BorderRadius.circular(radiusM),
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        c['username'] ?? 'Người dùng',
                        style: GoogleFonts.nunito(fontWeight: FontWeight.w700, fontSize: 13),
                      ),
                      const SizedBox(height: 2),
                      MentionText(
                        content: c['content'] ?? '',
                        fontSize: 14,
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 4),
                Row(
                  children: [
                    const SizedBox(width: 8),
                    InkWell(
                      onTap: () => _toggleLike(c['commentId'] ?? c['CommentId']),
                      child: Text(
                        likeCount > 0 ? '$likeCount Thích' : 'Thích',
                        style: GoogleFonts.nunito(
                          fontSize: 12, 
                          fontWeight: FontWeight.w800,
                          color: isLiked ? dangerColor : textSecondary
                        ),
                      ),
                    ),
                    const SizedBox(width: 16),
                    InkWell(
                      onTap: () => _handleReply(c),
                      child: Text(
                        'Trả lời',
                        style: GoogleFonts.nunito(fontSize: 12, fontWeight: FontWeight.w800, color: textSecondary),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
          if (isMe)
            Column(
              children: [
                IconButton(
                  icon: const Icon(Icons.edit_rounded, size: 16, color: textSecondary),
                  onPressed: () => _handleEdit(c),
                  padding: EdgeInsets.zero,
                  constraints: const BoxConstraints(minWidth: 24, minHeight: 24),
                ),
                IconButton(
                  icon: const Icon(Icons.close_rounded, size: 16, color: textSecondary),
                  onPressed: () => _deleteComment(c['commentId'] ?? c['CommentId']),
                  padding: EdgeInsets.zero,
                  constraints: const BoxConstraints(minWidth: 24, minHeight: 24),
                ),
              ],
            ),
        ],
      ),
    );
  }
}

class MentionText extends StatelessWidget {
  final String content;
  final double fontSize;

  const MentionText({Key? key, required this.content, this.fontSize = 14}) : super(key: key);

  @override
  Widget build(BuildContext context) {
    final regex = RegExp(r'([@#][a-zA-Z0-9._]+)');
    final matches = regex.allMatches(content);
    
    if (matches.isEmpty) {
      return Text(content, style: GoogleFonts.nunito(fontSize: fontSize, height: 1.5, color: textPrimary));
    }
    
    int lastEnd = 0;
    final List<TextSpan> spans = [];
    
    for (final match in matches) {
      if (match.start > lastEnd) {
        spans.add(TextSpan(text: content.substring(lastEnd, match.start)));
      }
      
      final tag = match.group(0)!;
      spans.add(TextSpan(
        text: tag,
        style: GoogleFonts.nunito(color: primaryColor, fontWeight: FontWeight.bold, fontSize: fontSize, height: 1.5),
        recognizer: TapGestureRecognizer()..onTap = () async {
          if (tag.startsWith('@')) {
            final username = tag.substring(1);
            try {
              final res = await http.get(Uri.parse('${ApiConfig.baseUrl}/Users/by-username/$username'));
              if (res.statusCode == 200) {
                final data = jsonDecode(res.body);
                if (context.mounted) {
                  Navigator.push(context, MaterialPageRoute(builder: (_) => ProfileScreen(userId: data['userId'])));
                }
              } else if (res.statusCode == 404) {
                if (context.mounted) {
                  ScaffoldMessenger.of(context).showSnackBar(
                    const SnackBar(content: Text('Người dùng không tồn tại')),
                  );
                }
              }
            } catch (e) {
              debugPrint('Lỗi khi fetch user: $e');
            }
          }
        },
      ));
      
      lastEnd = match.end;
    }
    
    if (lastEnd < content.length) {
      spans.add(TextSpan(text: content.substring(lastEnd)));
    }
    
    return RichText(
      text: TextSpan(
        style: GoogleFonts.nunito(fontSize: fontSize, height: 1.5, color: textPrimary),
        children: spans,
      ),
    );
  }
}
