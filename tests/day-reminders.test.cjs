const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const ts = require('../travel_planner_web/node_modules/typescript');
for (const app of ['travel_planner_web', 'travel_planner_host_web']) {
  const source = fs.readFileSync(path.join(__dirname, '..', app, 'src/lib/dayReminders.ts'), 'utf8');
  const js = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText;
  const moduleObject = { exports: {} };
  new Function('exports', 'module', js)(moduleObject.exports, moduleObject);
  const { extractDayReminders } = moduleObject.exports;
  const advice = 'Nếu trời mưa, nên mang áo mưa hoặc dù.';
  const result = extractDayReminders([
    { notes: 'Tham quan và chụp ảnh trong 2 giờ. ' + advice, location: { name: 'Biển' } },
    { notes: advice + '\nNên đặt vé trước khi đến.', location: { name: 'Bảo tàng' } },
    { notes: null },
  ]);
  assert.equal(result.length, 2);
  assert.equal(result[0].text, advice);
  assert.deepEqual(result[0].locations, ['Biển', 'Bảo tàng']);
  assert.equal(extractDayReminders([{ notes: 'Tham quan bảo tàng. Chi phí 100.000 đồng. Di chuyển 15 phút.' }]).length, 0);
  assert.equal(extractDayReminders([{ notes: 'Không nên bơi khi sóng lớn.' }])[0].text, 'Không nên bơi khi sóng lớn.');
  assert.equal(extractDayReminders([]).length, 0);
  const allocationNotes = 'Chạy xe ước lượng 2–7 phút + dự phòng 10 phút. Gồm thêm 13 phút làm tròn/đệm chuyển tiếp.\nGồm thêm 6 phút đệm chuyển tiếp.\nPhân bổ dự trù: chạy xe 4–15 phút + dự phòng 10 phút; giữ riêng 20 phút chuẩn bị/thủ tục.\nKhoảng nghỉ/chuẩn bị còn lại sau khi đã dành thời gian di chuyển dự trù.\nNên mặc trang phục kín đáo.\nĐiều kiện thực hiện: Cần có mặt tại nơi ở lúc 14:00 để nhận phòng.';
  const allocation = extractDayReminders([{notes: allocationNotes}]);
  assert.equal(allocation.length, 2);
  assert.ok(allocation.some(r => r.text.includes('trang phục kín đáo')));
  assert.ok(allocation.some(r => r.text.includes('14:00')));
  if (app === 'travel_planner_web') {
    const compact = extractDayReminders([{ notes: 'Kiểm tra KG khi lưu: Giờ chưa rõ; giá chưa rõ. Cần kiểm tra tuyến.\nDự phòng 30 phút để di chuyển và chuẩn bị.\nGợi ý tùy chọn: Nên kiểm tra giờ mở cửa trước khi chọn.\n' + advice }]);
    assert.deepEqual(compact.map(r => r.text), [advice]);
    const important = extractDayReminders([{ notes: 'Kiểm tra KG khi lưu: Giờ chưa rõ. Lưu ý nguồn tham khảo, chưa xác minh ngày đi: Cơ sở tạm dừng tiếp đón khách.' }]);
    assert.ok(important.some(r => r.text.includes('tạm dừng tiếp đón')));
  }
  console.log(`PASS: ${app}: advice filtering, deduplication, source locations, conditional wording and empty notes`);
}
