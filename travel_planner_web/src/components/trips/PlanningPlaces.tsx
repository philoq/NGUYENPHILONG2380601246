'use client'
import useSWR from 'swr'
import { fetcher } from '@/lib/api'
import { planningPlaceLabel } from '@/lib/activityNotes'
import type { ApprovedPlaceProof } from '@/lib/locationCatalog'
import ApprovedSourceNote from './ApprovedSourceNote'

export type PlanningPlace = { role: string; catalogId: number; locationId: number; name: string; address: string;
  latitude: number | null; longitude: number | null; coordinateBasis: string; supplementalProofs?: ApprovedPlaceProof[] | null }

export function PlanningPlaces({ places, saved = false }: { places?: PlanningPlace[]; saved?: boolean }) {
  if (!places?.length) return null
  return <div className="rounded-lg border border-border p-4 text-sm space-y-2">
    <p className="font-semibold">Địa điểm đã chọn trong danh mục</p>
    {places.map(place => <p key={place.role}>
      <strong>{place.role === 'accommodation' ? 'Nơi ở' : place.role === 'arrival' ? 'Nơi đến' : 'Nơi khởi hành'}:</strong> {planningPlaceLabel(place.name, place.address)}
      <span className="block text-xs text-text-secondary">{place.coordinateBasis === 'unknown' ? 'Chưa có tọa độ' : 'Có tọa độ đại diện · chưa xác minh tuyến/cổng vào'}</span>
      <ApprovedSourceNote proofs={place.supplementalProofs} saved={saved} />
    </p>)}
  </div>
}

export default function SavedPlanningPlaces({ itineraryId }: { itineraryId: number }) {
  const { data, error } = useSWR<{ aiPlanningContext?: { selectedPlaces: PlanningPlace[] } | null }>(
    `/Itineraries/full/${itineraryId}`, fetcher)
  if (error) return <p role="status" className="text-sm text-text-secondary">Chưa tải được thông tin địa điểm đã chọn. Hãy thử tải lại trang.</p>
  return <PlanningPlaces places={data?.aiPlanningContext?.selectedPlaces} saved />
}
