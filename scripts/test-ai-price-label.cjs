// Runs the actual TS label helper without adding a frontend test framework.
const fs = require('fs');
const path = require('path');
const assert = require('node:assert/strict');
const ts = require('../travel_planner_web/node_modules/typescript');
const source = fs.readFileSync(path.join(__dirname, '../travel_planner_web/src/lib/aiPriceLabel.ts'), 'utf8');
const compiled = ts.transpileModule(source, { compilerOptions: { module: ts.ModuleKind.CommonJS } }).outputText;
const moduleResult = { exports: {} };
new Function('exports', 'module', compiled)(moduleResult.exports, moduleResult);
const label = moduleResult.exports.missingActivityPriceLabel;
assert.equal(label(), 'Chưa có dữ liệu giá');
assert.equal(label({ referenceHints: [{ kind: 'hours', status: 'reference_only', text: '07–17' }] }), 'Chưa có dữ liệu giá');
assert.equal(label({ referenceHints: [{ kind: 'price', status: 'pending', text: '80000' }] }), 'Chưa có dữ liệu giá');
assert.equal(label({ referenceHints: [{ kind: 'price', status: 'reference_only', text: ' ' }] }), 'Chưa có dữ liệu giá');
assert.equal(label({ referenceHints: [{ kind: 'price', status: 'reference_only', text: 'Observed price, incomplete eligibility.' }] }), 'Có giá tham khảo · chưa tính được cho nhóm/ngày đi');
console.log('PASS: reference price label distinguishes applicable-price absence from published observations.');
