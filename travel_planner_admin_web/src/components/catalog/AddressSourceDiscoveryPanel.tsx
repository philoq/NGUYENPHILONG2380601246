'use client'
import { useRef, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import AddressProposalPreview from './AddressProposalPreview'
import AddressScheduleStatus from './AddressScheduleStatus'
import KnowledgeDisclosure from './KnowledgeDisclosure'

type Source = { provider: string; url: string; name: string; address: string; houseNumber: string | null; street: string; locator: string; documentHash: string; fetchedAt: string; role?: string; publisherGroup?: string | null; roleBasis?: string | null; publishedOn?: string | null; identityScope?: string | null }
type Row = { id: string; catalogId: number; createdAt: string; expiresAt: string; state: string; readable: boolean; current: boolean;
  body: { name: string; photonStreet: string | null; sources: Source[]; reasons: string[]; attempt?: number; retryAt?: string | null } | null }
type Candidate = { catalogId: number; name: string; gaps: string[]; supported: boolean; due: boolean; nextAt: string | null; lastState: string | null; attempt: number; sourceIds: string[]; waitReason: string }
type Queue = { enabled: boolean; total: number; due: number; waiting: number; unsupported: number; items: Candidate[] }
type Registry = { refreshMinutes: number; maxAttempts: number; sources: { id: string; publisherGroup: string; enabled: boolean; adapter: string; cityKey: string; kinds: string[]; url: string; namePrefix?: string | null; names?: string[] }[] }
type History = { page: number; total: number; totalRuns: number; currentPlaces: number; history: boolean; enabled: boolean; items: Row[] }
const states: Record<string, string> = { address_role_unconfirmed: 'Nguồn chưa xác nhận vai trò địa chỉ', source_unavailable: 'Chưa tìm được nguồn đọc và trích xuất được', source_conflict: 'Nguồn có địa chỉ khác nhau · giữ để đối chiếu', photon_conflict: 'Địa chỉ nguồn khác đề xuất Photon', missing_photon_proposal: 'Chưa có đề xuất Photon hiện hành để so sánh', single_publisher: 'Khớp sơ bộ · mới có một đơn vị xuất bản', corroborated_proposal: 'Các đơn vị xuất bản ghi địa chỉ phù hợp · chưa áp dụng', stale_target: 'Danh mục đã đổi trong lúc tìm nguồn' }
Object.assign(states, { retry: 'Lỗi nguồn tạm thời · chờ thử lại', stale_registry: 'Cấu hình nguồn đã đổi trong lúc chạy' })
const roles: Record<string, string> = { reported_address: 'Địa chỉ được nguồn ghi · chưa xác nhận là địa chỉ liên hệ hoặc cổng vào', approach_road_reference: 'Đường tiếp cận được bài viết mô tả · chưa xác nhận tuyến hoặc cổng hiện tại', unknown: 'Chưa phân loại vai trò trong biên bản này' }
const providers: Record<string, string> = { visitlamdong: 'Visit Lâm Đồng', giaophandalat: 'Giáo phận Đà Lạt', phatgiao: 'Phật giáo Việt Nam' }
Object.assign(providers, { laviet: 'Là Việt · danh sách cửa hàng chính thức', 'visitlamdong-market': 'Visit Lâm Đồng · mục Chợ Đà Lạt' })
Object.assign(providers, { 'visitlamdong-laviet': 'Visit Lâm Đồng · cơ sở Là Việt', 'lamdong-police-market': 'Công an Lâm Đồng · danh sách năm 2026' })
const kinds: Record<string, string> = { attraction: 'tham quan', hotel: 'lưu trú', restaurant: 'nhà hàng', cafe: 'cà phê', transport: 'điểm giao thông' }
const adapters: Record<string, string> = { tourism_slug: 'Dò trang theo tên, đối chiếu tiêu đề và nhãn địa chỉ', diocese_directory: 'Đối chiếu dòng danh bạ và trang chi tiết được liên kết', buddhist_approach: 'Trích tên đường trong mục hướng dẫn tới địa điểm' }
Object.assign(adapters, { laviet_branches: 'Tách chi nhánh trong mục Đà Lạt; không dùng địa chỉ công ty ở chân trang', market_article: 'Trích riêng mục Chợ Đà Lạt và ngày xuất bản bài viết' })
Object.assign(adapters, { laviet_listing: 'Đối chiếu tên và địa chỉ trang giới thiệu cơ sở', market_register: 'Đọc đúng hàng Chợ Đà Lạt trong danh sách năm 2026; chưa xác nhận hoạt động ngày đi' })
const gaps: Record<string, string> = { missing_address: 'thiếu địa chỉ', address_not_reviewed: 'địa chỉ chưa được đối chiếu', missing_street: 'thiếu tên đường' }
const reasonLabels: Record<string, string> = { fetch_date_not_effective_date: 'Ngày tải không phải ngày địa chỉ có hiệu lực', no_automatic_write_or_publication: 'Chỉ lưu bằng chứng nội bộ, chưa sửa địa chỉ hoặc công bố', tourism_source_http_error: 'Trang du lịch theo tên chưa truy cập được', tourism_identity_or_address_not_unique: 'Trang du lịch chưa khớp duy nhất tên và địa chỉ', diocese_directory_no_unique_name: 'Danh bạ chưa khớp duy nhất tên', diocese_detail_identity_or_address_not_unique: 'Trang chi tiết chưa trích xuất được địa chỉ đúng cấu trúc' }
Object.assign(reasonLabels, { reported_address_not_confirmed_contact_or_entrance: 'Trường địa chỉ của nguồn chưa xác nhận vai trò liên hệ hoặc cổng vào', approach_reference_does_not_resolve_address_conflict: 'Thông tin đường tiếp cận không giải quyết thay mâu thuẫn địa chỉ', secondary_approach_identity_or_role_not_confirmed: 'Bài tham khảo chưa khớp đúng địa điểm hoặc chưa trích xuất được vai trò đường', secondary_source_http_error: 'Nguồn tham khảo bổ sung chưa truy cập được', secondary_source_timeout: 'Nguồn tham khảo bổ sung phản hồi quá thời gian', secondary_source_backoff: 'Nguồn bổ sung đang chờ khoảng nghỉ giữa các lượt tải', secondary_robots_unavailable_or_denied: 'Chưa đủ điều kiện đọc quy tắc truy cập nguồn bổ sung' })
function time(value: string) { return new Date(value.endsWith('Z') ? value : `${value}Z`).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) }
function reason(value: string) {
  if (value === 'branch_listing_corroborated') return 'Một chi nhánh khớp duy nhất số nhà và tên đường của trang giới thiệu; cần xác nhận liên kết hồ sơ trước khi lưu'
  if (value === 'market_register_corroborated') return 'Đã đối chiếu tên đường với hàng riêng của Chợ Đà Lạt trong danh sách đăng năm 2026; bài cũ giữ làm lịch sử'
  if (value === 'branch_identity_requires_review') return 'Có các chi nhánh riêng; chưa xác định hồ sơ danh mục thuộc chi nhánh nào'
  if (value === 'historical_address_requires_current_source') return 'Địa chỉ từ bài viết cũ; cần nguồn hiện hành trước khi áp dụng'
  if (reasonLabels[value]) return reasonLabels[value]
  if (value.endsWith('identity_or_address_not_unique')) return 'Nguồn chưa khớp duy nhất tên và trường địa chỉ'
  if (value.includes('backoff') || value.includes('rate_limited')) return 'Nguồn đang giới hạn tần suất; cần chờ thử lại'
  if (value.includes('timeout') || value.includes('connection_error') || value.includes('server_error')) return 'Nguồn tạm thời không phản hồi đủ điều kiện'
  if (value.includes('robots')) return 'Quy tắc truy cập nguồn chưa cho phép tải nội dung'
  if (value.includes('http_error')) return 'Trang nguồn chưa truy cập được; chưa kết luận địa điểm sai'
  if (value === 'retry_limit_reached') return 'Đã hết số lần thử trong chu kỳ; cần kiểm tra hoặc chờ chu kỳ mới'
  return 'Còn điều kiện nguồn cần đối chiếu trước khi sử dụng'
}
export default function AddressSourceDiscoveryPanel({ disabled = false }: { disabled?: boolean }) {
  const [history, setHistory] = useState<History | null>(null)
  const [queue, setQueue] = useState<Queue | null>(null)
  const [registry, setRegistry] = useState<Registry | null>(null)
  const stop = useRef(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  async function load(page = 1, showHistory = false) { setHistory(await axiosClient.get<History>('/knowledge-graph/quality/address-discovery/history', { params: { page, history: showHistory } })) }
  async function action(run: boolean, page = 1, showHistory = history?.history ?? false) {
    setBusy(true); setMessage(''); stop.current = false
    try {
      if (run) {
        let processed = 0
        const seen: number[] = []
        while (processed < 10 && !stop.current) {
          const result = await axiosClient.post<{ processed: number; remainingDue: number; results: { catalogId: number }[] }>('/knowledge-graph/quality/address-discovery/run', { limit: Math.min(3, 10 - processed), excludeCatalogIds: seen }, { timeout: 180000 })
          processed += result.processed
          for (const row of result.results) if (!seen.includes(row.catalogId)) seen.push(row.catalogId)
          setMessage(`Đã xử lý ${processed} hồ sơ · còn ${result.remainingDue} hồ sơ đến hạn. Chỉ thu thập bằng chứng, chưa duyệt địa chỉ.`)
          if (result.processed === 0 || result.remainingDue === 0) break
        }
      }
      await load(page, run ? false : showHistory)
      const [nextQueue, nextRegistry] = await Promise.all([
        axiosClient.get<Queue>('/knowledge-graph/quality/address-discovery/queue'),
        axiosClient.get<Registry>('/knowledge-graph/quality/address-discovery/sources'),
      ])
      setQueue(nextQueue); setRegistry(nextRegistry)
    } catch { setMessage('Chưa hoàn tất tìm nguồn. Kiểm tra kết nối, quyền quản lý, migration và cấu hình nguồn rồi xem lại lịch sử.') }
    finally { setBusy(false) }
  }
  return <section className="rounded-lg border border-border p-4 space-y-3 text-sm">
    <h3 className="font-semibold">Tìm bằng chứng địa chỉ theo lô</h3>
    <p className="text-text-secondary">Tìm nguồn cho tối đa 10 hồ sơ Đà Lạt đến hạn. Kết quả được lưu làm bằng chứng để duyệt.</p>
    <div className="flex flex-wrap gap-3">
      <button type="button" className="btn-primary" disabled={disabled || busy || history?.enabled === false} onClick={() => action(true)}>Tìm nguồn cho tối đa 10 hồ sơ</button>
      <button type="button" className="btn-secondary" disabled={disabled || busy} onClick={() => action(false)}>Xem bằng chứng đã tìm</button>
      <button type="button" className="btn-secondary" disabled={disabled || busy} onClick={() => action(false, 1, !(history?.history ?? false))}>{history?.history ? 'Chỉ xem bản mới nhất' : 'Lịch sử đối chiếu'}</button>
      {busy && <button type="button" className="btn-secondary" onClick={() => { stop.current = true }}>Dừng sau lô hiện tại</button>}
    </div>
    {busy && <p role="status">Đang tìm nguồn theo lô; có thể dừng sau lô hiện tại.</p>}
    {message && <p role="status">{message}</p>}
    <KnowledgeDisclosure title="Đề xuất địa chỉ">
      <AddressProposalPreview key={history?.totalRuns ?? 0} disabled={disabled || busy} />
    </KnowledgeDisclosure>
    <KnowledgeDisclosure title="Lịch chạy và nguồn tìm kiếm">
    <AddressScheduleStatus disabled={disabled || busy} />
    {queue && <details><summary className="cursor-pointer">Hàng chờ: {queue.total} hồ sơ · {queue.due} đến hạn · {queue.waiting} chờ thử lại/chu kỳ · {queue.unsupported} chưa có adapter phù hợp</summary>
      <ul className="list-disc pl-5 space-y-1 mt-2">{queue.items.map(item => <li key={item.catalogId}>{item.name} · #{item.catalogId}: {!item.supported ? 'chưa có nguồn phù hợp' : item.due ? 'đến hạn tìm nguồn' : item.waitReason === 'retry' ? 'chờ thử lại' : 'chờ chu kỳ cập nhật'}{item.nextAt && ` · từ ${time(item.nextAt)}`}<span className="block text-text-secondary">{item.gaps.map(value => gaps[value] || 'cần bổ sung bằng chứng').join(' · ')}</span></li>)}</ul>
    </details>}
    {registry && <details><summary className="cursor-pointer">Nguồn đang cấu hình · thử lại tối đa {registry.maxAttempts} lần/chu kỳ</summary><p className="mt-2">Chu kỳ tìm lại kết quả đã hoàn tất: {registry.refreshMinutes} phút. Nguồn được áp dụng theo loại và phạm vi địa điểm.</p>
      <ul className="list-disc pl-5 space-y-2">{registry.sources.map(source => <li key={source.id}>{providers[source.id] || source.id} · {source.enabled ? 'bật' : 'tắt'} · {source.cityKey === 'dalat' ? 'Đà Lạt' : source.cityKey}
        <span className="block text-text-secondary">{source.kinds.map(value => kinds[value] || value).join(', ')} · {adapters[source.adapter] || 'Bộ đọc được cấu hình'}</span>
        {source.namePrefix && <span className="block text-text-secondary">Tên bắt đầu bằng: {source.namePrefix}</span>}
        {!!source.names?.length && <span className="block text-text-secondary">Tên được hỗ trợ: {source.names.join(', ')}</span>}
        <span className="block break-all text-text-secondary">{source.url}</span></li>)}</ul>
    </details>}
    </KnowledgeDisclosure>
    {history && <p>{history.currentPlaces} địa điểm · {history.totalRuns} biên bản. Đang xem {history.history ? 'lịch sử đối chiếu' : 'bản mới nhất của mỗi địa điểm'} · trang {history.page}. Bản cũ được giữ nguyên; bản mới nhất không bảo đảm nguồn còn hiện hành.</p>}
    {history?.items.map(row => <div key={row.id} className="border-t border-border pt-3 space-y-2">
      <p className="font-semibold">{row.body?.name || `Danh mục #${row.catalogId}`} · #{row.catalogId}</p>
      <p>{row.body?.reasons.includes('branch_listing_corroborated') ? 'Có đề xuất chi nhánh được nguồn đối chiếu · cần xác nhận' : row.body?.reasons.includes('market_register_corroborated') ? 'Đã có bằng chứng cấp đường trong danh sách năm 2026 · chưa áp dụng' : row.body?.reasons.includes('branch_identity_requires_review') ? 'Có ứng viên chi nhánh · cần xác định liên kết danh tính' : row.body?.reasons.includes('historical_address_requires_current_source') ? 'Có địa chỉ trong bài viết cũ · cần nguồn hiện hành' : states[row.state] || row.state}</p>
      <p className="text-text-secondary">Ghi lúc {time(row.createdAt)} · hạn đọc nội bộ {time(row.expiresAt)}. Không xác nhận nguồn còn hiện hành.</p>
      {!row.current && <p>Danh mục hiện tại đã khác bản được đối chiếu; cần chạy lại.</p>}
      {!row.readable || !row.body ? <p>Không hiển thị bằng chứng đã hết hạn đọc hoặc khi chức năng bị tắt.</p> : <>
        <p>Tên đường Photon lúc đối chiếu: {row.body.photonStreet || 'chưa có đề xuất đủ điều kiện'}</p>
        {row.body.retryAt && <p>Thử lại không sớm hơn {time(row.body.retryAt)} · lượt {row.body.attempt || 1}/{registry?.maxAttempts || 3} trong chu kỳ.</p>}
        {row.body.sources.map((source, index) => <div key={`${source.url}-${index}`} className="space-y-1">
          <a className="underline" href={source.url} target="_blank" rel="noopener noreferrer">{providers[source.provider] || 'Nguồn tham khảo'} · {source.name}</a>
          <p className="text-text-secondary">Vai trò: {roles[source.role || 'unknown'] || roles.unknown}</p>
          {source.address && <p>{source.address}</p>}
          {source.publishedOn && <p>Ngày xuất bản: {source.publishedOn} · không xác nhận địa chỉ còn hiện hành.</p>}
          {source.identityScope === 'branch_candidate' && <p>Ứng viên chi nhánh · chưa liên kết với hồ sơ tên chung.</p>}
          <p>{source.role === 'approach_road_reference' ? 'Đường được đoạn hướng dẫn nhắc tới' : 'Tên đường trích xuất'}: {source.street}{source.role !== 'approach_road_reference' && ` · số nhà: ${source.houseNumber || 'chưa xác định'}`}</p>
          {source.roleBasis && <p className="text-text-secondary">{source.roleBasis}</p>}
          <details className="text-text-secondary"><summary className="cursor-pointer">Dấu vết bằng chứng</summary><p>Đọc lúc {time(source.fetchedAt)} · {source.locator}</p><p className="break-all">Hash tài liệu: {source.documentHash}</p></details>
        </div>)}
        <details className="text-text-secondary"><summary className="cursor-pointer">Giới hạn và kết quả tìm</summary><ul className="list-disc pl-5">{row.body.reasons.map(value => <li key={value}>{reason(value)}</li>)}</ul></details>
      </>}
    </div>)}
    {history && history.total === 0 && <p>Chưa có lượt tìm nguồn được ghi.</p>}
    {history && <div className="flex gap-3"><button type="button" className="btn-secondary" disabled={busy || disabled || history.page <= 1} onClick={() => action(false, history.page - 1)}>Trang trước</button><button type="button" className="btn-secondary" disabled={busy || disabled || history.page * 10 >= history.total} onClick={() => action(false, history.page + 1)}>Trang tiếp</button></div>}
  </section>
}
