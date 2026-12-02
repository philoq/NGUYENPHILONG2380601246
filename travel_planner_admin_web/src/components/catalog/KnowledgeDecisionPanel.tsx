'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Item = { externalId: string; label?: string | null; decision: string; reasons: string[]; declaredPrecisionDegrees?: number | null; targets: { catalogId: number }[] }
type Report = { token: string; after?: string | null; limit: number; version: string; items: Item[]; counts: Record<string, number>; hasNext: boolean; nextCursor?: string | null; publicationEnabled: boolean }
type Run = { id: string; createdAt: string; status: string; payloadHash: string; isCurrentPreview: boolean; report: Report }
type History = { id: string; createdAt: string; retracted: boolean }
const labels: Record<string, string> = { no_change: 'Không đổi · không cần xử lý', blocked: 'Giữ lại', manual_review: 'Cần đối chiếu thủ công', eligible_new_proposal: 'Có thể đề xuất địa điểm mới', eligible_link_proposal: 'Có thể đề xuất liên kết danh mục' }
const reasons: Record<string, string> = {
  missing_coordinate: 'Thiếu tọa độ', multiple_coordinates: 'Có nhiều tọa độ', coordinate_precision_unknown: 'Chưa rõ độ phân giải tọa độ',
  coordinate_precision_too_coarse: 'Tọa độ nguồn quá thô theo ngưỡng sàng lọc', source_type_requires_manual_mapping: 'Cần đối chiếu loại địa điểm',
  identity_match_ambiguous_or_incompatible: 'Đối sánh danh tính chưa duy nhất hoặc không tương thích', canonical_target_not_eligible: 'Liên kết danh tính chưa đủ điều kiện',
  source_unchanged_no_catalog_action: 'Nguồn không đổi', proposal_only_not_authorized_to_publish: 'Chỉ là đề xuất, chưa được công bố',
  structured_identity_coordinate_and_type_pass: 'Qua sàng lọc tên, tọa độ và loại nguồn', unique_approved_name_coordinate_match: 'Khớp duy nhất tên và tọa độ của mục đã duyệt',
  published_operation_caution: 'Còn cảnh báo hoạt động', source_quarantined: 'Nguồn đang cách ly', source_model_inference_forbidden: 'Nguồn chưa cho phép sử dụng cho mô hình',
  historical_source_not_currently_accessible: 'Nguồn lịch sử hiện không đủ quyền hiển thị', publication_preview_blocked: 'Chưa qua điều kiện đề xuất công bố',
}
export default function KnowledgeDecisionPanel() {
  const [report, setReport] = useState<Report | null>(null)
  const [run, setRun] = useState<Run | null>(null)
  const [history, setHistory] = useState<History[]>([])
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [historyPage, setHistoryPage] = useState(1)
  const request = async (action: () => Promise<void>) => {
    setBusy(true); setError('')
    try { await action() } catch { setError('Chưa thực hiện được. Kiểm tra quyền biên tập hoặc tải lại kết quả đánh giá.') }
    finally { setBusy(false) }
  }
  const evaluate = (after?: string) => request(async () => { setRun(null); setReport(null); setReport(await axiosClient.get<Report>('/knowledge-graph/updates/decision-preview', { params: { after, limit: 20 } })) })
  const list = (page = 1) => request(async () => { setHistory(await axiosClient.get<History[]>('/knowledge-graph/updates/decision-runs', { params: { page } })); setHistoryPage(page) })
  const read = (id: string) => request(async () => { const result = await axiosClient.get<Run>(`/knowledge-graph/updates/decision-runs/${id}`); setRun(result); setReport(result.report); setNote('') })
  return <section className="card p-5 space-y-4">
    <h2 className="font-semibold text-lg">Kiểm tra điều kiện công bố</h2>
    <p className="text-sm text-text-secondary">Chạy thử trên snapshot hiện có, không thu thập nguồn mới. Đủ điều kiện đề xuất vẫn chưa được công bố và chưa bổ sung địa điểm cho AI.</p>
    <p className="text-xs text-text-secondary">Tọa độ phải có đúng một giá trị và độ phân giải nguồn khai báo không quá 0,001°. Đây là ngưỡng sàng lọc, chưa xác nhận độ chính xác, cổng vào hoặc tuyến đường.</p>
    <div className="flex flex-wrap gap-2">
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => evaluate()}>Đánh giá lô nguồn</button>
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => list()}>Lịch sử lô chạy thử</button>
    </div>
    {busy && <p role="status">Đang đối chiếu…</p>}
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {history.map(h => <button type="button" key={h.id} disabled={busy} onClick={() => read(h.id)} className="block text-sm underline break-all">{new Date(h.createdAt).toLocaleString('vi-VN')} · {h.id} · {h.retracted ? 'Đã thu hồi đánh giá' : 'Lô chạy thử'}</button>)}
    <div className="flex gap-2">{historyPage > 1 && <button type="button" disabled={busy} onClick={() => list(historyPage - 1)}>Trang lịch sử trước</button>}{history.length === 20 && <button type="button" disabled={busy} onClick={() => list(historyPage + 1)}>Trang lịch sử tiếp</button>}</div>
    {run && <div className="text-sm space-y-2 break-words">
      <p>Lô {run.id} · {run.status === 'retracted' ? 'Đã thu hồi đánh giá' : 'Đã lưu chạy thử'}</p>
      <p className="text-xs text-text-secondary">Hash biên bản: {run.payloadHash}</p>
      {!run.isCurrentPreview && <p role="status">Nguồn hoặc danh mục hiện tại khác lô này. Hãy đánh giá lại trước khi dùng kết quả.</p>}
      {run.status !== 'retracted' && <div>
        <label className="block">Lý do thu hồi bản đánh giá<input className="input w-full mt-1" value={note} maxLength={1000} onChange={e => setNote(e.target.value)} /></label>
        <button type="button" className="btn-secondary mt-2" disabled={busy || !note.trim()} onClick={() => request(async () => { setRun(await axiosClient.post<Run>(`/knowledge-graph/updates/decision-runs/${run.id}/retract`, { note })); setHistory([]) })}>Thu hồi bản đánh giá</button>
        <p className="text-xs text-text-secondary mt-1">Chỉ ghi nhận thu hồi kết quả chạy thử, không sửa dữ liệu địa điểm.</p>
      </div>}
    </div>}
    {report && <>
      <p className="text-sm">{report.items.length} nhóm nguồn trong trang · {report.version}</p>
      <ul className="text-sm space-y-1">{Object.entries(report.counts).map(([k, n]) => <li key={k}>{labels[k] || k}: {n}</li>)}</ul>
      {report.items.map(item => <details key={item.externalId} className="border border-border rounded-xl p-3 text-sm">
        <summary className="cursor-pointer">{item.label || item.externalId} · {labels[item.decision] || item.decision}</summary>
        <p className="text-text-secondary mt-2">{item.externalId}{item.declaredPrecisionDegrees != null ? ` · độ phân giải khai báo ${item.declaredPrecisionDegrees}°` : ''}</p>
        <ul className="list-disc pl-5 mt-2">{item.reasons.map(reason => <li key={reason}>{reasons[reason] || reason}</li>)}</ul>
        {!!item.targets.length && <p>Danh mục đối chiếu: {item.targets.map(t => `#${t.catalogId}`).join(', ')}</p>}
      </details>)}
      {!run && <button type="button" className="btn-secondary" disabled={busy || report.publicationEnabled} onClick={() => request(async () => { setRun(await axiosClient.post<Run>('/knowledge-graph/updates/decision-runs', { token: report.token, after: report.after, limit: report.limit })) })}>Lưu lô chạy thử</button>}
      {report.hasNext && report.nextCursor && <button type="button" className="btn-secondary ml-2" disabled={busy} onClick={() => evaluate(report.nextCursor!)}>Đánh giá trang nguồn tiếp</button>}
    </>}
  </section>
}
