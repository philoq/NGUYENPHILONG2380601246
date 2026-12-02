import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

class TimeInputWidget extends StatefulWidget {
  final String? initialTime; // Định dạng "HH:mm" (24h) nhận từ C#
  final ValueChanged<String> onTimeChanged; // Trả về định dạng "HH:mm" cho C#

  const TimeInputWidget({Key? key, this.initialTime, required this.onTimeChanged}) : super(key: key);

  @override
  State<TimeInputWidget> createState() => _TimeInputWidgetState();
}

class _TimeInputWidgetState extends State<TimeInputWidget> {
  late TextEditingController _hourController;
  late TextEditingController _minuteController;
  late FocusNode _hourFocus;
  late FocusNode _minuteFocus;
  String _amPm = 'AM';

  @override
  void initState() {
    super.initState();
    _hourFocus = FocusNode();
    _minuteFocus = FocusNode();
    _hourController = TextEditingController();
    _minuteController = TextEditingController();

    _initTime();
  }

  // Chuyển đổi từ giờ C# (24h) sang giao diện (12h AM/PM)
  void _initTime() {
    if (widget.initialTime != null && widget.initialTime!.isNotEmpty) {
      try {
        List<String> parts = widget.initialTime!.split(':');
        int h = int.parse(parts[0]);
        int m = int.parse(parts[1]);

        if (h >= 12) {
          _amPm = 'PM';
          if (h > 12) h -= 12;
        } else {
          _amPm = 'AM';
          if (h == 0) h = 12;
        }

        _hourController.text = h.toString().padLeft(2, '0');
        _minuteController.text = m.toString().padLeft(2, '0');
      } catch (e) { debugPrint(e.toString()); }
    }
  }

  // Gộp giờ + phút + AM/PM thành giờ 24h để gửi về C#
  void _updateOutput() {
    int h = int.tryParse(_hourController.text) ?? 0;
    int m = int.tryParse(_minuteController.text) ?? 0;

    if (_amPm == 'PM' && h < 12) h += 12;
    if (_amPm == 'AM' && h == 12) h = 0;

    String formattedTime = '${h.toString().padLeft(2, '0')}:${m.toString().padLeft(2, '0')}';
    widget.onTimeChanged(formattedTime); // Bắn dữ liệu ra ngoài
  }

  @override
  void dispose() {
    _hourController.dispose();
    _minuteController.dispose();
    _hourFocus.dispose();
    _minuteFocus.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    // InputDecorator giúp Widget này nhìn y hệt như một TextField bình thường
    return InputDecorator(
      decoration: const InputDecoration(
        labelText: 'Giờ đến',
        border: OutlineInputBorder(),
        contentPadding: EdgeInsets.symmetric(horizontal: 12, vertical: 4),
      ),
      child: Row(
        children: [
          const Icon(Icons.access_time, color: Colors.grey, size: 20),
          const SizedBox(width: 8),
          
          // ======================= Ô NHẬP GIỜ =======================
          SizedBox(
            width: 35,
            child: TextField(
              controller: _hourController,
              focusNode: _hourFocus,
              keyboardType: TextInputType.number,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
              decoration: const InputDecoration(border: InputBorder.none, hintText: '00', isDense: true),
              inputFormatters: [
                LengthLimitingTextInputFormatter(2),
                FilteringTextInputFormatter.digitsOnly,
              ],
              onChanged: (val) {
                if (val.isNotEmpty) {
                  int num = int.tryParse(val) ?? 0;
                  // LOGIC QUAN TRỌNG: Nhập > 1 (tức là 2-9) hoặc đã đủ 2 số thì tự nhảy sang phút
                  if (num > 1 || val.length == 2) {
                    _hourFocus.unfocus();
                    FocusScope.of(context).requestFocus(_minuteFocus);
                  }
                }
                _updateOutput();
              },
            ),
          ),
          const Text(':', style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold)),
          
          // ======================= Ô NHẬP PHÚT =======================
          SizedBox(
            width: 35,
            child: TextField(
              controller: _minuteController,
              focusNode: _minuteFocus,
              keyboardType: TextInputType.number,
              textAlign: TextAlign.center,
              style: const TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
              decoration: const InputDecoration(border: InputBorder.none, hintText: '00', isDense: true),
              inputFormatters: [
                LengthLimitingTextInputFormatter(2),
                FilteringTextInputFormatter.digitsOnly,
              ],
              onChanged: (val) {
                if (val.length == 2) {
                  _minuteFocus.unfocus(); // Đủ 2 số thì ẩn bàn phím
                } else if (val.isEmpty) {
                  // Mẹo UX: Xóa hết phút thì tự lùi con trỏ về ô Giờ
                  _minuteFocus.unfocus();
                  FocusScope.of(context).requestFocus(_hourFocus);
                }
                _updateOutput();
              },
            ),
          ),
          
          const Spacer(), // Đẩy AM/PM sát lề phải
          
          // ======================= CHỌN AM / PM =======================
          DropdownButtonHideUnderline(
            child: DropdownButton<String>(
              value: _amPm,
              icon: const Icon(Icons.arrow_drop_down, color: Colors.blue),
              items: ['AM', 'PM'].map((String value) {
                return DropdownMenuItem<String>(
                  value: value,
                  child: Text(value, style: const TextStyle(fontWeight: FontWeight.bold, color: Colors.blue)),
                );
              }).toList(),
              onChanged: (String? newValue) {
                if (newValue != null) {
                  setState(() => _amPm = newValue);
                  _updateOutput();
                }
              },
            ),
          ),
        ],
      ),
    );
  }
}