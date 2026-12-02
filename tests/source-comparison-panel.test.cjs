const fs = require('node:fs')
const assert = require('node:assert/strict')
const ts = require('../travel_planner_admin_web/node_modules/typescript')
const React = require('../travel_planner_admin_web/node_modules/react')
const { renderToStaticMarkup } = require('../travel_planner_admin_web/node_modules/react-dom/server')
const source = fs.readFileSync('travel_planner_admin_web/src/components/catalog/SourceComparisonPanel.tsx', 'utf8')
const js = ts.transpileModule(source, {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020, jsx: ts.JsxEmit.ReactJSX },
}).outputText
let state = [], cursor = 0
const loaded = { exports: {} }
new Function('require', 'exports', 'module', js)(name => {
  if (name === 'react') return { ...React, useState: initial => {
    const selected = cursor++
    return [selected < state.length ? state[selected] : initial, () => {}]
  } }
  if (name === 'next/link') return { default: props => React.createElement('a', props) }
  if (name === './KnowledgeQualityPanel') return { qualityLabel: value => value, differenceLabels: {} }
  if (name === './AddressProposalPreview') return { addressProposalReasons: { address_conflict: 'Các nguồn ghi địa chỉ khác nhau.' } }
  if (name === './KnowledgeUpdatesPanel') return { fieldText: {}, readableValue: value => value.valueJson, sourceUpdateReasons: () => '' }
  if (name === './PhotonFieldReview') return { default: () => null }
  if (name === '@/lib/axiosClient' || name === '@/lib/locationCatalog') return {}
  return require('../travel_planner_admin_web/node_modules/' + name)
}, loaded.exports, loaded)

const rows = loaded.exports.mergePlaces(
  [{ catalogId: 31, name: 'Dinh I', state: 'needs_review', issues: [] }, { catalogId: 40, name: 'Nhà thờ Du Sinh', state: 'held', issues: [] }],
  [{ catalogId: 31, name: 'Dinh I', due: true, gaps: [] }, { catalogId: 35, name: 'Hồ Than Thở', due: true, gaps: [] }],
  [{ catalogId: 31, name: 'Dinh I', group: 'review', runId: 'review31', currentAddress: 'Trần Quang Diệu',
    reasons: [], proposed: { address: '1 Trần Quang Diệu', url: 'https://example.org/dinh-i' }, sources: [] },
   { catalogId: 40, name: 'Nhà thờ Du Sinh', group: 'held', currentAddress: 'Đà Lạt', reasons: ['address_conflict'],
     sources: [{ name: 'Nguồn A', url: 'https://example.org/a', address: '12 Huyền Trân Công Chúa' },
       { name: 'Nguồn B', url: 'https://example.org/b', address: '39 Thánh Tâm' }] }],
  [{ catalogId: 40, externalId: 'Q40', status: 'review_changes', reasons: [], fields: [] },
    { externalId: 'Q41', status: 'new_candidate', reasons: [], fields: [] }],
)
assert.deepEqual(rows.map(row => [row.id, row.state]), [[40, 'conflict'], [31, 'review'], [35, 'missing']])
assert.equal(rows[0].updates.length, 1)
function render(selected, filter = 'all', query = '') {
  state = [rows, '', 0, false, filter, query, selected]
  cursor = 0
  return renderToStaticMarkup(React.createElement(loaded.exports.default))
}
const review = render(31, 'review')
assert.match(review, /Đang có.*Trần Quang Diệu.*Nguồn đề xuất.*1 Trần Quang Diệu/s)
assert.match(review, /addressProposal=review31#catalog-edit-form/)
assert.doesNotMatch(review, /Nhà thờ Du Sinh/)
const conflict = render(40, 'all', 'du sinh')
assert.match(conflict, /Các nguồn ghi địa chỉ khác nhau.*12 Huyền Trân Công Chúa.*39 Thánh Tâm/s)
assert.doesNotMatch(conflict, /Mở đề xuất để duyệt/)
assert.match(render(35, 'missing'), /Tìm bằng chứng/)
console.log('PASS: catalog ID deduplication and separate next actions for missing, proposed and conflicting evidence.')
