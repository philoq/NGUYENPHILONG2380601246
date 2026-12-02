import Modal from '@/components/ui/Modal'
import type { PlaceCandidate } from './AiPlaceCandidatesPanel'

export type CandidatePreview = {
  previewId: string; beforeName: string; beforeAddress: string; beforeLatitude: number | null; beforeLongitude: number | null
  candidate: PlaceCandidate; canApply: boolean; issues: string[]; warnings: string[]; expiresAt: string
  scheduleChanges?: string[]
  beforeTotal: { lower: number; upper: number } | null; afterTotal: { lower: number; upper: number } | null
  legs: { from: string; to: string; lowerMinutes: number | null; upperMinutes: number | null; timing: string; cost: { lower: number; upper: number } | null }[]
}
const money = (range: CandidatePreview['beforeTotal']) => range ? `${range.lower.toLocaleString('vi-VN')}–${range.upper.toLocaleString('vi-VN')}đ` : 'Chưa đủ dữ liệu'
const coordinate = (lat: number | null, lon: number | null) => lat != null && lon != null ? `${lat}, ${lon}` : 'Chưa có đủ tọa độ'
export default function CandidateChangePreview({ preview, busy, onCancel, onApply }: {
  preview: CandidatePreview | null; busy: boolean; onCancel: () => void; onApply: () => void
}) {
  return <Modal open={!!preview} onClose={() => { if (!busy) onCancel() }} title="Xem trước thay địa điểm" size="lg">
    {preview && <div className="px-5 pb-5 max-h-[75vh] overflow-y-auto text-sm space-y-4">
      <p>Chưa đổi phương án hoặc lưu chuyến. Xác nhận bên dưới chỉ cập nhật bản nháp hiện tại.</p>
      <table className="w-full border-collapse text-left"><thead><tr><th className="p-2 border border-border">Đang có</th><th className="p-2 border border-border">Ứng viên đã đối chiếu lại</th></tr></thead>
        <tbody><tr><td className="p-2 border border-border align-top"><strong>{preview.beforeName}</strong><p>{preview.beforeAddress || 'Chưa có địa chỉ'}</p><p className="text-xs">{coordinate(preview.beforeLatitude, preview.beforeLongitude)}</p></td>
          <td className="p-2 border border-border align-top"><strong>{preview.candidate.name}</strong><p>{preview.candidate.address}</p><p className="text-xs">{coordinate(preview.candidate.latitude, preview.candidate.longitude)}</p></td></tr></tbody>
      </table>
      <p>{preview.candidate.provider === 'photon' ? 'Photon/OpenStreetMap · chưa duyệt vào danh mục.' : 'Danh mục nội bộ.'} Tọa độ đại diện chưa xác nhận cổng vào. Giờ, thời lượng và các địa điểm khác được giữ nguyên; ghi chú mô tả cũ của điểm này được thay để tránh gán nhầm thông tin.</p>
      <p>Dự trù cả nhóm trước: <strong>{money(preview.beforeTotal)}</strong> · sau: <strong>{money(preview.afterTotal)}</strong>. Không gồm lưu trú; chưa phải tổng giá toàn chuyến.</p>
      {preview.legs.length > 0 && <ul className="list-disc pl-5">{preview.legs.map((leg, i) => <li key={i}>{leg.from} → {leg.to}: {leg.lowerMinutes != null && leg.upperMinutes != null ? `${leg.lowerMinutes}–${leg.upperMinutes} phút` : 'Chưa xác định thời gian'} · {money(leg.cost)}</li>)}</ul>}
      {!!preview.scheduleChanges?.length && <div><strong>Khoảng di chuyển/chờ do hệ thống tính lại</strong><ul className="list-disc pl-5">{preview.scheduleChanges.map((change, i) => <li key={i}>{change}</li>)}</ul></div>}
      {preview.issues.length > 0 && <div role="alert" className="text-danger"><strong>Chưa thể áp dụng</strong><ul className="list-disc pl-5">{preview.issues.map((issue, i) => <li key={i}>{issue}</li>)}</ul></div>}
      <ul className="list-disc pl-5 text-text-secondary">{preview.warnings.map((warning, i) => <li key={i}>{warning}</li>)}</ul>
      <p className="text-xs text-text-secondary">Bản xem trước hết hạn lúc {new Date(preview.expiresAt).toLocaleString('vi-VN')}. Khi xác nhận, server tìm lại ứng viên; nếu nguồn hoặc lịch thay đổi sẽ yêu cầu xem trước lại.</p>
      <div className="flex gap-3"><button type="button" disabled={busy} onClick={onCancel} className="btn-outline">Hủy · giữ phương án cũ</button>
        <button type="button" disabled={busy || !preview.canApply} onClick={onApply} className="btn-primary">{busy ? 'Đang kiểm tra lại...' : 'Xác nhận áp dụng'}</button></div>
    </div>}
  </Modal>
}
