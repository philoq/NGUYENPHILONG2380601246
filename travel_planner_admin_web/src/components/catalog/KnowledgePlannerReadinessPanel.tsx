'use client'

import { useState, type FormEvent } from 'react'
import axiosClient from '@/lib/axiosClient'

export type PlannerReadinessRow = {
  catalogId: number
  name: string
  holdReason: string | null
  retrieved: boolean
  identityCaution: boolean
  modelEligible: boolean
  hours: string
  price: string
  access: string
}

type Report = {
  visitDate: string
  checkedAt: string
  knowledgeStatus: string
  catalogTotal: number
  retrievedCatalogIds: number[]
  rankingCatalogIds: number[]
  rows: PlannerReadinessRow[]
}

const holdLabels: Record<string, string> = {
  outside_scope: 'Ngoài cụm lập lịch',
  held_operation: 'Cảnh báo tình trạng hoạt động',
  ordinal_mismatch: 'Tên có số thứ tự khác yêu cầu',
  missing_coordinates: 'Thiếu tọa độ',
  outside_catalog_bounds: 'Tọa độ ngoài phạm vi Đà Lạt',
  duplicate_or_unbound_name: 'Trùng tên hoặc chưa ghép được ID',
}

function evidence(value: string, forHours = false) {
  if (value === 'valid') return 'Có bằng chứng phù hợp'
  if (value === 'invalid') return forHours ? 'Không phù hợp khung giờ mẫu' : 'Không phù hợp mẫu'
  return 'Chưa đủ dữ liệu'
}

export default function KnowledgePlannerReadinessPanel({ onRows }: { onRows?: (rows: PlannerReadinessRow[]) => void }) {
  const [date, setDate] = useState('')
  const [report, setReport] = useState<Report | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [filter, setFilter] = useState('all')

  async function load(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true)
    setError('')
    setReport(null)
    onRows?.([])
    try {
      const result = await axiosClient.get<Report>('/knowledge-graph/planner-readiness', { params: date ? { date } : undefined })
      setReport(result)
      onRows?.(result.rows)
    } catch {
      setError('Chưa tải được dữ liệu. Kiểm tra API và thử lại.')
    } finally {
      setBusy(false)
    }
  }

  const ready = report?.rows.filter(PlannerReadinessRow => !PlannerReadinessRow.holdReason) ?? []
  const held = report?.rows.filter(PlannerReadinessRow => PlannerReadinessRow.holdReason) ?? []
  const reasons = Array.from(new Set(held.map(PlannerReadinessRow => PlannerReadinessRow.holdReason!)))
    .map(reason => ({ reason, count: held.filter(PlannerReadinessRow => PlannerReadinessRow.holdReason === reason).length }))
    .sort((a, b) => b.count - a.count)
  const gaps = (PlannerReadinessRow: PlannerReadinessRow) => PlannerReadinessRow.hours !== 'valid' || PlannerReadinessRow.price !== 'valid' || PlannerReadinessRow.access !== 'valid'
  const visible = report?.rows.filter(PlannerReadinessRow => filter === 'all' ||
    (filter === 'held' ? !!PlannerReadinessRow.holdReason : !PlannerReadinessRow.holdReason && gaps(PlannerReadinessRow)))

  return <section className="card p-4 sm:p-6 space-y-4" aria-labelledby="planner-readiness-title">
    <h2 className="text-lg font-semibold" id="planner-readiness-title">Dữ liệu Đà Lạt cho bộ lập lịch</h2>
    <p className="text-sm text-text-secondary">Kiểm tra điểm tham quan và quán cà phê đã duyệt. Mẫu một ngày cho 2 khách đi taxi. Giờ mở cửa và lối vào được đối chiếu lúc 10:00, với lượt tham quan 60 phút.</p>
    <form onSubmit={load} className="flex flex-wrap items-end gap-3">
      <label className="text-sm">Ngày đi mẫu
        <input aria-label="Ngày đi mẫu" type="date" min="2000-01-01" max="2098-12-31" value={date}
          onChange={event => setDate(event.target.value)} className="input mt-1 block" />
      </label>
      <button className="btn-secondary" disabled={busy}>{busy ? 'Đang đối chiếu…' : 'Kiểm tra dữ liệu lập lịch'}</button>
      {!date && <span className="text-xs text-text-secondary pb-2">Mặc định là ngày mai</span>}
    </form>
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {report && <>
      <p className="text-sm text-text-secondary">Ngày mẫu {report.visitDate.split('-').reverse().join('/')} · kiểm tra lúc {new Date(report.checkedAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</p>
      {report.knowledgeStatus !== 'available' && <p role="status" className="text-sm">Kho tri thức chưa phản hồi đầy đủ. Số liệu hiện dựa vào danh mục và cần kiểm tra lại.</p>}
      <dl className="grid gap-2 text-sm sm:grid-cols-2">
        <div><dt className="inline">Đủ điều kiện xét vào lịch</dt><dd className="inline font-semibold"> · {ready.length}</dd></div>
        <div><dt className="inline">Bị giữ lại</dt><dd className="inline font-semibold"> · {held.length}</dd></div>
        <div><dt className="inline">Ứng viên truy xuất từ danh mục/KG</dt><dd className="inline font-semibold"> · {report.retrievedCatalogIds.length}</dd></div>
        <div><dt className="inline">Đủ điều kiện đưa vào nhóm xếp hạng Ollama</dt><dd className="inline font-semibold"> · {report.rankingCatalogIds.length}</dd></div>
      </dl>
      {report.catalogTotal > report.rows.length && <p className="text-sm">Bộ lập lịch giới hạn {report.rows.length}/{report.catalogTotal} mục danh mục.</p>}
      {!!reasons.length && <ul className="list-disc pl-5 text-sm">{reasons.map(({ reason, count }) =>
        <li key={reason}>{holdLabels[reason] ?? reason} · {count}</li>)}</ul>}
      <p className="text-sm">Trong {ready.length} điểm đủ điều kiện xét, {ready.filter(PlannerReadinessRow => PlannerReadinessRow.hours === 'unknown').length} chưa đủ dữ liệu giờ mở cửa, {ready.filter(PlannerReadinessRow => PlannerReadinessRow.price === 'unknown').length} chưa tính được giá áp dụng và {ready.filter(PlannerReadinessRow => PlannerReadinessRow.access === 'unknown').length} chưa xác minh được lối vào. Một điểm có thể thiếu nhiều mục.</p>
      <p className="text-xs text-text-secondary">Bộ lập lịch còn xét thời gian, di chuyển và tình trạng hoạt động khi chọn điểm vào lịch cụ thể.</p>
      <label className="text-sm">Lọc kết quả
        <select className="input ml-2" value={filter} onChange={event => setFilter(event.target.value)}>
          <option value="all">Tất cả</option>
          <option value="held">Điểm bị giữ lại</option>
          <option value="gaps">Điểm có thể xét nhưng cần đối chiếu</option>
        </select>
      </label>
      <div className="overflow-x-auto">
        <table className="w-full text-sm text-left">
          <thead><tr className="border-b border-border">{['Địa điểm', 'Điều kiện lập lịch', 'Giờ mở cửa', 'Giá áp dụng', 'Lối vào'].map(label => <th key={label} scope="col" className="p-2">{label}</th>)}</tr></thead>
          <tbody>{visible?.map(PlannerReadinessRow => <tr key={PlannerReadinessRow.catalogId} className="border-b border-border align-top">
            <th scope="PlannerReadinessRow" className="p-2 font-medium">{PlannerReadinessRow.name} <span className="text-text-secondary">#{PlannerReadinessRow.catalogId}</span></th>
            <td className="p-2">{PlannerReadinessRow.holdReason ? holdLabels[PlannerReadinessRow.holdReason] ?? PlannerReadinessRow.holdReason : 'Có thể xét'}
              {PlannerReadinessRow.identityCaution && <span className="block text-xs text-text-secondary">Cảnh báo danh tính · hạ ưu tiên</span>}
              {report.rankingCatalogIds.includes(PlannerReadinessRow.catalogId) && <span className="block text-xs text-text-secondary">Trong nhóm xếp hạng Ollama</span>}</td>
            <td className="p-2">{evidence(PlannerReadinessRow.hours, true)}</td>
            <td className="p-2">{evidence(PlannerReadinessRow.price)}</td>
            <td className="p-2">{evidence(PlannerReadinessRow.access)}</td>
          </tr>)}</tbody>
        </table>
        {visible?.length === 0 && <p className="text-sm p-2">Không có địa điểm phù hợp bộ lọc.</p>}
      </div>
    </>}
  </section>
}
