const assert = require('node:assert/strict');
const path = require('node:path');
const draft = require('./load-planner-module.cjs')(path.join(__dirname, '../travel_planner_web/src/lib/plannerDraft.ts'));
class Store {
  rows = new Map();
  get length() { return this.rows.size }
  key(i) { return [...this.rows.keys()][i] ?? null }
  getItem(k) { return this.rows.get(k) ?? null }
  setItem(k,v) { this.rows.set(k,v) }
  removeItem(k) { this.rows.delete(k) }
}
const store = new Store();
const oldTimezone = process.env.TZ;
process.env.TZ = 'Asia/Bangkok';
assert.equal(draft.defaultPlannerForm(new Date('2026-11-22T17:30:00Z')).startDate, '2026-11-23');
if (oldTimezone === undefined) delete process.env.TZ; else process.env.TZ = oldTimezone;
const form = { ...draft.defaultPlannerForm(), destination: 'Đà Lạt', numberOfPeople: 2, budget: '5000000',
  accommodationSelection: { catalogId: 23, name: 'Selected hotel' } };
const result = { title: 'Plan', warnings: [], planningInput: { accommodationCatalogId: 23 }, selectedPlaces: [{ role: 'accommodation', catalogId: 23 }],
  generationReceipt: 'Opaque server receipt', days: [{ dayNumber: 1, destinations: [{ locationName: 'Café Tùng', expectedArrivalTime: '09:00', notes: 'Keep full notes' }] }] };
const id = draft.newSaveRequestId();
assert.ok(draft.validSaveId(id));
assert.notEqual(id, draft.newSaveRequestId());
assert.ok(draft.writePlannerDraft(store, 1, form, result, id));
const restored = draft.readPlannerDraft(store, 1);
assert.deepEqual(restored.form, form);
assert.deepEqual(restored.result, result);
assert.equal(restored.saveRequestId, id); // Lost save response + reload must retain this exact operation ID.
assert.equal(draft.readPlannerDraft(store, 2), null);
assert.equal(draft.readPlannerDraft(store, 0), null);
// Expiring authentication clears cookies, not this record; restoration still works for its owner.
assert.equal(draft.readPlannerDraft(store, 1).result.generationReceipt, result.generationReceipt);
assert.equal(draft.readPlannerDraft(store, 1, Date.now() + draft.DRAFT_TTL + 1000), null);
assert.equal(store.length, 0);
assert.ok(draft.writePlannerDraft(store, 1, form, null, null));
assert.equal(draft.readPlannerDraft(store, 1).result, null);
draft.writePlannerDraft(store, 2, form, result, id);
draft.keepOnlyPlannerAccount(store, 2);
assert.equal(draft.readPlannerDraft(store, 1), null);
assert.ok(draft.readPlannerDraft(store, 2));
draft.clearPlannerDraft(store, 2);
assert.equal(draft.readPlannerDraft(store, 2), null);
for (const raw of ['bad JSON', JSON.stringify({ version: 1, userId: 1, savedAt: Date.now(), form: {}, result: null }),
  JSON.stringify({ version: 1, userId: 2, savedAt: Date.now(), form, result, saveRequestId: id })]) {
  store.setItem('travel-planner:ai-draft:v1:1', raw);
  assert.equal(draft.readPlannerDraft(store, 1), null);
}
const blocked = { getItem() { throw Error('blocked') }, setItem() { throw Error('quota') }, removeItem() { throw Error('blocked') } };
assert.equal(draft.readPlannerDraft(blocked, 1), null);
assert.equal(draft.writePlannerDraft(blocked, 1, form, result, id), false);
assert.doesNotThrow(() => draft.clearPlannerDraft(blocked, 1));
assert.equal(draft.writePlannerDraft(store, 1, { ...form, preferences: 'x'.repeat(2_000_001) }, result, id), false);
console.log('PASS: account-scoped draft recovery, preserved save ID/receipt/selections, TTL, logout/account separation, malformed/quota handling.');
