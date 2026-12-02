const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const {buildItineraryCalendar}=require('./load-planner-module.cjs')(path.join(__dirname,'../travel_planner_web/src/lib/itineraryCalendar.ts'));
const dir=path.join(__dirname,'../docs/evidence/trip51-quality-fix-20261110');
const full=JSON.parse(fs.readFileSync(path.join(dir,'generated-fixture.midnight.saved.json'),'utf8'));
const days=full.itineraryDays.map(d=>({date:d.date,dayNumber:d.dayNumber,destinations:d.itineraryDestinations}));
const result=buildItineraryCalendar(full.title,days,new Date('2026-11-10T14:00:00Z'),full.aiPlanningContext);
assert.equal(result.missingDuration,0);assert.equal(result.skipped,0);
const events=result.content.replace(/\r\n[ \t]/g,'').split('BEGIN:VEVENT').slice(1).map(text=>{
 const value=key=>text.match(new RegExp('^'+key+':(.*)$','m'))?.[1].trim();
 return {text,name:value('SUMMARY'),start:value('DTSTART'),end:value('DTEND')};
}).sort((a,b)=>a.start.localeCompare(b.start));
for(let i=0;i<events.length;i++){assert.ok(events[i].end>events[i].start);if(i)assert.ok(events[i-1].end<=events[i].start);}
const overnight=events.find(e=>e.name.startsWith('Chờ qua đêm'));
assert.ok(overnight);assert.match(overnight.text,/Chưa xác định nơi nghỉ/);assert.match(overnight.text,/không mặc định được sử dụng phòng/);
assert.equal(overnight.start,'20261130T180000Z');assert.equal(overnight.end,'20261201T000000Z');
assert.ok(!days[0].destinations.some(d=>['Thác Datanla','Hồ Tuyền Lâm'].includes(d.location?.name)));
assert.ok(days[1].destinations.some(d=>d.location?.name==='Thác Datanla'));
const checkout=events.find(e=>e.name==='Trả phòng'),packing=events.find(e=>e.name==='Thu xếp hành lý');
assert.ok(checkout&&packing&&packing.end<=checkout.start);
fs.writeFileSync(path.join(dir,'midnight.ics'),result.content);
console.log('PASS: midnight save/reopen -> ICS retains unresolved overnight reception, local check-in day, full-day southern visit and non-overlapping hotel logistics.');
