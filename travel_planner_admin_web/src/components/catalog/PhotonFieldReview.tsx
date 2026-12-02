'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import CatalogSupplementFields, { supplementFieldNames } from './CatalogSupplementFields'
type Preview = { proposalId: string; catalogId: number; catalogSequence: number; token: string; fields: { field: string; before: string | null; proposed: string | null; canAccept: boolean; reasons: string[]; decision: string | null }[] }
type Receipt = { id: string; actorId: number; catalogSequence: number; readable: boolean; body: { note: string; fields: { field: string; action: string; before: string | null; value: string | null }[] } | null }
type History = { page: number; total: number; items: { id: string; catalogSequence: number; actorId: number }[] }
const reasons: Record<string,string> = { field_already_decided: 'Trường đã có quyết định', source_proposal_held: 'Hồ sơ đang giữ lại, chưa đủ điều kiện chấp nhận', identity_name_requires_separate_review: 'Tên nhận dạng cần quy trình riêng; có thể từ chối đề xuất tên', source_field_missing: 'Nguồn chưa có giá trị để chấp nhận', catalog_field_length_exceeded: 'Giá trị vượt giới hạn trường' }
export default function PhotonFieldReview({ proposalId, catalogId }: { proposalId: string; catalogId: number }) {
  const [preview, setPreview] = useState<Preview | null>(null)
  const [choices, setChoices] = useState<Record<string,string>>({})
  const [note, setNote] = useState('')
  const [receipt, setReceipt] = useState<Receipt | null>(null)
  const [history, setHistory] = useState<History | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  async function load() {
    setBusy(true); setError(''); setPreview(null); setChoices({})
    try { setPreview(await axiosClient.get<Preview>(`/knowledge-graph/supplemental/osm/proposals/${proposalId}/review-preview`)) }
    catch { setError('Chưa mở được preview duyệt. Nguồn có thể đã hết hạn, mất quyền hoặc danh mục đã đổi; cần đối chiếu lại.') }
    finally { setBusy(false) }
  }
  function choose(field: string, action: string) {
    setChoices(old => {
      const next = { ...old, [field]: action }
      if (action === 'accept' && field === 'photon.latitude' && preview?.fields.some(f => f.field === 'photon.longitude' && f.canAccept)) next['photon.longitude'] = 'accept'
      if (action === 'accept' && field === 'photon.longitude' && preview?.fields.some(f => f.field === 'photon.latitude' && f.canAccept)) next['photon.latitude'] = 'accept'
      return next
    })
  }
  async function save() {
    if (!preview) return
    setBusy(true); setError('')
    try {
      setReceipt(await axiosClient.post<Receipt>('/knowledge-graph/supplemental/osm/field-decisions', { proposalId, token: preview.token, note, fields: Object.entries(choices).filter(([, action]) => action).map(([field, action]) => ({ field, action })) }))
      setPreview(null); setChoices({}); setHistory(null); setRefresh(n => n + 1)
    } catch { setPreview(null); setError('Chưa xác nhận được quyết định. Xem lịch sử trước khi gửi lại; nguồn/danh mục hoặc quyết định có thể đã đổi.') }
    finally { setBusy(false) }
  }
  async function list(page = 1) {
    setBusy(true); setError('')
    try { setHistory(await axiosClient.get<History>(`/knowledge-graph/supplemental/osm/proposals/${proposalId}/field-decisions`, { params: { page } })) }
    catch { setError('Chưa đọc được lịch sử quyết định.') }
    finally { setBusy(false) }
  }
  async function read(id: string) {
    setBusy(true); setError(''); setReceipt(null)
    try { setReceipt(await axiosClient.get<Receipt>(`/knowledge-graph/supplemental/osm/field-decisions/${id}`)) }
    catch { setError('Chưa đọc được biên bản.') }
    finally { setBusy(false) }
  }
  return <div className="mt-3 border-t border-border pt-3 space-y-3 text-sm"><h4 className="font-semibold">Duyệt theo trường</h4>
    <p className="text-text-secondary">Chấp nhận ghi vào lớp trường bổ sung có nguồn. Giữ nguyên giá trị gốc và trạng thái duyệt địa điểm. Khi chính sách sử dụng bật, trường còn hiệu lực có thể dùng cho tìm kiếm và ước lượng theo khoảng cách; không đưa nội dung nguồn vào Ollama. Tọa độ chỉ là điểm đại diện, chưa xác nhận cổng vào/quyền ô tô.</p>
    <div className="flex flex-wrap gap-2"><button type="button" className="btn-secondary" disabled={busy} onClick={load}>Xem trước duyệt theo trường</button><button type="button" className="btn-secondary" disabled={busy} onClick={() => list()}>Lịch sử quyết định</button></div>
    {error && <p role="alert" className="text-danger">{error}</p>}{busy && <p role="status">Đang kiểm tra điều kiện duyệt…</p>}
    {preview && <div className="space-y-3">{preview.fields.map(f => <div key={f.field} className="border border-border rounded-lg p-3 space-y-1"><p className="font-semibold">{supplementFieldNames[f.field] || f.field}</p><p>Trước: {f.before ?? 'chưa có'} · Nguồn đề xuất: {f.proposed ?? 'chưa có'}</p>
      {f.decision ? <p>Quyết định đã ghi: {f.decision === 'accept' ? 'Chấp nhận bổ sung' : 'Từ chối'}. Lịch sử giữ nguyên.</p> : <select aria-label={`Quyết định ${supplementFieldNames[f.field] || f.field}`} className="border border-border rounded-lg p-2 bg-background text-text-primary" disabled={busy} value={choices[f.field] || ''} onChange={e => choose(f.field, e.target.value)}><option value="">Chưa quyết định</option><option value="accept" disabled={!f.canAccept}>Chấp nhận bổ sung</option><option value="reject">Từ chối đề xuất</option></select>}
      {f.reasons.length > 0 && <p className="text-xs text-text-secondary">{f.reasons.map(r => reasons[r] || r).join('; ')}</p>}
    </div>)}<label className="block">Ghi chú đối chiếu<textarea className="input w-full mt-1" maxLength={1000} disabled={busy} value={note} onChange={e => setNote(e.target.value)} /></label>
      <button type="button" className="btn-secondary" disabled={busy || !note.trim() || !Object.values(choices).some(Boolean)} onClick={save}>Ghi quyết định và áp dụng lớp bổ sung</button>
    </div>}
    {receipt && <div className="border border-border rounded-lg p-3 space-y-2"><p className="break-all">Biên bản {receipt.id} · người ghi #{receipt.actorId} · phiên bản lớp bổ sung {receipt.catalogSequence}</p>
      {!receipt.readable && <p>Nội dung biên bản bị ẩn do quyền nguồn/hạn đọc; metadata được giữ để truy vết.</p>}
      {receipt.body && <><p>Ghi chú: {receipt.body.note}</p>{receipt.body.fields.map(f => <p key={f.field}>{supplementFieldNames[f.field] || f.field}: {f.action === 'accept' ? 'Chấp nhận bổ sung' : 'Từ chối'} · trước {f.before ?? 'chưa có'} · nguồn {f.value ?? 'chưa có'}</p>)}</>}
    </div>}
    {history && <div className="space-y-2"><p>{history.total} biên bản · trang {history.page}</p>{history.items.map(h => <button type="button" key={h.id} className="block underline text-left" disabled={busy} onClick={() => read(h.id)}>Phiên bản {h.catalogSequence} · người ghi #{h.actorId} · {h.id.slice(0, 8)}</button>)}{history.page > 1 && <button type="button" className="btn-secondary mr-2" disabled={busy} onClick={() => list(history.page - 1)}>Trang trước</button>}{history.page * 20 < history.total && <button type="button" className="btn-secondary" disabled={busy} onClick={() => list(history.page + 1)}>Trang tiếp theo</button>}</div>}
    <CatalogSupplementFields catalogId={catalogId} refresh={refresh} />
  </div>
}
