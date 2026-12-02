import type { CatalogPlace } from './locationCatalog'

const PREFIX = 'travel-planner:ai-draft:v1:'
export const DRAFT_TTL = 7 * 24 * 60 * 60 * 1000
const MAX_SIZE = 2_000_000
export function defaultPlannerForm(now = new Date()) {
  const startDate = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-${String(now.getDate()).padStart(2, '0')}`
  return { destination: '', provinceCode: '', startDate, numberOfDays: 3, numberOfPeople: 1, budget: '', preferences: '',
    transport: 'taxi', pace: 'balanced', arrivalTime: '06:00', departureTime: '21:00', stayArea: 'center', accommodation: '',
    arrivalPlace: '', departurePlace: '', checkInTime: '', checkOutTime: '', luggage: 'unknown',
    accommodationSelection: null as CatalogPlace | null, arrivalSelection: null as CatalogPlace | null, departureSelection: null as CatalogPlace | null }
}
export type PlannerForm = ReturnType<typeof defaultPlannerForm>
export function plannerFormForResult(result: any): PlannerForm {
  const form = defaultPlannerForm()
  const input = result.planningInput || {}
  for (const key of Object.keys(form) as (keyof PlannerForm)[])
    if (typeof form[key] === 'string' && typeof input[key] === 'string') (form as any)[key] = input[key]
  form.numberOfDays = result.days.length
  form.numberOfPeople = input.numberOfPeople || 1
  form.budget = input.budget == null ? '' : String(input.budget)
  form.luggage = input.canStoreLuggage == null ? 'unknown' : input.canStoreLuggage ? 'yes' : 'no'
  for (const [role, field] of [['accommodation', 'accommodationSelection'], ['arrival', 'arrivalSelection'], ['departure', 'departureSelection']] as const) {
    const place = result.selectedPlaces?.find((p: any) => p.role === role)
    if (place) form[field] = { ...place, city: form.destination, kind: '', sourceReviewedOn: null,
      verificationScope: 'name', coordinateStatus: 'representative', supplementalProofs: place.supplementalProofs } as CatalogPlace
  }
  return form
}
export type PlannerDraft = { version: 1; userId: number; savedAt: number; form: PlannerForm; result: any; saveRequestId: string | null }
type Store = Pick<Storage, 'getItem' | 'setItem' | 'removeItem'>
const record = (v: any): v is Record<string, any> => v !== null && typeof v === 'object' && !Array.isArray(v)
export const validSaveId = (v: unknown): v is string => typeof v === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(v)
export function newSaveRequestId(): string {
  if (typeof crypto.randomUUID === 'function') return crypto.randomUUID()
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 15) | 64; bytes[8] = (bytes[8] & 63) | 128
  const hex = Array.from(bytes, b => b.toString(16).padStart(2, '0')).join('')
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`
}
function validForm(form: any): form is PlannerForm {
  if (!record(form)) return false
  const defaults = defaultPlannerForm()
  return Object.entries(defaults).every(([key, value]) => {
    const item = form[key]
    if (value === null) return item === null || record(item) && Number.isInteger(item.catalogId) && typeof item.name === 'string'
    return typeof item === typeof value && (typeof item !== 'number' || Number.isFinite(item))
  })
}
function validResult(result: any): boolean {
  return result === null || record(result) && typeof result.title === 'string' && Array.isArray(result.days) &&
    result.days.length > 0 && result.days.length <= 30 && result.days.every((d: any) => record(d) && Number.isInteger(d.dayNumber) &&
      Array.isArray(d.destinations) && d.destinations.every((p: any) => record(p) && typeof p.locationName === 'string' &&
        typeof p.expectedArrivalTime === 'string' && typeof p.notes === 'string')) &&
    (result.warnings == null || Array.isArray(result.warnings) && result.warnings.every((w: any) => typeof w === 'string'))
}
export function readPlannerDraft(store: Store, userId: number, now = Date.now()): PlannerDraft | null {
  if (!Number.isInteger(userId) || userId <= 0) return null
  try {
    const raw = store.getItem(PREFIX + userId)
    if (!raw) return null
    if (raw.length > MAX_SIZE) { store.removeItem(PREFIX + userId); return null }
    const draft = JSON.parse(raw)
    if (record(draft.form) && draft.form.provinceCode === undefined) draft.form.provinceCode = ''
    if (draft.version !== 1 || draft.userId !== userId || !Number.isFinite(draft.savedAt) || draft.savedAt > now + 300_000 ||
      now - draft.savedAt > DRAFT_TTL || !validForm(draft.form) || !validResult(draft.result) ||
      (draft.result !== null && !validSaveId(draft.saveRequestId))) {
      store.removeItem(PREFIX + userId); return null
    }
    return draft
  } catch { return null }
}
export function writePlannerDraft(store: Store, userId: number, form: PlannerForm, result: any, saveRequestId: string | null): boolean {
  if (!Number.isInteger(userId) || userId <= 0) return false
  try {
    const raw = JSON.stringify({ version: 1, userId, savedAt: Date.now(), form, result, saveRequestId })
    if (raw.length > MAX_SIZE) return false
    store.setItem(PREFIX + userId, raw); return true
  } catch { return false }
}
export function clearPlannerDraft(store: Store, userId: number): void {
  try { store.removeItem(PREFIX + userId) } catch {}
}
export function keepOnlyPlannerAccount(store: Storage, userId: number): void {
  try {
    for (let i = store.length - 1; i >= 0; i--) {
      const key = store.key(i)
      if (key?.startsWith(PREFIX) && key !== PREFIX + userId) store.removeItem(key)
    }
  } catch {}
}
