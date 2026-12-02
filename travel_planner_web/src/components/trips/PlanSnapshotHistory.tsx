'use client'
import { useRef, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import { getUserId } from '@/lib/api'
import { clearPlannerDraft, newSaveRequestId, plannerFormForResult, writePlannerDraft } from '@/lib/plannerDraft'

type Entry = { id: string; stage: string; capturedAt: string; version: string; timelineStatus: string; candidateCount: number; days?: number;
  candidateDecisions?: { catalogId: number; currentName?: string | null; decision?: string | null; modelRank?: number | null; candidateRank?: number | null;
    schedulerSteps?: { dayNumber: number; stage: string; code: string; reason: string }[] }[];
  model?: { provider: string; model?: string | null; outcome: string } | null }
type Proposal = { title: string; planningInput: { startDate: string }; days: { dayNumber: number; destinations: {
  locationName: string; expectedArrivalTime: string; durationMinutes?: number | null }[] }[]; warnings: string[];
  estimation?: { total: { lower: number; upper: number } } | null }
const decisionLabels: Record<string,string> = {scheduled:'Có trong lịch',dropped_timing:'Bỏ vì không đủ thời gian di chuyển dự trù',dropped_verification:'Bỏ sau kiểm tra KG',held_operation:'Giữ lại vì cảnh báo hoạt động',held_identity:'Giữ lại vì mâu thuẫn danh tính',identity_caution:'Có cảnh báo danh tính; hạ ưu tiên',outside_scope:'Ngoài cụm hỗ trợ',missing_coordinates:'Thiếu tọa độ',not_selected:'Không chọn; chưa ghi lý do cụ thể',not_considered_capacity:'Chưa xét vì đã đủ số điểm trong ngày',window_insufficient:'Không vừa khung giờ đã xét',short_day_area:'Khác khu vực lưu trú trong ngày ngắn',short_day_duration:'Thời lượng vượt giới hạn ngày ngắn',after_checkin_area:'Khác khu vực lưu trú sau nhận phòng',coffee_limit:'Đã đủ điểm cà phê',ordinal_mismatch:'Khác số thứ tự địa điểm yêu cầu',no_available_window:'Không có khung tham quan trống'}
function decisionLabel(candidate: NonNullable<Entry['candidateDecisions']>[number], days?: number): string {
  const fallback=decisionLabels[candidate.decision || ''] || 'Chưa ghi quyết định'
  const temporal=new Set(['short_day_area','short_day_duration','after_checkin_area','window_insufficient','no_available_window'])
  if (!temporal.has(candidate.decision || '') || !Number.isInteger(days) || !days || days < 1 || days > 30) return fallback
  const steps=(candidate.schedulerSteps || []).filter(s=>['filter','selection','capacity'].includes(s.stage) &&
    !['already_selected','fits_window','selected_initially'].includes(s.code))
  if (!Array.from({length:days},(_,i)=>i+1).every(day=>steps.some(s=>s.dayNumber===day))) return fallback
  if (new Set(steps.map(s=>s.code)).size < 2) return fallback
  return steps.every(s=>temporal.has(s.code))
    ? 'Không xếp được trong các khung giờ đã xét của chuyến'
    : 'Không được chọn · lý do khác nhau theo ngày'
}
export default function PlanSnapshotHistory({ itineraryId }: { itineraryId: number }) {
  const [rows, setRows] = useState<Entry[] | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState('')
  const [proposal, setProposal] = useState<Proposal | null>(null)
  const [draftWarning, setDraftWarning] = useState('')
  const saveId = useRef<string | null>(null)
  const proposalOwner = useRef(0)
  const busySaving = useRef(false)
  const propose = async () => {
    const userId = getUserId()
    if (!userId) { setError('Vui lòng đăng nhập để tạo phương án.'); return }
    setLoading(true); setError(''); setProposal(null)
    try {
      const input = await axiosClient.get(`/itineraries/${itineraryId}/plan-snapshots/replan-input`)
      const generated = await axiosClient.post<Proposal>('/AiItinerary/generate', input)
      if (getUserId() !== userId) return
      proposalOwner.current = userId
      saveId.current = newSaveRequestId()
      try {
        if (!writePlannerDraft(localStorage, userId, plannerFormForResult(generated), generated, saveId.current))
          setDraftWarning('Chưa lưu được nháp trên trình duyệt. Hãy giữ trang này cho đến khi lưu chuyến thành công.')
      } catch { setDraftWarning('Trình duyệt không cho phép lưu nháp. Hãy giữ trang này khi lưu chuyến.') }
      setProposal(generated)
    } catch (e) { setError((e as Error).message || 'Chưa tạo được phương án mới.') }
    finally { setLoading(false) }
  }
  const saveProposal = async () => {
    if (!proposal || busySaving.current) return
    const userId = getUserId()
    if (!userId || userId !== proposalOwner.current) {
      setProposal(null); setError('Tài khoản đã thay đổi. Hãy tạo lại phương án với tài khoản đang đăng nhập.'); return
    }
    busySaving.current = true
    const requestId = saveId.current || newSaveRequestId()
    saveId.current = requestId
    try {
      if (!writePlannerDraft(localStorage, userId, plannerFormForResult(proposal), proposal, requestId))
        setDraftWarning('Chưa lưu được nháp trên trình duyệt. Hãy giữ trang này cho đến khi lưu chuyến thành công.')
    } catch { setDraftWarning('Trình duyệt không cho phép lưu nháp. Hãy giữ trang này khi lưu chuyến.') }
    setLoading(true); setError('')
    try {
      const saved = await axiosClient.post<{ itineraryId: number }>('/AiItinerary/save', { generatedData: proposal, startDate: proposal.planningInput.startDate, saveRequestId: requestId }, { timeout: 60_000 })
      if (getUserId() !== userId) return
      try { clearPlannerDraft(localStorage, userId) } catch {}
      window.location.assign(`/trips/${saved.itineraryId}`)
    } catch (e) { setError(`Chưa xác nhận lưu thành công. Bạn có thể thử lại với cùng phương án; bản nháp và mã lưu được giữ. ${(e as Error).message || ''}`) }
    finally { busySaving.current = false; setLoading(false) }
  }
  const load = async () => {
    setLoading(true); setError('')
    try { setRows(await axiosClient.get<Entry[]>(`/itineraries/${itineraryId}/plan-snapshots`)) }
    catch { setRows(null); setError('Không đọc được lịch sử phương án. Bạn cần là chủ chuyến hoặc thành viên đã tham gia.') }
    finally { setLoading(false) }
  }
  return <section className="rounded-[8px] border border-border bg-surface p-4 text-sm">
    <div className="flex items-center justify-between gap-3">
      <strong>Lịch sử phương án</strong>
      <button type="button" onClick={load} disabled={loading} className="text-primary hover:underline disabled:opacity-50">
        {loading ? 'Đang đọc…' : rows === null ? 'Xem lịch sử' : 'Kiểm tra lại'}
      </button>
    </div>
    {error && <p role="status" className="mt-2 text-text-secondary">{error}</p>}
    {draftWarning && <p role="status" className="mt-2 text-text-secondary">{draftWarning}</p>}
    {rows && <>
      <p className="mt-2 text-text-secondary">Các bản lúc tạo và lúc lưu được giữ riêng. Đây là lịch sử phương án, không xác nhận dữ liệu nguồn còn hiện hành.</p>
      {rows.length === 0 && <p className="mt-2">Chuyến này chưa có lịch sử phương án theo cơ chế mới. Lịch cũ được giữ nguyên.</p>}
      <ol className="mt-3 space-y-3">{rows.map(row => <li key={row.id}>
        <strong>{row.stage === 'generation' ? 'Lúc tạo phương án' : row.stage === 'save_only' ? 'Lúc lưu · không có biên nhận lúc tạo' : 'Kiểm tra lại khi lưu'}</strong>
        <p className="text-xs text-text-secondary">{new Date(row.capturedAt).toLocaleString('vi-VN')} · {row.candidateCount} ứng viên</p>
        {row.model && <p className="text-xs text-text-secondary">{row.model.outcome === 'accepted' ? `Đã dùng xếp hạng ${row.model.provider} (${row.model.model || 'chưa rõ mô hình'}).` : 'Sử dụng thứ tự theo quy tắc; chưa có kết quả mô hình hợp lệ.'}</p>}
        {row.timelineStatus === 'changed' && <p role="status" className="text-xs mt-1">Các mốc giờ hiện tại khác bản này; bản lịch sử được giữ nguyên.</p>}
        {!!row.candidateDecisions?.some(c=>c.decision) && <details className="mt-2 text-xs text-text-secondary">
          <summary className="cursor-pointer">Quyết định và thứ hạng đã ghi ({row.candidateDecisions.length})</summary>
          <p className="mt-1">Tên hiện tại trong danh mục công khai chỉ dùng để đối chiếu ID; quyết định lịch sử được giữ nguyên.</p>
          <ul className="mt-2 space-y-1">{row.candidateDecisions.map(c=><li key={c.catalogId}>{c.currentName ? `${c.currentName} · #${c.catalogId}` : `Danh mục #${c.catalogId}`} · {decisionLabel(c, row.days)}{c.modelRank != null ? ` · Ollama #${c.modelRank}` : ''}{!!c.schedulerSteps?.length && <details className="mt-1"><summary className="cursor-pointer">Chuỗi xét và kiểm tra</summary><ol className="list-decimal pl-5 space-y-1">{c.schedulerSteps.map((step,index)=><li key={index}>Ngày {step.dayNumber}: {step.reason}</li>)}</ol></details>}</li>)}</ul>
        </details>}
      </li>)}</ol>
      {rows.length > 0 && <button type="button" onClick={propose} disabled={loading} className="mt-3 text-primary hover:underline disabled:opacity-50">Đề xuất phương án khác</button>}
    </>}
    {proposal && <div className="mt-4 border-t border-border pt-4">
      <strong>{proposal.title} · phương án mới</strong>
      <p className="mt-1 text-xs text-text-secondary">Dùng lại đầu vào của bản đã lưu và kiểm tra với dữ liệu hiện tại. Kết quả có thể giống lịch cũ; không bảo đảm nguồn còn đầy đủ. Chuyến hiện tại được giữ nguyên.</p>
      {proposal.estimation && <p className="mt-2">Dự trù cả nhóm: {proposal.estimation.total.lower.toLocaleString('vi-VN')}–{proposal.estimation.total.upper.toLocaleString('vi-VN')}đ. Không gồm lưu trú và các khoản còn thiếu.</p>}
      <details className="mt-2 text-xs text-text-secondary"><summary className="cursor-pointer">Giả định và lưu ý của phương án mới</summary><ul className="list-disc pl-5">{proposal.warnings.map((w, i) => <li key={i}>{w}</li>)}</ul></details>
      <div className="mt-3 max-h-80 overflow-y-auto space-y-3">{proposal.days.map(day => <div key={day.dayNumber}>
        <strong>Ngày {day.dayNumber}</strong>
        <ol className="text-xs text-text-secondary space-y-1">{day.destinations.map((a, i) => <li key={i}>{a.expectedArrivalTime} · {a.locationName}{a.durationMinutes ? ` · ${a.durationMinutes} phút` : ''}</li>)}</ol>
      </div>)}</div>
      <button type="button" onClick={saveProposal} disabled={loading} className="mt-3 text-primary hover:underline disabled:opacity-50">Lưu thành chuyến mới</button>
    </div>}
  </section>
}
