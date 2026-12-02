const assert = require('node:assert/strict');
const fs = require('node:fs');
const ts = require('../travel_planner_web/node_modules/typescript');
const js = ts.transpileModule(fs.readFileSync(require('node:path').join(__dirname, '../travel_planner_web/src/lib/plannerPlaceSelection.ts'), 'utf8'),
  { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020 } }).outputText;
const loaded = { exports: {} }; new Function('exports', 'module', js)(loaded.exports, loaded);
const { updatePlanningDestination, catalogSelectionDetails, assertPlanningSelections } = loaded.exports;
const hotel = { city: 'Đà Lạt', catalogId: 23, name: 'Dalat Palace Hotel' };
const station = { city: 'Đà Lạt', catalogId: 999, name: 'Synthetic transport' };
const form = { destination: '', accommodation: 'Dalat Palace Hotel, 02 Trần Phú', accommodationSelection: hotel,
  arrivalPlace: 'Synthetic transport', arrivalSelection: station, departurePlace: 'Typed address', departureSelection: null };
const selected = updatePlanningDestination(form, 'Đà Lạt');
assert.equal(selected.accommodationSelection.catalogId, 23);
assert.equal(selected.arrivalSelection.catalogId, 999);
assert.equal(updatePlanningDestination(selected, ' Da Lat ').accommodationSelection.catalogId, 23);
assert.equal(updatePlanningDestination(selected, 'Thành phố Đà Lạt').accommodationSelection.catalogId, 23);
const changed = updatePlanningDestination(selected, 'Hà Nội');
assert.equal(changed.accommodationSelection, null); assert.equal(changed.accommodation, '');
assert.equal(changed.arrivalSelection, null); assert.equal(changed.arrivalPlace, '');
assert.equal(changed.departurePlace, 'Typed address');
assert.deepEqual(catalogSelectionDetails(selected), { AccommodationCatalogId: 23, ArrivalCatalogId: 999, DepartureCatalogId: undefined });
assert.throws(() => assertPlanningSelections(selected, {}), /API chưa giữ/);
assert.throws(() => assertPlanningSelections(selected, { planningInput: { accommodationCatalogId: 23, arrivalCatalogId: 999 }, selectedPlaces: [] }), /API chưa giữ/);
assertPlanningSelections(selected, { planningInput: { accommodationCatalogId: 23, arrivalCatalogId: 999 },
  selectedPlaces: [{ role: 'accommodation', catalogId: 23 }, { role: 'arrival', catalogId: 999 }] });
assertPlanningSelections({ ...changed, arrivalSelection: null, accommodationSelection: null }, {});
assert.equal(form.destination, ''); assert.equal(form.accommodationSelection.catalogId, 23);
console.log('PASS: selecting hotel before destination, equivalent city spellings, cross-city clearing, request IDs and stale/missing API response guards.');
