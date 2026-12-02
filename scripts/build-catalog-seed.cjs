const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');
const previous = JSON.parse(fs.readFileSync(path.join(root, 'travel_planner_api/Data/dalat-places.json'), 'utf8'));
const points = JSON.parse(fs.readFileSync(path.join(root, 'travel_planner_api/Data/dalat-map-points.json'), 'utf8').replace(/^\uFEFF/, ''));
const aliases = {
  'xuan-huong': ['Xuan Huong Lake'], market: ['Dalat Market'], 'linh-son': ['Linh Son Pagoda'],
  domaine: ['Domaine de Marie Church'], 'cafe-tung': ['Cafe Tung', 'Cà phê Tùng'],
  'la-viet': ['Là Việt Coffee', 'Cà phê Là Việt'], datanla: ['Datanla Waterfall'],
  'truc-lam': ['Truc Lam Monastery'], 'tuyen-lam': ['Tuyen Lam Lake'],
  'linh-phuoc': ['Linh Phuoc Pagoda'], station: ['Dalat Railway Station', 'Ga xe lửa Đà Lạt']
};
const items = previous.places.map(p => {
  const point = points.find(x => x.id === p.id);
  return { seedKey: 'dalat:' + p.id, name: p.name, address: p.area, city: 'Đà Lạt',
    kind: ['cafe-tung', 'la-viet'].includes(p.id) ? 'cafe' : 'attraction', area: p.area,
    suggestedMinutes: p.minutes, aliases: aliases[p.id] || [], sourceUrl: p.source || previous.source,
    sourceReviewedOn: previous.reviewedOn, verificationScope: 'name_only',
    latitude: point?.latitude ?? null, longitude: point?.longitude ?? null };
});
// Only names/identities from the cited public pages. No copied descriptions, prices,
// opening hours, images or inferred coordinates. Every imported row starts pending.
const tourism = 'https://visitlamdong.vn/en/places';
const extra = [
  ['langbiang', 'Khu du lịch Langbiang', 'attraction', ['Langbiang'], tourism],
  ['crazy-house', 'Biệt thự Hằng Nga', 'attraction', ['Crazy House', 'Hang Nga Guesthouse'], 'https://visitlamdong.vn/en/bietthuhangnga'],
  ['palace-2', 'Dinh II Đà Lạt', 'attraction', ['King Palace II'], tourism],
  ['tunnel', 'Đường hầm điêu khắc Đà Lạt', 'attraction', ['Sculpture Tunnel', 'Đà Lạt Star'], tourism],
  ['van-thanh', 'Làng hoa Vạn Thành', 'attraction', ['Van Thanh Flower Village'], tourism],
  ['valley-love', 'Thung lũng Tình Yêu', 'attraction', ['Valley of Love'], tourism],
  ['flower-garden', 'Vườn hoa thành phố Đà Lạt', 'attraction', ['Dalat Flower Garden'], tourism],
  ['lam-vien', 'Quảng trường Lâm Viên', 'attraction', ['Lam Vien Square'], tourism],
  ['cu-lan', 'Làng Cù Lần', 'attraction', ['Cu Lan Village'], tourism],
  ['mongo-land', 'Mongo Land Đà Lạt', 'attraction', ['Mongo Land Dalat'], tourism],
  ['ana-mandara', 'Ana Mandara Villas Dalat', 'hotel', ['Ana Mandara Đà Lạt'], previous.source],
  ['dalat-palace', 'Dalat Palace Hotel', 'hotel', ['Khách sạn Dalat Palace'], previous.source],
  ['leuleu', 'Leuleu Hostels', 'hotel', ['Lều Lều Hostel'], previous.source],
  ['marigold', 'Marigold Hotel Dalat', 'hotel', ['Khách sạn Marigold Đà Lạt'], 'https://www.marigoldhotel.vn/'],
  ['thuy-ta', 'Nhà hàng Thủy Tạ', 'restaurant', ['Thuy Ta Restaurant'], 'https://visitlamdong.vn/en/restaurants'],
  ['hoan-kiet', 'Nhà hàng Hoàn Kiệt', 'restaurant', ['Hoan Kiet Restaurant'], 'https://visitlamdong.vn/en/restaurants'],
  ['fungi-chingu', 'Fungi Chingu - Nguyễn Thị Minh Khai', 'restaurant', ['Fungi Chingu Nguyễn Thị Minh Khai'], 'https://visitlamdong.vn/en/restaurants'],
  ['deja-vu', 'Nhà hàng Deja Vu', 'restaurant', ['Deja Vu Restaurant'], 'https://visitlamdong.vn/en/restaurants'],
  ['sushi-mimi', 'Sushi Mimi - Bùi Thị Xuân', 'restaurant', ['Sushi Mimi Bùi Thị Xuân'], 'https://visitlamdong.vn/en/restaurants']
];
for (const [id, name, kind, alternate, sourceUrl] of extra) items.push({
  seedKey: 'dalat:' + id, name, kind, city: 'Đà Lạt', address: '', area: '', aliases: alternate,
  sourceUrl, sourceReviewedOn: '2026-10-25', verificationScope: 'name_only'
});
// Explicit addresses visible on the cited primary pages, not extrapolated from a map.
Object.assign(items.find(p => p.seedKey === 'dalat:marigold'), {
  address: '83 Bùi Thị Xuân, phường Xuân Hương - Đà Lạt, Lâm Đồng', houseNumber: '83', street: 'Bùi Thị Xuân', verificationScope: 'name_address'
});
Object.assign(items.find(p => p.seedKey === 'dalat:fungi-chingu'), {
  address: '01 Nguyễn Thị Minh Khai, Đà Lạt', houseNumber: '01', street: 'Nguyễn Thị Minh Khai', verificationScope: 'name_address'
});
Object.assign(items.find(p => p.seedKey === 'dalat:sushi-mimi'), {
  address: '103 Bùi Thị Xuân, Đà Lạt', houseNumber: '103', street: 'Bùi Thị Xuân', verificationScope: 'name_address'
});
const target = path.join(root, 'travel_planner_api/Data/dalat-catalog-seed.json');
fs.writeFileSync(target, JSON.stringify({ items, commit: false }, null, 2) + '\n');
console.log(`Prepared ${items.length} pending catalog entries.`);
