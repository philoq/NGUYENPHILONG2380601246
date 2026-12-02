const fs=require('node:fs'),assert=require('node:assert/strict');
const ts=require('../travel_planner_web/node_modules/typescript'),React=require('../travel_planner_web/node_modules/react');
const {renderToStaticMarkup}=require('../travel_planner_web/node_modules/react-dom/server');
const source=fs.readFileSync('travel_planner_admin_web/src/components/catalog/KnowledgeControlledPublicationPanel.tsx','utf8');
const js=ts.transpileModule(source,{compilerOptions:{module:ts.ModuleKind.CommonJS,target:ts.ScriptTarget.ES2020,jsx:ts.JsxEmit.ReactJSX}}).outputText;
let state=[],cursor=0;const loaded={exports:{}};
new Function('require','exports','module',js)(name=>name==='react'?{...React,useState:()=>[state[cursor++],()=>{}]}:
 name==='@/lib/axiosClient'?{default:{get:()=>{throw Error('SSR must not fetch');},post:()=>{throw Error('SSR must not publish');}}}:require('../travel_planner_web/node_modules/'+name),loaded.exports,loaded);
const render=(preview=null,note='',result=null,last=null,error='')=>{state=[preview,note,result,last,false,error];cursor=0;return renderToStaticMarkup(React.createElement(loaded.exports.default));};
assert.match(render(),/Xem trước lô công bố/);assert.ok(!render().includes('Ghi chú công bố'));
const preview={token:'opaque',limit:20,items:[{candidateId:'id',externalId:'Q100',label:'<img onerror=unsafe>',targetId:7}],excluded:3,hasNext:false};
let html=render(preview);assert.match(html,/Liên kết danh mục #7/);assert.match(html,/giữ tên và tọa độ đã duyệt/);assert.match(html,/disabled=""/);assert.ok(!html.includes('<img onerror'));
assert.ok(!render({...preview,items:[]}).includes('Ghi chú công bố'));
const result={auditId:100,alreadyApplied:true,items:[{candidateId:'id',catalogId:7,status:'published'}],sync:{succeeded:false,message:'Cần thử lại'},indexed:0};
html=render(null,'',result,{token:'opaque'});assert.match(html,/không ghi trùng/);assert.match(html,/thử lại đồng bộ/);assert.match(html,/Đủ điều kiện dùng cho AI được kiểm tra riêng/);
console.log('PASS: controlled publication SSR, explicit preview, note gate, escaped names, preserved link fields, receipt and repair action.');
