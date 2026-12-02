import type { Destination } from '@/types'
import { travellerNotes, activityDescription } from '@/lib/activityNotes'

export default function SavedActivityDetails({ destination }: { destination: Destination }) {
  const notes = travellerNotes(destination.notes)
  const sourceLinks = Array.from(new Set(notes.split(/\r?\n/).flatMap(line => {
    const match = line.match(/^Nguồn địa danh:\s+(https:\/\/\S+)\s*$/) ??
      line.match(/^Lưu ý nguồn tham khảo,.* Nguồn:\s+(https:\/\/\S+)\s+\(đối chiếu /)
    if (!match) return []
    try {
      const url = new URL(match[1])
      return url.protocol === 'https:' && !url.username && !url.password ? [url.href] : []
    } catch { return [] }
  })))
  const visit = destination.activityType === 'visit' || (!destination.activityType && destination.notes?.includes('Kiểm tra KG khi lưu:'))
  const checkHours = visit && destination.openingHoursStatus !== 'valid'
  const condition = notes.split(/\r?\n/).find(line => line.startsWith('Điều kiện thực hiện: '))
  const referenceHours = notes.match(/Giờ nguồn công bố: (\d{2}:\d{2}–\d{2}:\d{2})/)
  const personalNote = notes.split(/\r?\n/).find(line => line.startsWith('Lưu ý của bạn: '))?.slice('Lưu ý của bạn: '.length)
  const description = personalNote || activityDescription({
    notes: notes.split(/\r?\n/).filter(line => !/^(Điều kiện thực hiện:|Đối chiếu địa điểm:|Lưu ý nguồn tham khảo,|Di chuyển ngày \d+:)/i.test(line)).join('\n'),
    condition: destination.openingHoursStatus === 'invalid'
      ? ['Khung giờ dự kiến không phù hợp. Hãy kiểm tra giờ mở cửa.', condition?.slice('Điều kiện thực hiện: '.length)].filter(Boolean).join(' ')
      : condition?.slice('Điều kiện thực hiện: '.length),
    checkHours,
  })
  const query = [destination.location?.name, destination.location?.address].filter(Boolean).join(', ')
  if (!description && !sourceLinks.length && !destination.location?.address && !referenceHours) return null
  return <details className="text-sm text-text-secondary mt-2">
      <summary className="cursor-pointer">Mô tả và nguồn</summary>
      {description && <p className="mt-2 break-words">{description}</p>}
      {checkHours && referenceHours && <p className="mt-2">Giờ tham khảo {referenceHours[1]} · Chưa xác nhận ngày đi.</p>}
      {destination.location?.address && <p className="mt-2 break-words">{destination.location.address}</p>}
      {checkHours && query && <a className="mt-1 block underline"
        href={`https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(query)}`}
        target="_blank" rel="noopener noreferrer">Tra giờ mở cửa trên Google Maps</a>}
      {sourceLinks.length > 0 && <ul className="mt-2 list-disc space-y-1 pl-4">
        {sourceLinks.map((source, index) => <li key={source}><a href={source} target="_blank"
          rel="noopener noreferrer" className="underline">Nguồn tham khảo {index + 1} · {new URL(source).hostname}</a></li>)}
      </ul>}
    </details>
}
