'use client'
import { useEffect, useRef, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import PhotonFieldReview from './PhotonFieldReview'
import KnowledgeAutoFillPanel from './KnowledgeAutoFillPanel'
import KnowledgeDisclosure from './KnowledgeDisclosure'

export type QualityTask = { id: string; catalogId: number; name: string; issues: string[]; state: string; attempt: number;
  retryAt: string | null; stagingRunId: string | null; findings: { findings: string[]; proposedFields: string[] } | null;
  difference?: { rule: string; category: string; candidateCount: number } | null }
export type QualityQueue = { page: number; total: number; currentPlaces: number; historyTasks: number; summary: Record<string, number>; enabled: boolean; items: QualityTask[] }
export type QualityDetail = { catalogId: number; readable: boolean; report: { attribution: string; licenseUrl: string; snapshot: { checkedAt: string; comparison: { state: string } } } | null;
  difference?: { rule: string; category: string; candidateCount: number } | null;
  proposals: { id: string; externalId: string; fieldComparisons?: { field: string; kind: string }[]; body: { candidate: { source: { name: string; sourceUrl: string } }; changes: { field: string; status: string; before: string | null; proposed: string | null; locator: string | null }[] } }[] }
export const differenceLabels: Record<string, string> = {
  entity_scope_difference: 'Khác phạm vi thực thể · cần phân biệt khuôn viên và công trình',
  name_display_difference: 'Tên nguồn khác tên hiển thị · không có đề xuất địa chỉ/tọa độ mới',
  incomplete_response: 'Kết quả nguồn chưa đầy đủ', no_match: 'Chưa có ứng viên khớp', multiple_candidates: 'Nhiều đối tượng nguồn · cần phân biệt',
  identity_conflict: 'Khác danh tính hoặc chi nhánh', address_conflict: 'Khác địa chỉ · cần bằng chứng', kind_mismatch: 'Khác loại địa điểm',
  position_difference: 'Khác vị trí đại diện', new_values: 'Nguồn có giá trị khác hoặc bổ sung so với danh mục gốc', format_only: 'Chỉ khác cách viết của các giá trị đã có', no_new_values: 'Không có giá trị mới trong phản hồi này',
}
const fieldComparisonLabels: Record<string, string> = { same: 'Giống giá trị đang có', format_only: 'Chỉ khác cách viết · giữ giá trị hiện có', different: 'Khác giá trị · cần đối chiếu', missing_in_source: 'Nguồn chưa có dữ liệu', missing_in_catalog: 'Danh mục chưa có giá trị này' }
const labels: Record<string, string> = {
  place_scope_requires_review: 'Nguồn mô tả vùng đất tôn giáo; chưa xác nhận cùng phạm vi với công trình hoặc địa điểm danh mục',
  unchanged: 'Không đổi · không cần duyệt lại', no_new_fields_to_review: 'Giá trị đã có trong danh mục hoặc lớp đã duyệt; không có trường mới cần chấp nhận',
  house_number_not_reported: 'Nguồn chưa công bố số nhà; không mặc định cơ sở phải có số nhà',
  catalog_changed: 'Danh mục đã đổi · cần quét lại', evidence_changed: 'Bằng chứng cần đối chiếu lại', evidence_unavailable: 'Bằng chứng hiện không đủ điều kiện đọc',
  evidence_changed_retry_required: 'Phản hồi hoặc token nguồn đã đổi; kiểm tra lại, chưa kết luận danh mục thay đổi', classifier_version_changed_rescan_required: 'Cần quét bằng quy tắc phân loại mới',
  evidence_context_changed_rescan_required: 'Liên kết bằng chứng đã đổi; quét lại theo ngữ cảnh mới, chưa kết luận địa chỉ danh mục thay đổi',
  place_kind_mismatch: 'Loại địa điểm nguồn khác loại cơ sở đang đối chiếu', unstructured_address_difference_requires_review: 'Tên đường nguồn khác địa chỉ đầy đủ trong danh mục',
  catalog_identity_links_ambiguous: 'Danh mục có nhiều mã liên kết danh tính', wikidata_identity_conflict: 'Mã Wikidata nguồn không khớp', exact_name_not_confirmed: 'Chưa xác nhận khớp tên cơ sở', ordinal_mismatch: 'Số định danh hoặc số chi nhánh không khớp',
  invalid_or_incomplete_source_response: 'Phản hồi nguồn sai cấu trúc hoặc chưa đầy đủ; chưa tạo đề xuất hợp lệ', search_result_limit_reached: 'Kết quả nguồn chạm giới hạn; chưa đủ cơ sở chọn một ứng viên',
  source_server_error: 'Máy chủ nguồn đang lỗi', source_http_error: 'Nguồn từ chối hoặc không trả phản hồi thành công', source_dns_error: 'Không phân giải được tên miền nguồn', source_connect_error: 'Không kết nối được máy chủ nguồn', source_tls_error: 'Kết nối bảo mật tới nguồn thất bại', source_transport_error: 'Lỗi truyền dữ liệu từ nguồn', source_encoding_error: 'Phản hồi nguồn sai mã hóa', source_body_too_large: 'Phản hồi nguồn vượt giới hạn kích thước', source_disabled: 'Nguồn đang tắt', contact_configuration_missing: 'Thiếu cấu hình định danh liên hệ nguồn', contact_configuration_invalid: 'Cấu hình định danh liên hệ nguồn không hợp lệ',
  superseded: 'Đã có tác vụ mới hơn · giữ lịch sử', source_no_identity_match: 'Nguồn chưa trả về ứng viên khớp đúng danh tính/chi nhánh',
  source_evidence_unreadable: 'Bằng chứng không đọc được hoặc chưa đủ quyền sử dụng',
  evidence_integrity_failed: 'Bằng chứng không khớp kiểm tra toàn vẹn; cần kiểm tra nguồn trước khi dùng',
  pending: 'Chờ tự đối chiếu', needs_review: 'Có thay đổi · cần duyệt', held: 'Đề xuất Photon bị giữ lại', retry: 'Chờ thử lại', blocked: 'Cần nguồn hoặc điều kiện bổ sung', obsolete: 'Thông tin đối chiếu cần kiểm tra lại',
  missing_address: 'Thiếu địa chỉ', missing_house_number: 'Thiếu số nhà', missing_street: 'Thiếu tên đường', missing_coordinate_pair: 'Thiếu cặp tọa độ', outside_supported_coordinate_scope: 'Tọa độ ngoài phạm vi hỗ trợ',
  multiple_identity_links: 'Có nhiều liên kết danh tính', reference_requires_refresh: 'Tham khảo cần đọc lại', source_identity_conflict: 'Nguồn có mâu thuẫn danh tính/địa chỉ', source_candidates_ambiguous: 'Nguồn có nhiều ứng viên', source_evidence_expired: 'Bằng chứng nguồn đã hết hạn đọc', source_currency_unverified: 'Chưa biết thời điểm nguồn cập nhật',
  anchor_missing_provider_requires_coordinate_pair: 'Nguồn tìm quanh hiện tại cần tọa độ nền; chưa tự đoán tọa độ', catalog_changed_rescan_required: 'Danh mục đã đổi, cần quét lại', evidence_or_catalog_changed_rescan_required: 'Bằng chứng hoặc danh mục đã đổi', catalog_no_longer_eligible: 'Hồ sơ không còn đủ điều kiện đối chiếu',
  source_disabled_rights_or_preconditions_require_review: 'Nguồn bị tắt, thiếu quyền hoặc thiếu điều kiện đối chiếu', source_not_sufficient_no_proposal: 'Chưa có phản hồi nguồn đủ điều kiện', source_rate_limited: 'Nguồn giới hạn tần suất', source_timeout: 'Nguồn phản hồi quá thời gian', local_backoff: 'Đang chờ khoảng nghỉ giữa các lượt tải',
  single_candidate_review_required: 'Một ứng viên vượt kiểm tra sơ bộ, chưa được tự chấp nhận', identity_not_resolved_no_auto_accept: 'Chưa phân biệt được cơ sở; giữ lại để đối chiếu', single_provider_not_independent_corroboration: 'Một provider chưa phải nhiều nguồn độc lập',
  house_number_conflict: 'Số nhà khác nhau', street_conflict: 'Tên đường khác nhau', structured_address_incomplete: 'Nguồn thiếu thành phần địa chỉ', representative_position_requires_review: 'Tọa độ khác biệt cần đối chiếu', multiple_osm_objects_require_review: 'Nhiều đối tượng OSM phù hợp',
  geocoder_point_not_entrance: 'Tọa độ geocoder chưa phải cổng vào đã xác minh', geocoder_address_not_verified_osm_tags: 'Địa chỉ geocoder chưa phải tag OSM đã đối chiếu', source_revision_unknown: 'Chưa biết revision nguồn', geocoder_properties_not_original_osm_tags: 'Thuộc tính geocoder không thay thế dữ liệu OSM gốc',
  'photon.housenumber': 'Số nhà', 'photon.street': 'Tên đường', 'photon.latitude': 'Vĩ độ đại diện', 'photon.longitude': 'Kinh độ đại diện',
}
export const qualityLabel = (s: string) => labels[s] || `Thông tin kiểm tra bổ sung: ${s}`
const informational = new Set(['source_currency_unverified', 'house_number_not_reported'])
type RunResult = { processed: number; remainingDue: number; waitingRetry: number; nextRetryAt: string | null; results: { catalogId: number }[] }
const time = (s: string) => new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(s) ? s : s + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
export default function KnowledgeQualityPanel() {
  const [queue, setQueue] = useState<QualityQueue | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [detail, setDetail] = useState<QualityDetail | null>(null)
  const [history, setHistory] = useState(false)
  const [allowReview, setAllowReview] = useState(true)
  const stop = useRef(false)
  useEffect(() => () => { stop.current = true }, [])
  const label = qualityLabel
  async function load(page = 1, showHistory = history) { setQueue(await axiosClient.get<QualityQueue>('/knowledge-graph/quality/tasks', { params: { page, history: showHistory } })) }
  async function action(run: boolean, page = 1, showHistory = history) {
    setBusy(true); setError(''); setDetail(null); stop.current = false
    try {
      if (!run) { await load(page, showHistory); return }
      setHistory(false)
      let after = 0, scanned = 0
      for (let n = 0; n < 4 && !stop.current; n++) {
        const scan = await axiosClient.post<{ scanned: number; hasNext: boolean; nextCursor: number | null }>('/knowledge-graph/quality/scan', { after })
        scanned += scan.scanned
        setStatus(`Đã phân loại ${scanned} hồ sơ. Đang tìm và đối chiếu nguồn…`)
        if (!scan.hasNext || scan.nextCursor == null) break
        after = scan.nextCursor
      }
      let processed = 0
      const places = new Set<number>()
      let last: RunResult | null = null
      for (let batch = 0; batch < 10 && !stop.current; batch++) {
        const result = await axiosClient.post<RunResult>('/knowledge-graph/quality/run', { limit: 3 })
        last = result
        result.results.forEach(r => places.add(r.catalogId))
        processed += result.processed
        setStatus(`Đã phân loại ${scanned} hồ sơ · đối chiếu ${processed} tác vụ trong lượt này.`)
        await load(1, false)
        if (result.processed === 0 || result.remainingDue === 0) break
      }
      const ending = stop.current ? 'Đã dừng trước lô tiếp theo.' : !last ? 'Chưa chạy đối chiếu.' : last.remainingDue > 0
        ? `Còn ${last.remainingDue} tác vụ đến hạn; có thể chạy tiếp (tối đa 30 lượt xử lý/lần).`
        : last.waitingRetry > 0 ? `Đã hết tác vụ đến hạn. Còn ${last.waitingRetry} tác vụ chờ thử lại${last.nextRetryAt ? `, sớm nhất ${time(last.nextRetryAt)}` : ''}.`
        : 'Đã hết tác vụ đến hạn. Xem kết quả không đổi, đề xuất cần duyệt hoặc bị giữ lại bên dưới.'
      setStatus(`Đã phân loại ${scanned} địa điểm · đối chiếu ${places.size} địa điểm (${processed} lượt xử lý). ${ending}`)
      await load(1, false)
    } catch { setError('Chưa hoàn tất lượt đối chiếu. Các kết quả đã ghi được giữ lại; kiểm tra API, migration và quyền nguồn rồi tải hàng đợi.') }
    finally { setBusy(false) }
  }
  async function read(id: string, state: string) {
    setBusy(true); setError(''); setDetail(null)
    setAllowReview(state !== 'unchanged')
    try { setDetail(await axiosClient.get<QualityDetail>(`/knowledge-graph/supplemental/osm/staging/${id}`)) }
    catch { setError('Chưa đọc được bằng chứng nguồn.') }
    finally { setBusy(false) }
  }
  return <section className="card p-5 space-y-4">
    <div><h2 className="text-lg font-semibold">Đối chiếu địa điểm theo lô</h2>
      <p className="text-sm text-text-secondary mt-1">Kiểm tra các địa điểm Đà Lạt đã duyệt và tìm đề xuất từ Photon.</p></div>
    <div className="flex flex-wrap gap-3">
      <button type="button" className="btn-primary" disabled={busy || queue?.enabled === false} onClick={() => action(true)}>Chạy đối chiếu</button>
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => { setHistory(false); action(false, 1, false) }}>Xem hàng đợi</button>
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => { setHistory(!history); action(false, 1, !history) }}>{history ? 'Chỉ xem hiện hành' : 'Xem lịch sử tác vụ'}</button>
      {busy && <button type="button" className="btn-secondary" onClick={() => { stop.current = true }}>Dừng sau lô đang chạy</button>}
    </div>
    {busy && <p role="status" className="text-sm">Đang xử lý; mỗi hồ sơ có thể cần 12–25 giây. Bạn có thể dừng trước lô tiếp theo.</p>}
    {status && <p role="status" className="text-sm">{status}</p>}{error && <p role="alert" className="text-sm text-danger">{error}</p>}
    <KnowledgeDisclosure title="Bổ sung số nhà và tên đường">
      <KnowledgeAutoFillPanel disabled={busy} onApplied={() => { setHistory(false); setDetail(null); return load(1, false) }} />
    </KnowledgeDisclosure>
    {queue && <div className="space-y-3 text-sm"><p>{queue.currentPlaces} địa điểm có tác vụ hiện hành · {queue.historyTasks} bản tác vụ trong lịch sử. Đang xem {history ? 'lịch sử' : 'hiện hành'} · trang {queue.page}.</p>
      <p className="text-text-secondary">Trạng thái hiển thị được đối chiếu theo dữ liệu và quyền nguồn hiện tại; biên bản cũ giữ nguyên. Giữ lại đề xuất Photon không làm mất trạng thái duyệt của địa điểm trong danh mục.</p>
      <p>{Object.entries(queue.summary).map(([s, n]) => `${label(s)}: ${n}`).join(' · ')}</p>
      <p className="text-text-secondary">Thử lại tối đa 3 lần, chỉ chạy khi đến hạn. Chưa bật lịch chạy nền.</p>
      {queue.items.length === 0 && <p>Chưa có tác vụ. Bấm tự phân loại để tạo và xử lý hàng đợi.</p>}
      {queue.items.map(task => <div key={task.id} className="rounded-lg border border-border p-3 space-y-2">
        <p className="font-semibold">{task.name} · #{task.catalogId}</p><p>{label(task.state)} · {task.attempt}/3 lượt</p>
        {task.difference && <p className="text-text-secondary">Phân nhóm: {differenceLabels[task.difference.category] || task.difference.category} · {task.difference.candidateCount} ứng viên. Đây là phân tích phản hồi, không phải quyết định duyệt.</p>}
        {task.issues.some(i => !informational.has(i)) && <p className="text-text-secondary">{task.issues.filter(i => !informational.has(i)).map(label).join(' · ')}</p>}
        {task.issues.some(i => informational.has(i)) && <details className="text-text-secondary"><summary className="cursor-pointer">Thông tin tham khảo · không phải lý do từ chối</summary><p className="mt-2">{task.issues.filter(i => informational.has(i)).map(label).join(' · ')}</p></details>}
        {task.retryAt && <p>Được thử lại từ {time(task.retryAt)}.</p>}
        {task.findings && <details><summary className="cursor-pointer">Kết quả phân tích</summary><ul className="mt-2 list-disc pl-5 space-y-1">{Array.from(new Set(task.findings.findings.map(label))).map(s => <li key={s}>{s}</li>)}</ul>
          {task.findings.proposedFields.length > 0 && <p className="mt-2">Trường có ứng viên bổ sung: {task.findings.proposedFields.map(label).join(', ')}. Chưa áp dụng.</p>}</details>}
        {task.stagingRunId && <button type="button" className="btn-secondary" disabled={busy} onClick={() => read(task.stagingRunId!, task.state)}>Xem bằng chứng và đề xuất</button>}
      </div>)}
      <div className="flex gap-3"><button type="button" className="btn-secondary" disabled={busy || queue.page <= 1} onClick={() => action(false, queue.page - 1)}>Trang trước</button><button type="button" className="btn-secondary" disabled={busy || queue.page * 20 >= queue.total} onClick={() => action(false, queue.page + 1)}>Trang tiếp</button></div>
    </div>}
    {detail && <div className="rounded-lg border border-border p-4 space-y-3 text-sm"><h3 className="font-semibold">Bằng chứng đối chiếu</h3>
      {!detail.readable || !detail.report ? <p>Nguồn đã hết hạn đọc hoặc thiếu quyền. Không hiển thị lại nội dung đã bị hạn chế.</p> : <>
        <a className="underline" href={detail.report.licenseUrl} target="_blank" rel="noopener noreferrer">{detail.report.attribution}</a><p>Tải lúc {time(detail.report.snapshot.checkedAt)}; không phải ngày dữ liệu có hiệu lực.</p>
        {detail.difference && <p>{differenceLabels[detail.difference.category] || detail.difference.category}. Không tự thay tên, số nhà, tọa độ hoặc gộp các đối tượng nguồn.</p>}
        {detail.proposals.length === 0 && <p>Chưa có ứng viên đủ khớp để tạo đề xuất; không chọn địa điểm gần nhất thay thế.</p>}
        {detail.proposals.map(p => <div key={p.id} className="border-t border-border pt-3 space-y-2"><p className="font-semibold">{p.body.candidate.source.name} · {p.externalId}</p>
          <a className="underline" href={p.body.candidate.source.sourceUrl} target="_blank" rel="noopener noreferrer">Đối tượng nguồn</a>
          {p.body.changes.map(c => {
            const kind = p.fieldComparisons?.find(f => f.field === c.field)?.kind
            const comparisonLabel = c.field === 'photon.name' && kind === 'different' && detail.difference?.category === 'name_display_difference'
              ? 'Tên nguồn khác tên hiển thị · giữ tên danh mục'
              : kind ? fieldComparisonLabels[kind] || kind : null
            return <p key={c.field}>{label(c.field)}: {c.before || 'chưa có'} → {c.proposed || 'nguồn chưa có'}{comparisonLabel && <span className="block text-text-secondary">{comparisonLabel}</span>}{c.locator && <span className="block text-xs text-text-secondary break-all">{c.locator}</span>}</p>
          })}
          {allowReview ? <PhotonFieldReview proposalId={p.id} catalogId={detail.catalogId} /> : <p>Không có trường mới cần duyệt lại theo dữ liệu hiện tại. Bản nguồn được giữ để đối chiếu, chưa xác nhận giờ/giá hoặc hoạt động ngày đi.</p>}
        </div>)}
      </>}
    </div>}
  </section>
}
