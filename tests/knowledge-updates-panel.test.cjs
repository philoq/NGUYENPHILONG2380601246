const fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const ts=require('../travel_planner_web/node_modules/typescript'),React=require('../travel_planner_web/node_modules/react');
const {renderToStaticMarkup}=require('../travel_planner_web/node_modules/react-dom/server');
const source=fs.readFileSync(path.join(__dirname,'../travel_planner_admin_web/src/components/catalog/KnowledgeUpdatesPanel.tsx'),'utf8');
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.CommonJS,target:ts.ScriptTarget.ES2020,jsx:ts.JsxEmit.ReactJSX}}).outputText;
let state=[],cursor=0;const loaded={exports:{}};
new Function('require','exports','module',js)(name=>name==='react'?{...React,useState:()=>[state[cursor++],()=>{}]}:
 name==='@/lib/axiosClient'?{default:{get:()=>{throw Error('SSR must not fetch sources');}}}:require('../travel_planner_web/node_modules/'+name),loaded.exports,loaded);
const render=(page=null,index=null,filter='all')=>{state=[page,index,filter,false,'',''];cursor=0;return renderToStaticMarkup(React.createElement(loaded.exports.default));};
assert.match(render(),/chưa tự duyệt/);
const value={factId:'fact',evidenceId:'proof',documentVersionId:'doc',documentHash:'abc',language:'vi',locator:'$.fixture',valueJson:'{"text":"<script>unsafe</script>"}'};
const row={externalId:'Q100',catalogId:1,label:'<img onerror=unsafe>',status:'review_changes',priority:2,baselineRevision:'10',latestRevision:'11',reasons:[],
 fields:[{field:'address',status:'missing_in_latest_revision',before:[value],after:[]}]};
const page={items:[row],hasNext:false,publicationEnabled:false};
const html=render(page);assert.match(html,/Thiếu trong bản mới/);assert.match(html,/chưa xóa dữ liệu cũ/);assert.match(html,/1 nhóm nguồn trong trang này/);
assert.ok(!html.includes('<script>')&&!html.includes('<img onerror'));assert.match(html,/&lt;script&gt;/);
assert.ok(!render(page,null,'unchanged').includes('$.fixture'));
const held={...row,status:'held',reasons:['published_operation_caution'],fields:[]};
assert.match(render({...page,items:[held]}),/Chưa giải quyết cảnh báo tiếp đón/);
assert.match(render(null,{token:'opaque',ready:0,alreadyIndexed:6,held:1,items:[]}),/disabled=""/);
console.log('PASS: source-update preview labels page scope, missing fields, policy/caution holds and disabled index action; source strings are escaped.');
