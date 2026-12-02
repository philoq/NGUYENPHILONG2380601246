'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
type Value = { factId: string; evidenceId: string; documentVersionId: string; documentHash: string; language?: string | null; valueJson: string; locator: string }
export type SourceUpdateRow = { externalId: string; catalogId?: number | null; label?: string | null; status: string; priority: number; baselineRevision?: string | null;
  latestRevision?: string | null; token: string; reasons: string[]; fields: { field: string; status: string; before: Value[]; after: Value[] }[] }
export type SourceUpdatePage = { items: SourceUpdateRow[]; hasNext: boolean; nextCursor?: string | null; counts?: Record<string, number>; publicationEnabled: boolean }
type IndexPreview = { token: string; ready: number; alreadyIndexed: number; held: number; items: { auditId: number; externalId?: string; status: string; reasons: string[] }[] }
const statusText: Record<string,string> = { unchanged: 'Không đổi', new_candidate: 'Nguồn chưa có liên kết đã duyệt', review_changes: 'Có thay đổi cần đối chiếu', held: 'Giữ lại để kiểm tra' }
export const fieldText: Record<string,string> = { name: 'Tên', alias: 'Tên thay thế', address: 'Địa chỉ', coordinate: 'Tọa độ', instance_of: 'Phân loại nguồn' }
const reasonText: Record<string,string> = { source_policy_unavailable: 'Nguồn chưa đủ quyền đọc/hiển thị hoặc chính sách đã đổi', source_quarantined: 'Bản nguồn đang bị cách ly',
  publication_receipt_requires_index_review: 'Đã có biên bản công bố nhưng chưa có chỉ mục hợp lệ', catalog_revision_changed: 'Danh mục đã đổi sau biên bản công bố',
  catalog_changed_since_publication: 'Danh mục đã đổi sau biên bản công bố', ambiguous_publication_receipts: 'Nhiều biên bản cho cùng danh tính nguồn',
  canonical_binding_not_unique: 'Liên kết danh tính chưa duy nhất', published_operation_caution: 'Chưa giải quyết cảnh báo tiếp đón/hoạt động',
  published_identity_caution: 'Chưa giải quyết mâu thuẫn danh tính/chi nhánh', revision_content_conflict: 'Cùng revision nhưng nội dung nguồn mâu thuẫn',
  snapshot_unavailable_or_invalid: 'Snapshot thiếu, hết thời hạn hoặc không khớp hash', receipt_evidence_lineage_mismatch: 'Biên bản và bằng chứng nguồn không khớp' }
export const sourceUpdateReasons = (values: string[]) => values.map(v => reasonText[v] || 'Cần kiểm tra nguồn và liên kết danh mục.').join(' · ')
export function readableValue(value: Value): string {
  try {
    const data = JSON.parse(value.valueJson)
    if (typeof data.text === 'string') return data.text
    if (typeof data.latitude === 'number' && typeof data.longitude === 'number')
      return data.latitude + ', ' + data.longitude + (typeof data.precisionDegrees === 'number' ? ' · độ phân giải nguồn khai báo: ' + data.precisionDegrees + '°' : ' · chưa rõ độ phân giải nguồn')
    if (typeof data.qid === 'string') return 'Mã phân loại nguồn: ' + data.qid
    return JSON.stringify(data)
  } catch { return 'Không đọc được giá trị nguồn' }
}
export default function KnowledgeUpdatesPanel() {
  const [page, setPage] = useState<SourceUpdatePage | null>(null)
  const [index, setIndex] = useState<IndexPreview | null>(null)
  const [filter, setFilter] = useState('all')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const preview = async (after?: string) => {
    setBusy(true); setError('')
    try { setPage(await axiosClient.get<SourceUpdatePage>('/knowledge-graph/updates/preview', { params: { after, limit: 20 } })) }
    catch { setPage(null); setError('Chưa đọc được đối chiếu cập nhật. Kiểm tra API, quyền biên tập.') }
    finally { setBusy(false) }
  }
  const indexPreview = async () => {
    setBusy(true); setError(''); setMessage('')
    try { setIndex(await axiosClient.get<IndexPreview>('/knowledge-graph/updates/index-preview')) }
    catch { setIndex(null); setError('Chưa đối chiếu được biên bản công bố để lập chỉ mục.') }
    finally { setBusy(false) }
  }
  const buildIndex = async () => {
    if (!index) return
    setBusy(true); setError('')
    try {
      const result = await axiosClient.post<{ indexed: number; held: number }>('/knowledge-graph/updates/index', { token: index.token })
      setMessage(`Đã thêm ${result.indexed} liên kết kỹ thuật; giữ lại ${result.held} mục cần đối chiếu. Chưa công bố địa điểm.`)
      setIndex(null); setPage(null)
    } catch { setIndex(null); setError('Chưa ghi được chỉ mục hoặc preview đã thay đổi. Hãy xem lại trước khi thử tiếp.') }
    finally { setBusy(false) }
  }
  return <section className="card p-5 space-y-4">
    <div><h2 className="font-semibold text-lg">Thay đổi từ Wikidata</h2>
      <p className="text-sm text-text-secondary mt-1">So sánh bản nguồn mới với bản đã công bố. Hệ thống chỉ hiển thị thay đổi, chưa tự duyệt.</p></div>
    <div className="flex flex-wrap gap-2">
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => preview()}>Xem thay đổi nguồn</button>
    </div>
    {busy && <p role="status" className="text-sm">Đang đối chiếu…</p>}
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {message && <p role="status" className="text-sm">{message}</p>}
    {page && <>
      <div className="flex flex-wrap gap-3 items-center text-sm">
        <label>Lọc trong trang <select value={filter} onChange={e => setFilter(e.target.value)} className="input ml-2"><option value="all">Tất cả</option>{Object.entries(statusText).map(([v, label]) => <option key={v} value={v}>{label}</option>)}</select></label>
        <span className="text-text-secondary">{page.items.length} nhóm nguồn trong trang này.</span>
      </div>
      {page.items.length === 0 && <p className="text-sm">Chưa có snapshot nguồn trong phạm vi này. Không có request thu thập mới nào được chạy bởi thao tác preview.</p>}
      {page.items.filter(r => filter === 'all' || r.status === filter).sort((a, b) => a.priority - b.priority || a.externalId.localeCompare(b.externalId)).map(row => <details key={row.externalId} className="border border-border rounded-xl p-3 text-sm">
        <summary className="cursor-pointer"><strong>{row.label || row.externalId}</strong> · {statusText[row.status] || row.status}{row.catalogId ? ` · danh mục #${row.catalogId}` : ''}</summary>
        <p className="text-xs text-text-secondary mt-2">{row.externalId} · bản đã duyệt {row.baselineRevision || 'chưa có'} → bản nguồn {row.latestRevision || 'chưa đủ điều kiện đọc'}</p>
        {!!row.reasons.length && <p className="mt-2">Lý do: {sourceUpdateReasons(row.reasons)}</p>}
        {row.fields.filter(f => f.status !== 'unchanged').map(field => <div key={field.field} className="mt-3">
          <strong>{fieldText[field.field] || field.field}: {({ missing_in_latest_revision: 'Thiếu trong bản mới · chưa xóa dữ liệu cũ', added: 'Bổ sung', changed: 'Thay đổi', conflicted: 'Mâu thuẫn' } as Record<string,string>)[field.status] || field.status}</strong>
          <div className="mt-1 space-y-2">{[['Trước', field.before], ['Sau', field.after]].map(([label, values]) => <div key={label as string}><span>{label as string}</span>
            {(values as Value[]).length === 0 ? <p className="text-text-secondary">Không có giá trị nguồn.</p> : (values as Value[]).map(v => <div key={v.factId} className="text-xs text-text-secondary break-words"><p>{readableValue(v)}</p><details><summary className="cursor-pointer">Chi tiết bằng chứng</summary><pre className="whitespace-pre-wrap">{v.valueJson}</pre><p>{v.language || 'und'} · {v.locator}</p><p>Snapshot {v.documentVersionId} · hash {v.documentHash}</p></details></div>)}
          </div>)}</div>
        </div>)}
      </details>)}
      {page.hasNext && page.nextCursor && <button type="button" className="btn-secondary" disabled={busy} onClick={() => preview(page.nextCursor!)}>Trang tiếp</button>}
    </>}
    <details className="rounded-xl border border-border p-3">
      <summary className="cursor-pointer text-sm font-semibold">Kiểm tra liên kết danh mục</summary>
      <div className="mt-3 space-y-2 text-sm">
        <button type="button" className="btn-secondary" disabled={busy} onClick={indexPreview}>Đối chiếu liên kết từ biên bản duyệt</button>
        {index && <>
          <p>{index.ready} đủ điều kiện lập chỉ mục · {index.alreadyIndexed} đã có · {index.held} giữ lại.</p>
          <button type="button" className="btn-secondary" disabled={busy || index.ready === 0} onClick={buildIndex}>Lập chỉ mục từ biên bản đã duyệt</button>
          {!!index.held && <details><summary className="cursor-pointer">Các biên bản giữ lại</summary><ul className="list-disc pl-5">{index.items.filter(i => i.status === 'held').map(i => <li key={i.auditId}>{i.externalId || 'Biên bản'} · #{i.auditId}: {sourceUpdateReasons(i.reasons)}</li>)}</ul></details>}
        </>}
      </div>
    </details>
  </section>
}
