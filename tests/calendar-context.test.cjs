const fs=require('node:fs'), path=require('node:path'), assert=require('node:assert/strict');
const {buildItineraryCalendar}=require('./load-planner-module.cjs')(path.join(__dirname,'../travel_planner_web/src/lib/itineraryCalendar.ts'));
const full=JSON.parse(fs.readFileSync(path.join(__dirname,'../docs/evidence/kg4-estimates-phase2-20261110/generated-fixture.saved.json'),'utf8'));
const days=full.itineraryDays.map(d=>({date:d.date,dayNumber:d.dayNumber,destinations:d.itineraryDestinations}));
const exportText=(context=full.aiPlanningContext)=>buildItineraryCalendar(full.title,days,new Date('2026-11-10T00:00:00Z'),context).content.replace(/\r\n /g,'');
const events=exportText().split('BEGIN:VEVENT').slice(1);
assert.equal(events.length,days.flatMap(d=>d.destinations).length);
const hotel=full.aiPlanningContext.selectedPlaces.find(p=>p.role==='accommodation');
for(const name of ['Nhận phòng','Trả phòng']) {
  const event=events.find(e=>e.includes('SUMMARY:'+name+'\r\n'));
  assert.ok(event.includes('LOCATION:'+hotel.name));
  assert.ok(event.includes('GEO:'+hotel.latitude+';'+hotel.longitude));
}
assert.ok(events.find(e=>e.includes('SUMMARY:Đến Đà Lạt')).includes('LOCATION:Bến xe mô phỏng'));
assert.ok(events.find(e=>e.includes('SUMMARY:Di chuyển ra điểm khởi hành')).includes('LOCATION:Bến xe mô phỏng'));
const meal=events.find(e=>e.includes('SUMMARY:Ăn trưa\r\n'));
assert.match(meal,/LOCATION:\r\n/); // Do not invent a restaurant location from the hotel.
assert.match(meal,/Khoản cốt lõi dự trù:/);
assert.match(exportText(),/Chi tiêu tùy chọn:/);
assert.match(exportText(),/Dự trù cả chuyến \/ cả nhóm: cốt lõi/);
assert.equal((exportText().match(/Dự trù cả chuyến \/ cả nhóm:/g)||[]).length,1,'trip budget scope is exported once, not once per day');
assert.match(exportText(),/Không bao gồm chi phí lưu trú/);
assert.match(exportText(),/Chi phí chặng dự trù:/);
assert.doesNotMatch(exportText(),/Chưa áp dụng kiểm tra KG cho loại hoạt động này|NaN|undefined/);
// Each cost is bound to the persisted activity order/name, not a broad name guess.
const changed=structuredClone(full.aiPlanningContext);changed.estimation.scheduleStatus='outdated';
assert.doesNotMatch(exportText(changed),/Dự trù cả chuyến|Khoản cốt lõi dự trù:|Chi phí chặng dự trù:/);
assert.match(exportText(changed),/dự trù cũ không còn phù hợp/);
assert.ok(!exportText(changed).includes('LOCATION:'+hotel.name));
const unknown=structuredClone(full.aiPlanningContext);
unknown.selectedPlaces.forEach(p=>{p.latitude=null;p.longitude=null;});
const unknownHotel=exportText(unknown).split('BEGIN:VEVENT').find(e=>e.includes('SUMMARY:Nhận phòng\r\n'));
assert.ok(unknownHotel.includes('LOCATION:'+hotel.name));assert.ok(!unknownHotel.includes('GEO:'));
assert.doesNotMatch(exportText(null),/Dự trù cả chuyến|NaN|undefined/);
const {travellerNotes}=require('./load-planner-module.cjs')(path.join(__dirname,'../travel_planner_web/src/lib/activityNotes.ts'));
assert.equal(travellerNotes('Nên mang áo mưa.\nKiểm tra KG khi lưu: Chưa áp dụng kiểm tra KG cho loại hoạt động này.\nĐiều kiện thực hiện: quay về trước 14:00.'),
  'Nên mang áo mưa.\nĐiều kiện thực hiện: quay về trước 14:00.');
assert.match(travellerNotes('Kiểm tra KG khi lưu: Giờ chưa rõ; giá chưa rõ.'),/Giờ chưa rõ/);
for(const suffix of ['tight','unknown','comfort']) {
  const scenario=JSON.parse(fs.readFileSync(path.join(__dirname,`../docs/evidence/kg4-estimates-phase2-20261110/generated-fixture.${suffix}.saved.json`),'utf8'));
  const calendar=buildItineraryCalendar(scenario.title,scenario.itineraryDays.map(d=>({date:d.date,dayNumber:d.dayNumber,destinations:d.itineraryDestinations})),new Date(),scenario.aiPlanningContext);
  assert.equal(calendar.skipped,0);assert.equal(calendar.missingDuration,0);
  const raw=calendar.content.replace(/\r\n /g,'');assert.doesNotMatch(raw,/NaN|undefined/);
  const all=scenario.itineraryDays.flatMap(d=>d.itineraryDestinations);
  assert.equal(raw.split('BEGIN:VEVENT').length-1,all.length);
  const stamps=raw.split('BEGIN:VEVENT').slice(1).map(e=>({
    start:e.match(/^DTSTART:(.*)$/m)[1].trim(),end:e.match(/^DTEND:(.*)$/m)[1].trim()
  })).sort((a,b)=>a.start.localeCompare(b.start));
  for(let i=0;i<stamps.length;i++) {
    assert.ok(stamps[i].start<stamps[i].end);
    if(i)assert.ok(stamps[i-1].end<=stamps[i].start);
  }
  if(suffix==='tight') assert.ok(!all.some(d=>d.activityType==='visit' && d.location.name==='Café Tùng'));
  if(suffix==='unknown') {
    const legs=scenario.aiPlanningContext.estimation.days.flatMap(d=>d.legs);
    assert.ok(legs.some(l=>l.status==='unknown'&&l.cost===null));
    const checkin=raw.split('BEGIN:VEVENT').find(e=>e.includes('SUMMARY:Nhận phòng\r\n'));
    assert.ok(checkin.includes('LOCATION:Marigold'));assert.ok(!checkin.includes('GEO:'));
  }
  if(suffix==='comfort') {
    assert.match(raw,/Giờ ăn đề xuất/);
    assert.match(raw,/Giữ ít nhất 15 phút nghỉ sau chặng dài/);
    const dinner=all.find(d=>d.location.name==='Ăn tối');
    assert.equal(dinner.expectedArrivalTime.slice(0,5),'18:15');
    const recoveryEvents=all.filter(d=>d.location.name==='Nghỉ sau chặng dài');
    assert.equal(recoveryEvents.length,2);assert.ok(recoveryEvents.every(d=>d.durationMinutes===15));
  }
}
console.log('PASS: saved snapshot -> ICS preserves selected hotel/station identities, cost scope and cautions; no invented meal coordinates or stale prices.');
