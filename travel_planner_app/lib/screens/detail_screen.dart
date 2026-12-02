// ignore_for_file: use_build_context_synchronously, deprecated_member_use, curly_braces_in_flow_control_structures
import 'dart:convert';
import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'dart:async';
import '../core/constants.dart';
import '../core/api_config.dart';
import '../core/realtime.dart';
import 'package:travel_planner_app/core/widgets/time_input_widget.dart';
import 'map_itinerary_screen.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:signalr_netcore/signalr_client.dart';
import '../services/api_service.dart';

class DetailScreen extends StatefulWidget {
  final int itineraryId;
  final bool isTemplate; // 1. KHAI BÁO BIẾN Ở ĐÂY

  const DetailScreen({
    Key? key, 
    required this.itineraryId, 
    this.isTemplate = false, //NHẬN DỮ LIỆU
  }) : super(key: key);

  @override
  State<DetailScreen> createState() => _DetailScreenState();
}

class _DetailScreenState extends State<DetailScreen> {
  Map<String, dynamic>? _fullData;
  bool _isLoading = true;

  @override
  void initState() {
    super.initState();

    _loadCurrentUserId();
    _fetchFullItinerary();
    //Chỉ gọi Chat nếu KHÔNG PHẢI là bản Được chia sẻ
    if (!widget.isTemplate) {
      _fetchChatMessages();
      _initSignalR();
    }
  }

  @override
  void dispose() {
    _hubConnection?.stop();
    _chatScrollController.dispose();
    _chatInputController.dispose();

    super.dispose();
  }


  // 1. CÁC HÀM GỌI API
  Future<void> _fetchFullItinerary() async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/full/${widget.itineraryId}'),
        headers: headers,
      );

      if (response.statusCode == 200) {
        setState(() {
          _fullData = jsonDecode(response.body);
          _isLoading = false;
        });
        _fetchSplitsSummary(); // Lấy smart splits sau khi lấy xong lịch trình
      } else {
        setState(() => _isLoading = false);
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }

  // 1.1 Lấy Smart Splits
  List<dynamic> _debtSummary = [];
  Future<void> _fetchSplitsSummary() async {
    final data = await ApiService().getSplitsSummary(widget.itineraryId);
    if (mounted) {
      setState(() {
        _debtSummary = data;
      });
    }
  }

  // 1.2 Tối ưu bằng AI
  bool _isOptimizing = false;
  Future<void> _optimizeByAI() async {
    setState(() => _isOptimizing = true);
    ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('AI đang tính toán... vui lòng chờ!'), duration: Duration(seconds: 3)));
    
    final data = await ApiService().optimizeItinerary(widget.itineraryId);
    setState(() => _isOptimizing = false);
    
    if (data == null) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Lỗi tối ưu hóa từ AI')));
      return;
    }

    if (data['isAlreadyOptimized'] == true) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('✨ Lịch trình hiện tại đã tối ưu!'), backgroundColor: Colors.green)
        );
      }
      return;
    }
    
    // Show preview sheet
    if (mounted) {
      showModalBottomSheet(
        context: context,
        isScrollControlled: true,
        backgroundColor: Colors.transparent,
        builder: (ctx) => _buildAIPreviewSheet(data),
      );
    }
  }

  Widget _buildAIPreviewSheet(Map<String, dynamic> data) {
    final days = data['days'] as List<dynamic>? ?? [];
    bool applying = false;

    return StatefulBuilder(
      builder: (ctx, setSheetState) {
        return Container(
          height: MediaQuery.of(context).size.height * 0.85,
          decoration: const BoxDecoration(
            color: Colors.white,
            borderRadius: BorderRadius.vertical(top: Radius.circular(24)),
          ),
          child: Column(
            children: [
              Container(
                padding: const EdgeInsets.all(16),
                decoration: BoxDecoration(color: Colors.purple.shade50, borderRadius: const BorderRadius.vertical(top: Radius.circular(24))),
                child: Row(
                  children: [
                    const Icon(Icons.auto_awesome, color: Colors.purple, size: 28),
                    const SizedBox(width: 10),
                    const Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text('Gợi ý từ AI', style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold, color: Colors.purple)),
                          Text('Dựa trên logic di chuyển và thời tiết', style: TextStyle(fontSize: 12, color: Colors.black54)),
                        ],
                      ),
                    ),
                    IconButton(icon: const Icon(Icons.close), onPressed: () => Navigator.pop(ctx)),
                  ],
                ),
              ),
              Expanded(
                child: ListView.builder(
                  padding: const EdgeInsets.all(16),
                  itemCount: days.length,
                  itemBuilder: (context, index) {
                    final day = days[index];
                    final dests = day['destinations'] as List<dynamic>? ?? [];
                    return Card(
                      margin: const EdgeInsets.only(bottom: 16),
                      elevation: 2,
                      child: Padding(
                        padding: const EdgeInsets.all(12),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text('Ngày ${day['dayNumber']}', style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 16, color: Colors.purple)),
                            const Divider(),
                            ...dests.map((dest) {
                              String time = dest['expectedArrivalTime'] ?? '';
                              if (time.length > 5) time = time.substring(0, 5);
                              return Padding(
                                padding: const EdgeInsets.symmetric(vertical: 4),
                                child: Row(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(time, style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.blue)),
                                    const SizedBox(width: 12),
                                    Expanded(
                                      child: Column(
                                        crossAxisAlignment: CrossAxisAlignment.start,
                                        children: [
                                          Text(dest['locationName'] ?? '', style: const TextStyle(fontWeight: FontWeight.bold)),
                                          if (dest['notes'] != null && dest['notes'].toString().isNotEmpty)
                                            Text(dest['notes'], style: TextStyle(fontSize: 12, color: Colors.grey.shade600)),
                                        ],
                                      ),
                                    ),
                                  ],
                                ),
                              );
                            }).toList(),
                            if (dests.isEmpty) const Text('Không có địa điểm', style: TextStyle(color: Colors.grey, fontStyle: FontStyle.italic)),
                          ],
                        ),
                      ),
                    );
                  },
                ),
              ),
              Container(
                padding: const EdgeInsets.all(16),
                decoration: BoxDecoration(border: Border(top: BorderSide(color: Colors.grey.shade300))),
                child: Row(
                  children: [
                    Expanded(
                      child: OutlinedButton(
                        onPressed: () => Navigator.pop(ctx),
                        child: const Text('Huỷ'),
                      ),
                    ),
                    const SizedBox(width: 16),
                    Expanded(
                      child: ElevatedButton(
                        style: ElevatedButton.styleFrom(backgroundColor: Colors.purple, foregroundColor: Colors.white),
                        onPressed: applying ? null : () async {
                          setSheetState(() => applying = true);
                          final success = await ApiService().applyOptimized(widget.itineraryId, data);
                          if (success) {
                            if (mounted) Navigator.pop(ctx);
                            ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã áp dụng lịch trình!'), backgroundColor: Colors.green));
                            _fetchFullItinerary();
                          } else {
                            setSheetState(() => applying = false);
                            if (mounted) ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Lỗi khi áp dụng!'), backgroundColor: Colors.red));
                          }
                        },
                        child: applying ? const CircularProgressIndicator(color: Colors.white) : const Text('Áp dụng ngay'),
                      ),
                    ),
                  ],
                ),
              ),
            ],
          ),
        );
      },
    );
  }

  // Hàm Xóa Ngày
  Future<void> _deleteDay(int dayId) async {
    final confirm = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Xóa ngày?'),
        content: const Text('Toàn bộ địa điểm trong ngày này cũng sẽ bị xóa. Bạn chắc chứ?'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          TextButton(onPressed: () => Navigator.pop(context, true), child: const Text('Xóa', style: TextStyle(color: Colors.red))),
        ],
      ),
    );

    if (confirm != true) return;

    setState(() => _isLoading = true);
    final headers = await ApiConfig.getHeaders();
    final response = await http.delete(
      Uri.parse('${ApiConfig.baseUrl}/ItineraryDays/$dayId'),
      headers: headers,
    );

    if (response.statusCode == 200 || response.statusCode == 204) {
      _fetchFullItinerary();
    } else {
      setState(() => _isLoading = false);
    }
  }
  
  List<dynamic> _chatMessages = [];
  HubConnection? _hubConnection;
  final ScrollController _chatScrollController = ScrollController();
  final TextEditingController _chatInputController = TextEditingController();
  int _currentUserId = 0; // Để phân biệt tin nhắn của mình và của người khác trong Chat

  // Khởi tạo SignalR
  Future<void> _initSignalR() async {
    final serverUrl = ApiConfig.baseUrl.replaceAll('/api', '/itineraryHub'); // Chuyển baseUrl /api thành /itineraryHub
    _hubConnection = authenticatedHub(serverUrl, 'JoinItinerary', widget.itineraryId.toString());
    _hubConnection?.on("ReceiveChatMessage", _handleReceiveChatMessage);

    try {
      await _hubConnection?.start();
      await _hubConnection?.invoke("JoinItinerary", args: [widget.itineraryId.toString()]);
    } catch (e) {
      debugPrint('SignalR Error: $e');
    }
  }

  void _handleReceiveChatMessage(List<Object?>? args) {
    if (args != null && args.isNotEmpty) {
      final rawMsg = args[0];
      Map<String, dynamic> newMsg = {};
      
      // SignalR netcore usually passes JSON as Map
      if (rawMsg is Map) {
        newMsg = Map<String, dynamic>.from(rawMsg);
      } else if (rawMsg is String) {
        newMsg = jsonDecode(rawMsg);
      }
      
      if (mounted) {
        setState(() {
          _chatMessages.add(newMsg);
        });
        WidgetsBinding.instance.addPostFrameCallback((_) {
          if (_chatScrollController.hasClients) {
            _chatScrollController.animateTo(
              _chatScrollController.position.maxScrollExtent,
              duration: const Duration(milliseconds: 300),
              curve: Curves.easeOut,
            );
          }
        });
      }
    }
  }

  // Hàm tải tin nhắn chống crash
  Future<void> _fetchChatMessages() async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.get(Uri.parse('${ApiConfig.baseUrl}/Itineraries/${widget.itineraryId}/chat'), headers: headers);
      
      if (response.statusCode == 200) {
        // Nếu màn hình đã bị đóng, dừng hàm lại ngay lập tức!
        if (!mounted) return; 
        
        setState(() {
          _chatMessages = jsonDecode(response.body);
        });

        //Đợi Flutter vẽ xong danh sách tin nhắn mới rồi mới cuộn
        WidgetsBinding.instance.addPostFrameCallback((_) {
          // Kiểm tra lại lần nữa: Nếu màn hình vẫn còn và ScrollController vẫn sống thì mới cuộn
          if (mounted && _chatScrollController.hasClients) {
            _chatScrollController.jumpTo(_chatScrollController.position.maxScrollExtent);
          }
        });
      }
    } catch (e) { 
      debugPrint(e.toString()); 
    }
  }

  // Hàm lôi ID người dùng ra khỏi bộ nhớ tạm
  Future<void> _loadCurrentUserId() async {
    final prefs = await SharedPreferences.getInstance();
    setState(() {
      // Lấy chuỗi String ra, sau đó ép nó (parse) thành số nguyên (int)
    _currentUserId = int.tryParse(prefs.getString('userId') ?? '0') ?? 0;
    });
  }

  // Hàm gửi tin nhắn
  Future<void> _sendMessage() async {
    if (_chatInputController.text.trim().isEmpty) return;
    
    final messageText = _chatInputController.text.trim();
    _chatInputController.clear(); // Xóa trắng ô nhập liền cho mượt

    try {
      final headers = await ApiConfig.getHeaders();
      await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/${widget.itineraryId}/chat'),
        headers: headers,
        body: jsonEncode({'Message': messageText}),
      );
      // Gửi xong không tải lại ngay, chờ SignalR bắn về
    } catch (e) { debugPrint(e.toString()); }
  }

  

  // Hàm hiển thị Form Sửa Ngày
  void _showEditDayDialog(int dayId, int currentNum, String currentDate) {
    final numController = TextEditingController(text: currentNum.toString());
    final dateController = TextEditingController(text: currentDate.split('T')[0]);

    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Sửa thông tin ngày'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(controller: numController, decoration: const InputDecoration(labelText: 'Thứ tự ngày'), keyboardType: TextInputType.number),
            const SizedBox(height: 10),
            TextField(controller: dateController, decoration: const InputDecoration(labelText: 'Ngày tháng (YYYY-MM-DD)')),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
          ElevatedButton(
            onPressed: () async {
              Navigator.pop(context);
              setState(() => _isLoading = true);
              final headers = await ApiConfig.getHeaders();
              await http.put(
                Uri.parse('${ApiConfig.baseUrl}/ItineraryDays/$dayId'),
                headers: headers,
                body: jsonEncode({
                  'DayNumber': int.parse(numController.text),
                  'StartDate': dateController.text, // Backend dùng chung DTO StartDate
                }),
              );
              _fetchFullItinerary();
            },
            child: const Text('Lưu'),
          ),
        ],
      ),
    );
  }

  // HÀM TRỢ LÝ: HIỂN THỊ LỊCH CHỌN NGÀY
  Future<DateTime?> _selectDate(BuildContext context, DateTime initialDate) async {
    return await showDatePicker(
      context: context,
      initialDate: initialDate,
      firstDate: DateTime(2000),
      lastDate: DateTime(2100),
    );
  }


  // HÀM GỌI API: THÊM CHI PHÍ
  Future<void> _createExpense(String title, double amount, DateTime expenseDate) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/Expenses'), 
        headers: headers,
        body: jsonEncode({
          'ItineraryId': widget.itineraryId,
          'Description': title, 
          'Amount': amount,
          'ExpenseDate': expenseDate.toIso8601String(), 
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 201) {
        await _fetchFullItinerary(); 
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã thêm khoản chi!'), backgroundColor: Colors.green));
      } else {
        if (!mounted) return;
        setState(() => _isLoading = false);
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Lỗi Server: ${response.statusCode}'), backgroundColor: Colors.redAccent));
      }
    } catch (e) {
      if (!mounted) return;
      setState(() => _isLoading = false);
    }
  }


  // HÀM GỌI API: SỬA CHI PHÍ
  Future<void> _editExpense(int expenseId, String title, double amount, DateTime expenseDate) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/Expenses/$expenseId'),
        headers: headers,
        body: jsonEncode({
          'ItineraryId': widget.itineraryId,
          'Description': title,
          'Amount': amount,
          'ExpenseDate': expenseDate.toIso8601String(),
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 204) {
        await _fetchFullItinerary();
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Cập nhật khoản chi thành công!')));
      } else {
        setState(() => _isLoading = false);
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }


  // HÀM GỌI API: XÓA CHI PHÍ
  Future<void> _deleteExpense(int expenseId) async {
    final confirm = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Xóa khoản chi?'),
        content: const Text('Bạn có chắc chắn muốn xóa khoản chi này không? Tiền chia cũng sẽ được tính lại.'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          TextButton(onPressed: () => Navigator.pop(context, true), child: const Text('Xóa', style: TextStyle(color: Colors.red))),
        ],
      ),
    );

    if (confirm != true) return;

    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.delete(Uri.parse('${ApiConfig.baseUrl}/Expenses/$expenseId'), headers: headers);

      if (response.statusCode == 200 || response.statusCode == 204) {
        await _fetchFullItinerary();
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã xóa khoản chi!')));
      } else {
        setState(() => _isLoading = false);
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }
  // Hàm lấy danh sách gợi ý từ C#
  // Cập nhật kiểu trả về thành List<Map<String, dynamic>>
  Future<List<Map<String, dynamic>>> _searchLocations(String query) async {
    if (query.isEmpty) return [];
    try {
      final response = await http.get(
        Uri.parse('${ApiConfig.baseUrl}/Locations/search?query=$query'),
      );
      if (response.statusCode == 200) {
        final List<dynamic> data = jsonDecode(response.body);
        // Ép kiểu từng phần tử trong danh sách sang chuẩn Map
        return data.map((item) => item as Map<String, dynamic>).toList();
      }
    } catch (e) {
      debugPrint('Lỗi tìm kiếm: $e');
    }
    return [];
  }

  // HÀM GỌI API THÊM ĐỊA ĐIỂM VÀO NGÀY
  Future<void> _createDestination(int dayId, String locationName, String time) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryDestinations'), // API Backend C#
        headers: headers,
        body: jsonEncode({
          'ItineraryDayId': dayId,
          'LocationName': locationName, 
          'ExpectedArrivalTime': time.isEmpty ? "08:00:00" : "$time:00", 
          'VisitOrder': 1, // Fix cứng số 1, C# sẽ tự xếp lại
        }),
      );
      
      if (response.statusCode == 200 || response.statusCode == 201) {
        await _fetchFullItinerary(); 
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text('Đã thêm địa điểm!'), backgroundColor: Colors.green),
        );
      } else {
        if (!mounted) return;
        debugPrint('Lỗi Server: ${response.body}');
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Lỗi Server: ${response.statusCode}'), backgroundColor: Colors.redAccent),
        );
        setState(() => _isLoading = false);
      }
    } catch (e) {
      if (!mounted) return;
      setState(() => _isLoading = false);
    }
  }

  // =======================================================
  // HÀM XÓA (Dùng chung cho cả Tour thật và Bản sao được chia sẻ)
  // =======================================================
  Future<void> _deleteItinerary() async {
    // Kiểm tra xem đây là bản sao hay tour thật
    bool isTemplate = _fullData?['isTemplate'] ?? false;

    final confirm = await showDialog<bool>(
      context: context,
      builder: (dialogContext) => AlertDialog(
        // Tùy biến câu chữ cho thân thiện
        title: Text(isTemplate ? 'Xóa bản sao này?' : 'Xóa chuyến đi?', style: const TextStyle(color: Colors.red, fontWeight: FontWeight.bold)),
        content: Text(isTemplate 
            ? 'Bản sao này sẽ bị xóa khỏi mục "Được chia sẻ". Bạn vẫn có thể lưu lại từ Bảng tin sau này.' 
            : 'Chuyến đi này sẽ bị xóa vĩnh viễn và không thể khôi phục.'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialogContext, false), 
            child: const Text('Hủy', style: TextStyle(color: Colors.grey))
          ),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: Colors.red, foregroundColor: Colors.white),
            onPressed: () => Navigator.pop(dialogContext, true),
            child: const Text('Xóa'),
          ),
        ],
      ),
    );

    if (confirm != true) return;

    ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đang xóa...'), duration: Duration(seconds: 1)));

    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.delete(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/${widget.itineraryId}'),
        headers: headers,
      );

      if (!mounted) return;

      if (response.statusCode == 200 || response.statusCode == 204) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text("Đã xóa thành công!"), backgroundColor: Colors.green)
        );
        // Đóng màn hình chi tiết, trả về true để màn hình Danh sách bên ngoài tự load lại
        Navigator.pop(context, true); 
      } else {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(content: Text("Lỗi hệ thống khi xóa!"), backgroundColor: Colors.red)
        );
      }
    } catch (e) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text("Không thể kết nối đến Server!"), backgroundColor: Colors.red));
    }
  }

  // HÀM GỌI API SỬA ĐỊA ĐIỂM
  Future<void> _editDestination(int destId, String locationName, String time) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryDestinations/$destId'),
        headers: headers,
        body: jsonEncode({
          'LocationName': locationName,
          'ExpectedArrivalTime': time.length == 5 ? "$time:00" : time, 
          'VisitOrder': 1, // Fix cứng số 1, C# sẽ tự xếp lại
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 204) {
        await _fetchFullItinerary();
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Cập nhật địa điểm thành công!')));
      } else {
        setState(() => _isLoading = false);
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }


  // CỬA SỔ FORM SỬA ĐỊA ĐIỂM
  void _showEditDestinationDialog(int destId, String currentName, String currentTime) {
    // Đảm bảo 2 biến này phải tồn tại ở đầu hàm
    String finalLocationName = currentName;
    String finalTime = currentTime;

    showDialog(
      context: context,
      builder: (context) {
        return AlertDialog(
          title: const Text('Sửa địa điểm', style: TextStyle(color: primaryColor)),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Autocomplete<Map<String, dynamic>>(
                initialValue: TextEditingValue(text: currentName), 
                optionsBuilder: (TextEditingValue textEditingValue) async {
                  if (textEditingValue.text.isEmpty) return const Iterable<Map<String, dynamic>>.empty();
                  return await _searchLocations(textEditingValue.text);
                },
                displayStringForOption: (option) => option['name'] ?? '',
                onSelected: (option) => finalLocationName = option['name'],
                fieldViewBuilder: (context, controller, focusNode, onFieldSubmitted) {
                  return TextField(
                    controller: controller,
                    focusNode: focusNode,
                    decoration: const InputDecoration(labelText: 'Tên địa điểm', border: OutlineInputBorder(), prefixIcon: Icon(Icons.search)),
                    onChanged: (value) => finalLocationName = value,
                  );
                },
                optionsViewBuilder: (context, onSelected, options) {
                  return Align(
                    alignment: Alignment.topLeft,
                    child: Material(
                      elevation: 4,
                      child: ConstrainedBox(
                        constraints: BoxConstraints(maxHeight: 200, maxWidth: MediaQuery.of(context).size.width * 0.65),
                        child: ListView.builder(
                          padding: EdgeInsets.zero, shrinkWrap: true, itemCount: options.length,
                          itemBuilder: (context, index) {
                            final option = options.elementAt(index);
                            return ListTile(
                              title: Text(option['name'] ?? ''), subtitle: Text(option['address'] ?? '', maxLines: 1),
                              onTap: () => onSelected(option),
                            );
                          },
                        ),
                      ),
                    ),
                  );
                },
              ),
              const SizedBox(height: 12),
              TimeInputWidget(
                initialTime: currentTime, // Bơm giờ cũ vào
                onTimeChanged: (val) {
                  finalTime = val; 
                },
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy', style: TextStyle(color: Colors.grey))),
            ElevatedButton(
              style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
              onPressed: () {
                Navigator.pop(context);
                if (finalLocationName.isNotEmpty) {
                  // Truyền đúng 3 thông tin
                  _editDestination(destId, finalLocationName, finalTime);
                }
              },
              child: const Text('Lưu thay đổi'),
            ),
          ],
        );
      },
    );
  }

  // HÀM XÓA ĐỊA ĐIỂM
  Future<void> _deleteDestination(int destId) async {
    final confirm = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Xóa địa điểm?'),
        content: const Text('Bạn có chắc chắn muốn gạch tên địa điểm này khỏi lịch trình không?'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          TextButton(
            onPressed: () => Navigator.pop(context, true), 
            child: const Text('Xóa', style: TextStyle(color: Colors.red, fontWeight: FontWeight.bold))
          ),
        ],
      ),
    );

    if (confirm != true) return;

    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.delete(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryDestinations/$destId'),
        headers: headers,
      );

      if (response.statusCode == 200 || response.statusCode == 204) {
        await _fetchFullItinerary();
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã gỡ địa điểm khỏi lịch trình!')));
      } else {
        setState(() => _isLoading = false);
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Lỗi xóa: ${response.statusCode}')));
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }


  // CỬA SỔ HIỂN THỊ NHẬP ĐỊA ĐIỂM
  void _showAddDestinationDialog(int dayId) {
    // Đảm bảo 2 biến này tồn tại ở đầu hàm
    String finalLocationName = ''; 
    String finalTime = "08:00";

    showDialog(
      context: context,
      builder: (context) {
        return AlertDialog(
          title: const Text('Thêm địa điểm', style: TextStyle(color: primaryColor)),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Autocomplete<Map<String, dynamic>>(
                optionsBuilder: (TextEditingValue textEditingValue) async {
                  if (textEditingValue.text.isEmpty) {
                    return const Iterable<Map<String, dynamic>>.empty();
                  }
                  return await _searchLocations(textEditingValue.text);
                },
                displayStringForOption: (option) => option['name'] ?? '',
                onSelected: (option) {
                  finalLocationName = option['name'];
                },
                fieldViewBuilder: (context, textEditingController, focusNode, onFieldSubmitted) {
                  return TextField(
                    controller: textEditingController,
                    focusNode: focusNode,
                    decoration: const InputDecoration(
                      labelText: 'Tên địa điểm (Nhập để tìm...)', 
                      border: OutlineInputBorder(),
                      prefixIcon: Icon(Icons.search),
                    ),
                    onChanged: (value) {
                      finalLocationName = value; 
                    },
                  );
                },
                optionsViewBuilder: (context, onSelected, options) {
                  return Align(
                    alignment: Alignment.topLeft,
                    child: Material(
                      elevation: 4,
                      shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(8)),
                      child: ConstrainedBox(
                        constraints: BoxConstraints(
                          maxHeight: 250, 
                          maxWidth: MediaQuery.of(context).size.width * 0.65
                        ),
                        child: ListView.builder(
                          padding: EdgeInsets.zero,
                          shrinkWrap: true,
                          itemCount: options.length,
                          itemBuilder: (context, index) {
                            final option = options.elementAt(index);
                            return ListTile(
                              leading: const Icon(Icons.location_on, color: Colors.redAccent),
                              title: Text(option['name'] ?? '', style: const TextStyle(fontWeight: FontWeight.bold)),
                              subtitle: Text(option['address'] ?? 'Chưa có địa chỉ', maxLines: 1, overflow: TextOverflow.ellipsis),
                              onTap: () => onSelected(option),
                            );
                          },
                        ),
                      ),
                    ),
                  );
                },
              ),
              const SizedBox(height: 12),
              TimeInputWidget(
                initialTime: "08:00", 
                onTimeChanged: (val) {
                  finalTime = val; 
                },
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy', style: TextStyle(color: Colors.grey))),
            ElevatedButton(
              style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
              onPressed: () {
                Navigator.pop(context);
                if (finalLocationName.isNotEmpty) {
                  // Truyền đúng 3 thông tin
                  _createDestination(dayId, finalLocationName, finalTime);
                }
              },
              child: const Text('Lưu'),
            ),
          ],
        );
      },
    );
  }


  // FORM THÊM CHI PHÍ
  void _showAddExpenseDialog() {
    final titleController = TextEditingController();
    final amountController = TextEditingController();
    DateTime selectedDate = DateTime.now(); 

    showDialog(
      context: context,
      builder: (context) => StatefulBuilder( // StatefulBuilder giúp cập nhật UI Lịch ngay trong Dialog
        builder: (context, setDialogState) => AlertDialog(
          title: const Text('Thêm Khoản Chi', style: TextStyle(color: Colors.orange)),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(controller: titleController, decoration: const InputDecoration(labelText: 'Tên khoản chi (VD: Ăn trưa)', border: OutlineInputBorder()), autofocus: true),
              const SizedBox(height: 12),
              TextField(controller: amountController, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số tiền (VND)', border: OutlineInputBorder())),
              const SizedBox(height: 12),
              ListTile(
                contentPadding: EdgeInsets.zero,
                title: Text("Ngày chi: ${selectedDate.toString().split(' ')[0]}", style: const TextStyle(fontWeight: FontWeight.bold)),
                trailing: const Icon(Icons.calendar_today, color: Colors.orange),
                onTap: () async {
                  DateTime? picked = await _selectDate(context, selectedDate);
                  if (picked != null) setDialogState(() => selectedDate = picked);
                },
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
            ElevatedButton(
              style: ElevatedButton.styleFrom(backgroundColor: Colors.orange, foregroundColor: Colors.white),
              onPressed: () {
                Navigator.pop(context);
                if (titleController.text.isNotEmpty && amountController.text.isNotEmpty) {
                  _createExpense(titleController.text, double.tryParse(amountController.text) ?? 0, selectedDate);
                }
              },
              child: const Text('Lưu'),
            ),
          ],
        ),
      ),
    );
  }


  // FORM SỬA CHI PHÍ
  void _showEditExpenseDialog(Map<String, dynamic> expense) {
    final titleController = TextEditingController(text: expense['description'] ?? expense['title'] ?? '');
    final amountController = TextEditingController(text: expense['amount']?.toString() ?? '');
    
    // Parse lại ngày cũ từ C#, nếu không có thì lấy ngày hiện tại
    DateTime selectedDate = DateTime.now();
    if (expense['createdAt'] != null) {
      selectedDate = DateTime.tryParse(expense['createdAt']) ?? DateTime.now();
    }
    
    final int expenseId = expense['expenseId'] ?? expense['ExpenseId'];

    showDialog(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, setDialogState) => AlertDialog(
          title: const Text('Sửa Khoản Chi', style: TextStyle(color: Colors.blue)),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(controller: titleController, decoration: const InputDecoration(labelText: 'Tên khoản chi', border: OutlineInputBorder())),
              const SizedBox(height: 12),
              TextField(controller: amountController, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số tiền (VND)', border: OutlineInputBorder())),
              const SizedBox(height: 12),
              ListTile(
                contentPadding: EdgeInsets.zero,
                title: Text("Ngày chi: ${selectedDate.toString().split(' ')[0]}", style: const TextStyle(fontWeight: FontWeight.bold)),
                trailing: const Icon(Icons.calendar_today, color: Colors.blue),
                onTap: () async {
                  DateTime? picked = await _selectDate(context, selectedDate);
                  if (picked != null) setDialogState(() => selectedDate = picked);
                },
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
            ElevatedButton(
              style: ElevatedButton.styleFrom(backgroundColor: Colors.blue, foregroundColor: Colors.white),
              onPressed: () {
                Navigator.pop(context);
                if (titleController.text.isNotEmpty && amountController.text.isNotEmpty) {
                  _editExpense(expenseId, titleController.text, double.tryParse(amountController.text) ?? 0, selectedDate);
                }
              },
              child: const Text('Cập nhật'),
            ),
          ],
        ),
      ),
    );
  }

 
  // HÀM CHỐT HẠ: TỪ BẢN NHÁP (ĐƯỢC CHIA SẺ) SANG TOUR CHÍNH THỨC
  Future<void> _showAddTourDialog() async {
    TextEditingController nameController = TextEditingController(text: _fullData?['title'] ?? '');

    showDialog(
      context: context,
      //Đổi tên thành dialogContext để không bị trùng
      builder: (dialogContext) => AlertDialog( 
        title: const Text("Đặt tên chuyến đi của bạn"),
        content: TextField(
          controller: nameController,
          decoration: const InputDecoration(hintText: "Ví dụ: Đà Lạt 3N2Đ cùng gia đình"),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(dialogContext), child: const Text("Hủy", style: TextStyle(color: Colors.grey))),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
            onPressed: () async {
              if (nameController.text.trim().isEmpty) return;

              //Đóng hộp thoại bằng dialogContext
              Navigator.pop(dialogContext); 

              // Gọi API Finalize
              final headers = await ApiConfig.getHeaders();
              final response = await http.post(
                Uri.parse('${ApiConfig.baseUrl}/Itineraries/${widget.itineraryId}/finalize'),
                headers: headers,
                body: jsonEncode({"NewTitle": nameController.text.trim()})
              );

              // Kiểm tra xem màn hình DetailScreen (context gốc) còn sống không
              if (!mounted) return; 

              if (response.statusCode == 200) {
                //Dùng context gốc của DetailScreen để hiện thông báo
                ScaffoldMessenger.of(context).showSnackBar(
                  const SnackBar(content: Text("Đã thêm vào Tour thành công!"), backgroundColor: Colors.green)
                );
                
                // Sau đó đóng màn hình DetailScreen bằng context gốc
                Navigator.pop(context, true); 
              } else {
                ScaffoldMessenger.of(context).showSnackBar(
                  const SnackBar(content: Text("Lỗi khi thêm vào Tour"), backgroundColor: Colors.red)
                );
              }
            },
            child: const Text("Xác nhận"),
          ),
        ],
      ),
    );
  }


  // 3. GIAO DIỆN CHÍNH CỦA MÀN HÌNH
  @override
  Widget build(BuildContext context) {
    if (_isLoading) {
      return const Scaffold(body: Center(child: CircularProgressIndicator()));
    }

    if (_fullData == null) {
      return const Scaffold(body: Center(child: Text('Không tải được dữ liệu!')));
    }
    final days = _fullData!['itineraryDays'] as List<dynamic>? ?? [];

    return DefaultTabController(
      // 1. Nếu là Template thì chỉ có 1 Tab, ngược lại thì có đủ 4 Tab
      length: widget.isTemplate ? 1 : 4, 
      
      child: Scaffold(
        backgroundColor: Colors.grey.shade100,
        appBar: AppBar(
          title: Text(_fullData?['title'] ?? 'Chi tiết chuyến đi'),
          actions: [
            if (_fullData?['myRole'] == 'Owner')
              IconButton(
                icon: const Icon(Icons.delete_outline, color: Colors.red),
                tooltip: 'Xóa',
                onPressed: _deleteItinerary, 
              ),
          ],
          bottom: TabBar(
            indicatorColor: Colors.white,
            indicatorWeight: 3,
            labelColor: Colors.white,
            unselectedLabelColor: Colors.white70,
            tabs: [
              const Tab(icon: Icon(Icons.map_outlined), text: 'Lịch trình'),
              if (!widget.isTemplate) const Tab(icon: Icon(Icons.group_outlined), text: 'Thành viên'),
              if (!widget.isTemplate) const Tab(icon: Icon(Icons.account_balance_wallet_outlined), text: 'Quỹ'),
              if (!widget.isTemplate) const Tab(text: 'Chat', icon: Icon(Icons.chat_bubble)),
            ],
          ),
        ),
        body: TabBarView(
          children: [
            // ==========================================
            // 🌟 TAB 1: LỊCH TRÌNH (Luôn hiển thị)
            // ==========================================
            ListView.builder(
              padding: const EdgeInsets.all(8.0),
              itemCount: days.length,
              itemBuilder: (context, index) {
                final day = days[index];
                final destinations = day['itineraryDestinations'] as List<dynamic>? ?? [];
                return Card(
                  margin: const EdgeInsets.symmetric(vertical: 8.0, horizontal: 4.0),
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12)),
                  child: ExpansionTile(
                    title: Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'Ngày ${day['dayNumber']}',
                              style: const TextStyle(fontWeight: FontWeight.bold, color: primaryColor, fontSize: 18),
                            ),
                            Text(
                              day['date'] != null ? day['date'].toString().split('T')[0] : 'Chưa có ngày',
                              style: TextStyle(fontSize: 13, color: Colors.grey.shade600),
                            ),
                          ],
                        ),
                        Row(
                          children: [
                            IconButton(
                              icon: const Icon(Icons.edit_calendar, size: 20, color: Colors.blue),
                              onPressed: () => _showEditDayDialog(day['dayId'], day['dayNumber'], day['date'] ?? ''),
                            ),
                            IconButton(
                              icon: const Icon(Icons.map, size: 20, color: Colors.green),
                              onPressed: () {
                                Navigator.push(
                                  context,
                                  MaterialPageRoute(
                                    builder: (context) => MapItineraryScreen(
                                      dayTitle: 'Ngày ${day['dayNumber']}',
                                      destinations: destinations,
                                    ),
                                  ),
                                );
                              },
                            ),
                            IconButton(
                              icon: const Icon(Icons.delete_sweep, size: 20, color: Colors.red),
                              onPressed: () => _deleteDay(day['dayId']),
                            ),
                          ],
                        )
                      ],
                    ),
                    initiallyExpanded: true,
                    children: [ 
                      ...destinations.map((dest) {
                      final location = dest['location'];
                      return ListTile(
                        leading: Container(
                          padding: const EdgeInsets.all(8),
                          decoration: BoxDecoration(color: Colors.orangeAccent.shade100, borderRadius: BorderRadius.circular(8)),
                          child: Text(dest['expectedArrivalTime'] ?? '--:--', style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.deepOrange)),
                        ),
                        title: Text(location?['name'] ?? 'Chưa rõ địa điểm', style: const TextStyle(fontWeight: FontWeight.w600)),
                        subtitle: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            if (location != null && location['address'] != null && location['address'].toString().isNotEmpty) ...[
                              const SizedBox(height: 4),
                              Text(location['address'], style: TextStyle(color: Colors.grey.shade700, fontSize: 13), maxLines: 2, overflow: TextOverflow.ellipsis),
                            ],
                            const SizedBox(height: 4),
                            Text('Thứ tự tham quan: ${dest['visitOrder']}'),
                          ],
                        ),
                        trailing: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            IconButton(
                              icon: const Icon(Icons.edit, color: Colors.blue, size: 20),
                              onPressed: () {
                                final int destId = dest['destinationId'] ?? dest['DestinationId'];
                                final String name = location?['name'] ?? '';
                                String time = dest['expectedArrivalTime'] ?? '';
                                if (time.length > 5) time = time.substring(0, 5); 
                                _showEditDestinationDialog(destId, name, time);
                              },
                            ),
                            IconButton(
                              icon: const Icon(Icons.delete, color: Colors.redAccent, size: 20),
                              onPressed: () {
                                final int destId = dest['destinationId'] ?? dest['DestinationId'];
                                _deleteDestination(destId);
                              },
                            ),
                          ],
                        ),
                      );
                    }).toList(),
                    Padding(
                      padding: const EdgeInsets.symmetric(vertical: 8.0),
                      child: TextButton.icon(
                        onPressed: () {
                          final int currentDayId = day['dayId'] ?? day['DayId'];
                          _showAddDestinationDialog(currentDayId);
                        },
                        icon: const Icon(Icons.add_location_alt, color: primaryColor),
                        label: const Text('Thêm địa điểm', style: TextStyle(color: primaryColor, fontWeight: FontWeight.bold)),
                      ),
                    ),
                  ], 
                ),
              );
            },
          ),

            // ==========================================
            // 🌟 TAB 2: THÀNH VIÊN
            // ==========================================
            if (!widget.isTemplate)
            Builder(builder: (context) {
              final members = _fullData!['itineraryMembers'] as List<dynamic>? ?? [];
              final String myRole = _fullData!['myRole'] ?? 'Viewer'; 

              return Column(
                children: [
                  if (myRole == 'Owner' || myRole == 'Deputy')
                    Padding(
                      padding: const EdgeInsets.all(12.0),
                      child: SizedBox(
                        width: double.infinity,
                        child: ElevatedButton.icon(
                          icon: const Icon(Icons.person_add),
                          label: const Text('Mời thành viên mới', style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
                          style: ElevatedButton.styleFrom(backgroundColor: Colors.blueAccent, foregroundColor: Colors.white, padding: const EdgeInsets.symmetric(vertical: 12), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))),
                          onPressed: _showInviteDialog,
                        ),
                      ),
                    ),
                  Expanded(
                    child: members.isEmpty 
                      ? const Center(child: Text('Chưa có thành viên nào.'))
                      : ListView.separated(
                          padding: const EdgeInsets.all(12),
                          itemCount: members.length,
                          separatorBuilder: (_, __) => const Divider(),
                          itemBuilder: (context, index) {
                            final member = members[index];
                            final user = member['user'];
                            final bool isPending = member['status'] == 'Pending'; 
                            final String targetRole = member['role'] ?? 'Member';
                            final int targetUserId = member['userId'];
                            final String targetUsername = user?['username'] ?? 'Người dùng Ẩn';

                            List<PopupMenuEntry<String>> menuItems = [];
                            if (!isPending && targetRole != 'Owner') {
                              if (myRole == 'Owner') {
                                if (targetRole == 'Member') {
                                  menuItems.add(const PopupMenuItem(value: 'promote', child: Text('Thăng lên Phó nhóm', style: TextStyle(color: Colors.blue))));
                                } else if (targetRole == 'Deputy') menuItems.add(const PopupMenuItem(value: 'demote', child: Text('Giáng xuống Thành viên', style: TextStyle(color: Colors.orange))));
                                menuItems.add(const PopupMenuItem(value: 'kick', child: Text('Đuổi khỏi nhóm', style: TextStyle(color: Colors.red))));
                              } else if (myRole == 'Deputy') {
                                if (targetRole == 'Member') menuItems.add(const PopupMenuItem(value: 'kick', child: Text('Đuổi khỏi nhóm', style: TextStyle(color: Colors.red))));
                              }
                            }

                            return ListTile(
                              contentPadding: EdgeInsets.zero,
                              leading: CircleAvatar(backgroundColor: isPending ? Colors.grey.shade300 : primaryColor.withValues(alpha: 0.2), child: Icon(Icons.person, color: isPending ? Colors.grey : primaryColor)),
                              title: Text(targetUsername, style: TextStyle(fontWeight: FontWeight.bold, color: isPending ? Colors.grey : Colors.black)),
                              subtitle: Text(isPending ? 'Đang chờ xác nhận...' : 'Vai trò: $targetRole', style: TextStyle(color: isPending ? Colors.orange : (targetRole == 'Admin' || targetRole == 'Owner' ? Colors.redAccent : Colors.grey))),
                              trailing: menuItems.isNotEmpty
                                  ? PopupMenuButton<String>(
                                      icon: const Icon(Icons.more_vert),
                                      onSelected: (value) {
                                        if (value == 'promote') {
                                          _changeMemberRole(targetUserId, 'promote');
                                        } else if (value == 'demote') _changeMemberRole(targetUserId, 'demote');
                                        else if (value == 'kick') _kickMember(targetUserId, targetUsername);
                                      },
                                      itemBuilder: (context) => menuItems,
                                    )
                                  : null,
                            );
                          },
                        ),
                  ),
                ],
              );
            }),

          // ==========================================
          // 🌟 TAB 3: QUỸ NHÓM & CHI PHÍ
          // ==========================================
          if (!widget.isTemplate)
            Builder(builder: (context) {
              final expenses = _fullData!['expenses'] as List<dynamic>? ?? [];
              double totalFund = (_fullData!['totalFund'] ?? 0).toDouble();
              double totalSpent = expenses.fold(0.0, (sum, item) => sum + (item['amount'] ?? 0));
              double remaining = totalFund - totalSpent;

              return Column(
                children: [
                  Container(
                    padding: const EdgeInsets.all(16),
                    margin: const EdgeInsets.all(12),
                    decoration: BoxDecoration(gradient: LinearGradient(colors: [Colors.green.shade700, Colors.teal.shade500]), borderRadius: BorderRadius.circular(16), boxShadow: [BoxShadow(color: Colors.grey.shade400, blurRadius: 10, offset: const Offset(0, 5))]),
                    child: Column(
                      children: [
                        const Text('SỐ TIỀN CÒN LẠI', style: TextStyle(color: Colors.white70, fontWeight: FontWeight.bold, letterSpacing: 1.5)),
                        const SizedBox(height: 8),
                        Text('${remaining >= 0 ? remaining : 0} VND', style: const TextStyle(fontSize: 32, fontWeight: FontWeight.bold, color: Colors.white)),
                        if (remaining < 0) const Text('⚠️ Quỹ đang âm!', style: TextStyle(color: Colors.redAccent, fontWeight: FontWeight.bold)),
                        const Divider(color: Colors.white30, height: 25),
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Expanded(child: ElevatedButton.icon(style: ElevatedButton.styleFrom(backgroundColor: Colors.white, foregroundColor: Colors.green.shade700), icon: const Icon(Icons.add_chart, size: 18), label: const Text('Nạp quỹ', style: TextStyle(fontWeight: FontWeight.bold)), onPressed: _showAddFundDialog)),
                            const SizedBox(width: 10),
                            Expanded(child: ElevatedButton.icon(style: ElevatedButton.styleFrom(backgroundColor: Colors.orange.shade500, foregroundColor: Colors.white), icon: const Icon(Icons.receipt_long, size: 18), label: const Text('Thêm chi phí', style: TextStyle(fontWeight: FontWeight.bold)), onPressed: _showAddExpenseDialog)),
                          ],
                        ),
                        const SizedBox(height: 12),
                        Container(
                          width: double.infinity,
                          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12),
                          decoration: BoxDecoration(color: Colors.white24, borderRadius: BorderRadius.circular(8)),
                          child: Row(
                            mainAxisAlignment: MainAxisAlignment.spaceBetween,
                            children: [
                              const Text('Đã tiêu', style: TextStyle(color: Colors.white70, fontSize: 13, fontWeight: FontWeight.bold)),
                              Text('$totalSpent VND', style: const TextStyle(color: Colors.white, fontWeight: FontWeight.bold, fontSize: 16)),
                            ],
                          ),
                        )
                      ],
                    ),
                  ),
                  const Padding(
                    padding: EdgeInsets.symmetric(horizontal: 16, vertical: 4),
                    child: Align(alignment: Alignment.centerLeft, child: Text('Chi tiết các khoản chi', style: TextStyle(fontWeight: FontWeight.bold, fontSize: 16, color: Colors.black54))),
                  ),
                  Expanded(
                    child: expenses.isEmpty 
                      ? const Center(child: Text('Chưa có khoản chi nào.', style: TextStyle(color: Colors.grey, fontStyle: FontStyle.italic)))
                      : ListView.builder(
                          padding: const EdgeInsets.symmetric(horizontal: 8),
                          itemCount: expenses.length,
                          itemBuilder: (context, index) {
                            final expense = expenses[index];
                            final payer = expense['paidByUser'];
                            String dateString = expense['createdAt'] != null ? expense['createdAt'].toString().split('T')[0] : "Chưa rõ ngày";

                            return Card(
                              margin: const EdgeInsets.symmetric(horizontal: 4, vertical: 4),
                              elevation: 1,
                              child: ListTile(
                                leading: CircleAvatar(backgroundColor: Colors.orange.shade100, child: const Icon(Icons.receipt_long, color: Colors.orange)),
                                title: Text(expense['description'] ?? 'Khoản chi không tên', style: const TextStyle(fontWeight: FontWeight.bold)),
                                subtitle: Text('Người trả: ${payer?['username'] ?? ''}\nNgày: $dateString', style: const TextStyle(fontSize: 12)),
                                trailing: Row(
                                  mainAxisSize: MainAxisSize.min,
                                  children: [
                                    Text('${expense['amount']} đ', style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.redAccent)),
                                    IconButton(icon: const Icon(Icons.edit, size: 18, color: Colors.blue), onPressed: () => _showEditExpenseDialog(expense)),
                                    IconButton(icon: const Icon(Icons.delete, size: 18, color: Colors.red), onPressed: () => _deleteExpense(expense['expenseId'] ?? expense['ExpenseId'])),
                                  ],
                                ),
                              ),
                            );
                          },
                        ),
                  ),

                  // Smart Splitting Section
                  if (_debtSummary.isNotEmpty) ...[
                    const Padding(
                      padding: EdgeInsets.symmetric(horizontal: 16, vertical: 8),
                      child: Align(alignment: Alignment.centerLeft, child: Text('✨ Phương án chia tiền tối ưu', style: TextStyle(fontWeight: FontWeight.bold, fontSize: 16, color: Colors.indigo))),
                    ),
                    Expanded(
                      flex: 1,
                      child: ListView.builder(
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        itemCount: _debtSummary.length,
                        itemBuilder: (context, index) {
                          final debt = _debtSummary[index];
                          return Card(
                            margin: const EdgeInsets.only(bottom: 8),
                            color: Colors.indigo.shade50,
                            elevation: 0,
                            shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12), side: BorderSide(color: Colors.indigo.shade100)),
                            child: Padding(
                              padding: const EdgeInsets.all(12),
                              child: Row(
                                children: [
                                  Expanded(child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      const Text('Người gửi', style: TextStyle(fontSize: 10, color: Colors.grey)),
                                      Text(debt['debtorName'] ?? '', style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 14)),
                                    ],
                                  )),
                                  Column(
                                    children: [
                                      const Icon(Icons.arrow_forward_rounded, color: Colors.indigo, size: 20),
                                      Text('${debt['amount']} đ', style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.indigo, fontSize: 14)),
                                    ],
                                  ),
                                  Expanded(child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.end,
                                    children: [
                                      const Text('Người nhận', style: TextStyle(fontSize: 10, color: Colors.grey)),
                                      Text(debt['creditorName'] ?? '', style: const TextStyle(fontWeight: FontWeight.bold, fontSize: 14)),
                                    ],
                                  )),
                                ],
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                  ],
                ],
              );
            }
              ),
              
              // ==========================================
              // 🌟 TAB 4: BOX CHAT NHÓM
              // ==========================================
              if (!widget.isTemplate)
            Column(
              children: [
                Expanded(
                  child: Container(
                    color: Colors.blueGrey.shade50,
                    child: ListView.builder(
                      controller: _chatScrollController,
                      padding: const EdgeInsets.all(12),
                      itemCount: _chatMessages.length,
                      itemBuilder: (context, index) {
                        final chat = _chatMessages[index];
                        bool isMe = chat['userId'].toString() == _currentUserId.toString();

                        return Align(
                          alignment: isMe ? Alignment.centerRight : Alignment.centerLeft,
                          child: Container(
                            margin: const EdgeInsets.only(bottom: 12),
                            padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 10),
                            decoration: BoxDecoration(
                              color: isMe ? Colors.blue.shade600 : Colors.white,
                              borderRadius: BorderRadius.circular(16).copyWith(bottomRight: isMe ? const Radius.circular(0) : const Radius.circular(16), bottomLeft: isMe ? const Radius.circular(16) : const Radius.circular(0)),
                              boxShadow: const [BoxShadow(color: Colors.black12, blurRadius: 4, offset: Offset(0, 2))],
                            ),
                            child: Column(
                              crossAxisAlignment: isMe ? CrossAxisAlignment.end : CrossAxisAlignment.start,
                              children: [
                                if (!isMe) ...[
                                  Text(chat['username'] ?? 'Ẩn danh', style: TextStyle(fontWeight: FontWeight.bold, fontSize: 12, color: Colors.blueGrey.shade700)),
                                  const SizedBox(height: 4),
                                ],
                                Text(chat['message'], style: TextStyle(color: isMe ? Colors.white : Colors.black87, fontSize: 15)),
                                ],
                              ),
                            ),
                          );
                        },
                      ),
                    ),
                  ),
                  Container(
                    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 8),
                    decoration: const BoxDecoration(color: Colors.white, boxShadow: [BoxShadow(color: Colors.black12, blurRadius: 5, offset: Offset(0, -2))]),
                    child: Row(
                      children: [
                        Expanded(
                          child: TextField(
                            controller: _chatInputController,
                            decoration: InputDecoration(hintText: 'Nhập tin nhắn...', contentPadding: const EdgeInsets.symmetric(horizontal: 16, vertical: 12), border: OutlineInputBorder(borderRadius: BorderRadius.circular(24), borderSide: BorderSide.none), filled: true, fillColor: Colors.grey.shade200),
                            onSubmitted: (value) => _sendMessage(),
                          ),
                        ),
                        const SizedBox(width: 8),
                        CircleAvatar(radius: 22, backgroundColor: Colors.blue.shade600, child: IconButton(icon: const Icon(Icons.send, color: Colors.white, size: 20), onPressed: _sendMessage))
                      ],
                    ),
                  )
                ],
              ),
            ],
          ),

        // NÚT BẤM DƯỚI GÓC PHẢI (CHỈ HIỆN KHI LÀ TOUR THẬT)
        floatingActionButton: widget.isTemplate 
          ? null 
          : Builder(
              builder: (context) {
                final tabController = DefaultTabController.of(context);
                return AnimatedBuilder(
                  animation: tabController,
                  builder: (context, child) {
                    if (tabController.index == 0) {
                      return Column(
                        mainAxisAlignment: MainAxisAlignment.end,
                        crossAxisAlignment: CrossAxisAlignment.end,
                        children: [
                          if (_isOptimizing) 
                            const FloatingActionButton.extended(onPressed: null, label: Text('Đang tối ưu...'), icon: SizedBox(width: 16, height: 16, child: CircularProgressIndicator(color: Colors.white, strokeWidth: 2))),
                          if (!_isOptimizing)
                            FloatingActionButton.extended(
                              heroTag: 'btn_optimize', 
                              onPressed: _optimizeByAI, 
                              backgroundColor: Colors.purple, 
                              foregroundColor: Colors.white, 
                              icon: const Icon(Icons.auto_awesome), 
                              label: const Text('Tối ưu AI', style: TextStyle(fontWeight: FontWeight.bold))
                            ),
                          const SizedBox(height: 10),
                          FloatingActionButton.extended(heroTag: 'btn_add_day', onPressed: _showAddDayOptionsDialog, backgroundColor: primaryColor, foregroundColor: Colors.white, icon: const Icon(Icons.add_task), label: const Text('Thêm ngày', style: TextStyle(fontWeight: FontWeight.bold))),
                        ],
                      );
                    } else if (tabController.index == 2) {
                      return Padding(
                        padding: const EdgeInsets.only(left: 32.0), 
                        child: Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            FloatingActionButton.extended(heroTag: 'btn_fund', backgroundColor: Colors.green.shade600, foregroundColor: Colors.white, onPressed: _showAddFundDialog, icon: const Icon(Icons.add_chart), label: const Text('Nạp quỹ', style: TextStyle(fontWeight: FontWeight.bold))),
                            FloatingActionButton.extended(heroTag: 'btn_expense', backgroundColor: Colors.orange.shade600, foregroundColor: Colors.white, onPressed: _showAddExpenseDialog, icon: const Icon(Icons.receipt_long), label: const Text('Thêm chi phí', style: TextStyle(fontWeight: FontWeight.bold))),
                          ],
                        ),
                      );
                    } else {
                      return const SizedBox.shrink();
                    }
                  },
                );
              },
            ),

        // THANH MENU DƯỚI CÙNG (CHỈ DÀNH CHO BẢN ĐƯỢC CHIA SẺ)
        bottomNavigationBar: widget.isTemplate 
          ? SafeArea(
              child: Padding(
                padding: const EdgeInsets.all(16.0),
                child: ElevatedButton.icon(
                  style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white, minimumSize: const Size(double.infinity, 50), shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(12))),
                  icon: const Icon(Icons.add_to_photos),
                  label: const Text("Thêm vào Tour của tôi", style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold)),
                  onPressed: _showAddTourDialog,
                ),
              ),
            )
          : null,
      ),
    );
  }

  Future<void> _inviteMember(String userIdStr) async {
    int? userId = int.tryParse(userIdStr);
    if (userId == null) {
      ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('ID người dùng phải là số!')));
      return;
    }

    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/invite'),
        headers: headers,
        body: jsonEncode({
          'ItineraryId': widget.itineraryId,
          'InviteeUserId': userId,
        }),
      );

      if (response.statusCode == 200) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã gửi lời mời thành công!'), backgroundColor: Colors.green));
      } else {
        if (!mounted) return;
        final errorMsg = jsonDecode(response.body)['message'] ?? 'Lỗi không xác định';
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(errorMsg), backgroundColor: Colors.redAccent));
      }
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Lỗi kết nối: $e')));
    } finally {
      setState(() => _isLoading = false);
    }
  }


  // HÀM THĂNG CHỨC / GIÁNG CHỨC
  Future<void> _changeMemberRole(int targetUserId, String action) async {
    // action sẽ là 'promote' hoặc 'demote'
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/$action/${widget.itineraryId}/$targetUserId'),
        headers: headers,
      );

      if (response.statusCode == 200) {
        await _fetchFullItinerary(); // Tải lại danh sách
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Cập nhật chức vụ thành công!'), backgroundColor: Colors.green));
      } else {
        if (!mounted) return;
        final errorMsg = jsonDecode(response.body)['message'] ?? 'Lỗi không xác định';
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(errorMsg), backgroundColor: Colors.redAccent));
      }
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Lỗi kết nối: $e')));
    } finally {
      if (mounted) setState(() => _isLoading = false);
    }
  }


  // HÀM ĐUỔI THÀNH VIÊN
  Future<void> _kickMember(int targetUserId, String username) async {
    final confirm = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Đuổi thành viên'),
        content: Text('Bạn có chắc chắn muốn xóa "$username" khỏi chuyến đi này không?'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context, false), child: const Text('Hủy')),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: Colors.red, foregroundColor: Colors.white),
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Đuổi', style: TextStyle(color: Colors.white)),
          ),
        ],
      ),
    );

    if (confirm != true) return;

    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.delete(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryMembers/kick/${widget.itineraryId}/$targetUserId'),
        headers: headers,
      );

      if (response.statusCode == 200) {
        await _fetchFullItinerary(); 
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Đã gỡ thành viên khỏi chuyến đi!')));
      } else {
        if (!mounted) return;
        final errorMsg = jsonDecode(response.body)['message'] ?? 'Lỗi không xác định';
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(errorMsg), backgroundColor: Colors.redAccent));
      }
    } catch (e) {
       debugPrint(e.toString());
    } finally {
      if (mounted) setState(() => _isLoading = false);
    }
  }



  // HÀM GỌI API: NẠP THÊM QUỸ
  Future<void> _addFund(double amount) async {
    setState(() => _isLoading = true);
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.put(
        Uri.parse('${ApiConfig.baseUrl}/Itineraries/${widget.itineraryId}/add-fund'),
        headers: headers,
        body: jsonEncode({'Amount': amount}),
      );

      if (response.statusCode == 200) {
        await _fetchFullItinerary(); // Kéo lại dữ liệu
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Nạp quỹ thành công!'), backgroundColor: Colors.green));
      } else {
        setState(() => _isLoading = false);
      }
    } catch (e) {
      setState(() => _isLoading = false);
    }
  }


  // FORM NHẬP TIỀN NẠP QUỸ
  void _showAddFundDialog() {
    final amountController = TextEditingController();
    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Nạp Thêm Quỹ Nhóm', style: TextStyle(color: Colors.green)),
        content: TextField(
          controller: amountController,
          keyboardType: TextInputType.number,
          decoration: const InputDecoration(labelText: 'Số tiền nạp (VND)', border: OutlineInputBorder(), prefixIcon: Icon(Icons.account_balance)),
          autofocus: true,
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: Colors.green, foregroundColor: Colors.white),
            onPressed: () {
              Navigator.pop(context);
              if (amountController.text.isNotEmpty) {
                _addFund(double.tryParse(amountController.text) ?? 0);
              }
            },
            child: const Text('Nạp ngay'),
          ),
        ],
      ),
    );
  }

  void _showInviteDialog() {
    final userIdController = TextEditingController();

    showDialog(
      context: context,
      builder: (context) => AlertDialog(
        title: const Text('Thêm thành viên', style: TextStyle(color: primaryColor, fontWeight: FontWeight.bold)),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            const Text('Nhập ID của người dùng bạn muốn mời tham gia chuyến đi này.'),
            const SizedBox(height: 16),
            TextField(
              controller: userIdController,
              keyboardType: TextInputType.number,
              decoration: const InputDecoration(
                labelText: 'User ID',
                prefixIcon: Icon(Icons.person_search),
                border: OutlineInputBorder(),
              ),
              autofocus: true,
            ),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(context), child: const Text('Hủy')),
          ElevatedButton(
            style: ElevatedButton.styleFrom(backgroundColor: primaryColor, foregroundColor: Colors.white),
            onPressed: () {
              Navigator.pop(context);
              if (userIdController.text.isNotEmpty) {
                _inviteMember(userIdController.text);
              }
            },
            child: const Text('Gửi lời mời'),
          ),
        ],
      ),
    );
  }


  // GỌI API THÊM 1 NGÀY CỤ THỂ
  Future<void> _addSingleDay(DateTime selectedDate) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryDays'),
        headers: headers,
        body: jsonEncode({
          'ItineraryId': widget.itineraryId,
          'DayNumber': 0, // Backend sẽ tự tính lại số này
          'Date': selectedDate.toIso8601String(),
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 201) {
        if (!mounted) return;
        Navigator.pop(context); // Đóng hộp thoại
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Thêm ngày thành công!'), backgroundColor: Colors.green));
        _fetchFullItinerary(); // Load lại toàn bộ lịch trình
      } else {
        final error = jsonDecode(response.body)['message'] ?? 'Lỗi không xác định';
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(error), backgroundColor: Colors.red));
      }
    } catch (e) {
      debugPrint(e.toString());
    }
  }


  // GỌI API TẠO HÀNG LOẠT NGÀY
  Future<void> _generateMultipleDays(int numberOfDays, DateTime startDate) async {
    try {
      final headers = await ApiConfig.getHeaders();
      final response = await http.post(
        Uri.parse('${ApiConfig.baseUrl}/ItineraryDays/generate'),
        headers: headers,
        body: jsonEncode({
          'ItineraryId': widget.itineraryId,
          'NumberOfDays': numberOfDays,
          'StartDate': startDate.toIso8601String(),
        }),
      );

      if (response.statusCode == 200 || response.statusCode == 201) {
        if (!mounted) return;
        Navigator.pop(context); // Đóng hộp thoại
        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Tạo lịch trình thành công!'), backgroundColor: Colors.green));
        _fetchFullItinerary(); // Load lại toàn bộ lịch trình
      } else {
        final error = jsonDecode(response.body)['message'] ?? 'Lỗi không xác định';
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text(error), backgroundColor: Colors.red));
      }
    } catch (e) {
      debugPrint(e.toString());
    }
  }


  // UI: HỘP THOẠI CHỌN CHẾ ĐỘ THÊM NGÀY
  void _showAddDayOptionsDialog() {
    int selection = 1; // 1 = Thêm 1 ngày, 2 = Thêm nhiều ngày
    DateTime singleSelectedDate = DateTime.now();
    DateTime multiStartDate = DateTime.now();
    final TextEditingController daysCountController = TextEditingController(text: '3'); // Mặc định gợi ý 3 ngày

    showDialog(
      context: context,
      builder: (context) {
        return StatefulBuilder(
          builder: (context, setDialogState) {
            return AlertDialog(
              title: const Text('Thêm ngày du lịch', style: TextStyle(fontWeight: FontWeight.bold)),
              content: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    // --- OPTION 1: THÊM 1 NGÀY ---
                    RadioListTile<int>(
                      title: const Text('Thêm 1 ngày cụ thể', style: TextStyle(fontWeight: FontWeight.bold)),
                      value: 1,
                      groupValue: selection,
                      activeColor: Colors.blue,
                      onChanged: (val) => setDialogState(() => selection = val!),
                    ),
                    if (selection == 1)
                      Padding(
                        padding: const EdgeInsets.only(left: 48, bottom: 16),
                        child: OutlinedButton.icon(
                          icon: const Icon(Icons.calendar_today, size: 18),
                          label: Text('Chọn ngày: ${singleSelectedDate.day}/${singleSelectedDate.month}/${singleSelectedDate.year}'),
                          onPressed: () async {
                            final picked = await showDatePicker(
                              context: context,
                              initialDate: singleSelectedDate,
                              firstDate: DateTime(2000),
                              lastDate: DateTime(2100),
                            );
                            if (picked != null) {
                              setDialogState(() => singleSelectedDate = picked);
                            }
                          },
                        ),
                      ),

                    // --- OPTION 2: THÊM NHIỀU NGÀY ---
                    RadioListTile<int>(
                      title: const Text('Tạo nhiều ngày liên tiếp', style: TextStyle(fontWeight: FontWeight.bold)),
                      value: 2,
                      groupValue: selection,
                      activeColor: Colors.blue,
                      onChanged: (val) => setDialogState(() => selection = val!),
                    ),
                    if (selection == 2)
                      Padding(
                        padding: const EdgeInsets.only(left: 48),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            TextField(
                              controller: daysCountController,
                              keyboardType: TextInputType.number,
                              decoration: const InputDecoration(
                                labelText: 'Số ngày muốn tạo',
                                border: OutlineInputBorder(),
                                isDense: true,
                              ),
                            ),
                            const SizedBox(height: 12),
                            OutlinedButton.icon(
                              icon: const Icon(Icons.flight_takeoff, size: 18),
                              label: Text('Ngày bắt đầu: ${multiStartDate.day}/${multiStartDate.month}/${multiStartDate.year}'),
                              onPressed: () async {
                                final picked = await showDatePicker(
                                  context: context,
                                  initialDate: multiStartDate,
                                  firstDate: DateTime(2000),
                                  lastDate: DateTime(2100),
                                );
                                if (picked != null) {
                                  setDialogState(() => multiStartDate = picked);
                                }
                              },
                            ),
                          ],
                        ),
                      ),
                  ],
                ),
              ),
              actions: [
                TextButton(
                  onPressed: () => Navigator.pop(context),
                  child: const Text('Hủy', style: TextStyle(color: Colors.grey)),
                ),
                ElevatedButton(
                  style: ElevatedButton.styleFrom(backgroundColor: Colors.blue, foregroundColor: Colors.white),
                  onPressed: () {
                    // Xử lý khi bấm nút LƯU
                    if (selection == 1) {
                      _addSingleDay(singleSelectedDate);
                    } else {
                      int count = int.tryParse(daysCountController.text) ?? 0;
                      if (count > 0 && count <= 30) {
                        _generateMultipleDays(count, multiStartDate);
                      } else {
                        ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Số ngày phải từ 1 đến 30!'), backgroundColor: Colors.orange));
                      }
                    }
                  },
                  child: const Text('Xác nhận'),
                ),
              ],
            );
          },
        );
      },
    );
  }
}
