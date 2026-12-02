'use client'
import EstimatePanel, { type TripEstimate } from './EstimatePanel'
import { PlanningPlaces, type PlanningPlace } from './PlanningPlaces'
import { calendarActivityNotes } from '@/lib/activityNotes'
import { activityTimeRange } from '@/lib/itineraryCalendar'

export type PrintableTrip = {
  title: string
  itineraryDays: {
    dayId: number; dayNumber: number; date: string
    itineraryDestinations: {
      destinationId: number; expectedArrivalTime?: string | null; durationMinutes?: number | null; notes?: string | null
      isCancelled?: boolean
      location?: { name?: string; address?: string } | null
    }[]
  }[]
  aiPlanningContext?: { selectedPlaces?: PlanningPlace[]; estimation?: TripEstimate | null } | null
}

// A complete, read-only snapshot; independent of collapsed days and the active screen tab.
export default function PrintableItinerary({ trip }: { trip?: PrintableTrip }) {
  if (!trip) return null
  const dateLabel = (date: string) => {
    const match = /^(\d{4})-(\d{2})-(\d{2})/.exec(date)
    return match ? `${match[3]}/${match[2]}/${match[1]}` : 'Chưa xác định ngày'
  }
  return <article className="trip-print-document hidden print:block" aria-label="Bản in lịch trình">
    <h1>{trip.title}</h1>
    <p className="print-intro">Giờ hoạt động theo giờ Việt Nam (UTC+7). Thời gian và chi phí là dự trù; dữ liệu chưa xác minh cần kiểm tra lại trước khi đi.</p>
    <PlanningPlaces places={trip.aiPlanningContext?.selectedPlaces} saved />
    <EstimatePanel estimate={trip.aiPlanningContext?.estimation} saved expanded />
    {[...trip.itineraryDays].sort((a,b) => a.dayNumber-b.dayNumber).map(day => <section className="print-day" key={day.dayId}>
      <h2>Ngày {day.dayNumber} · {dateLabel(day.date)}</h2>
      {day.itineraryDestinations.length === 0 && <p>Chưa có hoạt động.</p>}
      {day.itineraryDestinations.map(destination => <section className="print-activity" key={destination.destinationId}>
        <div className="print-activity-heading">
          <h3>{destination.location?.name || 'Hoạt động'}{destination.isCancelled && ' · Đã hủy'}</h3>
          <p>{activityTimeRange(destination.expectedArrivalTime, destination.durationMinutes) || 'Chưa xác định giờ'}</p>
        </div>
        {destination.location?.address && <p className="print-address">{destination.location.address}</p>}
        {destination.notes && <p className="print-notes">{calendarActivityNotes(destination.notes)}</p>}
      </section>)}
    </section>)}
  </article>
}
