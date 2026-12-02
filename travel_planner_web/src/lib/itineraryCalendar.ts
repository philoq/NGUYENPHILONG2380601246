import { calendarActivityNotes } from './activityNotes'

type CalendarDestination = {
  destinationId: number; expectedArrivalTime?: string | null; durationMinutes?: number | null; notes?: string | null; activityType?: string | null;
  location?: { name?: string; address?: string; latitude?: number | null; longitude?: number | null } | null
}
type CalendarDay = { date: string; dayNumber?: number; destinations: CalendarDestination[] }
type Money = { lower: number; upper: number }
type Place = { role: string; name: string; address?: string; latitude?: number | null; longitude?: number | null }
export type CalendarContext = {
  selectedPlaces?: Place[];
  estimation?: { scheduleStatus: string; budgetScope?: string | null; profileVersion: string; total: Money;
    timePolicies?: { key: string; name: string; kind: string; explanation: string }[];
    coreTotal?: Money | null; optionalTotal?: Money | null; missing: string[]; assumptions: string[];
    days: { dayNumber: number; costs: { key: string; name: string; spending?: string; amount: Money; sources?: string[] | null; assumption?: string }[];
      legs: { from: string; to: string; windowStart?: string | null; windowEnd?: string | null; cost?: Money | null }[] }[] } | null
}
const money = (r: Money) => `${r.lower.toLocaleString('vi-VN')}đ–${r.upper.toLocaleString('vi-VN')}đ`

function calendarDetails(dest: CalendarDestination, index: number, day: CalendarDay, context?: CalendarContext | null, includeTripSummary = false) {
  const name = dest.location?.name || ''
  // Use the persisted selected identity only for well-defined logistics, never a restaurant guess.
  const role = name === 'Nhận phòng' || name === 'Trả phòng' || name.startsWith('Thu xếp hành lý') ? 'accommodation'
    : name.startsWith('Đến Đà Lạt') || name === 'Di chuyển từ điểm đến' ? 'arrival' : name === 'Di chuyển ra điểm khởi hành' ? 'departure' : null
  const place = role && context?.estimation?.scheduleStatus !== 'outdated' ? context?.selectedPlaces?.find(p => p.role === role) : null
  const location = place ? { ...place, address: [place.name, place.address].filter(Boolean).join(', ') } : dest.location
  const estimate = context?.estimation
  const lines: string[] = []
  if (estimate?.scheduleStatus === 'current') {
    const estimatedDay = estimate.days.find(d => d.dayNumber === day.dayNumber)
    const cost = estimatedDay?.costs.find(c => c.key === `${day.dayNumber}:${index + 1}` && c.name === name)
    const policy=estimate.timePolicies?.find(p=>p.key===`${day.dayNumber}:${index+1}`&&p.name===name)
    if(policy && policy.kind !== 'flexible' && policy.kind !== 'derived') lines.push(`Khung giờ: ${policy.explanation}`)
    if (cost) lines.push(`${cost.spending === 'optional' ? 'Chi tiêu tùy chọn' : 'Khoản cốt lõi dự trù'}: ${money(cost.amount)} / cả nhóm.`)
    if (cost?.sources?.length) lines.push(`Nguồn mốc dự trù, chưa xác nhận giá ngày đi: ${cost.sources.join(' · ')}`)
    if (cost?.assumption) lines.push(cost.assumption)
    // Match by window start AND destination; no amount is inferred from the activity name alone.
    const leg = estimatedDay?.legs.find(l => l.windowStart === dest.expectedArrivalTime?.slice(0, 5)
      && (name.startsWith('Di chuyển dự trù:') ? name === `Di chuyển dự trù: ${l.from} → ${l.to}`.slice(0, 200)
        : role === 'arrival' ? l.from === place?.name : role === 'departure' || name.startsWith('Thu xếp hành lý') ? l.to === place?.name : false))
    if (leg?.cost) lines.push(`Chi phí chặng dự trù: ${money(leg.cost)} / cả nhóm; đã nằm trong tổng, không cộng thêm lần nữa.`)
    if (includeTripSummary) lines.push(`Dự trù cả chuyến / cả nhóm: cốt lõi ${money(estimate.coreTotal || estimate.total)}${estimate.optionalTotal ? `; tùy chọn ${money(estimate.optionalTotal)}` : ''}; tổng kể cả tùy chọn ${money(estimate.total)}.`,
      `Bộ tham số: ${estimate.profileVersion}.`, ...estimate.missing, ...estimate.assumptions,
      ...(estimatedDay?.costs.filter(c => !/^\d+:\d+$/.test(c.key)).map(c => `${c.name}: ${money(c.amount)} / cả nhóm; đã nằm trong tổng.`) || []))
    if (includeTripSummary) lines.push('Không bao gồm chi phí lưu trú. Chưa phải tổng giá toàn chuyến; không phải báo giá.')
  } else if (estimate) lines.push('Lịch đã thay đổi; dự trù cũ không còn phù hợp và không được xuất.')
  const notes = calendarActivityNotes(dest.notes).split('\n').filter(line => !lines.length || !/^Giá áp dụng: chưa xác định; xem khoảng dự trù riêng/.test(line)).join('\n')
  return { location, notes, estimateLines: lines }
}

export function activityTimeRange(time?: string | null, duration?: number | null): string {
  if (!time) return 'Chưa có giờ bắt đầu'
  const start = time.slice(0, 5)
  if (!Number.isInteger(duration) || duration! < 1 || duration! > 1440) return `${start} · Chưa có thời lượng`
  const [h, m] = start.split(':').map(Number)
  const end = h * 60 + m + duration!
  return `${start}–${String(Math.floor(end / 60) % 24).padStart(2, '0')}:${String(end % 60).padStart(2, '0')}${end >= 1440 ? ' (+1 ngày)' : ''} · ${duration} phút`
}

const escapeText = (value: string) => value.replace(/\\/g, '\\\\').replace(/\r\n|\r|\n/g, '\\n').replace(/;/g, '\\;').replace(/,/g, '\\,')
const stamp = (date: Date) => date.toISOString().replace(/[-:]/g, '').split('.')[0] + 'Z'
// Fold by UTF-8 octets, without splitting a Vietnamese code point.
function fold(line: string): string {
  let current = ''; let bytes = 0; const parts: string[] = []
  for (const char of line) {
    const size = new TextEncoder().encode(char).length
    if (bytes + size > 75) { parts.push(current); current = ' '; bytes = 1 }
    current += char; bytes += size
  }
  parts.push(current)
  return parts.join('\r\n')
}

export function buildItineraryCalendar(title: string, days: CalendarDay[], now = new Date(), context?: CalendarContext | null) {
  const lines = ['BEGIN:VCALENDAR', 'VERSION:2.0', 'PRODID:-//Travel Planner//VN', 'CALSCALE:GREGORIAN']
  let missingDuration = 0; let skipped = 0; let emitted = 0
  for (const day of days) for (let index = 0; index < day.destinations.length; index++) {
    const dest = day.destinations[index]
    const time = dest.expectedArrivalTime
    if (!time || !/^\d{2}:\d{2}(?::\d{2})?$/.test(time) || !/^\d{4}-\d{2}-\d{2}/.test(day.date)) { skipped++; continue }
    const [h, m, s = 0] = time.split(':').map(Number)
    if (h > 23 || m > 59 || s > 59) { skipped++; continue }
    // The planner's civil dates/times are in Vietnam, regardless of browser timezone.
    const start = new Date(`${day.date.slice(0, 10)}T${time.slice(0, 5)}:00+07:00`)
    if (!Number.isFinite(start.getTime())) { skipped++; continue }
    lines.push('BEGIN:VEVENT', `UID:${dest.destinationId}@travelplanner`, `DTSTAMP:${stamp(now)}`, `DTSTART:${stamp(start)}`)
    const duration = dest.durationMinutes
    const known = Number.isInteger(duration) && duration! >= 1 && duration! <= 1440
    if (known) lines.push(`DTEND:${stamp(new Date(start.getTime() + duration! * 60000))}`)
    else missingDuration++
    const detail = calendarDetails(dest, index, day, context, emitted++ === 0)
    const description = [`Nằm trong chuyến đi: ${title}`, detail.notes, ...detail.estimateLines, !known ? 'Chưa có thời lượng; chưa xác định giờ kết thúc.' : ''].filter(Boolean).join('\n')
    lines.push(`SUMMARY:${escapeText(dest.location?.name || 'Hoạt động')}`, `DESCRIPTION:${escapeText(description)}`,
      `LOCATION:${escapeText(detail.location?.address || '')}`)
    const lat = detail.location?.latitude; const lon = detail.location?.longitude
    if (lat != null && lon != null && Number.isFinite(lat) && Number.isFinite(lon) && Math.abs(lat) <= 90 && Math.abs(lon) <= 180)
      lines.push(`GEO:${lat};${lon}`)
    lines.push('END:VEVENT')
  }
  lines.push('END:VCALENDAR')
  return { content: lines.map(fold).join('\r\n') + '\r\n', missingDuration, skipped }
}
