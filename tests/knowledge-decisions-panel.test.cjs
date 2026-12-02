const fs=require('node:fs'),assert=require('node:assert/strict');
const ts=require('../travel_planner_web/node_modules/typescript'),React=require('../travel_planner_web/node_modules/react');
const {renderToStaticMarkup}=require('../travel_planner_web/node_modules/react-dom/server');
const source=fs.readFileSync('travel_planner_admin_web/src/components/catalog/KnowledgeDecisionPanel.tsx','utf8');
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.CommonJS,target:ts.ScriptTarget.ES2020,jsx:ts.JsxEmit.ReactJSX}}).outputText;
let states=[],cursor=0;const loaded={exports:{}};
new Function('require','exports','module',js)(name=>name==='react'?{...React,useState:()=>[states[cursor++],()=>{}]}:
 name==='@/lib/axiosClient'?{default:{get:()=>{throw Error('SSR must not fetch');},post:()=>{throw Error('SSR must not write');}}}:require('../travel_planner_web/node_modules/'+name),loaded.exports,loaded);
const render=(report=null,run=null,note='')=>{states=[report,run,[],note,false,'',1];cursor=0;return renderToStaticMarkup(React.createElement(loaded.exports.default));};
assert.match(render(),/chưa được công bố/);assert.match(render(),/chưa xác nhận độ chính xác/);
const report={token:'opaque',limit:20,version:'fixture',items:[{externalId:'Q100',label:'<img onerror=unsafe>',decision:'manual_review',reasons:['coordinate_precision_too_coarse'],targets:[]}],counts:{manual_review:1},hasNext:false,publicationEnabled:false};
const html=render(report);assert.match(html,/Tọa độ nguồn quá thô/);assert.match(html,/Lưu lô chạy thử/);assert.ok(!html.includes('<img onerror'));
const run={id:'run',payloadHash:'hash',status:'recorded_dry_run',isCurrentPreview:false,report};
assert.match(render(report,run),/Nguồn hoặc danh mục hiện tại khác lô này/);assert.match(render(report,run),/disabled=""/);
assert.ok(!render(report,{...run,status:'retracted'}).includes('Lý do thu hồi'));
assert.ok(!render(report,run).includes('>Lưu lô chạy thử<'));
console.log('PASS: KG-6.3 SSR proposal wording, source escaping, coarse-coordinate reason, stale history and retraction controls.');
