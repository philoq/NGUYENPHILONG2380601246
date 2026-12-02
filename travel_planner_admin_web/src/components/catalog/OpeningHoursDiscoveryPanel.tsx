'use client'

import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Evidence = { start: string; end: string; summary: string; sourceUrl: string; sourceTitle: string;
  mentionedSources?: string[]; citationStatus?: string }
type Result = {
  enabled: boolean
  items: { id: number; name: string; status: string; checkedAt?: string | null; nextAttemptAt?: string | null; evidence?: Evidence[] | null }[]
}

const labels: Record<string, string> = {
  not_started: 'Chưa tra cứu',
  queued: 'Chờ tra cứu',
  running: 'Đang tra cứu',
  reference_only: 'Có giờ tham khảo',
  conflicting_hours: 'Cần đối chiếu giờ khác nhau',
  no_grounded_hours: 'Chưa tìm được khung giờ có nguồn',
  timeout: 'Nguồn phản hồi quá thời gian',
  invalid_response: 'Phản hồi chưa đọc được',
}

export default function OpeningHoursDiscoveryPanel() {
  const [data, setData] = useState<Result>()
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)

  async function load() {
    setBusy(true)
    setFailed(false)
    try {
      setData(await axiosClient.get<Result>('/admin/knowledge/opening-hours-discovery'))
    } catch {
      setFailed(true)
    } finally {
      setBusy(false)
    }
  }

  return <section className="space-y-3">
    <button type="button" className="btn-secondary" onClick={load} disabled={busy}>{busy ? 'Đang tải…' : 'Xem đề xuất giờ mở cửa'}</button>
    {failed && <p role="alert" className="text-danger">Chưa tải được đề xuất giờ mở cửa.</p>}
    {data && <>
      <p className="text-sm text-text-secondary">{data.enabled ? 'Cấu hình API có bật lịch tra cứu.' : 'Cấu hình API chưa bật lịch tra cứu.'} Các đề xuất đang chờ đối chiếu trước khi dùng để xếp lịch.</p>
      <ul className="space-y-3">
        {data.items.map(item => <li key={item.id} className="rounded-lg border border-border p-3">
          <p className="font-semibold">{item.name} · #{item.id}</p>
          <p className="text-sm text-text-secondary">{labels[item.status] ?? `Tra cứu gặp lỗi (${item.status})`}
            {item.checkedAt && ` · ${new Date(item.checkedAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}`}
          </p>
          {item.evidence?.map(source => <div key={`${source.sourceUrl}:${source.start}:${source.end}`} className="mt-2 text-sm">
            <strong>{source.start}–{source.end}</strong>
            <p>{source.summary}</p>
            {source.citationStatus === 'different_source' && <p className="mt-1 text-danger">
              Nguồn đính kèm khác nguồn được nhắc đến ({source.mentionedSources?.join(', ')}). Cần mở nguồn gốc để đối chiếu.
            </p>}
            <a className="text-primary underline" href={source.sourceUrl} target="_blank" rel="noopener noreferrer">{source.sourceTitle || 'Mở nguồn đối chiếu'}</a>
          </div>)}
        </li>)}
      </ul>
    </>}
  </section>
}
