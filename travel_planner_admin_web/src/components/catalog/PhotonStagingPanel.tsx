'use client'
import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import PhotonFieldReview from './PhotonFieldReview'

type PreviewRef = { provider: string; token: string; documentHash?: string; target: { catalogId: number }; comparison: { state: string } }
type Profile = { ready: boolean; retentionDays: number; note: string }
type Run = { id: string; catalogId: number; actorId: number; createdAt: string; documentVersionId: string }
type Queue = { page: number; total: number; items: Run[] }
type Detail = Run & { readable: boolean; retentionDeadline: string; report: { attribution: string; licenseUrl: string; snapshot: { checkedAt: string; documentHash: string; target: { address?: string }; comparison: { state: string } } } | null; proposals: { id: string; externalId: string; state: string; body: { candidate: { source: { name: string }; issues: string[] }; changes: { field: string; status: string; before: string | null; proposed: string | null; locator: string | null }[] } }[] }
const time = (v: string) => new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(v) ? v : v + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
const states: Record<string,string> = { pending_review: 'Chờ đối chiếu dữ liệu nguồn', held_ambiguous: 'Giữ lại · nhiều ứng viên', held_conflict: 'Giữ lại · có khác biệt cần đối chiếu', held_incomplete: 'Giữ lại · kết quả chưa đủ' }
const changes: Record<string,string> = { missing_in_source: 'Nguồn chưa có · không xóa dữ liệu hiện có', missing_in_catalog: 'Trường danh mục còn thiếu', same: 'Giống giá trị đang có', different: 'Khác giá trị đang có' }
export default function PhotonStagingPanel({ preview }: { preview: PreviewRef | null }) {
  const [profile, setProfile] = useState<Profile | null>(null)
  const [queue, setQueue] = useState<Queue | null>(null)
  const [detail, setDetail] = useState<Detail | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => {
    let active = true
    setProfile(null); setError('')
    if (preview?.provider === 'photon') axiosClient.get<Profile>('/knowledge-graph/supplemental/osm/staging/source').then(p => { if (active) setProfile(p) }).catch(() => { if (active) setError('Chưa kiểm tra được chính sách lưu snapshot Photon.') })
    return () => { active = false }
  }, [preview?.provider, preview?.token])
  async function list(page = 1) {
    setBusy(true); setError('')
    try { setQueue(await axiosClient.get<Queue>('/knowledge-graph/supplemental/osm/staging', { params: { page } })) }
    catch { setError('Chưa đọc được hồ sơ staging; kiểm tra API và schema mới.') }
    finally { setBusy(false) }
  }
  async function read(id: string) {
    setBusy(true); setError(''); setDetail(null)
    try { setDetail(await axiosClient.get<Detail>(`/knowledge-graph/supplemental/osm/staging/${id}`)) }
    catch { setError('Chưa đọc được hồ sơ này.') }
    finally { setBusy(false) }
  }
  async function save() {
    if (!preview) return
    setBusy(true); setError('')
    try { setDetail(await axiosClient.post<Detail>('/knowledge-graph/supplemental/osm/staging', { catalogId: preview.target.catalogId, token: preview.token })); setQueue(null) }
    catch { setError('Chưa xác nhận được kết quả lưu. Xem hồ sơ đã lưu trước khi gửi lại; nếu nguồn hoặc danh mục đã đổi, cần tạo preview mới.') }
    finally { setBusy(false) }
  }
  const validPreview = preview?.provider === 'photon' && preview.documentHash && !['source_unavailable', 'missing_anchor', 'out_of_scope'].includes(preview.comparison.state)
  return <div className="border-t border-border pt-4 space-y-3 text-sm">
    <h3 className="font-semibold">Lưu dữ liệu đối chiếu từ Photon</h3>
    <p className="text-text-secondary">Đây là hồ sơ nguồn bổ sung. Staging chưa làm thay đổi danh mục hoặc lịch trình. Chỉ trường đã chấp nhận, còn hiệu lực và được chính sách sử dụng cho phép mới được dùng trong tìm kiếm và ước lượng theo khoảng cách.</p>
    {profile && <p className="text-text-secondary">{profile.note}{!profile.ready && ' Chính sách lưu nguồn chưa sẵn sàng; hiện chỉ xem preview.'}</p>}
    <div className="flex flex-wrap gap-2">{validPreview && <button type="button" className="btn-secondary" disabled={busy || !profile?.ready} onClick={save}>Lưu snapshot và tạo hồ sơ staging</button>}<button type="button" className="btn-secondary" disabled={busy} onClick={() => list()}>Xem hồ sơ dữ liệu Photon</button></div>
    {busy && <p role="status">Đang đối chiếu hồ sơ…</p>}{error && <p role="alert" className="text-danger">{error}</p>}
    {queue && <div className="space-y-2"><p>{queue.total} hồ sơ · trang {queue.page}</p>{queue.items.map(r => <button key={r.id} type="button" className="block underline text-left" disabled={busy} onClick={() => read(r.id)}>Danh mục #{r.catalogId} · {time(r.createdAt)} · {r.id.slice(0, 8)}</button>)}
      {queue.page > 1 && <button type="button" className="btn-secondary mr-2" disabled={busy} onClick={() => list(queue.page - 1)}>Trang trước</button>}{queue.page * 20 < queue.total && <button type="button" className="btn-secondary" disabled={busy} onClick={() => list(queue.page + 1)}>Trang tiếp theo</button>}
    </div>}
    {detail && <div className="border border-border rounded-lg p-3 space-y-3"><p className="font-semibold break-all">Hồ sơ {detail.id} · danh mục #{detail.catalogId}</p><p>Tạo {time(detail.createdAt)} · người ghi #{detail.actorId} · hạn đọc nội dung {time(detail.retentionDeadline)}.</p>
      {!detail.readable && <p>Nội dung nguồn/đề xuất đang bị giữ do quyền đọc hoặc hạn lưu. Chỉ hiện metadata truy vết; không hiển thị lại dữ liệu nguồn cũ.</p>}
      {detail.report && <><a className="underline" href={detail.report.licenseUrl} target="_blank" rel="noopener noreferrer">{detail.report.attribution}</a><p>Địa chỉ danh mục lúc đối chiếu: {detail.report.snapshot.target.address || 'chưa có'}.</p><p className="text-xs break-all">Hash snapshot: {detail.report.snapshot.documentHash} · tải {time(detail.report.snapshot.checkedAt)}. Đây là hồ sơ lịch sử, không xác nhận nguồn hiện tại.</p></>}
      {detail.readable && detail.proposals.length === 0 && <p>Đã ghi snapshot hợp lệ; chưa có ứng viên liên quan để tạo đề xuất.</p>}
      {detail.proposals.map(p => <details key={p.id} className="border border-border rounded-lg p-3"><summary className="cursor-pointer">{p.body.candidate.source.name} · {p.externalId} · trạng thái ban đầu: {states[p.state] || p.state}</summary>
        {p.body.candidate.issues.includes('unstructured_address_difference_requires_review') && <p className="mt-2">Đường từ geocoder khác nội dung địa chỉ danh mục dạng văn bản. Chưa tự tách hoặc sửa địa chỉ; cần đối chiếu đúng cơ sở.</p>}
        <div className="mt-2 space-y-2">{p.body.changes.map(c => <div key={c.field} className="break-words"><p className="font-semibold">{c.field}: {changes[c.status] || c.status}</p><p>Đang có: {c.before ?? 'chưa biết'} · Nguồn đề xuất: {c.proposed ?? 'chưa có'}</p>{c.locator && <p className="text-xs text-text-secondary break-all">{c.locator}</p>}</div>)}</div>
        <PhotonFieldReview proposalId={p.id} catalogId={detail.catalogId} />
      </details>)}
    </div>}
  </div>
}
