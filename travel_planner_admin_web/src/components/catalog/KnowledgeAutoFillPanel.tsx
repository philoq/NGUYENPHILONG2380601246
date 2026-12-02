'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Preview = { policy: string; token: string; enabled: boolean; eligibleRows: number; rows: { catalogId: number; name: string; reasons: string[];
  fields: { field: string; before: string | null; proposed: string | null; eligible: boolean; reasons: string[] }[] }[] }
type Result = { replay: boolean; expectedRows: number; skippedCatalogIds: number[]; receipts: { id: string; catalogId: number; fields: string[] }[] }
type History = { page: number; total: number; items: { id: string; catalogId: number; actorId: number; createdAt: string; policy: string; fields: string[] }[] }
const names: Record<string, string> = { 'photon.housenumber': 'Số nhà', 'photon.street': 'Tên đường', 'photon.latitude': 'Vĩ độ', 'photon.longitude': 'Kinh độ' }
const reasons: Record<string, string> = {
  identity_and_coordinates_not_automatic: 'Tên và tọa độ được giữ nguyên, cần quy trình riêng', field_not_review_eligible: 'Trường chưa đủ điều kiện duyệt',
  prior_field_decision_requires_manual_review: 'Đã có quyết định trước; không tự ghi đè', existing_value_never_overwritten: 'Giữ nguyên giá trị hiện có',
  approved_address_does_not_corroborate: 'Địa chỉ đầy đủ đã duyệt chưa đối chiếu được giá trị này', published_identity_or_operation_caution: 'Có cảnh báo danh tính/hoạt động cần đối chiếu',
  automatic_fill_disabled: 'Tự bổ sung đang tắt', source_or_catalog_requires_recheck: 'Nguồn hoặc danh mục đã đổi, cần kiểm tra lại',
  catalog_address_not_reviewed: 'Danh mục mới duyệt tên, chưa duyệt địa chỉ', catalog_address_source_missing: 'Địa chỉ danh mục thiếu liên kết nguồn hợp lệ', catalog_address_review_requires_refresh: 'Địa chỉ danh mục cần đối chiếu nguồn lại',
}
export default function KnowledgeAutoFillPanel({ onApplied, disabled = false }: { onApplied: () => Promise<void>; disabled?: boolean }) {
  const [preview, setPreview] = useState<Preview | null>(null)
  const [result, setResult] = useState<Result | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [history, setHistory] = useState<History | null>(null)
  async function readHistory(page = 1) {
    setBusy(true); setError('')
    try { setHistory(await axiosClient.get<History>('/knowledge-graph/quality/auto-fill/history', { params: { page } })) }
    catch { setError('Chưa đọc được biên bản tự bổ sung.') }
    finally { setBusy(false) }
  }
  async function inspect() {
    setBusy(true); setError(''); setPreview(null); setResult(null)
    try { setPreview(await axiosClient.get<Preview>('/knowledge-graph/quality/auto-fill/preview')) }
    catch { setError('Chưa lập được phương án tự bổ sung. Kiểm tra API và quyền nguồn.') }
    finally { setBusy(false) }
  }
  async function apply() {
    if (!preview) return
    setBusy(true); setError('')
    try {
      setResult(await axiosClient.post<Result>('/knowledge-graph/quality/auto-fill/apply', { token: preview.token }))
      setPreview(null); await onApplied()
    } catch { setPreview(null); setError('Chưa áp dụng được phương án. Nguồn, danh mục hoặc quyết định có thể đã đổi; xem trước lại để tiếp tục. Kết quả đã ghi vẫn có biên bản.') }
    finally { setBusy(false) }
  }
  return <div className="rounded-lg border border-border p-4 space-y-3 text-sm">
    <h3 className="font-semibold">Tự bổ sung thành phần địa chỉ đã có bằng chứng</h3>
    <p className="text-text-secondary">Chỉ bổ sung số nhà/tên đường còn trống khi Photon khớp duy nhất và giá trị đã có trong địa chỉ đầy đủ được duyệt. Giữ nguyên tên, tọa độ và giá trị hiện có. Mỗi địa điểm có biên bản riêng; trường chưa đủ điều kiện tiếp tục giữ lại.</p>
    <button type="button" className="btn-secondary" disabled={busy || disabled} onClick={inspect}>Xem nhóm đủ điều kiện tự bổ sung</button>
    <button type="button" className="btn-secondary ml-2" disabled={busy || disabled} onClick={() => readHistory()}>Xem biên bản tự bổ sung</button>
    {error && <p role="alert" className="text-danger">{error}</p>}
    {preview && <div className="space-y-3"><p>{preview.rows.length} hồ sơ đang có thay đổi cần đối chiếu · {preview.eligibleRows} hồ sơ có trường đủ điều kiện tự bổ sung.</p>
      {!preview.enabled && <p>Tự bổ sung đang tắt trong cấu hình.</p>}
      {preview.rows.map(row => <div key={row.catalogId} className="border-t border-border pt-2"><p className="font-semibold">{row.name} · #{row.catalogId}</p>
        {row.reasons.map(r => <p key={r}>{reasons[r] || 'Cần kiểm tra lại trước khi bổ sung'}</p>)}
        {row.fields.map(f => <p key={f.field}>{names[f.field] || f.field}: {f.before || 'chưa có'} → {f.proposed || 'nguồn chưa có'} · {f.eligible ? 'Đủ điều kiện tự bổ sung' : f.reasons.map(r => reasons[r] || 'Cần đối chiếu riêng').join('; ')}</p>)}
      </div>)}
      <button type="button" className="btn-primary" disabled={busy || disabled || !preview.enabled || preview.eligibleRows === 0} onClick={apply}>Áp dụng nhóm đủ điều kiện</button>
    </div>}
    {result && <div role="status" className="space-y-2"><p>{result.replay ? 'Đọc lại kết quả đã ghi' : 'Đã ghi kết quả'}: {result.receipts.length}/{result.expectedRows} địa điểm có biên bản tự bổ sung.</p>
      {result.receipts.map(r => <p key={r.id}>Danh mục #{r.catalogId}: {r.fields.map(f => names[f] || f).join(', ')}<span className="block text-xs text-text-secondary break-all">Biên bản {r.id}</span></p>)}
      {result.receipts.length < result.expectedRows && <p>Các hồ sơ còn lại chưa được áp dụng; xem trước lại theo dữ liệu hiện tại.</p>}
      <p className="text-text-secondary">Lớp bổ sung có nguồn được ghi riêng; dữ liệu gốc và chuyến cũ giữ nguyên. Các thay đổi tọa độ còn lại không được tự áp dụng.</p>
    </div>}
    {history && <div className="space-y-2"><p>{history.total} biên bản · trang {history.page}. Đây là lịch sử thao tác, không xác nhận giá trị nguồn còn hiệu lực hiện tại.</p>
      {history.items.map(r => <div key={r.id} className="border-t border-border pt-2"><p>Danh mục #{r.catalogId}: {r.fields.map(f => names[f] || f).join(', ')} · ghi tự động</p><p className="text-xs text-text-secondary break-all">{r.id} · người khởi chạy #{r.actorId} · {r.policy}</p></div>)}
      <div className="flex gap-2"><button type="button" className="btn-secondary" disabled={busy || history.page <= 1} onClick={() => readHistory(history.page - 1)}>Trang trước</button><button type="button" className="btn-secondary" disabled={busy || history.page * 20 >= history.total} onClick={() => readHistory(history.page + 1)}>Trang tiếp</button></div>
    </div>}
  </div>
}
