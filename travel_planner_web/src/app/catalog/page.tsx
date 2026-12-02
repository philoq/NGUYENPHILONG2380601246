'use client'
import { useRef, useState } from 'react'
import AppLayout from '@/components/layout/AppLayout'
import { catalogApi, CatalogPlace } from '@/lib/locationCatalog'
import PlaceProposal from '@/components/PlaceProposal'
const kinds: Record<string, string> = { attraction: 'Tham quan', restaurant: 'Ăn uống', cafe: 'Cà phê', hotel: 'Lưu trú', transport: 'Đón/trả khách' }
export default function CatalogPage() {
  const [query, setQuery] = useState(''); const [city, setCity] = useState('Đà Lạt'); const [places, setPlaces] = useState<CatalogPlace[]>([]); const [busy, setBusy] = useState(false); const [error, setError] = useState(''); const [searched, setSearched] = useState(false); const serial = useRef(0)
  async function search(event: React.FormEvent) {
    event.preventDefault(); const current = ++serial.current; setBusy(true); setError('')
    try { const found = await catalogApi.search(query.trim(), city || undefined); if (current === serial.current) { setPlaces(found); setSearched(true) } }
    catch (e) { if (current === serial.current) setError((e as Error).message) }
    finally { if (current === serial.current) setBusy(false) }
  }
  function changed() { serial.current++; setPlaces([]); setSearched(false); setBusy(false) }
  return <AppLayout><main className="max-w-4xl mx-auto px-4 py-8 space-y-5">
    <h1 className="text-2xl font-display font-bold">Danh mục địa điểm</h1><p className="text-text-secondary text-sm">Tra cứu địa điểm đã duyệt và nguồn tham khảo để chuẩn bị chuyến đi.</p>
    <form onSubmit={search} className="flex flex-wrap gap-3"><input aria-label="Tên hoặc địa chỉ" className="input flex-1 min-w-0" maxLength={200} placeholder="Tên, tên thay thế hoặc địa chỉ" value={query} onChange={e => { changed(); setQuery(e.target.value) }} /><input aria-label="Điểm đến" className="input w-40" maxLength={100} value={city} onChange={e => { changed(); setCity(e.target.value) }} /><button className="btn-primary" disabled={busy || query.trim().length < 2}>{busy ? 'Đang tìm…' : 'Tìm địa điểm'}</button></form>
    {error && <p role="alert" className="text-danger">{error}</p>}
    {places.map(place => <article key={place.catalogId} className="card p-4 space-y-2"><h2 className="font-semibold">{place.name}</h2><p>{place.address || place.city} · {kinds[place.kind] || place.kind}</p><p className="text-sm text-text-secondary">{place.verificationScope === 'name_address' ? 'Đã đối chiếu tên và địa chỉ' : 'Đã đối chiếu tên'}{place.sourceReviewedOn && ` · ${place.sourceReviewedOn}`} · giờ, giá và lối vào cần kiểm tra riêng.</p><a className="underline text-sm" href={place.sourceUrl} target="_blank" rel="noopener noreferrer">Nguồn tham khảo</a></article>)}
    {searched && !places.length && <p>Chưa tìm được địa điểm đã duyệt phù hợp. Hãy thử tên hoặc địa chỉ cụ thể hơn.</p>}
    <PlaceProposal />
  </main></AppLayout>
}
