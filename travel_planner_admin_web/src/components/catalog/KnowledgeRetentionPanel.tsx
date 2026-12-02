'use client'

import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type References = Record<string, number | null>
type Item = { versionId: string; contentHash: string; deadline: string; state: string; action: string; references: References; historyScanComplete: boolean }
type Preview = { rule: string; token: string; checkedAt: string; expiredTotal: number; dueWithin7DaysTotal: number; items: Item[]; after: string | null; limit: number; hasNext: boolean; nextCursor: string | null; deletionEnabled: boolean; manualErasureEnabled?: boolean }
type Erasure = { id: string; versionId: string; actorId: number; createdAt: string; contentHash: string; payloadHash: string }
type ErasureHistory = { page: number; total: number; items: Erasure[] }
type Receipt = { id: string; actorId: number; createdAt: string; payloadHash: string; report: Preview }
type History = { page: number; total: number; items: Omit<Receipt, 'report'>[] }
const time = (value: string) => new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(value) ? value : value + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
const actions: Record<string, string> = { not_due: 'Chưa đến hạn · chuẩn bị rà soát', review_preserve_lineage: 'Đến hạn, còn tham chiếu · rà soát nội dung và giữ truy vết', review_unreferenced: 'Đến hạn · chưa tìm thấy tham chiếu trong phạm vi kiểm tra', review_incomplete_history: 'Đến hạn · chưa kiểm tra hết lịch sử' }
const refLabels: Record<string, string> = { evidence: 'Bằng chứng', assertionLinks: 'Liên kết khẳng định (gồm lịch sử)', staging: 'Staging', extractions: 'Lượt trích xuất', sourceLinks: 'Liên kết nguồn', fetchAttempts: 'Lượt tải', discoveryJobs: 'Job discovery', savedTrips: 'Ngữ cảnh chuyến đã lưu', planSnapshots: 'Lịch sử phương án', catalogAudits: 'Biên bản danh mục', decisionRuns: 'Lô quyết định nguồn', supplementRuns: 'Hồ sơ staging Photon' }

export default function KnowledgeRetentionPanel() {
  const [erasures, setErasures] = useState<ErasureHistory | null>(null)
  const [pendingErasure, setPendingErasure] = useState<string | null>(null)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [history, setHistory] = useState<History | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function load(after?: string) {
    setBusy(true); setError(''); setReceipt(null); setPendingErasure(null)
    try { setPreview(await axiosClient.get<Preview>('/knowledge-graph/updates/retention/preview', { params: { after, limit: 10 } })) }
    catch { setPreview(null); setError('Chưa đọc được preview retention. Kiểm tra kết nối, quyền biên tập và schema KG mới.') }
    finally { setBusy(false) }
  }
  async function loadErasures(page = 1) {
    setBusy(true); setError('')
    try { setErasures(await axiosClient.get<ErasureHistory>('/knowledge-graph/updates/retention/erasures', { params: { page } })) }
    catch { setErasures(null); setError('Chưa đọc được lịch sử xử lý nội dung.') }
    finally { setBusy(false) }
  }
  async function erase() {
    if (!preview || !pendingErasure) return
    setBusy(true); setError('')
    try {
      await axiosClient.post<Erasure>('/knowledge-graph/updates/retention/erase', { versionId: pendingErasure, token: preview.token, after: preview.after, limit: preview.limit })
      setPreview(null); setPendingErasure(null); setReceipt(null)
      setErasures(await axiosClient.get<ErasureHistory>('/knowledge-graph/updates/retention/erasures'))
    } catch { setPreview(null); setPendingErasure(null); setError('Chưa xác nhận được kết quả xử lý. Xem lịch sử xử lý và tải preview mới trước khi thử lại.') }
    finally { setBusy(false) }
  }
  async function record() {
    if (!preview) return
    setBusy(true); setError('')
    try { setReceipt(await axiosClient.post<Receipt>('/knowledge-graph/updates/retention/assessments', { token: preview.token, after: preview.after, limit: preview.limit })); setHistory(null) }
    catch { setPreview(null); setError('Chưa ghi được biên bản hoặc preview đã đổi. Xem lại trước khi ghi; chưa có thao tác xóa nào được thực hiện.') }
    finally { setBusy(false) }
  }
  async function loadHistory(page = 1) {
    setBusy(true); setError('')
    try { setHistory(await axiosClient.get<History>('/knowledge-graph/updates/retention/assessments', { params: { page } })) }
    catch { setHistory(null); setError('Chưa đọc được lịch sử biên bản retention.') }
    finally { setBusy(false) }
  }
  async function read(id: string) {
    setBusy(true); setError('')
    try { setReceipt(await axiosClient.get<Receipt>(`/knowledge-graph/updates/retention/assessments/${id}`)) }
    catch { setReceipt(null); setError('Chưa đọc được biên bản này.') }
    finally { setBusy(false) }
  }
  function rows(data: Preview, current = false) {
    return <div className="space-y-3 text-sm">
      <p>{data.expiredTotal} tài liệu quá hạn · {data.dueWithin7DaysTotal} tài liệu đến hạn trong 7 ngày (toàn bộ dữ liệu có thời hạn lưu).</p>
      <p className="text-xs text-text-secondary">Đánh giá lúc {time(data.checkedAt)} · giờ Việt Nam. Trang này có {data.items.length} mục; biên bản chỉ ghi nhận trang đang xem. Tham chiếu có thể giao nhau, không cộng thành số hồ sơ cần xóa.</p>
      {data.items.length === 0 && <p>Không có tài liệu đến hạn trong phạm vi trang này. Các phiên bản bị hạn chế quyền đọc không tự trở thành tài liệu cần xóa.</p>}
      {data.items.map(item => <details key={item.versionId} className="border border-border rounded-lg p-3">
        <summary className="cursor-pointer">{actions[item.action] || 'Cần rà soát'} · hạn {time(item.deadline)}</summary>
        {item.action === 'payload_absent' && <p>Nội dung nguồn không còn trong phiên bản này; metadata truy vết được giữ lại. Xem lịch sử xử lý để đối chiếu.</p>}
        <p className="break-all text-xs mt-2">Mã phiên bản: {item.versionId}</p>
        <p className="break-all text-xs text-text-secondary">Hash nội dung: {item.contentHash}</p>
        <dl className="mt-2 space-y-1">{Object.entries(item.references).map(([key, value]) => <div key={key} className="flex justify-between gap-3"><dt>{refLabels[key] || key}</dt><dd>{value === null ? 'Chưa kiểm tra hết' : value}</dd></div>)}</dl>
        {!item.historyScanComplete && <p className="mt-2">Lịch sử vượt phạm vi kiểm tra hoặc hash tài liệu chưa hợp lệ. Cần phân vùng/đối chiếu thêm; không kết luận hết tham chiếu.</p>}
        <p className="text-xs text-text-secondary mt-2">Biên bản này không cấp quyền xóa. Nếu sau này xử lý nội dung nguồn, phải kiểm tra lại tham chiếu và giữ đường truy vết lịch sử.</p>
        {current && data.manualErasureEnabled && item.action === 'review_unreferenced' && item.historyScanComplete && <button type="button" className="btn-secondary mt-2" disabled={busy} onClick={() => setPendingErasure(item.versionId)}>Xem trước tẩy nội dung nguồn</button>}
      </details>)}
    </div>
  }
  return <section className="card p-5 space-y-4">
    <div><h2 className="font-semibold text-lg">Thời hạn lưu dữ liệu</h2>
      <p className="text-sm text-text-secondary mt-1">Xem tài liệu có hạn lưu, kiểm tra tham chiếu và ghi biên bản rà soát. Bạn có thể xử lý nội dung hết hạn không còn tham chiếu khi chức năng này được bật.</p></div>
    <div className="flex flex-wrap gap-2"><button type="button" className="btn-secondary" disabled={busy} onClick={() => load()}>Xem tài liệu đến hạn</button><button type="button" className="btn-secondary" disabled={busy} onClick={() => loadHistory()}>Lịch sử biên bản</button></div>
    {busy && <p role="status" className="text-sm">Đang đối chiếu…</p>}{error && <p role="alert" className="text-sm text-danger">{error}</p>}
    <button type="button" className="btn-secondary" disabled={busy} onClick={() => loadErasures()}>Lịch sử xử lý nội dung</button>
    {preview && <div className="space-y-3">{rows(preview, true)}
      {!preview.manualErasureEnabled && <p className="text-sm text-text-secondary">Tẩy nội dung thủ công đang tắt. Xem trước và ghi biên bản vẫn hoạt động.</p>}
      <div className="flex flex-wrap gap-2">
      <button type="button" className="btn-secondary" disabled={busy} onClick={record}>Ghi biên bản trang này</button>
      {preview.hasNext && preview.nextCursor && <button type="button" className="btn-secondary" disabled={busy} onClick={() => load(preview.nextCursor!)}>Trang tiếp theo</button>}
    </div></div>}
    {pendingErasure && <div className="border border-border rounded-lg p-3 space-y-2 text-sm">
      <p className="break-all">Tẩy nội dung gốc của phiên bản {pendingErasure}. Thao tác này không thể khôi phục nội dung từ ứng dụng; ID, hash và biên bản được giữ. Máy chủ sẽ kiểm tra lại hạn lưu, quyền metadata và tham chiếu trước khi ghi.</p>
      <button type="button" className="btn-secondary mr-2" disabled={busy} onClick={erase}>Xác nhận tẩy nội dung</button><button type="button" className="btn-secondary" disabled={busy} onClick={() => setPendingErasure(null)}>Hủy</button>
    </div>}
    {erasures && <div className="space-y-2 text-sm"><p>{erasures.total} biên bản xử lý nội dung · trang {erasures.page}</p>
      {erasures.items.map(item => <div key={item.id} className="border border-border rounded-lg p-3 break-all">{time(item.createdAt)} · người xử lý #{item.actorId}<br />Phiên bản: {item.versionId}<br />Biên bản: {item.id}<br />Hash gốc: {item.contentHash}</div>)}
      {erasures.page > 1 && <button type="button" className="btn-secondary mr-2" disabled={busy} onClick={() => loadErasures(erasures.page - 1)}>Trang trước</button>}
      {erasures.page * 20 < erasures.total && <button type="button" className="btn-secondary" disabled={busy} onClick={() => loadErasures(erasures.page + 1)}>Trang tiếp theo</button>}
    </div>}
    {receipt && <details open className="border border-border rounded-lg p-3 space-y-2 text-sm"><summary className="cursor-pointer font-semibold">Biên bản đã ghi · {time(receipt.createdAt)}</summary>
      <p className="break-all text-xs">{receipt.id} · người ghi #{receipt.actorId}</p><p>Đây là đánh giá lịch sử tại thời điểm ghi; không xác nhận tham chiếu hoặc quyền nguồn hiện tại.</p>{rows(receipt.report)}
    </details>}
    {history && <div className="text-sm space-y-2"><p>{history.total} biên bản · trang {history.page}</p>
      {history.items.map(item => <button key={item.id} type="button" className="block underline text-left" disabled={busy} onClick={() => read(item.id)}>{time(item.createdAt)} · người ghi #{item.actorId} · {item.id.slice(0, 8)}</button>)}
      {history.page > 1 && <button type="button" className="btn-secondary mr-2" disabled={busy} onClick={() => loadHistory(history.page - 1)}>Trang trước</button>}
      {history.page * 20 < history.total && <button type="button" className="btn-secondary" disabled={busy} onClick={() => loadHistory(history.page + 1)}>Trang tiếp theo</button>}
    </div>}
  </section>
}
