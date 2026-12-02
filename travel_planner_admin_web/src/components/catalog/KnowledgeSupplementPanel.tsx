'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import PhotonStagingPanel from './PhotonStagingPanel'

type Source = { enabled: boolean; attribution: string; licenseUrl: string; note: string; endpoint: string }
type Targets = { items: { catalogId: number; name: string; kind: string; address?: string; hasCoordinate: boolean; needsStructuredAddress: boolean }[]; hasNext: boolean; nextCursor?: number }
type Fact = { field: string; value: string; locator: string }
type Match = { source: { externalId: string; revision: number | null; editedAt: string | null; name: string; sourceUrl: string; positionRole: string; facts: Fact[] }; distanceMeters: number; identityCompatible: boolean; issues: string[] }
type Preview = { target: { catalogId: number; name: string; address?: string; catalogRevision: string }; token: string; provider: string; fromCache: boolean; checkedAt: string; baseTimestamp?: string; httpStatus?: number; retryAfterSeconds?: number; documentHash?: string; attribution: string; licenseUrl: string; endpoint: string; comparison: { state: string; matches: Match[]; issues: string[] } }
const labels: Record<string,string> = { review_candidate: 'Có ứng viên để đối chiếu, chưa duyệt', ambiguous: 'Nhiều đối tượng OSM phù hợp · cần phân biệt', identity_conflict: 'Có mâu thuẫn danh tính hoặc vị trí', not_found: 'Nguồn chưa tìm thấy đối tượng phù hợp', missing_anchor: 'Thiếu tọa độ để tìm trong phạm vi nhỏ', out_of_scope: 'Ngoài phạm vi Đà Lạt thí điểm', response_requires_review: 'Phản hồi thiếu hoặc không hợp lệ · chưa dùng', source_unavailable: 'Chưa lấy được dữ liệu nguồn' }
const reasons: Record<string,string> = { source_disabled: 'Nguồn đang tắt trong cấu hình', contact_configuration_missing: 'Cần cấu hình User-Agent có URL liên hệ', contact_configuration_invalid: 'User-Agent chưa hợp lệ', local_backoff: 'Đang chờ trước lượt tải tiếp theo', source_rate_limited: 'Nguồn giới hạn tần suất', source_server_error: 'Máy chủ nguồn đang lỗi', source_http_error: 'Nguồn chưa chấp nhận yêu cầu', source_timeout: 'Nguồn phản hồi quá lâu', source_transport_error: 'Không kết nối được nguồn', source_body_too_large: 'Phản hồi vượt giới hạn dung lượng', invalid_or_incomplete_source_response: 'Phản hồi thiếu, vượt giới hạn hoặc sai cấu trúc', catalog_coordinate_missing_no_geocoding_guess: 'Không tự đoán tọa độ từ tên', catalog_outside_pilot: 'Tọa độ danh mục ngoài vùng thí điểm', exact_name_not_confirmed: 'Chưa đối chiếu được tên chính xác', ordinal_mismatch: 'Số thứ tự địa điểm không khớp', catalog_identity_links_ambiguous: 'Danh mục có nhiều liên kết Wikidata', wikidata_identity_conflict: 'Mã Wikidata mâu thuẫn', place_kind_mismatch: 'Loại địa điểm không khớp', representative_position_requires_review: 'Tọa độ ngoài vùng hoặc lệch quá ngưỡng đối chiếu', house_number_conflict: 'Số nhà không khớp', street_conflict: 'Tên đường không khớp', structured_address_incomplete: 'Nguồn thiếu số nhà hoặc tên đường', area_center_not_entrance: 'Tâm vùng bao OSM, không phải cổng vào', mapped_point_not_verified_entrance: 'Điểm OSM chưa xác minh là cổng vào', multiple_osm_objects_require_review: 'Không tự gộp node/way/relation cùng tên' }
const transportReasons: Record<string,string> = { source_dns_error: 'Không phân giải được tên máy chủ nguồn', source_connect_error: 'Không kết nối được tới máy chủ nguồn', source_tls_error: 'Không thiết lập được kết nối bảo mật tới nguồn', source_encoding_error: 'Phản hồi nguồn không có mã hóa UTF-8 hợp lệ' }
const photonReasons: Record<string,string> = { source_revision_unknown: 'Revision và thời điểm sửa OSM gốc chưa biết', geocoder_properties_not_original_osm_tags: 'Trường geocoder chưa được đối chiếu trực tiếp với thẻ OSM gốc', geocoder_point_not_entrance: 'Tọa độ đại diện geocoder chưa xác minh cổng vào', geocoder_address_not_verified_osm_tags: 'Địa chỉ từ geocoder, chưa xác minh tại cơ sở' }
const readable = (values: string[]) => values.map(v => v === 'search_result_limit_reached' ? 'Đã chạm giới hạn tìm kiếm; giữ các ứng viên đã nhận, chưa kết luận danh sách đầy đủ' : v === 'unstructured_address_difference_requires_review' ? 'Tên đường geocoder khác nội dung địa chỉ danh mục dạng văn bản; cần đối chiếu, chưa tự tách hoặc sửa địa chỉ' : reasons[v] || transportReasons[v] || photonReasons[v] || v).join('; ')
const time = (value: string) => new Date(value).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })

export default function KnowledgeSupplementPanel() {
  const [provider, setProvider] = useState<'photon' | 'overpass'>('photon')
  const [source, setSource] = useState<Source | null>(null)
  const [targets, setTargets] = useState<Targets | null>(null)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function load(after = 0) {
    setBusy(true); setError(''); setPreview(null)
    try {
      const [info, rows] = await Promise.all([axiosClient.get<Source>('/knowledge-graph/supplemental/osm/source', { params: { provider } }), axiosClient.get<Targets>('/knowledge-graph/supplemental/osm/targets', { params: { after } })])
      setSource(info); setTargets(rows)
    } catch { setSource(null); setTargets(null); setError('Chưa đọc được phạm vi nguồn bổ sung. Kiểm tra API và quyền biên tập.') }
    finally { setBusy(false) }
  }
  async function inspect(catalogId: number) {
    setBusy(true); setError(''); setPreview(null)
    try { setPreview(await axiosClient.post<Preview>('/knowledge-graph/supplemental/osm/preview', { catalogId, provider })) }
    catch { setError('Chưa đối chiếu được nguồn. Danh mục giữ nguyên; hãy kiểm tra lại kết nối hoặc trạng thái địa điểm.') }
    finally { setBusy(false) }
  }
  return <section className="card p-5 space-y-4">
    <div><h2 className="font-semibold text-lg">Kiểm tra trên OpenStreetMap</h2><p className="text-sm text-text-secondary mt-1">Chọn nguồn và địa điểm Đà Lạt đã duyệt để so sánh địa chỉ, tọa độ.</p></div>
    <div className="flex flex-wrap items-center gap-3"><label className="text-sm" htmlFor="supplement-provider">Nguồn đối chiếu</label>
      <select id="supplement-provider" className="border border-border bg-background text-text-primary rounded-lg p-2 text-sm" value={provider} disabled={busy} onChange={e => { setProvider(e.target.value as 'photon' | 'overpass'); setPreview(null); setSource(null); setTargets(null); setError('') }}>
        <option value="photon">Photon · tìm theo tên trong danh mục</option><option value="overpass">Overpass · tìm quanh tọa độ danh mục</option>
      </select><button type="button" className="btn-secondary" disabled={busy} onClick={() => load()}>Xem địa điểm cần đối chiếu</button>
    </div>
    {busy && <p role="status" className="text-sm">Đang đối chiếu… Nguồn có thể cần tới 25 giây cho một địa điểm.</p>}{error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {source && <div className="text-sm space-y-1">
      {!source.enabled && <p>Nguồn đang tắt trong cấu hình.</p>}
      <details><summary className="cursor-pointer">Thông tin nguồn</summary>
        <a className="underline" href={source.licenseUrl} target="_blank" rel="noopener noreferrer">{source.attribution}</a>
        <p className="text-text-secondary">{source.note}</p>
      </details>
    </div>}
    {targets && <div className="space-y-2 text-sm">{targets.items.length === 0 && <p>Chưa có địa điểm công khai phù hợp trên trang này.</p>}{targets.items.map(item => <div key={item.catalogId} className="border border-border rounded-lg p-3 flex flex-wrap justify-between gap-3 items-center">
      <div><p className="font-semibold">{item.name} · #{item.catalogId}</p><p className="text-text-secondary">{item.address || 'Chưa có địa chỉ'}</p><p className="text-xs text-text-secondary">{item.needsStructuredAddress ? 'Địa chỉ chưa được tách đủ trường' : 'Có thành phần địa chỉ'} · {item.hasCoordinate ? 'Có tọa độ để tìm quanh' : 'Thiếu tọa độ'}</p></div>
      <button type="button" className="btn-secondary" disabled={busy || !source?.enabled} onClick={() => inspect(item.catalogId)}>Đối chiếu {provider === 'photon' ? 'Photon' : 'Overpass'}</button>
    </div>)}{targets.hasNext && targets.nextCursor && <button type="button" className="btn-secondary" disabled={busy} onClick={() => load(targets.nextCursor)}>Trang tiếp theo</button>}</div>}
    {preview && <div className="border border-border rounded-lg p-4 space-y-3 text-sm">
      <h3 className="font-semibold">{preview.target.name}: {labels[preview.comparison.state] || 'Cần đối chiếu'}</h3>
      <p>Danh mục hiện tại: {preview.target.address || 'Chưa có địa chỉ'}</p>
      <details className="text-xs text-text-secondary">
        <summary className="cursor-pointer">Thời điểm đọc và phiên bản nguồn</summary>
        <p className="break-all">{preview.provider} · {preview.endpoint}</p>
        <p>Tải lúc {time(preview.checkedAt)}{preview.baseTimestamp ? ` · mốc dữ liệu OSM ${time(preview.baseTimestamp)}` : ''}.</p>
        {preview.fromCache && <p>Đang dùng lại phản hồi của lượt tải gần nhất.</p>}
        {preview.documentHash && <p className="break-all">Hash phản hồi: {preview.documentHash} · chưa lưu bản đối chiếu.</p>}
      </details>
      {preview.comparison.issues.length > 0 && <p>{readable(preview.comparison.issues)}</p>}{preview.retryAfterSeconds && <p>Chờ khoảng {preview.retryAfterSeconds} giây trước khi thử lại; hệ thống không tự gửi lặp.</p>}
      {preview.comparison.matches.map(match => <details key={match.source.externalId} className="border border-border rounded-lg p-3"><summary className="cursor-pointer">{match.source.name || 'Chưa có tên'} · {match.source.externalId} · lệch tọa độ đại diện {match.distanceMeters} m</summary>
        <p className="mt-2">{match.identityCompatible ? 'Qua các điều kiện đối chiếu sơ bộ; chưa xác nhận cùng cơ sở.' : 'Còn mâu thuẫn; chưa đề xuất dùng dữ liệu.'}</p><p className="text-text-secondary">{readable(match.issues)}</p>
        <a className="underline" href={match.source.sourceUrl} target="_blank" rel="noopener noreferrer">Xem đối tượng trên OpenStreetMap</a><p className="text-xs">Revision: {match.source.revision ?? 'chưa biết'} · sửa trên OSM: {match.source.editedAt ? time(match.source.editedAt) : 'chưa biết'}</p>
        <dl className="space-y-2 mt-2">{match.source.facts.map(fact => <div key={fact.locator} className="break-words"><dt className="font-semibold">{fact.field}</dt><dd>{fact.value}<span className="block text-xs text-text-secondary break-all">{fact.locator}</span></dd></div>)}</dl>
      </details>)}
      <p className="text-text-secondary">Không tìm thấy trong OSM không có nghĩa địa điểm không tồn tại. Thiếu trường nào giữ trường đó chưa xác định; chưa tự điền từ tọa độ hoặc mô hình.</p>
    </div>}
    <PhotonStagingPanel preview={preview} />
  </section>
}
