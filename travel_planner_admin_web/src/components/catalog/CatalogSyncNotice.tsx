'use client'

import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

export type CatalogSyncResult = { succeeded: boolean; message: string; runId?: string | null }
export function catalogChanged() { window.dispatchEvent(new Event('catalog-changed')) }

export default function CatalogSyncNotice({ result }: { result?: CatalogSyncResult | null }) {
  const [retry, setRetry] = useState<CatalogSyncResult | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const shown = retry ?? result
  return <div className="space-y-2 text-sm">
    {shown && <p role="status" className={shown.succeeded ? 'text-text-secondary' : 'text-danger'}>{shown.message}</p>}
    {error && <p role="alert" className="text-danger">{error}</p>}
    {(!shown || !shown.succeeded) && <button type="button" className="btn-secondary" disabled={busy} onClick={async () => {
      setBusy(true); setError('')
      try { setRetry(await axiosClient.post<CatalogSyncResult>('/knowledge-graph/publication/sync')); catalogChanged() }
      catch (e) { setError((e as Error).message) } finally { setBusy(false) }
    }}>{busy ? 'Đang đồng bộ…' : shown ? 'Thử lại đồng bộ' : 'Đồng bộ lại kho tri thức'}</button>}
  </div>
}
