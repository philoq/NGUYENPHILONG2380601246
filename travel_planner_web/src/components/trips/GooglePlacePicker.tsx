'use client'
import { useEffect, useId, useRef, useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Choice = { id: string; name: string; address: string; mapsUrl: string; attributions: { provider: string; providerUri: string | null }[] }

export default function GooglePlacePicker({ label, query, onQuery, onSelect, destination, disabled = false }: {
  label: string; query: string; onQuery: (value: string) => void; onSelect: (id: string) => void; destination: string; disabled?: boolean
}) {
  const inputId = useId()
  const [results, setResults] = useState<Choice[]>([])
  const [selected, setSelected] = useState('')
  const [busy, setBusy] = useState(false)
  const [searched, setSearched] = useState(false)
  const [error, setError] = useState('')
  const generation = useRef(0)
  useEffect(() => { generation.current++; setResults([]); setSelected(''); setSearched(false); setError(''); setBusy(false) }, [query, destination])
  useEffect(() => () => { generation.current++ }, [])
  async function search() {
    const version = ++generation.current
    setBusy(true); setError(''); setResults([]); setSelected(''); setSearched(false); onSelect('')
    try {
      const values = await axiosClient.get<Choice[]>('/places/search', { params: {
        query, dalatOnly: ['đà lạt', 'da lat', 'dalat', 'thành phố đà lạt'].includes(destination.trim().toLowerCase())
      } })
      if (generation.current === version) { setResults(values); setSearched(true) }
    } catch (e) { if (generation.current === version) setError((e as Error).message) }
    finally { if (generation.current === version) setBusy(false) }
  }
  return <div className="space-y-2">
    <label className="label" htmlFor={inputId}>{label}</label>
    <input id={inputId} className="input w-full" maxLength={200} value={query} disabled={disabled || busy}
      placeholder="Tên cơ sở hoặc địa chỉ, thành phố" onChange={e => { onSelect(''); onQuery(e.target.value) }} />
    <button type="button" className="btn-outline" disabled={disabled || busy || query.trim().length < 3} onClick={search}>{busy ? 'Đang tìm…' : 'Tìm địa điểm'}</button>
    <p className="text-xs text-text-secondary">Khi bấm Tìm, tên/địa chỉ được gửi tới Google Maps. <a className="underline" href="https://policies.google.com/privacy" target="_blank" rel="noopener noreferrer">Quyền riêng tư của Google</a></p>
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {searched && <div className="border border-border rounded-lg p-3 space-y-3 text-sm">
      <p translate="no" className="font-semibold">Google Maps</p>
      {results.length === 0 && <p>Chưa có kết quả phù hợp. Thử tên cơ sở kèm địa chỉ và thành phố.</p>}
      {results.map(place => <div key={place.id} className="space-y-1">
        <label className="flex gap-2 items-start">
          <input type="radio" name={inputId} checked={selected === place.id} disabled={disabled} onChange={() => { setSelected(place.id); onSelect(place.id) }} />
          <span><strong>{place.name || place.address}</strong><br />{place.address}</span>
        </label>
        <a className="underline" href={place.mapsUrl} target="_blank" rel="noopener noreferrer">Đối chiếu trên Google Maps</a>
        {place.attributions.map((a, i) => <p key={i} className="text-xs">{a.providerUri ? <a href={a.providerUri} target="_blank" rel="noopener noreferrer">{a.provider}</a> : a.provider}</p>)}
      </div>)}
    </div>}
    {selected && <p className="text-xs text-text-secondary">Đã chọn địa điểm. Các chặng liên quan vẫn dùng thời gian dự phòng.</p>}
  </div>
}
