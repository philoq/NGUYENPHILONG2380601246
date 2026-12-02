'use client'
import { useId, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import { travelRouteSamples } from '@/lib/travelRouteSamples'

type Place = { name: string; address: string; latitude: number; longitude: number; osmType: string; osmId: number }
type Hours = { openingHours: string | null; sourceUrl: string; note: string; checkedAtUtc: string }
type Route = { kilometers: number | null; drivingMinutes: number | null; recommendedMinutes: number | null; fits: boolean; checkedAtUtc: string; evidence: { status: string; reason: string; bufferMinutes: number | null; fromSnapMeters: number | null; toSnapMeters: number | null; dataVersion: string | null } }

export default function TravelRouteCheck({ suggestions, onRecord, destination = '' }: { suggestions: string[]; onRecord: (note: string) => void; destination?: string }) {
  const dalatOnly = ['đà lạt', 'da lat', 'dalat', 'thành phố đà lạt'].includes(destination.trim().toLowerCase())
  const listId = useId()
  const [queries, setQueries] = useState(['', ''])
  const [choices, setChoices] = useState<Place[][]>([[], []])
  const [selected, setSelected] = useState<(Place | null)[]>([null, null])
  const [hours, setHours] = useState<(Hours | null)[]>([null, null])
  const [minutes, setMinutes] = useState('30')
  const [route, setRoute] = useState<Route | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [searched, setSearched] = useState([false, false])
  const [recorded, setRecorded] = useState(false)
  const [recordedHours, setRecordedHours] = useState<string[]>([])
  const reset = () => { setRoute(null); setRecorded(false); setError('') }
  async function search(index: number) {
    reset(); setBusy(true)
    setSelected(old => old.map((v, i) => i === index ? null : v))
    setHours(old => old.map((v, i) => i === index ? null : v))
    setChoices(old => old.map((v, i) => i === index ? [] : v))
    setSearched(old => old.map((v, i) => i === index ? false : v))
    try {
      const values = await axiosClient.get<Place[]>('/travel-maps/search', { params: { query: queries[index], dalatOnly } })
      setChoices(old => old.map((v, i) => i === index ? values : v))
      setSearched(old => old.map((v, i) => i === index ? true : v))
    } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  async function loadHours(index: number) {
    const point = selected[index]; if (!point) return
    setBusy(true); setError('')
    try {
      const data = await axiosClient.get<Hours>(`/travel-maps/hours/${point.osmType}/${point.osmId}`)
      setHours(old => old.map((v, i) => i === index ? data : v))
    } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  async function checkRoute() {
    if (!selected[0] || !selected[1]) return
    reset(); setBusy(true)
    try {
      setRoute(await axiosClient.post<Route>('/travel-maps/route', {
        fromLatitude: selected[0].latitude, fromLongitude: selected[0].longitude,
        toLatitude: selected[1].latitude, toLongitude: selected[1].longitude, availableMinutes: Number(minutes)
      }))
    } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  return <details className="card p-4">
    <summary className="cursor-pointer font-bold">Nâng cao: kiểm tra riêng một chặng và giờ mở cửa</summary>
    <div className="space-y-4 mt-4">
      <p className="text-sm text-text-secondary">Chọn đúng hai địa điểm để kiểm tra một chặng. Kết quả chưa xác nhận toàn bộ lịch và không tự thay đổi giờ. Chỉ nhập tên/địa chỉ địa điểm công khai; truy vấn bản đồ được gửi tới Photon, OpenStreetMap và OSRM.</p>
      {dalatOnly && <p className="text-sm text-text-secondary">Tìm kiếm được giới hạn quanh Đà Lạt. Không tìm thấy địa chỉ cụ thể thì không chọn đường/hẻm hoặc cơ sở gần giống thay thế.</p>}
      <details className="border border-border rounded-lg p-3">
        <summary className="cursor-pointer font-semibold">Cặp địa điểm mẫu để thử nhanh</summary>
        <p className="text-xs text-text-secondary mt-2">Số phút dưới đây là dữ liệu thử, không phải thời gian đường đi. Chọn mẫu, bấm Tìm ở từng điểm, chọn đúng kết quả rồi kiểm tra chặng.</p>
        <ul className="mt-3 space-y-2">
          {travelRouteSamples.map(sample => <li key={sample.id}>
            <button type="button" disabled={busy} className="btn-outline w-full text-left whitespace-normal" onClick={() => {
              reset(); setQueries([sample.from, sample.to]); setMinutes(String(sample.minutes))
              setChoices([[], []]); setSelected([null, null]); setHours([null, null]); setSearched([false, false])
            }}>
              <span className="block">{sample.from} → {sample.to} · {sample.minutes} phút</span>
              <span className="block text-xs text-text-secondary">{sample.purpose}</span>
            </button>
          </li>)}
        </ul>
      </details>
      <datalist id={listId}>{suggestions.map(v => <option key={v} value={v} />)}</datalist>
      {[0, 1].map(index => <div key={index} className="border border-border rounded-lg p-3 space-y-2">
        <label className="label" htmlFor={`${listId}-${index}`}>{index === 0 ? 'Điểm xuất phát' : 'Điểm đến'}</label>
        <div className="flex gap-2">
          <input id={`${listId}-${index}`} list={listId} className="input flex-1 min-w-0" disabled={busy} maxLength={200} placeholder="Tên địa điểm, địa chỉ, thành phố" value={queries[index]} onChange={e => {
            reset(); setQueries(old => old.map((v, i) => i === index ? e.target.value : v))
            setSelected(old => old.map((v, i) => i === index ? null : v))
            setChoices(old => old.map((v, i) => i === index ? [] : v))
            setHours(old => old.map((v, i) => i === index ? null : v))
            setSearched(old => old.map((v, i) => i === index ? false : v))
          }} />
          <button type="button" className="btn-outline" disabled={busy || queries[index].trim().length < 3} onClick={() => search(index)}>Tìm</button>
        </div>
        {searched[index] && choices[index].length === 0 && <p className="text-sm">Chưa tìm thấy vị trí khớp tên hoặc đúng số nhà và tên đường trong nguồn bản đồ. Các kết quả sai đường, thiếu số nhà đã được loại bỏ. Bạn có thể thử tên cơ sở kèm địa chỉ; không cần chọn một địa điểm gần giống.</p>}
        {choices[index].map(point => <label key={`${point.osmType}/${point.osmId}`} className="flex gap-2 text-sm py-1">
          <input type="radio" name={`${listId}-point-${index}`} disabled={busy} checked={selected[index]?.osmId === point.osmId && selected[index]?.osmType === point.osmType} onChange={() => {
            reset(); setSelected(old => old.map((v, i) => i === index ? point : v)); setHours(old => old.map((v, i) => i === index ? null : v))
          }} />
          <span><strong>{point.name || 'Địa điểm chưa có tên'}</strong><br />{point.address}</span>
        </label>)}
        {selected[index] && <div className="text-sm space-y-2">
          <a className="underline text-primary-700" target="_blank" rel="noopener noreferrer" href={`https://www.openstreetmap.org/${selected[index]!.osmType}/${selected[index]!.osmId}`}>Mở bản đồ để đối chiếu vị trí</a>
          <button type="button" className="btn-outline block" disabled={busy} onClick={() => loadHours(index)}>Tra giờ mở cửa từ nguồn bản đồ</button>
          {hours[index] && <>
            <p>{hours[index]!.openingHours || 'Chưa có dữ liệu giờ mở cửa'}<br /><span className="text-text-secondary">{hours[index]!.note}</span></p>
            <button type="button" className="btn-outline" disabled={recordedHours.includes(hours[index]!.sourceUrl)} onClick={() => {
              const data = hours[index]!
              onRecord(`Giờ mở cửa ${selected[index]!.name}: ${data.openingHours || 'Chưa có dữ liệu'}. ${data.note} Nguồn: ${data.sourceUrl}. Tra cứu: ${data.checkedAtUtc}.`)
              setRecordedHours(old => [...old, data.sourceUrl])
            }}>{recordedHours.includes(hours[index]!.sourceUrl) ? 'Đã ghi vào lịch' : 'Ghi thông tin giờ mở cửa vào đầu lịch'}</button>
          </>}
        </div>}
      </div>)}
      <label className="label">Số phút dành riêng cho chặng di chuyển này
        <input className="input mt-1" type="number" min={0} max={1440} step={1} disabled={busy} value={minutes} onChange={e => { reset(); setMinutes(e.target.value) }} />
      </label>
      <p className="text-xs text-text-secondary">Lấy giờ bắt đầu hoạt động sau trừ giờ kết thúc hoạt động trước; trừ riêng thời gian ăn, nghỉ, nhận/trả phòng hoặc thủ tục nếu có.</p>
      <button type="button" className="btn-primary" disabled={busy || !selected[0] || !selected[1] || minutes === '' || !Number.isInteger(Number(minutes)) || Number(minutes) < 0 || Number(minutes) > 1440} onClick={checkRoute}>{busy ? 'Đang tra cứu…' : 'Kiểm tra chặng ô tô / taxi'}</button>
      {error && <p role="alert" className="text-sm text-danger">{error}</p>}
      {route && <div aria-live="polite" className="border border-border rounded-lg p-3 space-y-2 text-sm">
        <p>{route.evidence.status === 'routed' ? 'Đã tính tuyến' : route.evidence.status === 'no_route' ? 'Không tìm được tuyến' : 'Cần dùng dự phòng'} · {route.evidence.reason}</p>
        {route.evidence.status === 'routed' && <>
          <p>{route.kilometers} km · chạy xe {route.drivingMinutes} phút + dự phòng {route.evidence.bufferMinutes} phút = {route.recommendedMinutes} phút.</p>
          <p className={route.fits ? 'text-text-primary' : 'text-danger'}>{route.fits ? 'Khoảng giờ đã nhập đủ theo ước tính cho chặng này.' : `Thiếu ${(route.recommendedMinutes ?? 0) - Number(minutes)} phút theo mức dự phòng; cần điều chỉnh lịch.`}</p>
        </>}
        <p className="text-text-secondary">Độ lệch tới đường: {route.evidence.fromSnapMeters?.toFixed(0) ?? 'chưa rõ'} m / {route.evidence.toSnapMeters?.toFixed(0) ?? 'chưa rõ'} m. Phiên bản dữ liệu đường: {route.evidence.dataVersion ?? 'chưa rõ'}.</p>
        <p className="text-text-secondary">Tuyến ô tô OSRM, không có giao thông trực tiếp; không áp dụng như tuyến xe máy. Mức đề xuất cộng 25% thời gian chạy xe và 10 phút dự phòng, không bao gồm thủ tục bến xe/sân bay.</p>
        <button type="button" className="btn-outline" disabled={recorded || route.evidence.status !== 'routed'} onClick={() => {
          onRecord(`Kiểm tra chặng ${selected[0]!.name} (${selected[0]!.address}) → ${selected[1]!.name} (${selected[1]!.address}): OSRM ô tô ${route.kilometers} km, ${route.drivingMinutes} phút; dự phòng đề xuất ${route.recommendedMinutes} phút, khung nhập ${minutes} phút. ${route.fits ? 'Đủ theo ước tính.' : 'Thiếu thời gian, cần chỉnh lịch.'} Tra cứu ${route.checkedAtUtc}. Không có giao thông trực tiếp; chưa xác nhận toàn bộ lịch. Nguồn vị trí: https://www.openstreetmap.org/${selected[0]!.osmType}/${selected[0]!.osmId} và https://www.openstreetmap.org/${selected[1]!.osmType}/${selected[1]!.osmId}.`)
          setRecorded(true)
        }}>{recorded ? 'Đã ghi vào lịch' : 'Ghi kết quả vào ghi chú đầu lịch'}</button>
      </div>}
      <p className="text-xs text-text-secondary">Dữ liệu © <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer" className="underline">OpenStreetMap contributors</a> · tìm kiếm Photon · tuyến đường OSRM.</p>
    </div>
  </details>
}
