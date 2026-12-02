const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const ts=require('../travel_planner_web/node_modules/typescript'),React=require('../travel_planner_web/node_modules/react');
const {renderToStaticMarkup}=require('../travel_planner_web/node_modules/react-dom/server');
const source=fs.readFileSync(path.join(__dirname,'../travel_planner_web/src/components/trips/PlanSnapshotHistory.tsx'),'utf8');
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.CommonJS,target:ts.ScriptTarget.ES2020,jsx:ts.JsxEmit.ReactJSX}}).outputText;
let state=[],cursor=0;const loaded={exports:{}};
new Function('require','exports','module',js)(name=>name==='react'?{...React,useState:()=>[state[cursor++],()=>{}]}:
 name==='@/lib/axiosClient'?{default:{get:()=>{throw Error('SSR must not request history automatically');}}}:
 name==='@/lib/api'?{getUserId:()=>1}:
 name==='@/lib/plannerDraft'?require('./load-planner-module.cjs')(path.join(__dirname,'../travel_planner_web/src/lib/plannerDraft.ts')):
 require('../travel_planner_web/node_modules/'+name),loaded.exports,loaded);
const render=(rows,error='',proposal=null)=>{state=[rows,false,error,proposal];cursor=0;return renderToStaticMarkup(React.createElement(loaded.exports.default,{itineraryId:53}));};
assert.match(render(null),/Xem lịch sử/);assert.match(render([]),/chưa có lịch sử/);
const row={id:'sample',stage:'generation',capturedAt:'2026-11-10T12:00:00Z',version:'v1',timelineStatus:'changed',candidateCount:22,
 model:{provider:'Ollama',model:'<script>alert(1)</script>',outcome:'accepted'},payloadJson:'SECRET_SOURCE_PAYLOAD'};
const html=render([row]);assert.match(html,/Lúc tạo phương án/);assert.match(html,/mốc giờ hiện tại khác/);
assert.ok(!html.includes('<script>')&&!html.includes('SECRET_SOURCE_PAYLOAD'));assert.match(html,/&lt;script&gt;/);
assert.match(render([{...row,stage:'save_only',model:null}]),/không có biên nhận lúc tạo/);
const decisions=render([{...row,candidateDecisions:[{catalogId:39,decision:'dropped_timing',modelRank:1}]}]);
assert.match(decisions,/Danh mục #39/);assert.match(decisions,/Bỏ vì không đủ thời gian/);assert.match(decisions,/Ollama #1/);
const named=render([{...row,candidateDecisions:[{catalogId:39,currentName:'Thác Prenn',decision:'dropped_timing',schedulerSteps:[{dayNumber:2,stage:'selection',code:'selected_initially',reason:'Được chọn ban đầu.'}]}]}]);
assert.match(named,/Thác Prenn · #39/);assert.match(named,/Chuỗi xét và kiểm tra/);assert.match(named,/Được chọn ban đầu/);
const lake={catalogId:35,currentName:'Hồ Than Thở',decision:'short_day_area',modelRank:2,schedulerSteps:[
 {dayNumber:1,stage:'filter',code:'short_day_area',reason:'Khác khu vực ngày 1.'},
 {dayNumber:2,stage:'selection',code:'window_insufficient',reason:'Không vừa khung ngày 2.'},
 {dayNumber:3,stage:'filter',code:'short_day_area',reason:'Khác khu vực ngày 3.'}]};
const aggregate=render([{...row,days:3,candidateDecisions:[lake]}]);
assert.match(aggregate,/Không xếp được trong các khung giờ đã xét của chuyến/);assert.match(aggregate,/Không vừa khung ngày 2/);assert.match(aggregate,/Ollama #2/);
assert.ok(!render([{...row,days:3,candidateDecisions:[{...lake,schedulerSteps:lake.schedulerSteps.slice(0,2)}]}]).includes('Không xếp được trong các khung giờ đã xét của chuyến'));
const capacity={...lake,schedulerSteps:lake.schedulerSteps.map(s=>s.dayNumber===2?{...s,stage:'capacity',code:'not_considered_capacity',reason:'Đã đủ số điểm.'}:s)};
assert.match(render([{...row,days:3,candidateDecisions:[capacity]}]),/lý do khác nhau theo ngày/);
assert.match(render(null,'Không đọc được lịch sử'),/Không đọc được lịch sử/);
const proposal={title:'Phương án thử',planningInput:{startDate:'2026-12-01'},warnings:['<script>unsafe</script>'],estimation:{total:{lower:1000,upper:2000}},
 days:[{dayNumber:1,destinations:[{locationName:'Điểm thử',expectedArrivalTime:'09:00',durationMinutes:60}]}]};
const preview=render([row],'',proposal);assert.match(preview,/Lưu thành chuyến mới/);assert.match(preview,/Giả định và lưu ý/);assert.match(preview,/Điểm thử/);
assert.ok(!preview.includes('<script>'));assert.match(preview,/&lt;script&gt;unsafe/);
console.log('PASS: snapshot history distinguishes legacy/create/save, manual timeline changes and escaped model metadata without raw source payload.');
