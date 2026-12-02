'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import Link from 'next/link'

type Source = { url: string; name: string; address: string; houseNumber: string | null; street: string; role: string; fetchedAt: string; locator: string; documentHash: string; publishedOn?: string | null; identityScope?: string | null }
export type AddressProposalItem = { catalogId: number; name: string; runId: string; group: string; reasons: string[]; currentAddress: string | null; currentHouseNumber: string | null; currentStreet: string | null; proposed: Source | null; sources: Source[] }
type Preview = { checkedAt: string; total: number; counts: Record<string, number>; items: AddressProposalItem[] }
const groups: Record<string, string> = { review: 'Có địa chỉ để xem trước duyệt', applied: 'Đã áp dụng đề xuất · danh mục đã đổi phiên bản', held: 'Giữ lại để xử lý mâu thuẫn hoặc vai trò', missing: 'Cần tìm thêm bằng chứng địa chỉ', unavailable: 'Cần làm mới hoặc kiểm tra quyền nguồn', covered: 'Địa chỉ đã có phạm vi duyệt phù hợp' }
export const addressProposalReasons: Record<string, string> = {
  branch_listing_corroborated: 'Một chi nhánh có số nhà và tên đường khớp trang giới thiệu đúng tên cơ sở. Đây là đề xuất liên kết để người quản lý xác nhận; không chọn theo tọa độ và chưa xác minh vị trí/cổng vào.',
  market_register_corroborated: 'Địa chỉ cấp đường được đối chiếu với hàng riêng của Chợ Đà Lạt trong danh sách đăng năm 2026. Bài 2019 chỉ giữ làm tham khảo lịch sử; chưa xác nhận giờ, giá hoặc hoạt động ngày đi.',
  branch_identity_requires_review: 'Nguồn có chi nhánh cụ thể; cần xác định hồ sơ hiện tại thuộc chi nhánh nào. Không tự chọn chi nhánh đầu tiên hoặc gần tọa độ nhất.',
  historical_address_requires_current_source: 'Nguồn là bài viết cũ; giữ địa chỉ để đối chiếu và cần bằng chứng hiện hành trước khi nạp vào biểu mẫu.',
  address_conflict: 'Các địa chỉ nguồn hoặc đề xuất Photon khác nhau; chưa chọn một bên.',
  applied_approved: 'Biên bản xác nhận đề xuất đã được lưu; hồ sơ hiện tại đã duyệt và khớp bản đã áp dụng. Không cần duyệt lại đề xuất này.',
  applied_pending_review: 'Đề xuất đã được lưu vào danh mục; hồ sơ hiện tại đang chờ duyệt.',
  application_history_not_source_validity: 'Đây là lịch sử áp dụng, không xác nhận nguồn còn hiện hành hoặc gia hạn quyền đọc. Không nạp lại biên bản cũ.',
  source_read_expired: 'Bằng chứng nguồn đã hết hạn đọc; không hiển thị lại nội dung nguồn.',
  source_configuration_changed: 'Cấu hình hoặc quy tắc đọc nguồn đã thay đổi; cần kiểm tra riêng nếu muốn đối chiếu nguồn lại.',
  source_permission_changed: 'Nguồn không còn đủ điều kiện đọc theo cấu hình hiện tại; nội dung nguồn được giữ ẩn.',
  discovery_disabled: 'Chức năng tìm bằng chứng đang tắt; không hiển thị nội dung nguồn.',
  catalog_or_target_changed: 'Danh mục hoặc dữ liệu đối chiếu đã đổi; chưa có đủ biên bản chứng minh bản hiện tại là kết quả áp dụng đề xuất này.',
  existing_component_conflict: 'Số nhà hoặc tên đường khác giá trị hiện có; cần đối chiếu riêng.',
  address_role_needs_review: 'Giá trị giống tên hồ; chưa đủ cơ sở coi là tên đường.',
  reviewed_address_difference: 'Địa chỉ đã duyệt chưa đối chiếu được tên đường nguồn đề xuất.',
  no_address_fact: 'Chưa trích xuất được địa chỉ khớp tên; chưa kết luận địa điểm không tồn tại.',
  address_role_unconfirmed: 'Chưa có trường địa chỉ; đường tiếp cận chưa thay thế địa chỉ.',
  refresh_or_source_permission_required: 'Bản mới nhất hết hạn, thay đổi danh mục/cấu hình hoặc không đủ quyền đọc. Không lấy bản cũ thay thế.',
  address_already_covered: 'Không cần duyệt lại chỉ để xử lý hàng chờ này.',
  human_source_review_required: 'Người quản lý cần mở nguồn và xác nhận trước khi sửa hoặc duyệt danh mục.',
  single_publisher: 'Mới có một đơn vị xuất bản; đây là đề xuất xem trước, chưa phải địa chỉ đã xác minh.',
  publishers_not_proven_independent: 'Khác đơn vị xuất bản chưa chứng minh các nguồn độc lập.',
}
function time(value: string) { return new Date(value.endsWith('Z') ? value : `${value}Z`).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) }
export default function AddressProposalPreview({ disabled = false }: { disabled?: boolean }) {
  const [data, setData] = useState<Preview | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function load() {
    setBusy(true); setError(''); setData(null)
    try { setData(await axiosClient.get<Preview>('/knowledge-graph/quality/address-discovery/proposal-preview')) }
    catch { setError('Chưa tải được bản xem trước. Kiểm tra quyền quản lý và khởi động lại API nếu vừa cập nhật mã.') }
    finally { setBusy(false) }
  }
  return <div className="border-t border-border pt-3 space-y-3">
    <h4 className="font-semibold">Xem trước đề xuất địa chỉ</h4>
    <p className="text-text-secondary">Tổng hợp bản mới nhất của từng địa điểm. Chỉ đọc bằng chứng đã có, không tải nguồn mới hoặc tự ghi danh mục. Tên, tọa độ, cổng vào và giờ/giá cần quy trình riêng.</p>
    <button type="button" className="btn-secondary" disabled={disabled || busy} onClick={load}>{busy ? 'Đang đối chiếu…' : 'Tổng hợp đề xuất địa chỉ'}</button>
    {error && <p role="alert">{error}</p>}
    {data && <>
      <p role="status">{data.total} địa điểm · kiểm tra lúc {time(data.checkedAt)}. Đây là ảnh chụp lúc kiểm tra; bấm tổng hợp lại sau khi thay đổi dữ liệu.</p>
      {Object.entries(groups).map(([key, label]) => <details key={key} open={key === 'review'}>
        <summary className="cursor-pointer font-semibold">{label}: {data.counts[key] || 0}</summary>
        {data.items.filter(row => row.group === key).map(row => <article key={row.runId} className="border-t border-border py-3 space-y-2">
          <p className="font-semibold">{row.name} · #{row.catalogId}</p>
          <p>Đang có: {row.currentAddress || 'chưa có địa chỉ'} · số nhà: {row.currentHouseNumber || 'chưa có'} · đường: {row.currentStreet || 'chưa có'}</p>
          {row.proposed && <p>Đề xuất để đối chiếu: {row.proposed.address} · số nhà: {row.proposed.houseNumber || 'chưa xác định'} · đường: {row.proposed.street}</p>}
          <ul className="list-disc pl-5">{row.reasons.map(reason => <li key={reason}>{addressProposalReasons[reason] || 'Cần đối chiếu thêm trước khi sử dụng.'}</li>)}</ul>
          {row.sources.map((source, i) => <details key={`${source.url}-${i}`}>
            <summary className="cursor-pointer">{source.name} · {source.role === 'reported_address' ? source.address : `Tham khảo đường tiếp cận: ${source.street}`}</summary>
            {source.publishedOn && <p>Ngày xuất bản: {source.publishedOn} · chưa xác nhận hiện trạng.</p>}
            {source.identityScope === 'branch_candidate' && <p>Chi nhánh nguồn ghi · chưa liên kết với hồ sơ danh mục.</p>}
            <a className="underline" href={source.url} target="_blank" rel="noopener noreferrer">Mở nguồn đối chiếu</a>
            <p className="text-text-secondary">Tải lúc {time(source.fetchedAt)}; không phải ngày có hiệu lực. Chưa xác nhận địa chỉ liên hệ hoặc cổng vào.</p>
            <p className="break-all text-text-secondary">{source.locator} · Hash: {source.documentHash}</p>
          </details>)}
          <p className="text-xs text-text-secondary break-all">Biên bản nguồn: {row.runId}</p>
          {key === 'review' && <Link className="btn-secondary inline-flex" href={`/catalog?addressProposal=${encodeURIComponent(row.runId)}#catalog-edit-form`}>Nạp đề xuất vào biểu mẫu</Link>}
        </article>)}
      </details>)}
    </>}
  </div>
}
