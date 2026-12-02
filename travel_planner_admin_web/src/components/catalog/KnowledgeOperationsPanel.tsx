'use client'

import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Alert = { kind: string; id: string; code: string; dueAt?: string | null; catalogId?: number | null; displayName?: string | null; reasons?: string[] | null }
type Overview = { checkedAt: string; collectorConfigured: boolean; recurringCollectionEnabled: boolean; automaticDeletionEnabled: boolean;
  counts: Record<string, number>; referenceScanLimit: number; referenceScanTruncated: boolean; alerts: Alert[]; alertLimitPerKind: number;
  worker?: { status: string; lastHeartbeatAt?: string | null; lastCycleCompletedAt?: string | null; outcome?: string | null };
  recurring?: { configuredEnabled: boolean; configurationError?: string | null; intervalMinutes: number; batchSize: number; scope: string;
    lastTickAt?: string | null; lastEnqueuedAt?: string | null; lastSuccessAt?: string | null; nextDueAt?: string | null; outcome: string; lastJobId?: string | null; lastBlockCode?: string | null } }
const time = (value: string) => new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(value) ? value : value + 'Z')
  .toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
const labels: Record<string, string> = {
  jobs_failed: 'Job lỗi hoặc hoàn tất có lỗi', jobs_backoff: 'Job đang chờ đến giờ thử lại', jobs_retry_due: 'Job đã đến giờ thử lại', jobs_lease_expired: 'Job đang chạy có lease hết hạn hoặc thiếu lease',
  fetch_429_24h: 'Phản hồi giới hạn tần suất (429) trong 24 giờ', fetch_5xx_24h: 'Phản hồi lỗi máy chủ nguồn (5xx) trong 24 giờ', fetch_errors_24h: 'Lượt tải có mã lỗi trong 24 giờ',
  documents_policy_blocked: 'Phiên bản không đủ quyền đọc nội dung (gồm bản lịch sử)', documents_policy_blocked_current: 'Trong số trên: đang được bằng chứng công khai dẫn chiếu', retention_expired: 'Phiên bản tài liệu hết thời hạn lưu', retention_due_7d: 'Phiên bản tài liệu đến hạn lưu trong 7 ngày',
  latest_quarantined: 'Bản staging mới nhất đang cách ly', projection_needs_review: 'Liên kết cần đối chiếu danh mục và kho tri thức', references_stale: 'Tham khảo quá 30 ngày', references_due_7d: 'Tham khảo đến hạn đối chiếu trong 7 ngày', references_invalid: 'Hồ sơ tham khảo không đọc được hoặc sai thời điểm'
}
const codes: Record<string, string> = { job_failed: 'Kiểm tra job và mã lỗi ở phần thu thập nguồn; không duyệt lại địa điểm chỉ vì lỗi tải.', lease_expired: 'Kiểm tra worker. Cơ chế lease sẽ kiểm tra lại quyền sở hữu trước khi tiếp tục; không chạy song song thủ công.',
  policy_blocked: 'Đối chiếu chính sách nguồn hiện hành; không dùng bản quyền cũ để đọc lại nội dung.', retention_expired: 'Đến hạn xử lý lưu giữ. Đợt này chỉ cảnh báo, chưa tự xóa bằng chứng.',
  source_quarantined: 'Mở đối chiếu nguồn để xử lý dữ liệu thiếu hoặc mâu thuẫn; chưa tự công bố.', projection_drift: 'Đối chiếu revision, trạng thái danh mục và liên kết danh tính; chưa kết luận đồng bộ bị lỗi.',
  reference_stale: 'Cần đối chiếu lại nguồn và duyệt phiên bản mới. Không đổi ngày kiểm tra để gia hạn tự động.', reference_invalid: 'Kiểm tra hồ sơ nội bộ; không dùng nội dung chưa đọc được cho lập lịch.' }
const dispositions: Record<string, string> = { outside_pilot_scope: 'Giữ lại · ngoài phạm vi thí điểm', coordinate_conflict: 'Giữ lại · mâu thuẫn tọa độ', canonical_not_public: 'Giữ lại · gốc KG chưa công khai' }
const triage: Record<string, string> = {
  outside_pilot_scope: 'Tọa độ nguồn nằm ngoài phạm vi đang hỗ trợ. Giữ cách ly; chỉ xét lại khi mở rộng phạm vi và phương án di chuyển, không sửa tọa độ để ép vào Đà Lạt.',
  coordinate_conflict: 'Nguồn có nhiều tọa độ hiện hành. Cần phân biệt đỉnh núi, khu du lịch và điểm đón/cổng vào; không tự lấy tọa độ đầu hoặc trung bình để duyệt.',
  canonical_not_public: 'Liên kết đang trỏ tới gốc KG ở phạm vi nội bộ. Cần đối chiếu bằng chứng danh tính trước khi công khai; trạng thái này chưa chứng minh đồng bộ bị lỗi.'
}
const workerStatus: Record<string, string> = { disabled: 'Worker đang tắt', never_seen: 'Chưa ghi nhận heartbeat', stale: 'Heartbeat quá 2 phút; cần kiểm tra worker', recent: 'Có heartbeat trong 2 phút gần đây', clock_invalid: 'Thời điểm heartbeat không hợp lệ; kiểm tra đồng hồ máy chủ' }
const scheduleStatus: Record<string, string> = { not_run: 'Chưa chạy', disabled: 'Đang tắt', not_due: 'Chưa đến lịch', enqueued: 'Đã tạo job cập nhật', active_job: 'Đang có job; chưa tạo thêm',
  configuration_changed_deferred: 'Đã đổi cấu hình; chờ một chu kỳ mới', configuration_changed_requires_review: 'Cấu hình thay đổi trong lượt kiểm tra; chưa tạo job',
  invalid_configuration: 'Cấu hình không hợp lệ', collector_disabled: 'Worker thu thập đang tắt', authority_unavailable: 'Tài khoản được giao quyền không còn hợp lệ',
  source_unavailable: 'Chưa có nguồn đã cấu hình', source_configuration_invalid: 'Thiếu cấu hình liên hệ nguồn hợp lệ', policy_unavailable: 'Quyền nguồn chưa đủ hoặc đã hết hiệu lực', scope_limit: 'Vượt phạm vi xử lý; cần phân vùng', no_eligible_links: 'Chưa có liên kết đủ điều kiện' }

export default function KnowledgeOperationsPanel() {
  const [data, setData] = useState<Overview | null>(null)
  const [busy, setBusy] = useState(true)
  const [error, setError] = useState('')
  const [revision, setRevision] = useState(0)
  useEffect(() => {
    const controller = new AbortController()
    setBusy(true)
    setError('')
    axiosClient.get<Overview>('/knowledge-graph/updates/operations', { signal: controller.signal })
      .then(result => { if (!controller.signal.aborted) setData(result) })
      .catch(() => {
        if (controller.signal.aborted) return
        setData(null)
        setError('Chưa đọc được trạng thái vận hành. Kiểm tra kết nối API và quyền biên tập.')
      })
      .finally(() => { if (!controller.signal.aborted) setBusy(false) })
    return () => controller.abort()
  }, [revision])
  return <section className="card p-5 space-y-4">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 className="text-lg font-semibold">Trạng thái Worker</h2>
      <button type="button" className="btn-secondary text-sm" disabled={busy} onClick={() => setRevision(value => value + 1)}>
        {busy ? 'Đang đọc…' : 'Tải lại'}
      </button>
    </div>
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {data && <div className="space-y-4 text-sm">
      <dl className="space-y-2">
        <div><dt className="font-semibold">Trạng thái</dt>
          <dd>{workerStatus[data.worker?.status ?? ''] || 'Chưa xác định trạng thái Worker'}</dd></div>
        <div><dt className="font-semibold">Chu kỳ hoàn tất gần nhất</dt>
          <dd>{data.worker?.lastCycleCompletedAt ? time(data.worker.lastCycleCompletedAt) : 'Chưa ghi nhận'}</dd></div>
        <div><dt className="font-semibold">Mục cần xem</dt>
          <dd>{data.alerts.length ? `${data.alerts.length} cảnh báo trong kết quả kiểm tra` : 'Chưa ghi nhận cảnh báo trong lần kiểm tra.'}</dd></div>
      </dl>
      {data.worker?.outcome === 'cycle_error' && <p role="alert" className="text-danger">Chu kỳ Worker gần nhất gặp lỗi.</p>}
      {(data.counts.jobs_failed > 0 || data.counts.fetch_errors_24h > 0) && <p className="text-danger">
        {data.counts.jobs_failed ?? 0} tác vụ có lỗi · {data.counts.fetch_errors_24h ?? 0} lượt tải lỗi trong 24 giờ.
      </p>}
      <details className="space-y-4">
      <summary className="cursor-pointer font-semibold">Xem cảnh báo, lịch chạy và chỉ số</summary>
      <p role="status">Kiểm tra lúc {time(data.checkedAt)} · giờ Việt Nam. Đây là ảnh chụp dữ liệu tại lúc kiểm tra.</p>
      <p className="text-text-secondary">Worker thu thập: {data.collectorConfigured ? 'cấu hình cho phép xử lý job đã tạo' : 'đang tắt trong cấu hình'}. Lịch tạo lượt thu thập định kỳ: {data.recurringCollectionEnabled ? 'cấu hình đã bật' : 'chưa bật'}. Xóa bằng chứng tự động: {data.automaticDeletionEnabled ? 'bật' : 'chưa bật'}.</p>
      {data.worker && <div className="border border-border rounded-lg p-3 space-y-1">
        <p className="font-semibold">{workerStatus[data.worker.status] || 'Chưa xác định trạng thái worker'}</p>
        <p>Heartbeat: {data.worker.lastHeartbeatAt ? time(data.worker.lastHeartbeatAt) : 'Chưa ghi nhận'} · Chu kỳ worker hoàn tất gần nhất: {data.worker.lastCycleCompletedAt ? time(data.worker.lastCycleCompletedAt) : 'Chưa ghi nhận'}.</p>
        {data.worker.outcome === 'cycle_error' && <p>Vòng xử lý gần nhất gặp lỗi; cần kiểm tra log API và các bộ đếm phía dưới.</p>}
        <p className="text-xs text-text-secondary">Heartbeat chỉ xác nhận vòng xử lý đã kết nối SQL; không xác nhận nguồn bên ngoài đang hoạt động hoặc dữ liệu du lịch đã chính xác.</p>
      </div>}
      {data.recurring && <div className="border border-border rounded-lg p-3 space-y-1">
        <p className="font-semibold">Lịch cập nhật các mã nguồn đã liên kết</p>
        <p>Chu kỳ cấu hình: {data.recurring.intervalMinutes} phút · tối đa {data.recurring.batchSize} mã/lượt · phạm vi {data.recurring.scope}.</p>
        <p>{scheduleStatus[data.recurring.configurationError || data.recurring.outcome] || 'Cần kiểm tra trạng thái lịch'}.</p>
        {data.recurring.lastBlockCode && <p>Lý do hoãn gần nhất: {scheduleStatus[data.recurring.lastBlockCode] || 'Cần đối chiếu cấu hình và quyền nguồn'}.</p>}
        <p>Kiểm tra lịch gần nhất: {data.recurring.lastTickAt ? time(data.recurring.lastTickAt) : 'Chưa ghi nhận'}.</p>
        <p>Tạo job gần nhất: {data.recurring.lastEnqueuedAt ? time(data.recurring.lastEnqueuedAt) : 'Chưa ghi nhận'} · Job thành công gần nhất: {data.recurring.lastSuccessAt ? time(data.recurring.lastSuccessAt) : 'Chưa ghi nhận'}.</p>
        <p>Lần dự kiến tiếp theo: {data.recurring.configuredEnabled && data.recurring.nextDueAt ? time(data.recurring.nextDueAt) : 'Chưa có lịch đang bật'}.</p>
        {data.recurring.lastJobId && <p className="text-xs text-text-secondary break-all">Job gần nhất: {data.recurring.lastJobId}</p>}
        <p className="text-xs text-text-secondary">Chỉ cập nhật Wikidata đã liên kết, không tìm thêm địa điểm hoặc tự công bố. Mốc tiếp theo có thể hoãn khi có job đang chạy, lỗi hoặc quyền nguồn chưa đủ.</p>
      </div>}
      <div className="overflow-x-auto"><table className="w-full text-left"><thead><tr className="border-b border-border"><th className="py-2">Chỉ số</th><th className="py-2 text-right">Số lượng</th></tr></thead>
        <tbody>{Object.entries(labels).map(([key, label]) => <tr key={key} className="border-b border-border"><td className="py-2 pr-4">{label}</td><td className="py-2 text-right tabular-nums">{data.counts[key] ?? 0}</td></tr>)}</tbody></table></div>
      <p className="text-xs text-text-secondary">Chỉ số tham khảo được tính trên {data.counts.references_evaluated} hồ sơ phù hợp trong {data.counts.references_scanned} tài liệu nội bộ đang có bằng chứng duyệt; tối đa {data.referenceScanLimit} tài liệu{data.referenceScanTruncated ? ' · còn dữ liệu ngoài phạm vi quét' : ''}. Đối chiếu liên kết: {data.counts.projection_scanned} liên kết{data.counts.projection_scan_truncated ? ' · chưa quét hết' : ''}. Các chỉ số job, quyền, retention và cách ly đếm toàn bộ dữ liệu hiện có. Các nhóm có thể giao nhau, không cộng thành số địa điểm lỗi.</p>
      <p className="text-xs text-text-secondary">Không đủ quyền đọc nội dung có thể là bản lịch sử hoặc nguồn chỉ cho phép dùng metadata; không có nghĩa phải duyệt lại tất cả địa điểm. Chỉ hiện cảnh báo quyền cho tài liệu còn được bằng chứng công khai dẫn chiếu.</p>
      <details><summary className="cursor-pointer font-semibold">Các mục cần đối chiếu hoặc đang giữ lại ({data.alerts.length} mục hiển thị)</summary>
        <p className="text-xs text-text-secondary my-2">Tối đa {data.alertLimitPerKind} mục mỗi nhóm kỹ thuật. Số mục hiển thị có thể nhỏ hơn bộ đếm phía trên. Không hiển thị nội dung nguồn đã hết quyền.</p>
        {data.alerts.length === 0 ? <p>Chưa có mục cảnh báo trong các phạm vi đã kiểm tra; không xác nhận toàn bộ dữ liệu du lịch đã chính xác.</p>
          : <ul className="divide-y divide-border">{data.alerts.map(a => <li className="py-3 space-y-1" key={`${a.kind}:${a.id}`}>
            {a.displayName && <p className="font-semibold">{a.displayName}</p>}
            {dispositions[a.code] && <p>{dispositions[a.code]}</p>}
            <p>{triage[a.code] || codes[a.code] || 'Cần đối chiếu hồ sơ.'}</p>
            {a.reasons?.includes('missing_address') && <p className="text-text-secondary">Nguồn còn thiếu địa chỉ; chưa tự điền địa chỉ từ tên hoặc tọa độ.</p>}
            <p className="text-xs text-text-secondary break-all">Mã hồ sơ: {a.id}{a.catalogId ? ` · danh mục #${a.catalogId}` : ''}{a.dueAt ? ` · mốc đối chiếu ${time(a.dueAt)}` : ''}</p>
          </li>)}</ul>}
      </details>
      </details>
    </div>}
  </section>
}
