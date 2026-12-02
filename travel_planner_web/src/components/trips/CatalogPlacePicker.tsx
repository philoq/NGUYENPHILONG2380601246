'use client'
import { useEffect, useId, useRef, useState } from 'react'
import { catalogApi, CatalogPlace } from '@/lib/locationCatalog'
import ApprovedSourceNote from './ApprovedSourceNote'

export default function CatalogPlacePicker({ label, query, onQuery, selected, destination, disabled = false }: {
  label: string; query: string; onQuery: (value: string, place: CatalogPlace | null) => void;
  selected: CatalogPlace | null; destination: string; disabled?: boolean
}) {
  const id = useId()
  const serial = useRef(0)
  const [results, setResults] = useState<CatalogPlace[]>([])
  const [busy, setBusy] = useState(false)
  const [searched, setSearched] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => { serial.current++; setResults([]); setSearched(false); setError(''); setBusy(false) }, [destination])
  useEffect(() => () => { serial.current++ }, [])
  async function search() {
    const version = ++serial.current
    setBusy(true); setResults([]); setError(''); setSearched(false)
    try {
      const places = await catalogApi.search(query, destination.trim() || undefined)
      if (serial.current === version) { setResults(places); setSearched(true) }
    } catch (e) { if (serial.current === version) setError((e as Error).message) }
    finally { if (serial.current === version) setBusy(false) }
  }
  return <div className="space-y-2">
    <label className="label" htmlFor={id}>{label}</label>
    <input id={id} className="input w-full" value={query} maxLength={200} disabled={disabled || busy}
      placeholder="Tên hoặc địa chỉ trong danh mục" onChange={e => { serial.current++; setResults([]); setSearched(false); onQuery(e.target.value, null) }} />
    <button type="button" className="btn-outline" onClick={search} disabled={disabled || busy || query.trim().length < 2}>{busy ? 'Đang tìm…' : 'Tìm trong danh mục'}</button>
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {searched && results.length === 0 && <p className="text-xs text-text-secondary">Chưa có địa điểm đã duyệt khớp yêu cầu. Bạn có thể nhập thông tin nơi ở và giữ thời gian di chuyển dự phòng, hoặc gửi đề xuất tại trang Danh mục địa điểm.</p>}
    {results.length > 0 && <div className="border border-border rounded-lg p-3 space-y-3 text-sm">
      <p className="font-semibold">Danh mục nội bộ · đã duyệt theo phạm vi nguồn</p>
      {results.map(place => <div key={place.locationId}>
        <button type="button" className="text-left w-full py-2 hover:text-primary-600" disabled={disabled} onClick={() => {
          setResults([]); setSearched(false)
          onQuery([place.name, place.address].filter(Boolean).join(', ').slice(0, 200), place)
        }}><strong>{place.name}</strong><br />{place.address || place.city}</button>
        <p className="text-xs text-text-secondary">{place.verificationScope === 'name_address' ? 'Đã đối chiếu tên và địa chỉ' : 'Mới đối chiếu tên địa điểm'} · chưa xác nhận giờ mở cửa/giá</p>
        <ApprovedSourceNote proofs={place.supplementalProofs} />
      </div>)}
    </div>}
    {selected && <p className="text-xs text-text-secondary">Đã chọn {selected.name} · {selected.latitude != null && selected.longitude != null ? 'Có tọa độ đại diện trong danh mục' : 'Chưa có tọa độ'}. Chưa xác minh tuyến hoặc cổng vào. <a className="underline" href={selected.sourceUrl} target="_blank" rel="noopener noreferrer">Nguồn địa điểm</a></p>}
    {!selected && query.trim() && <p role="status" className="text-xs text-text-secondary">Đang dùng tên nhập tay · chưa có ID danh mục. Bấm “Tìm trong danh mục”, rồi chọn đúng kết quả để giữ cơ sở và tọa độ.</p>}
    {selected && <ApprovedSourceNote proofs={selected.supplementalProofs} />}
  </div>
}
