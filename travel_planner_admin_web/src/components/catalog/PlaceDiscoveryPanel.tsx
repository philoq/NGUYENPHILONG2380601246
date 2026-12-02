'use client'

import { useState, type FormEvent } from 'react'
import Link from 'next/link'
import axiosClient from '@/lib/axiosClient'
import { catalogApi, type CatalogDraft } from '@/lib/locationCatalog'
import { catalogChanged } from './CatalogSyncNotice'

type DiscoveryPlace = {
  name: string
  locality: string
  osmUrl: string
  draft: CatalogDraft
  websiteUrl?: string | null
  referenceUrl?: string | null
}

export default function PlaceDiscoveryPanel() {
  const [city, setCity] = useState('')
  const [kind, setKind] = useState('attraction')
  const [keyword, setKeyword] = useState('')
  const [results, setResults] = useState<DiscoveryPlace[] | null>(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [adding, setAdding] = useState<string | null>(null)
  const [saved, setSaved] = useState<Record<string, 'pending' | 'existing'>>({})

  async function search(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (busy || adding || city.trim().length < 2 || keyword.trim().length < 2) return
    setBusy(true)
    setError('')
    setResults(null)
    try {
      const data = await axiosClient.get<{ items: DiscoveryPlace[] }>('/location-catalog/discover', {
        params: { city: city.trim(), kind, keyword: keyword.trim() },
      })
      setResults(data.items)
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Chưa tìm được địa điểm. Hãy thử lại.')
    } finally {
      setBusy(false)
    }
  }

  async function addPlace(place: DiscoveryPlace) {
    if (busy || adding || saved[place.osmUrl]) return
    setAdding(place.osmUrl)
    setError('')
    try {
      const result = await catalogApi.import([place.draft], true)
      if (!result.committed) throw new Error(result.rows[0]?.error || 'Chưa lưu được địa điểm.')
      setSaved(current => ({ ...current, [place.osmUrl]: result.newCount === 1 ? 'pending' : 'existing' }))
      if (result.newCount === 1) catalogChanged()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Chưa lưu được địa điểm. Hãy thử lại.')
    } finally {
      setAdding(null)
    }
  }

  return (
    <details className="card p-4 sm:p-5">
      <summary className="cursor-pointer font-semibold">Thêm tự động</summary>
      <div className="mt-4 space-y-4">
        <form className="space-y-3" onSubmit={search}>
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="label">Thành phố hoặc khu vực
              <input className="input mt-1 w-full" placeholder="Đà Nẵng" value={city}
                onChange={e => setCity(e.target.value)} required minLength={2} maxLength={80} disabled={busy} />
            </label>
            <label className="label">Loại địa điểm
              <select className="input mt-1 w-full" value={kind} onChange={e => setKind(e.target.value)} disabled={busy}>
                <option value="attraction">Tham quan</option>
                <option value="restaurant">Ăn uống</option>
                <option value="cafe">Cà phê</option>
                <option value="hotel">Lưu trú</option>
                <option value="transport">Đón/trả khách</option>
              </select>
            </label>
          </div>
          <label className="label block">Từ khóa
            <input className="input mt-1 w-full" placeholder="Chùa" value={keyword}
              onChange={e => setKeyword(e.target.value)} required minLength={2} maxLength={80} disabled={busy} />
          </label>
          <button className="btn-primary" disabled={busy || !!adding || city.trim().length < 2 || keyword.trim().length < 2}>
            {busy ? 'Đang tìm…' : 'Tìm địa điểm'}
          </button>
        </form>
        {error && <p role="alert" className="text-sm text-danger">{error}</p>}
        {results && <p role="status" className="text-sm text-text-secondary">
          {results.length ? `${results.length} ứng viên để đối chiếu` : 'Chưa thấy ứng viên phù hợp ngoài danh mục. Thử từ khóa khác.'}
        </p>}
        {!!results?.length && <>
          <ul className="divide-y divide-border">
            {results.map(place => <li key={place.osmUrl} className="space-y-1 py-3">
              <h3 className="font-semibold">{place.name}</h3>
              <p className="text-sm text-text-secondary">{place.draft.address || place.locality}</p>
              <div className="flex flex-wrap gap-x-4 gap-y-1 text-sm">
                {place.websiteUrl && <a className="underline" href={place.websiteUrl} target="_blank" rel="noopener noreferrer">Trang web được ghi nhận</a>}
                {place.referenceUrl && <a className="underline" href={place.referenceUrl} target="_blank" rel="noopener noreferrer">Bài tham khảo</a>}
                <a className="underline" href={place.osmUrl} target="_blank" rel="noopener noreferrer">OpenStreetMap</a>
              </div>
              <div className="pt-2">
                {saved[place.osmUrl]
                  ? <p role="status" className="text-sm">
                    {saved[place.osmUrl] === 'pending' ? 'Đã thêm vào chờ duyệt. ' : 'Địa điểm đã có trong danh mục. '}
                    <Link className="underline" href={saved[place.osmUrl] === 'pending' ? '/catalog' : '/knowledge#catalog-search'}>{saved[place.osmUrl] === 'pending' ? 'Mở Duyệt địa điểm' : 'Mở Kho tri thức'}</Link>
                  </p>
                  : <button type="button" className="btn-secondary text-sm" onClick={() => addPlace(place)} disabled={busy || !!adding}>
                    {adding === place.osmUrl ? 'Đang thêm…' : 'Thêm vào chờ duyệt'}
                  </button>}
              </div>
            </li>)}
          </ul>
          <p className="text-xs text-text-secondary">Dữ liệu từ Photon và <a className="underline" href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">© OpenStreetMap contributors</a>.</p>
        </>}
      </div>
    </details>
  )
}

