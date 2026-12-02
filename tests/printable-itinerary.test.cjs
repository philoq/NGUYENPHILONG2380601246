const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const ts = require('../travel_planner_web/node_modules/typescript');
const React = require('../travel_planner_web/node_modules/react');
const { renderToStaticMarkup } = require('../travel_planner_web/node_modules/react-dom/server');
const base = path.join(__dirname, '../travel_planner_web/src');
const cache = new Map();
function load(relative) {
  if (cache.has(relative)) return cache.get(relative);
  const source = fs.readFileSync(path.join(base, relative), 'utf8');
  const js = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020, jsx: ts.JsxEmit.ReactJSX } }).outputText;
  const mod = { exports: {} };
  new Function('require','exports','module',js)(name => {
    if (name === 'react/jsx-runtime') return require('../travel_planner_web/node_modules/react/jsx-runtime');
    if (name === './PlanningPlaces') return { PlanningPlaces: () => null }; // Network-free fixture; location rendering is covered separately.
    if (name === './EstimatePanel') return load('components/trips/EstimatePanel.tsx');
    if (name === '@/lib/activityNotes' || name === './activityNotes') return load('lib/activityNotes.ts');
    if (name === '@/lib/itineraryCalendar') return load('lib/itineraryCalendar.ts');
    throw Error('Unexpected import '+name);
  },mod.exports,mod);
  cache.set(relative,mod.exports); return mod.exports;
}
const Component = load('components/trips/PrintableItinerary.tsx').default;
const estimation = JSON.parse(fs.readFileSync(path.join(__dirname,'../docs/evidence/kg4-estimates-phase2-20261110/generated-fixture.json'),'utf8')).estimation;
const destinations = Array.from({length:14},(_,i)=>({destinationId:i+1,expectedArrivalTime:`${String(6+i).padStart(2,'0')}:00`,durationMinutes:30,
  location:{name:i===0?'Café Tùng':'Hoạt động '+(i+1),address:'6 Khu Hòa Bình'},notes:'Lưu ý: mang áo mưa.\n<script>alert(1)</script>'}));
const trip = {title:'Đà Lạt 2 ngày · 2 người',itineraryDays:[
  {dayId:2,dayNumber:2,date:'2026-11-25',itineraryDestinations:[]},
  {dayId:1,dayNumber:1,date:'2026-11-24',itineraryDestinations:destinations}],aiPlanningContext:{estimation}};
const html = renderToStaticMarkup(React.createElement(Component,{trip}));
assert.equal((html.match(/class="print-activity"/g)||[]).length,14);
assert.ok(html.indexOf('24/11/2026')<html.indexOf('25/11/2026'));
assert.ok(html.includes('06:00–06:30 · 30 phút'));
assert.ok(html.includes('Café Tùng') && html.includes('mang áo mưa'));
assert.ok(html.includes('&lt;script&gt;') && !html.includes('<script>'));
assert.ok(html.includes('Chưa có hoạt động.'));
assert.ok(html.includes('Không bao gồm chi phí lưu trú.'));
assert.ok(html.includes('Các khoản chưa tính và giả định'));
for(const details of html.matchAll(/<details([^>]*)>/g)) assert.match(details[1],/open=""/);
assert.ok(!html.includes('<button') && !html.includes('<nav'));
assert.equal(renderToStaticMarkup(React.createElement(Component,{})),'');
const outdated = renderToStaticMarkup(React.createElement(Component,{trip:{...trip,aiPlanningContext:{estimation:{...estimation,scheduleStatus:'outdated'}}}}));
assert.ok(outdated.includes('Lịch đã thay đổi'));
assert.ok(!outdated.includes('Dự trù khoản cốt lõi đã tính'));
console.log('Printable itinerary: full days/activities, times, notes, expanded assumptions, escaping, stale-estimate warning passed.');
