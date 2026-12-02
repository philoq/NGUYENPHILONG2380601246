'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Preview = { token: string; after?: string | null; limit: number; items: { candidateId: string; externalId: string; label: string; targetId?: number | null }[]; excluded: number; hasNext: boolean; nextCursor?: string | null }
type Request = { token: string; after?: string | null; limit: number; note: string }
type Result = { auditId: number; alreadyApplied: boolean; items: { candidateId: string; catalogId: number; status: string }[]; sync: { succeeded: boolean; message: string }; indexed: number; indexHeld: number }
export default function KnowledgeControlledPublicationPanel() {
  const [preview, setPreview] = useState<Preview | null>(null)
  const [note, setNote] = useState('')
  const [result, setResult] = useState<Result | null>(null)
  const [lastRequest, setLastRequest] = useState<Request | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const read = async (after?: string) => {
    setBusy(true); setError(''); setPreview(null); setResult(null); setLastRequest(null)
    try { setPreview(await axiosClient.get<Preview>('/knowledge-graph/updates/publication-preview', { params: { after, limit: 20 } })) }
    catch { setError('Chưa đọc được bản công bố. Kiểm tra API và quyền biên tập.') }
    finally { setBusy(false) }
  }
  const apply = async (request: Request) => {
    setBusy(true); setError(''); setLastRequest(request)
    try { setResult(await axiosClient.post<Result>('/knowledge-graph/updates/publication-batches', request)); setPreview(null) }
    catch { setPreview(null); setError('Chưa xác nhận được kết quả. Có thể gửi lại cùng lô để đối chiếu biên bản; nếu dữ liệu đã đổi, hãy xem trước lại.') }
    finally { setBusy(false) }
  }
  return <section className="card p-5 space-y-4">
    <h2 className="text-lg font-semibold">Công bố theo lô</h2>
    <p className="text-sm text-text-secondary">Xem lại các đề xuất đủ điều kiện rồi công bố cả lô trong trang. Mục mâu thuẫn hoặc thiếu dữ liệu được giữ lại. Lưu lô chạy thử không tự công bố địa điểm.</p>
    <button type="button" className="btn-secondary" disabled={busy} onClick={() => read()}>Xem trước lô công bố</button>
    {busy && <p role="status" className="text-sm">Đang đối chiếu lô…</p>}
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {preview && <div className="space-y-3 text-sm">
      <p>{preview.items.length} đề xuất đủ điều kiện · {preview.excluded} nhóm không đưa vào lô trong trang này.</p>
      <ul className="space-y-2">{preview.items.map(i => <li key={i.candidateId}><strong>{i.label}</strong> · {i.externalId} · {i.targetId ? `Liên kết danh mục #${i.targetId}, giữ tên và tọa độ đã duyệt` : 'Tạo địa điểm mới'}</li>)}</ul>
      {!!preview.items.length && <>
        <p className="text-text-secondary">Chỉ công bố danh tính địa điểm. Giờ mở cửa, giá, điều kiện tham quan và tuyến đường chưa được xác nhận bởi thao tác này.</p>
        <label className="block">Ghi chú công bố<textarea value={note} maxLength={700} onChange={e => setNote(e.target.value)} className="input w-full mt-1" /></label>
        <button type="button" className="btn-primary" disabled={busy || !note.trim()} onClick={() => apply({ token: preview.token, after: preview.after, limit: preview.limit, note })}>Công bố {preview.items.length} đề xuất đã xem</button>
      </>}
      {preview.hasNext && preview.nextCursor && <button type="button" className="btn-secondary" disabled={busy} onClick={() => read(preview.nextCursor!)}>Xem trang đề xuất tiếp</button>}
    </div>}
    {result && <div role="status" className="text-sm space-y-2">
      <p>Biên bản lô #{result.auditId} · {result.alreadyApplied ? 'Lô này đã công bố trước đó, không ghi trùng' : 'Đã công bố lô'}.</p>
      <p>{result.sync.message}</p>
      <ul>{result.items.map(i => <li key={i.candidateId}>Danh mục #{i.catalogId} · {i.status === 'already_linked' ? 'Đã liên kết trước đó' : 'Đã công bố'}</li>)}</ul>
      <p className="text-text-secondary">Đã lập thêm {result.indexed} liên kết nguồn kỹ thuật. Đủ điều kiện dùng cho AI được kiểm tra riêng.</p>
    </div>}
    {lastRequest && (error || result && !result.sync.succeeded) && <button type="button" className="btn-secondary" disabled={busy} onClick={() => apply(lastRequest)}>Đối chiếu lại lô / thử lại đồng bộ</button>}
  </section>
}
