'use client'

type Money = { lower: number; upper: number }
type Cost = { key: string; name: string; basis: string; unit: string; quantity: number; unitPrice: Money; amount: Money; assumption: string; spending?: string; sources?: string[] | null }
type Leg = { from: string; to: string; status: string; lowerKm?: number | null; upperKm?: number | null;
  lowerMinutes?: number | null; upperMinutes?: number | null; bufferMinutes: number; windowMinutes: number; reservedMinutes: number;
  spareMinutes?: number | null; roundingMinutes?: number; recoveryMinutes?: number; timing: string; cost?: Money | null; assumption: string; windowStart?: string | null; windowEnd?: string | null }
export type TripEstimate = { profileVersion: string; budgetScope?: string | null; calculatedAt: string; scheduleStatus: string; total: Money; budgetStatus: string;
  references?: { id: string; title: string; url: string; publisher: string; checkedOn: string; unit: string; scope: string; limitations: string; use: string }[];
  schedulingPolicy?: string | null; timePolicies?: { key: string; name: string; kind: string; explanation: string }[];
  removedVisits: number; shiftedVisits: number; needsAdjustment: boolean; missing: string[]; assumptions: string[]; tripCosts: Cost[];
  coreTotal?: Money | null; optionalTotal?: Money | null; withOptionalBudgetStatus?: string | null;
  days: { dayNumber: number; costs: Cost[]; legs: Leg[] }[] }
const vnd = (n: number) => n.toLocaleString('vi-VN') + 'đ'
export const moneyRange = (r: Money) => r.lower === r.upper ? vnd(r.lower) : `${vnd(r.lower)}–${vnd(r.upper)}`
const unit = (value: string) => ({ person: 'người', group: 'nhóm', vehicle_day: 'xe/ngày', room_night: 'phòng-đêm' }[value] || value)
export function ActivityEstimatePrice({ estimate, dayNumber, index, activityType }: { estimate: TripEstimate; dayNumber: number; index: number; activityType?: string }) {
  const cost = estimate.days.find(d => d.dayNumber === dayNumber)?.costs.find(c => c.key === `${dayNumber}:${index + 1}`)
  if (!cost) return activityType === 'visit' || activityType === 'meal' ? <p className="text-xs text-text-secondary mt-2">Chưa tính.</p> : null
  return <p className="text-xs text-text-secondary mt-2">{cost.spending === 'optional' ? 'Chi tiêu tùy chọn' : cost.basis === 'verified' ? 'Khoản có giá áp dụng' : 'Ước lượng'}: {moneyRange(cost.amount)} / cả nhóm</p>
}

export default function EstimatePanel({ estimate, saved = false, expanded = false }: { estimate?: TripEstimate | null; saved?: boolean; expanded?: boolean }) {
  if (!estimate) return null
  if (estimate.scheduleStatus === 'outdated') return <section className="rounded-lg border border-border p-4 text-sm" role="status">
    Lịch đã thay đổi sau khi tính dự trù. Khoảng tổng và thời gian cũ không còn phù hợp; hãy tạo lại lịch để tính lại.
  </section>
  const costs = (items: Cost[]) => <ul className="space-y-2">{items.map(c => <li key={c.key}>
    <p><strong>{c.name}:</strong> {moneyRange(c.amount)} / cả nhóm · {c.spending === 'optional' ? 'Chi tiêu tùy chọn' : c.basis === 'verified' ? 'Khoản có giá áp dụng' : 'Ước lượng'}</p>
    <p className="text-xs text-text-secondary">{c.quantity} {unit(c.unit)} × {moneyRange(c.unitPrice)} · {c.assumption}</p>
    {c.sources?.filter(url => url.startsWith('https://')).map(url => <a key={url} href={url} target="_blank" rel="noopener noreferrer" className="text-xs underline mr-3">Nguồn tham khảo giá</a>)}
  </li>)}</ul>
  return <section className="rounded-[8px] border border-border bg-surface p-4 space-y-3" aria-label="Ước lượng thời gian và chi phí">
    <p className="font-bold">{estimate.coreTotal ? 'Dự trù khoản cốt lõi đã tính' : 'Khoảng dự trù các khoản đã tính'}: {moneyRange(estimate.coreTotal || estimate.total)} / cả nhóm</p>
    {estimate.optionalTotal && <p className="text-sm">Chi tiêu tùy chọn: {moneyRange(estimate.optionalTotal)} · Tổng nếu tính cả tùy chọn: {moneyRange(estimate.total)} / cả nhóm.</p>}
    {estimate.budgetScope === 'excluding_accommodation' && <p className="text-sm text-text-secondary">Không bao gồm chi phí lưu trú.</p>}
    <p className="text-sm text-text-secondary">Chưa phải tổng giá toàn chuyến. {saved ? 'Bản dự trù tại thời điểm lưu AI.' : 'Tính từ tọa độ và tham số dự trù; xem nguồn hiệu chỉnh và giả định bên dưới. Không phải báo giá hoặc tuyến đã xác minh.'}</p>
    {estimate.budgetStatus === 'partial_over' && <p className="text-sm text-danger">Ngay đầu dưới của các khoản đã tính đã vượt ngân sách.</p>}
    {estimate.budgetStatus === 'partial_risk' && <p className="text-sm text-danger">Khoảng dự trù cắt qua ngân sách: có nguy cơ vượt, chưa gồm các khoản còn thiếu.</p>}
    {estimate.budgetStatus === 'partial_within' && <p className="text-sm">Các khoản đã tính nằm dưới ngân sách; chưa thể kết luận đủ ngân sách toàn chuyến.</p>}
    {['partial_risk', 'partial_over'].includes(estimate.withOptionalBudgetStatus || '') && estimate.budgetStatus === 'partial_within' && <p className="text-sm text-danger">Tính thêm chi tiêu tùy chọn có nguy cơ vượt ngân sách.</p>}
    {estimate.needsAdjustment && <p role="alert" className="text-sm text-danger">Khung giờ cố định chưa đủ cho thời gian di chuyển dự trù. Cần điều chỉnh trước khi lưu.</p>}
    {estimate.removedVisits > 0 && <p className="text-sm">Đã bỏ {estimate.removedVisits} điểm không vừa khoảng di chuyển dự trù; giữ nguyên các mốc cố định.</p>}
    {estimate.shiftedVisits > 0 && <p className="text-sm">Đã điều chỉnh giờ {estimate.shiftedVisits} điểm còn trong lịch để chừa đủ thời gian di chuyển dự trù.</p>}
    <details open={expanded || undefined} className="text-sm"><summary className="cursor-pointer font-semibold">Các khoản chưa tính và giả định</summary>
      <ul className="list-disc pl-5 mt-2 space-y-1">{[...estimate.missing, ...estimate.assumptions].map((s,i) => <li key={i}>{s}</li>)}</ul>
      <p className="text-xs text-text-secondary mt-2">Bộ tham số: {estimate.profileVersion} · tính lúc {new Date(estimate.calculatedAt).toLocaleString('vi-VN')}</p>
    </details>
    {!!estimate.timePolicies?.length && <details open={expanded || undefined} className="text-sm">
      <summary className="cursor-pointer font-semibold">Mốc cố định và giờ linh hoạt</summary>
      <ul className="space-y-2 mt-2">{estimate.timePolicies.filter(p => ['fixed', 'bounded', 'recovery'].includes(p.kind)).map(p => <li key={p.key}>
        <strong>{p.name}:</strong> {p.explanation}
      </li>)}</ul>
    </details>}
    {!!estimate.references?.length && <details open={expanded || undefined} className="text-sm">
      <summary className="cursor-pointer font-semibold">Nguồn hiệu chỉnh và giới hạn áp dụng</summary>
      <p className="text-xs text-text-secondary mt-2">Ngày đối chiếu không phải ngày hiệu lực. Nguồn chỉ tham khảo không được dùng như giá áp dụng.</p>
      <ul className="space-y-3 mt-2">{estimate.references.map(r => <li key={r.id}>
        <a href={r.url} target="_blank" rel="noopener noreferrer" className="underline">{r.title}</a>
        <p className="text-xs text-text-secondary">{r.publisher} · đối chiếu {r.checkedOn} · {r.use === 'calibration' ? 'Mốc hiệu chỉnh dự trù' : 'Chỉ tham khảo, chưa áp dụng'}</p>
        <p className="text-xs text-text-secondary">{r.scope} {r.limitations}</p>
      </li>)}</ul>
    </details>}
    {estimate.tripCosts.length > 0 && <details open={expanded || undefined} className="text-sm"><summary className="cursor-pointer font-semibold">Lưu trú</summary><div className="mt-2">{costs(estimate.tripCosts)}</div></details>}
    {estimate.days.map(day => <details open={expanded || undefined} key={day.dayNumber} className="border-t border-border pt-2 text-sm">
      <summary className="cursor-pointer font-semibold">Ngày {day.dayNumber} · Chi phí và phân bổ di chuyển</summary>
      <div className="mt-3 space-y-3">{costs(day.costs)}
        <p className="font-semibold">Di chuyển trong các khoảng thời gian hiện có</p>
        {day.legs.map((leg,i) => <div key={i} className="border-l-2 border-border pl-3 space-y-1">
          <p>{leg.from} → {leg.to}</p>
          {leg.status === 'estimated' ? <>
            <p>{leg.lowerKm}–{leg.upperKm} km quy đổi · chạy xe {leg.lowerMinutes}–{leg.upperMinutes} phút + dự phòng {leg.bufferMinutes} phút.{!!leg.roundingMinutes && <> Thêm {leg.roundingMinutes} phút đệm chuyển tiếp.</>}</p>
            <p className={leg.timing === 'insufficient' ? 'text-danger' : ''}>Khung {leg.windowStart && leg.windowEnd ? `${leg.windowStart}–${leg.windowEnd} · ` : ''}{leg.windowMinutes} phút: giữ riêng {leg.reservedMinutes} phút thủ tục/chuẩn bị;{!!leg.recoveryMinutes && <> thêm {leg.recoveryMinutes} phút nghỉ sau chặng dài;</>} còn {leg.spareMinutes} phút chưa phân bổ theo đầu trên dự trù. {leg.timing === 'insufficient' ? 'Chưa đủ thời gian.' : ''}</p>
            {leg.cost && <p>Chi phí chặng ước lượng: {moneyRange(leg.cost)} / cả nhóm.</p>}
          </> : <p>Thời gian và chi phí chặng này: Chưa tính.</p>}
          <p className="text-xs text-text-secondary">{leg.assumption}</p>
        </div>)}
      </div>
    </details>)}
  </section>
}
