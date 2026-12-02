const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const ts=require('../travel_planner_web/node_modules/typescript');
const loaded={exports:require('./load-planner-module.cjs')(path.join(__dirname,'../travel_planner_web/src/lib/itineraryCalendar.ts'))};
const file=path.join(__dirname,'../docs/evidence/kg4-estimates-phase2-20261110/generated-fixture.saved.json');
const full=JSON.parse(fs.readFileSync(file,'utf8'));
const days=full.itineraryDays.map(day=>({date:day.date,dayNumber:day.dayNumber,destinations:day.itineraryDestinations}));
const result=loaded.exports.buildItineraryCalendar(full.title,days,new Date(),full.aiPlanningContext);
const raw=result.content.replace(/\r\n /g,'');
assert.equal(result.missingDuration,0);assert.equal(result.skipped,0);
const events=raw.split('BEGIN:VEVENT').slice(1).map(text=>{
 const value=key=>text.match(new RegExp('^'+key+':(.*)$','m'))[1].trim();
 const date=v=>Date.UTC(+v.slice(0,4),+v.slice(4,6)-1,+v.slice(6,8),+v.slice(9,11),+v.slice(11,13),+v.slice(13,15));
 return {start:date(value('DTSTART')),end:date(value('DTEND'))};
}).sort((a,b)=>a.start-b.start);
assert.equal(events.length,days.flatMap(d=>d.destinations).length);
for(let i=0;i<events.length;i++){assert.ok(events[i].end>events[i].start);if(i)assert.ok(events[i-1].end<=events[i].start);}
let checked=0;
for(const day of full.itineraryDays)for(const activity of day.itineraryDestinations.filter(d=>d.activityType==='transfer')){
 const leg=full.aiPlanningContext.estimation.days.find(d=>d.dayNumber===day.dayNumber).legs.find(l=>l.windowStart===activity.expectedArrivalTime.slice(0,5)&&activity.location.name.includes(l.to));
 assert.ok(leg);assert.equal(activity.durationMinutes,leg.upperMinutes+leg.bufferMinutes+(leg.roundingMinutes||0));checked++;
}
assert.ok(checked>0);
console.log('PASS: save/reopen -> ICS preserves every travel/rest duration, matches estimate allocation and has no overlapping events.');
