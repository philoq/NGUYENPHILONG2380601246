const fs = require('fs');

// --- 1. Update detail_screen.dart ---
const detailFile = 'c:\\DoAnCoSo\\travel_planner_app\\lib\\screens\\detail_screen.dart';
let detailContent = fs.readFileSync(detailFile, 'utf8');

// The invite API payload needs to change from InviteeUserId: int to InviteeIdOrUsername: string.
detailContent = detailContent.replace(
  /jsonEncode\(\{\s*'ItineraryId': widget\.itineraryId,\s*'InviteeUserId': int\.parse\(_inviteCtrl\.text\),\s*\}\)/g,
  "jsonEncode({ 'ItineraryId': widget.itineraryId, 'InviteeIdOrUsername': _inviteCtrl.text.trim(), })"
);

// The dialog text
detailContent = detailContent.replace(
  "'Nhập ID của người dùng bạn muốn mời tham gia chuyến đi này.'",
  "'Nhập ID hoặc Tên người dùng của người bạn muốn mời tham gia chuyến đi này.'"
);

// The TextField inside dialog
detailContent = detailContent.replace(
  "keyboardType: TextInputType.number,",
  "keyboardType: TextInputType.text,"
);
detailContent = detailContent.replace(
  "labelText: 'User ID',",
  "labelText: 'User ID hoặc Tên người dùng',"
);

fs.writeFileSync(detailFile, detailContent);
console.log('detail_screen.dart updated');
