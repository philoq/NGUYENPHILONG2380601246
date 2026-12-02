'use client'

import { useEffect, useState } from 'react'
import Link from 'next/link'
import { catalogApi, type CatalogEntry } from '@/lib/locationCatalog'

const pageSize = 10

export default function CatalogReviewQueue() {
  const [entries, setEntries] = useState<CatalogEntry[] | null>(null)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  const [page, setPage] = useState(0)

  useEffect(() => {
    let active = true
    setError('')
    setEntries(null)
    setPage(0)
    catalogApi.entries('pending')
      .then(items => { if (active) setEntries(items) })
      .catch(() => { if (active) setError('Chưa tải được hồ sơ chờ duyệt.') })
    return () => { active = false }
  }, [refresh])

  useEffect(() => {
    const reload = () => setRefresh(value => value + 1)
    window.addEventListener('catalog-changed', reload)
    return () => window.removeEventListener('catalog-changed', reload)
  }, [])

  return <section className="card space-y-3 p-4">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 className="text-lg font-semibold">Hồ sơ chờ duyệt</h2>
      <button type="button" className="btn-secondary text-sm" disabled={!entries && !error}
        onClick={() => setRefresh(value => value + 1)}>Tải lại</button>
    </div>
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {!entries && !error && <p role="status" className="text-sm text-text-secondary">Đang tải hồ sơ…</p>}
    {entries?.length === 0 && <p className="text-sm text-text-secondary">Danh mục hiện không có hồ sơ chờ duyệt.</p>}
    {!!entries?.length && <>
      <ul className="divide-y divide-border">
        {entries.slice(page * pageSize, (page + 1) * pageSize).map(entry => <li key={entry.id} className="flex flex-wrap items-center justify-between gap-2 py-3">
          <div className="min-w-0">
            <p className="font-medium">{entry.draft.name}</p>
            <p className="break-words text-sm text-text-secondary">{entry.draft.address || entry.draft.city}</p>
          </div>
          <Link className="btn-secondary inline-flex text-sm" href={`/catalog#catalog-entry-${entry.id}`}>Mở để duyệt</Link>
        </li>)}
      </ul>
      {entries.length > pageSize && <div className="flex flex-wrap items-center gap-2 text-sm">
        <button type="button" className="btn-secondary" disabled={page === 0} onClick={() => setPage(value => value - 1)}>Trang trước</button>
        <span>Trang {page + 1}/{Math.ceil(entries.length / pageSize)}</span>
        <button type="button" className="btn-secondary" disabled={(page + 1) * pageSize >= entries.length} onClick={() => setPage(value => value + 1)}>Trang tiếp</button>
      </div>}
      {entries.length === 200 && <p className="text-sm text-text-secondary">Đang hiển thị tối đa 200 hồ sơ gần nhất.</p>}
    </>}
  </section>
}
