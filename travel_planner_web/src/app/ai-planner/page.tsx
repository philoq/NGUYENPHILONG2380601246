'use client'
import { useEffect, useRef, useState } from 'react'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import { Sparkles, MapPin, Calendar, Wallet, Tags, ArrowLeft, Save, Users } from 'lucide-react'
import AppLayout from '@/components/layout/AppLayout'
import CatalogPlacePicker from '@/components/trips/CatalogPlacePicker'
import AiPlaceCandidatesPanel from '@/components/trips/AiPlaceCandidatesPanel'
import type { PlaceCandidate } from '@/components/trips/AiPlaceCandidatesPanel'
import CandidateChangePreview, { type CandidatePreview } from '@/components/trips/CandidateChangePreview'
import { PlanningPlaces } from '@/components/trips/PlanningPlaces'
import { ActivityEstimatePrice } from '@/components/trips/EstimatePanel'
import { activityDescription } from '@/lib/activityNotes'
import { aiItineraryApi, getUserId } from '@/lib/api'
import ProvinceSelect from '@/components/trips/ProvinceSelect'
import { defaultPlannerForm, readPlannerDraft, writePlannerDraft, clearPlannerDraft, newSaveRequestId, type PlannerDraft } from '@/lib/plannerDraft'
import { assertPlanningSelections, catalogSelectionDetails, updatePlanningDestination } from '@/lib/plannerPlaceSelection'

const needsPlaceReview = (plan: any) => !!plan?.requiresPlaceReview || plan?.days?.some((day: any) =>
  plan.unscheduledSuggestions?.some((suggestion: any) => suggestion.dayNumber === day.dayNumber && suggestion.place.activityType === 'visit') &&
  !day.destinations.some((point: any) => point.activityType === 'visit'))

function ActivityNoteEditor({ note, disabled, onSave }: {
  note: string
  disabled: boolean
  onSave: (value: string) => void
}) {
  const [draft, setDraft] = useState<string | null>(null)
  if (draft === null) return <button type="button" disabled={disabled} className="mt-2 text-sm text-primary underline"
    onClick={() => setDraft(note)}>{note ? 'Sửa lưu ý' : 'Thêm lưu ý'}</button>

  return <div className="mt-2 space-y-2">
    <label className="block">
      Lưu ý
      <textarea className="input mt-1 min-h-[70px]" maxLength={500} value={draft} disabled={disabled}
        onChange={event => setDraft(event.target.value)} />
    </label>
    <div className="flex gap-2">
      <button type="button" className="btn-outline" onClick={() => setDraft(null)}>Hủy</button>
      <button type="button" className="btn-primary" disabled={disabled || !draft.trim()} onClick={() => {
        onSave(draft.trim().replace(/\s+/g, ' '))
        setDraft(null)
      }}>Lưu lưu ý</button>
    </div>
  </div>
}

export default function AiPlannerPage() {
  const router = useRouter()
  const [loading, setLoading] = useState(false)
  const [generationError, setGenerationError] = useState('')
  const [saving, setSaving] = useState(false)
  
  const [form, setForm] = useState(defaultPlannerForm)
  
  const [result, setResult] = useState<any>(null)
  const resultRef = useRef<any>(null)
  const [candidateBusy, setCandidateBusy] = useState(false)
  const [candidatePreview, setCandidatePreview] = useState<{ data: CandidatePreview; base: any } | null>(null)
  useEffect(() => { resultRef.current = result; setCandidatePreview(null) }, [result])
  const [saveRequestId, setSaveRequestId] = useState<string | null>(null)
  const [accountId, setAccountId] = useState(0)
  const [draftReady, setDraftReady] = useState(false)
  const [pendingDraft, setPendingDraft] = useState<PlannerDraft | null>(null)
  const [draftWarning, setDraftWarning] = useState('')
  const account = useRef(0)
  const completed = useRef(false)
  const savingNow = useRef(false)

  useEffect(() => {
    const readAccount = () => {
      const id = getUserId()
      account.current = id; setAccountId(id)
      setForm(defaultPlannerForm()); setResult(null); setSaveRequestId(null); setGenerationError('')
      completed.current = false
      try { setPendingDraft(readPlannerDraft(localStorage, id)) }
      catch { setDraftWarning('Trình duyệt không cho phép lưu nháp. Hãy giữ trang này cho đến khi lưu chuyến thành công.') }
      setDraftReady(true)
    }
    readAccount()
    const checkAccount = () => { if (getUserId() !== account.current) readAccount() }
    window.addEventListener('focus', checkAccount)
    return () => window.removeEventListener('focus', checkAccount)
  }, [])

  useEffect(() => {
    if (!draftReady || pendingDraft || completed.current || accountId <= 0 || getUserId() !== accountId) return
    if (!result && JSON.stringify(form) === JSON.stringify(defaultPlannerForm())) return
    try {
      if (!writePlannerDraft(localStorage, accountId, form, result, saveRequestId))
        setDraftWarning('Chưa lưu được nháp trên trình duyệt. Hãy giữ trang này cho đến khi lưu chuyến thành công.')
    } catch { setDraftWarning('Trình duyệt không cho phép lưu nháp. Hãy giữ trang này trong khi lưu chuyến.') }
  }, [draftReady, pendingDraft, accountId, form, result, saveRequestId])

  const restoreDraft = () => {
    if (!pendingDraft || getUserId() !== pendingDraft.userId) { window.location.reload(); return }
    setForm(pendingDraft.form); setResult(pendingDraft.result); setSaveRequestId(pendingDraft.saveRequestId)
    setPendingDraft(null)
  }
  const discardDraft = () => {
    try { clearPlannerDraft(localStorage, accountId) } catch {}
    setPendingDraft(null); setForm(defaultPlannerForm()); setResult(null); setSaveRequestId(null)
  }

  const handleGenerate = async () => {
    if (!draftReady || pendingDraft || loading || getUserId() !== account.current) return
    const requestOwner = account.current
    if (!form.provinceCode) {
      toast.error('Vui lòng chọn tỉnh/thành phố')
      return
    }
    if (!form.destination) {
      toast.error('Vui lòng nhập điểm đến')
      return
    }
    const input = updatePlanningDestination(form, form.destination)
    setForm(input)
    setGenerationError('')
    setLoading(true)
    try {
      const data = await aiItineraryApi.generate(
        input.destination,
        input.numberOfDays,
        input.numberOfPeople,
        input.budget ? Number(input.budget) : undefined,
        input.preferences,
        input.transport,
        input.pace, input.arrivalTime, input.departureTime, input.stayArea, input.accommodation,
        { ProvinceCode: input.provinceCode, StartDate: input.startDate, ArrivalPlace: input.arrivalPlace || undefined, DeparturePlace: input.departurePlace || undefined,
          ...catalogSelectionDetails(input),
          CheckInTime: input.numberOfDays > 1 ? input.checkInTime || undefined : undefined,
          CheckOutTime: input.numberOfDays > 1 ? input.checkOutTime || undefined : undefined,
          CanStoreLuggage: input.numberOfDays > 1 && input.luggage !== 'unknown' ? input.luggage === 'yes' : null }
      )
      assertPlanningSelections(input, data)
      if (getUserId() !== requestOwner || account.current !== requestOwner) return
      setSaveRequestId(newSaveRequestId())
      completed.current = false
      setResult(data)
      toast.success('Đã tạo xong lịch trình!')
    } catch (e: any) {
      if (getUserId() === requestOwner && account.current === requestOwner) setGenerationError(e.message || 'Chưa tạo được lịch trình hợp lệ.')
      toast.error(e.message || 'Có lỗi xảy ra')
    } finally {
      setLoading(false)
    }
  }

  const handleSave = async () => {
    if (!result || savingNow.current || candidateBusy || candidatePreview) return
    if (!result.planningInput?.provinceCode || result.planningInput.provinceCode !== form.provinceCode) {
      toast.error('Hãy chọn tỉnh/thành phố và tạo lại lịch trình trước khi lưu')
      return
    }
    const userId = getUserId()
    if (!userId || userId !== account.current) {
      toast.error('Vui lòng đăng nhập lại')
      return
    }
    savingNow.current = true
    setSaving(true)
    try {
      const requestId = saveRequestId || newSaveRequestId()
      setSaveRequestId(requestId)
      try { writePlannerDraft(localStorage, userId, form, result, requestId) } catch {}
      assertPlanningSelections(form, result)
      const data = await aiItineraryApi.save(userId, result, form.startDate, requestId)

      if (getUserId() !== userId || account.current !== userId) return
      completed.current = true
      try { clearPlannerDraft(localStorage, userId) } catch {}
      toast.success(data.replayed ? 'Chuyến đã được lưu trước đó. Đang mở lại chuyến.' : 'Đã lưu lịch trình!')
      router.push(`/trips/${data.itineraryId}`)
    } catch (e: any) {
      toast.error(`Chưa xác nhận lưu thành công. Bạn có thể thử lại với bản nháp đang giữ. ${e.message || ''}`)
    } finally {
      savingNow.current = false
      setSaving(false)
    }
  }

  const previewCandidate = async (dayNumber: number, index: number, candidate: PlaceCandidate) => {
    if (candidateBusy || savingNow.current || !resultRef.current) return
    const base = resultRef.current; const owner = getUserId()
    setCandidateBusy(true)
    try {
      const data = await aiItineraryApi.previewCandidate(base, dayNumber, index, candidate) as CandidatePreview
      if (getUserId() === owner && account.current === owner && resultRef.current === base) setCandidatePreview({ data, base })
    } catch (error: any) { toast.error(error.message || 'Chưa xem trước được thay đổi. Phương án cũ được giữ nguyên.') }
    finally { setCandidateBusy(false) }
  }
  const applyCandidate = async () => {
    if (candidateBusy || !candidatePreview || resultRef.current !== candidatePreview.base) return
    const pending = candidatePreview; const owner = getUserId()
    setCandidateBusy(true)
    try {
      const updated = await aiItineraryApi.applyCandidate(pending.data.previewId, pending.base)
      if (getUserId() !== owner || account.current !== owner || resultRef.current !== pending.base) return
      setResult(updated); setSaveRequestId(newSaveRequestId()); setCandidatePreview(null); completed.current = false
      toast.success('Đã cập nhật phương án. Chưa lưu thành chuyến đi.')
    } catch (error: any) { setCandidatePreview(null); toast.error(error.message || 'Chưa áp dụng được. Phương án cũ được giữ nguyên.') }
    finally { setCandidateBusy(false) }
  }

  return (
    <AppLayout>
      <div className="max-w-3xl mx-auto px-4 py-8">
        <button onClick={() => router.back()} className="flex items-center gap-2 text-text-secondary hover:text-text-primary mb-6">
          <ArrowLeft className="w-4 h-4" /> Quay lại
        </button>

        <div className="mb-8">
          <h1 className="text-3xl font-black flex items-center gap-2">
            <Sparkles className="w-8 h-8 text-primary-500" /> Tạo Lịch Trình AI
          </h1>
          <p className="text-text-secondary mt-2">Đà Lạt 1–3 ngày có danh mục địa điểm kèm nguồn và kiểm tra trùng điểm. Ở điểm đến khác, địa điểm AI chưa đối chiếu được sẽ giữ ở gợi ý ngoài lịch.</p>
        </div>

        {draftWarning && <p role="status" className="mb-4 rounded-lg border border-border p-3 text-sm">{draftWarning}</p>}
        {pendingDraft && <section className="card p-4 mb-4 space-y-3" aria-label="Bản nháp lịch trình">
          <p className="font-bold">Bạn có bản nháp chưa hoàn tất</p>
          <p className="text-sm text-text-secondary">{pendingDraft.form.destination || 'Chuyến đi chưa đặt điểm đến'} · {new Date(pendingDraft.savedAt).toLocaleString('vi-VN')}. Thông tin địa điểm và dự trù sẽ được kiểm tra lại khi lưu.</p>
          <div className="flex flex-wrap gap-3">
            <button type="button" className="btn-primary" onClick={restoreDraft}>Tiếp tục bản nháp</button>
            <button type="button" className="btn-outline" onClick={discardDraft}>Bỏ bản nháp</button>
          </div>
        </section>}
        {pendingDraft ? null : !result ? (
          <fieldset disabled={loading} className="card p-6 space-y-5 min-w-0">
            <div className="grid gap-4 sm:grid-cols-2">
              <ProvinceSelect id="planner-province" value={form.provinceCode} disabled={loading}
                onChange={provinceCode => setForm(previous => ({ ...previous, provinceCode }))} />
              <div>
                <label htmlFor="planner-destination" className="label flex items-center gap-2"><MapPin className="w-4 h-4"/> Điểm đến</label>
                <input id="planner-destination" className="input" placeholder="VD: Đà Lạt, Hội An" value={form.destination}
                  onChange={e => setForm(previous => ({ ...previous, destination: e.target.value }))}
                  onBlur={e => { const value = e.target.value; setForm(previous => updatePlanningDestination(previous, value)) }} />
              </div>
            </div>
            <div className="grid grid-cols-2 md:grid-cols-[minmax(0,1.2fr)_minmax(0,0.75fr)_minmax(0,0.75fr)_minmax(0,2fr)] gap-4">
              <div className="col-span-2 md:col-span-1 min-w-0">
                <label className="label flex items-center gap-2"><Calendar className="w-4 h-4"/> Ngày đi</label>
                <input type="date" className="input w-full min-w-0" value={form.startDate} onChange={e => setForm({...form, startDate: e.target.value})} />
              </div>
              <div className="min-w-0">
                <label className="label flex items-center gap-2"><Calendar className="w-4 h-4"/> Số ngày</label>
                <input type="number" min="1" max="14" className="input w-full min-w-0" value={form.numberOfDays} onChange={e => setForm({...form, numberOfDays: Number(e.target.value)})} />
              </div>
              <div className="min-w-0">
                <label className="label flex items-center gap-2"><Users className="w-4 h-4"/> Số người</label>
                <input type="number" min="1" className="input w-full min-w-0" value={form.numberOfPeople} onChange={e => setForm({...form, numberOfPeople: Number(e.target.value)})} />
              </div>
              <div className="col-span-2 md:col-span-1 min-w-0">
                <label className="label flex items-center gap-2"><Wallet className="w-4 h-4"/> Ngân sách</label>
                <input type="number" className="input w-full min-w-0" aria-describedby="planner-budget-note" placeholder="VD: 5000000" value={form.budget} onChange={e => setForm({...form, budget: e.target.value})} />
                <p id="planner-budget-note" className="text-xs text-text-secondary mt-1">Không bao gồm chi phí lưu trú.</p>
              </div>
            </div>

            <div>
              <label className="label flex items-center gap-2"><Tags className="w-4 h-4"/> Sở thích (tùy chọn)</label>
              <textarea className="input min-h-[60px]" placeholder="VD: Thích thiên nhiên, tránh nơi quá đông người, ăn chay..." value={form.preferences} onChange={e => setForm({...form, preferences: e.target.value})} />
            </div>

            <details className="rounded-lg border border-border">
              <summary className="cursor-pointer px-4 py-3 text-sm font-semibold">Tùy chọn thêm</summary>
              <div className="space-y-5 border-t border-border px-4 py-4">
                <fieldset className="space-y-3">
                  <legend className="font-semibold">Di chuyển đến–về</legend>
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <label className="label">Giờ đến điểm đến ngày đầu
                      <input type="time" className="input w-full mt-1" value={form.arrivalTime} onChange={e => setForm({ ...form, arrivalTime: e.target.value })} />
                    </label>
                    <label className="label">Giờ chuyến bay/xe khởi hành ngày cuối
                      <input type="time" className="input w-full mt-1" value={form.departureTime} onChange={e => setForm({ ...form, departureTime: e.target.value })} />
                    </label>
                    <CatalogPlacePicker label="Nơi đến" query={form.arrivalPlace} destination={form.destination} disabled={loading}
                      selected={form.arrivalSelection} onQuery={(value, place) => setForm({ ...form, arrivalPlace: value, arrivalSelection: place })} />
                    <CatalogPlacePicker label="Nơi khởi hành về" query={form.departurePlace} destination={form.destination} disabled={loading}
                      selected={form.departureSelection} onQuery={(value, place) => setForm({ ...form, departurePlace: value, departureSelection: place })} />
                  </div>
                  <p className="text-xs text-text-secondary">Giờ tại sân bay/bến xe, không phải giờ đến hoặc rời khách sạn. Tạm chừa 60 phút sau đến và 90 phút trước khởi hành; cần xác nhận đủ thời gian thực tế.</p>
                </fieldset>
                <fieldset className="space-y-3">
                  <legend className="font-semibold">Nơi lưu trú</legend>
                  <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                    <label className="label">Khu vực lưu trú (áp dụng Đà Lạt)
                      <select className="input w-full mt-1" value={form.stayArea} onChange={e => setForm({ ...form, stayArea: e.target.value })}>
                        <option value="center">Trung tâm</option><option value="south">Tuyền Lâm / phía nam</option><option value="east">Trại Mát / phía đông</option>
                      </select>
                    </label>
                    {form.numberOfDays > 1 && <>
                      <label className="label">Được nhận phòng từ (để trống nếu chưa biết)
                        <input type="time" className="input w-full mt-1" value={form.checkInTime} onChange={e => setForm({ ...form, checkInTime: e.target.value })} />
                      </label>
                      <label className="label">Phải trả phòng trước (để trống nếu chưa biết)
                        <input type="time" className="input w-full mt-1" value={form.checkOutTime} onChange={e => setForm({ ...form, checkOutTime: e.target.value })} />
                      </label>
                      <label className="label">Gửi hành lý trước/sau thời gian ở
                        <select className="input w-full mt-1" value={form.luggage} onChange={e => setForm({ ...form, luggage: e.target.value })}>
                          <option value="unknown">Chưa xác nhận</option><option value="yes">Đã xác nhận được gửi</option><option value="no">Không được gửi</option>
                        </select>
                      </label>
                    </>}
                    <CatalogPlacePicker label="Nơi lưu trú (tuỳ chọn)" query={form.accommodation} destination={form.destination} disabled={loading}
                      selected={form.accommodationSelection} onQuery={(value, place) => setForm({ ...form, accommodation: value, accommodationSelection: place })} />
                  </div>
                  <p className="text-xs text-text-secondary">Giờ phòng do bạn xác nhận với khách sạn. Chọn kết quả trong danh mục để giữ đúng cơ sở và tọa độ nếu có; nhập tên tự do chưa xác định được vị trí.</p>
                </fieldset>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                  <label className="label">Phương tiện dự kiến
                    <select className="input w-full mt-2" value={form.transport} onChange={e => setForm({ ...form, transport: e.target.value })}>
                      <option value="taxi">Taxi</option><option value="motorbike">Xe máy</option>
                    </select>
                  </label>
                  <label className="label">Nhịp độ
                    <select className="input w-full mt-2" value={form.pace} onChange={e => setForm({ ...form, pace: e.target.value })}>
                      <option value="balanced">Cân bằng</option><option value="relaxed">Thư thả</option>
                    </select>
                  </label>
                </div>
              </div>
            </details>

            {generationError && <p role="alert" className="text-sm text-danger">{generationError}</p>}
            <button onClick={handleGenerate} disabled={loading || !draftReady} className="btn-primary w-full h-12 text-base mt-4">
              {loading ? (
                <div className="flex items-center justify-center gap-2"><span className="w-5 h-5 rounded-full animate-spin"/> Đang suy nghĩ...</div>
              ) : (
                <div className="flex items-center justify-center gap-2"><Sparkles className="w-5 h-5"/> Tạo lịch trình</div>
              )}
            </button>
          </fieldset>
        ) : (
          <div className="space-y-6">
            <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-4">
              <h2 className="text-2xl font-bold">{result.title}</h2>
              <button onClick={handleSave} disabled={saving || candidateBusy || !!candidatePreview || needsPlaceReview(result) || result.days.some((day: any) => !day.destinations.length) || result.estimation?.needsAdjustment || result.placeValidation?.conflicts > 0} className="btn-primary flex items-center justify-center gap-2 whitespace-nowrap shrink-0">
                 {saving ? <span className="w-4 h-4 rounded-full animate-spin"/> : <Save className="w-4 h-4"/>} Lưu chuyến đi này
              </button>
            </div>
            
            <PlanningPlaces places={result.selectedPlaces} />
            {needsPlaceReview(result) && <p role="alert" className="border border-border rounded-lg p-4 text-sm text-danger">Chưa đủ địa điểm để hoàn tất lịch. Một số ngày chỉ còn ăn/nghỉ, hậu cần hoặc chưa có hoạt động sau khi tách các điểm chưa đối chiếu. Cần bổ sung danh mục và tạo lại trước khi lưu.</p>}
            {result.warnings?.filter((warning: string) => warning.includes('vượt ngân sách')).map((warning: string) =>
              <p key={warning} className="text-sm text-danger">{warning}</p>)}
            {result.placeValidation?.conflicts > 0 && <p role="alert" className="text-sm text-danger">Chưa thể lưu vì có địa điểm mâu thuẫn tỉnh/thành. Hãy tạo lại phương án.</p>}
            {result.estimation?.needsAdjustment && <p role="alert" className="text-sm text-danger">Khung giờ chưa đủ cho thời gian di chuyển dự trù. Hãy điều chỉnh trước khi lưu.</p>}
            {result.planSnapshot && <p className="text-xs text-text-secondary">Đã ghi nhận bản phương án lúc tạo. Khi lưu, hệ thống sẽ kiểm tra lại dữ liệu và giữ riêng kết quả hai thời điểm.</p>}
            <div className="space-y-6">
              {result.days.map((day: any) => (
                <div key={day.dayNumber} className="card p-5">
                  <h3 className="font-black text-lg mb-4 text-primary-700">Ngày {day.dayNumber}</h3>
                  {!day.destinations.length && <p role="alert" className="text-sm text-text-secondary">Chưa có hoạt động đủ điều kiện xếp lịch. Cần bổ sung địa điểm đã đối chiếu trước khi lưu; xem gợi ý ngoài lịch bên dưới.</p>}
                  {!result.estimation && day.transportNote && (
                    <div className="mb-4 rounded-lg border border-border px-3 py-2 text-sm">
                      <span className="font-semibold">Di chuyển: {day.transportEstimate == null ? 'Chưa có dữ liệu giá' : `${day.transportEstimate.toLocaleString('vi-VN')}đ`}</span>
                      <span className="block text-xs text-text-secondary">{day.transportNote}</span>
                    </div>
                  )}
                  <div className="space-y-4">
                    {day.destinations.map((dest: any, idx: number) => {
                      const isVisit = dest.activityType === 'visit' || !dest.activityType
                      const referenceHours = isVisit && dest.knowledgeCheck?.hours !== 'valid'
                        ? dest.knowledgeCheck?.referenceHints?.find((hint: { kind: string }) => hint.kind === 'hours')
                        : undefined
                      const description = dest.userNote || activityDescription({
                        summary: dest.activitySummary, notes: dest.notes, condition: dest.condition,
                        checkHours: isVisit && (dest.knowledgeCheck ? dest.knowledgeCheck.hours !== 'valid' : dest.openingHoursChecked === false),
                      })
                      return (
                      <div key={idx} className="flex gap-4 p-3 bg-surface rounded-lg">
                        <div className="w-12 shrink-0 text-sm font-bold text-text-secondary pt-1">{dest.expectedArrivalTime}</div>
                        <div className="min-w-0 flex-1">
                          <div className="flex flex-wrap items-baseline gap-x-2">
                            <p className="font-bold text-text-primary">{dest.locationName}</p>
                            {dest.durationMinutes != null && <span className="text-xs text-text-secondary">{dest.durationMinutes} phút</span>}
                          </div>
                          {result.estimation ? <ActivityEstimatePrice estimate={result.estimation} dayNumber={day.dayNumber} index={idx} /> : dest.costEstimation != null && (
                            <p className="text-xs font-semibold text-success-dark mt-2">{dest.costEstimation === 0 ? 'Dự trù: 0đ' : `Dự trù: ${dest.costEstimation.toLocaleString('vi-VN')}đ / cả nhóm`}</p>
                          )}
                          <details className="mt-2 text-sm text-text-secondary">
                            <summary className="cursor-pointer">Mô tả và nguồn</summary>
                            {description && <p className="mt-2 break-words">{description}</p>}
                            {referenceHours && <p className="mt-2">Giờ tham khảo · Chưa xác nhận ngày đi. {referenceHours.text}</p>}
                            <ActivityNoteEditor note={description} disabled={saving || candidateBusy || !!candidatePreview} onSave={userNote => {
                              setResult((plan: any) => ({ ...plan, days: plan.days.map((entry: any) =>
                                entry.dayNumber === day.dayNumber ? { ...entry, destinations: entry.destinations.map((item: any, index: number) =>
                                  index === idx ? { ...item, userNote } : item) } : entry) }))
                              setSaveRequestId(newSaveRequestId())
                            }} />
                            {dest.sourceUrl && <a href={dest.sourceUrl} target="_blank" rel="noopener noreferrer" className="block mt-1 text-primary-700 underline">Nguồn địa danh</a>}
                            {isVisit && (
                              <AiPlaceCandidatesPanel lookup={dest.placeCandidates} currentPlace={dest} disabled={saving || candidateBusy || !!candidatePreview} onPreview={candidate => previewCandidate(day.dayNumber, idx, candidate)} />
                            )}
                          </details>
                        </div>
                      </div>
                      )
                    })}
                  </div>
                </div>
              ))}
            </div>

            {!!result.unscheduledSuggestions?.length && <section className="card p-5 space-y-4" aria-label="Gợi ý ngoài lịch">
              <h3 className="font-bold text-lg">Gợi ý ngoài lịch · chưa được xếp lịch</h3>
              <p className="text-sm text-text-secondary">Các điểm dưới đây chưa đủ bằng chứng để tự đưa vào lịch chính. Chưa tính giờ, chi phí hoặc di chuyển; không có nghĩa địa điểm không tồn tại. Cần đối chiếu và bổ sung danh mục trước khi tạo lại.</p>
              {result.unscheduledSuggestions.map((suggestion: any, i: number) => <div key={i} className="border border-border rounded-lg p-3 text-sm">
                <p className="font-semibold">Ngày {suggestion.dayNumber} · {suggestion.place.locationName}</p>
                <p>{suggestion.place.address || 'Chưa có địa chỉ'}</p><p className="text-text-secondary">{suggestion.reason}</p>
                <AiPlaceCandidatesPanel lookup={suggestion.place.placeCandidates} />
              </div>)}
            </section>}

            {result.googlePlaceReferences?.length > 0 && <div className="card p-4 space-y-2">
              <p className="font-semibold">Địa điểm bạn đã chọn · <span translate="no">Google Maps</span></p>
              {result.googlePlaceReferences.map((reference: { role: string; url: string }) => <a key={reference.role} className="block underline" href={reference.url} target="_blank" rel="noopener noreferrer">{reference.role}</a>)}
              <p className="text-xs text-text-secondary">Các chặng đến/về những điểm này đang dùng dự phòng, chưa được tính tuyến tự động.</p>
            </div>}
            <div className="pt-4 flex justify-between">
              <button disabled={saving || candidateBusy} onClick={() => { setResult(null); setSaveRequestId(null) }} className="btn-outline">Làm lại</button>
            </div>
          </div>
        )}
      </div>
      <CandidateChangePreview preview={candidatePreview?.data ?? null} busy={candidateBusy} onCancel={() => setCandidatePreview(null)} onApply={applyCandidate} />
    </AppLayout>
  )
}
