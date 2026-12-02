const assert = require('node:assert/strict');
const fs = require('node:fs');
const ts = require('../travel_planner_web/node_modules/typescript');
const { buildItineraryCalendar, activityTimeRange } = require('./load-planner-module.cjs')(require('node:path').join(__dirname, '../travel_planner_web/src/lib/itineraryCalendar.ts'));
const event = (id, time, minutes) => ({ destinationId: id, expectedArrivalTime: time, durationMinutes: minutes,
  location: { name: `Điểm ${id}`, address: 'Đà Lạt, Việt Nam', latitude: 11.94, longitude: 108.44 } });
const result = buildItineraryCalendar('Mẫu, thử; nghiệm', [{ date: '2026-11-11', destinations: [
  event(1, '08:00', 30), event(2, '08:30', 120), event(3, '13:30', 90), event(4, '18:00', null)
] }], new Date('2026-11-10T00:00:00Z'));
const unfolded = result.content.replace(/\r\n /g, '');
const events = unfolded.split('BEGIN:VEVENT').slice(1).map(s => s.split('END:VEVENT')[0]);
assert.match(events[0], /DTSTART:20261111T010000Z\r\nDTEND:20261111T013000Z/);
assert.match(events[1], /DTSTART:20261111T013000Z\r\nDTEND:20261111T033000Z/);
assert.match(events[2], /DTEND:20261111T080000Z/);
assert.ok(!events[3].includes('DTEND:'));
assert.match(events[3], /Chưa có thời lượng/);
assert.equal(result.missingDuration, 1);
assert.equal(result.skipped, 0);
assert.equal(activityTimeRange('08:30:00', 120), '08:30–10:30 · 120 phút');
assert.equal(activityTimeRange('08:30:00', null), '08:30 · Chưa có thời lượng');
assert.equal(activityTimeRange('23:30:00', 90), '23:30–01:00 (+1 ngày) · 90 phút');
for (const line of result.content.split('\r\n')) assert.ok(Buffer.byteLength(line, 'utf8') <= 75);
const escaped = buildItineraryCalendar('T', [{ date: '2026-11-11', destinations: [{ ...event(1, '09:00', 60),
  notes: 'Nên mang áo mưa.\nBEGIN:VEVENT\nThông tin, dài; ' + 'Đà Lạt 🌿 '.repeat(50) }] }]);
const text = escaped.content.replace(/\r\n /g, '');
assert.equal((text.match(/^BEGIN:VEVENT$/gm) || []).length, 1);
assert.ok(text.includes('\\nBEGIN:VEVENT\\n'));
assert.ok(text.includes('Đà Lạt\\, Việt Nam'));
assert.ok(text.includes('GEO:11.94;108.44'));
for (const line of escaped.content.split('\r\n')) assert.ok(Buffer.byteLength(line, 'utf8') <= 75);
assert.equal(buildItineraryCalendar('T', [{ date: '2026-11-11', destinations: [event(1, '25:00', 60)] }]).skipped, 1);
console.log('PASS: calendar duration 30/90/120, non-overlap boundaries, legacy unknown, Vietnam timezone, Unicode folding and ICS escaping.');
const fixturePath = process.argv.find(arg => arg.startsWith('--fixture='))?.slice('--fixture='.length);
if (fixturePath) {
  const full = JSON.parse(fs.readFileSync(fixturePath, 'utf8'));
  const calendar = buildItineraryCalendar(full.title, full.itineraryDays.map(day => ({ date: day.date, destinations: day.itineraryDestinations })));
  const raw = calendar.content.replace(/\r\n /g, '');
  assert.equal(calendar.missingDuration, 0);
  assert.match(raw, /DTSTART:20261201T030000Z\r\nDTEND:20261201T043000Z/);
  assert.equal(full.aiPlanningContext.selectedPlaces.find(p => p.role === 'accommodation').catalogId, 2);
  assert.equal(full.itineraryDays[0].itineraryDestinations[0].durationMinutes, 90);
  console.log('PASS: actual backend save/reopen fixture -> ICS retains 90 minutes and selected hotel/transport IDs.');
}
