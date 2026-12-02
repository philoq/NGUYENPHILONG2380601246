const fs = require('node:fs'), path = require('node:path'), assert = require('node:assert/strict');
const { buildItineraryCalendar } = require('./load-planner-module.cjs')(path.join(__dirname, '../travel_planner_web/src/lib/itineraryCalendar.ts'));
const dir = path.join(__dirname, '../docs/evidence/trip50-checkout-fix-20261110');
const full = JSON.parse(fs.readFileSync(path.join(dir, 'generated-fixture.unknown-checkout.saved.json'), 'utf8'));
const days = full.itineraryDays.map(d => ({ date: d.date, dayNumber: d.dayNumber, destinations: d.itineraryDestinations }));
const result = buildItineraryCalendar(full.title, days, new Date('2026-11-10T13:00:00Z'), full.aiPlanningContext);
assert.equal(result.missingDuration, 0); assert.equal(result.skipped, 0);
const raw = result.content.replace(/\r\n[ \t]/g, '');
const events = raw.split('BEGIN:VEVENT').slice(1).map(text => {
  const field = name => text.match(new RegExp('^' + name + ':(.*)$', 'm'))?.[1].trim();
  return { text, name: field('SUMMARY'), start: field('DTSTART'), end: field('DTEND') };
}).sort((a, b) => a.start.localeCompare(b.start));
for (let i = 0; i < events.length; i++) {
  assert.ok(events[i].end > events[i].start);
  if (i) assert.ok(events[i - 1].end <= events[i].start, `${events[i - 1].name} overlaps ${events[i].name}`);
}
const packing = events.filter(e => e.name === 'Thu xếp hành lý');
const checkout = events.filter(e => e.name === 'Trả phòng');
assert.equal(packing.length, 1); assert.equal(checkout.length, 1);
assert.ok(packing[0].end <= checkout[0].start);
assert.match(checkout[0].text, /Giờ trả phòng chưa xác định/);
assert.match(checkout[0].text, /LOCATION:Dalat Palace Hotel/);
assert.match(packing[0].text, /GEO:11\.937626;108\.440385/);
const returnLeg = events.find(e => e.name.includes('→ Dalat Palace Hotel') && e.start.slice(0, 8) === checkout[0].start.slice(0, 8));
assert.ok(returnLeg && returnLeg.end <= packing[0].start, 'hotel return must finish before packing');
const departure = events.find(e => e.name === 'Di chuyển ra điểm khởi hành');
assert.ok(checkout[0].end <= departure.start);
fs.writeFileSync(path.join(dir, 'unknown-checkout.ics'), result.content);
console.log('PASS: unknown-checkout save/reopen -> ICS keeps hotel return, packing, proposed checkout, hotel coordinates and no overlapping events.');
