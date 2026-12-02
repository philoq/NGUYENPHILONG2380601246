import type { CatalogPlace } from './locationCatalog'

export type PlannerPlaceForm = {
  destination: string; accommodation: string; arrivalPlace: string; departurePlace: string;
  accommodationSelection: CatalogPlace | null; arrivalSelection: CatalogPlace | null; departureSelection: CatalogPlace | null
}
const cityKey = (value: string) => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '')
  .replace(/[đĐ]/g, 'd').toLowerCase().replace(/[^a-z0-9]/g, '').replace(/^thanhpho/, '')

export function updatePlanningDestination<T extends PlannerPlaceForm>(form: T, destination: string): T {
  const matches = (place: CatalogPlace | null) => !place || cityKey(place.city) === cityKey(destination)
  const hotel = matches(form.accommodationSelection); const arrival = matches(form.arrivalSelection); const departure = matches(form.departureSelection)
  return { ...form, destination,
    accommodationSelection: hotel ? form.accommodationSelection : null, accommodation: hotel ? form.accommodation : '',
    arrivalSelection: arrival ? form.arrivalSelection : null, arrivalPlace: arrival ? form.arrivalPlace : '',
    departureSelection: departure ? form.departureSelection : null, departurePlace: departure ? form.departurePlace : '' }
}

export function catalogSelectionDetails(form: PlannerPlaceForm) {
  return { AccommodationCatalogId: form.accommodationSelection?.catalogId,
    ArrivalCatalogId: form.arrivalSelection?.catalogId, DepartureCatalogId: form.departureSelection?.catalogId }
}

type SelectionResponse = { planningInput?: { accommodationCatalogId?: number; arrivalCatalogId?: number; departureCatalogId?: number } | null;
  selectedPlaces?: { role: string; catalogId: number }[] }
export function assertPlanningSelections(form: PlannerPlaceForm, response: SelectionResponse | null | undefined) {
  for (const [role, property, place] of [
    ['accommodation', 'accommodationCatalogId', form.accommodationSelection],
    ['arrival', 'arrivalCatalogId', form.arrivalSelection], ['departure', 'departureCatalogId', form.departureSelection]
  ] as const) {
    if (!place) continue
    if (response?.planningInput?.[property] !== place.catalogId ||
      !response.selectedPlaces?.some(p => p.role === role && p.catalogId === place.catalogId))
      throw new Error(`API chưa giữ lựa chọn ${place.name}. Hãy khởi động lại API với bản mới trước khi tạo/lưu lịch.`)
  }
}
