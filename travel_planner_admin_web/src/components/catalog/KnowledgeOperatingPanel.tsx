'use client'

import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Field = { assertionId: string; field: string; state: string }
type Proposal = { versionId: string; revision: string; blockers: string[]; fields: Field[]; draft: {
  entityId: string; sourceUrl: string; locator: string; sourceCheckedAt: string; note: string; serviceScope: string;
  validFrom: string | null; validTo: string | null;
  hours: { pattern: string; timezone: string; tier: string; noSeparateLastAdmission: boolean; windows: { weekday: number | null; startMinute: number; endMinute: number; lastAdmissionMinute: number | null }[] } | null;
  admission: { visitorAccess: string; conditions: string | null } | null; operationalStatus: string | null;
  reportedHours: { startMinute: number; endMinute: number; scopeNote: string } | null;
  referenceFacts?: {kind:string;text:string;sourceUrl?:string|null}[];
  statusObservedAt: string | null;
  exceptions: { localDate: string; kind: string; priority: number; noSeparateLastAdmission: boolean; windows: { startMinute: number; endMinute: number; lastAdmissionMinute: number | null }[] }[] | null;
} }
type Check = { result: { status: string; hoursStatus: string; admissionStatus: string; operationStatus: string;
  reasons: string[]; openingWindows: { start: string; end: string; lastAdmission: string | null }[] };
  references: { evidenceId: string; referenceUrl: string | null }[]; notice: string }
const fieldNames: Record<string, string> = { HAS_OPENING_SCHEDULE: 'Giờ tham quan', HAS_SCHEDULE_EXCEPTION: 'Ngoại lệ theo ngày', HAS_ADMISSION_POLICY: 'Quyền tham quan', HAS_OPERATIONAL_STATUS: 'Tình trạng hoạt động' }
const stateNames: Record<string, string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt theo nguồn', rejected: 'Đã từ chối', superseded: 'Phiên bản cũ' }
const statusNames: Record<string, string> = { valid: 'Phù hợp theo dữ liệu đã kiểm tra', invalid: 'Không phù hợp', unknown: 'Chưa đủ dữ liệu' }
const patterns: Record<string, string> = { unknown: 'Chưa xác định lịch tuần', weekly: 'Lịch theo thứ', always_open: 'Mở liên tục 24/7 có nguồn', closed: 'Đóng cửa theo nguồn' }
const accessNames: Record<string, string> = { unknown: 'Chưa xác nhận', allowed: 'Được tham quan', restricted: 'Có điều kiện', not_allowed: 'Không đón khách tham quan' }
const operationNames: Record<string, string> = { unknown: 'Chưa xác định', operating: 'Đang hoạt động', temporarily_closed: 'Đóng cửa tạm', permanently_closed: 'Đóng cửa vĩnh viễn' }
const reasons: Record<string, string> = {
  hours_unknown: 'Chưa có giờ tham quan đủ điều kiện.', calendar_conflict_or_unknown: 'Lịch giờ thiếu phạm vi áp dụng, bằng chứng hoặc có mâu thuẫn.',
  exception_conflict_or_unknown: 'Ngoại lệ ngày chưa được xác minh hoặc mâu thuẫn.', timezone_conflict: 'Các nguồn không thống nhất múi giờ.',
  dst_boundary_unresolved: 'Chưa phân giải được ngày đổi giờ mùa hè.', dst_time_unresolved: 'Khung giờ trùng hoặc bị bỏ qua khi đổi giờ mùa hè.',
  admission_unknown: 'Chưa xác nhận quyền vào tham quan.', admission_evidence_unknown: 'Bằng chứng quyền tham quan chưa đủ hoặc đã hết hạn.',
  admission_conflict: 'Nguồn về quyền tham quan mâu thuẫn.', admission_conditions_unresolved: 'Cần xác nhận điều kiện tiếp đón khách.',
  visitors_not_allowed: 'Nguồn xác nhận không tiếp đón khách tham quan trong phạm vi này.', operation_unknown: 'Chưa xác nhận tình trạng hoạt động.',
  operation_evidence_unknown: 'Bằng chứng tình trạng hoạt động chưa đủ hoặc đã hết hạn.', operation_conflict: 'Các nguồn về hoạt động mâu thuẫn.',
  venue_closed: 'Có thông tin đóng cửa đang áp dụng.', after_last_admission: 'Giờ đến sau hạn nhận khách cuối.',
  validity_unknown: 'Nguồn chưa xác định thời gian hiệu lực.', outside_validity: 'Thông tin không có hiệu lực cho khoảng được kiểm tra.',
  source_use_not_allowed: 'Quyền sử dụng nguồn chưa đủ hoặc đã hết hạn.', stale_or_future_check: 'Nguồn cần được đối chiếu lại.',
  insufficient_evidence: 'Bằng chứng còn thiếu.', operational_review_required: 'Thông tin đang chờ duyệt.', control_only: 'Thông tin chưa được công bố.',
  source_conflict: 'Có bằng chứng phản bác.', not_sourced_fact: 'Thông tin đang là giả định.', coverage_unknown: 'Chưa đủ dữ liệu cho toàn bộ khoảng tham quan.',
  last_admission_unknown: 'Chưa xác nhận hạn nhận khách cuối hoặc việc không áp dụng hạn riêng.',
  visit_outside_opening_window: 'Thời lượng tham quan và rời điểm không nằm trọn trong khoảng mở cửa.', entity_inactive: 'Hồ sơ địa điểm đã ngừng sử dụng.',
}
const minute = (s: string) => Number(s.split(':')[0]) * 60 + Number(s.split(':')[1])
const clock = (n: number) => `${String(Math.floor((n % 1440) / 60)).padStart(2, '0')}:${String(n % 60).padStart(2, '0')}${n >= 1440 ? ' (+1 ngày)' : ''}`
const inVietnam = (s: string) => new Date(s).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })
const vnInputNow = () => new Date(Date.now() + 7 * 3600000).toISOString().slice(0, 16)

export default function KnowledgeOperatingPanel({ entityId }: { entityId: string }) {
  const [rows, setRows] = useState<Proposal[]>([])
  const [selected, setSelected] = useState<Record<string, boolean>>({})
  const [reviewNotes, setReviewNotes] = useState<Record<string, string>>({})
  const [busy, setBusy] = useState(false), [error, setError] = useState(''), [message, setMessage] = useState('')
  const [source, setSource] = useState(''), [note, setNote] = useState(''), [checkedAt, setCheckedAt] = useState(vnInputNow)
  const [pattern, setPattern] = useState('unknown'), [days, setDays] = useState<number[]>([])
  const [opening, setOpening] = useState('08:00'), [closing, setClosing] = useState('17:00'), [lastEntry, setLastEntry] = useState('')
  const [validFrom, setValidFrom] = useState(''), [validTo, setValidTo] = useState(''), [tier, setTier] = useState('weekly')
  const [visitorAccess, setVisitorAccess] = useState('unknown'), [conditions, setConditions] = useState('')
  const [operationalStatus, setOperationalStatus] = useState('')
  const [statusObservedAt, setStatusObservedAt] = useState(''), [noSeparateLastAdmission, setNoSeparateLastAdmission] = useState(false)
  const [exceptionNoCutoff, setExceptionNoCutoff] = useState(false)
  const [exceptionDate, setExceptionDate] = useState(''), [exceptionKind, setExceptionKind] = useState('closed')
  const [exceptionOpen, setExceptionOpen] = useState('08:00'), [exceptionClose, setExceptionClose] = useState('12:00')
  const [arrival, setArrival] = useState(vnInputNow), [duration, setDuration] = useState(60), [buffer, setBuffer] = useState(0)
  const [check, setCheck] = useState<Check | null>(null)
  async function load() { setRows(await axiosClient.get<Proposal[]>('/knowledge-graph/operating/proposals', { params: { entityId } })) }
  useEffect(() => {
    let active = true
    axiosClient.get<Proposal[]>('/knowledge-graph/operating/proposals', { params: { entityId } }).then(data => { if (active) setRows(data) })
      .catch((e: Error) => { if (active) setError(e.message) })
    return () => { active = false }
  }, [entityId])
  async function task(work: () => Promise<void>) {
    setBusy(true); setError(''); setMessage('')
    try { await work() } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  function windowFor(day: number | null, start: string, finish: string, last = '') {
    const a = minute(start), b = minute(finish), end = b <= a ? b + 1440 : b
    const latest = last ? minute(last) : null
    return { weekday: day, startMinute: a, endMinute: end, lastAdmissionMinute: latest !== null && latest < a && end > 1440 ? latest + 1440 : latest }
  }
  return <section className="space-y-4 rounded-xl border border-border p-4">
    <div><h3 className="font-semibold">Giờ và quyền tham quan</h3>
      <p className="text-sm text-text-secondary mt-1">Duyệt riêng từng trường theo nguồn. Thiếu ngày hiệu lực hoặc chưa xác nhận nhận khách sẽ được ghi rõ khi kiểm tra.</p></div>
    {error && <p role="alert" className="text-danger text-sm">{error}</p>}
    {message && <p role="status" className="text-primary-600 text-sm">{message}</p>}
    <details><summary className="cursor-pointer font-medium">Bổ sung thông tin từ nguồn đã đối chiếu</summary>
      <form className="mt-3 space-y-3" onSubmit={e => { e.preventDefault(); task(async () => {
        if (pattern === 'weekly' && days.length === 0) throw new Error('Chọn những thứ được nguồn xác nhận mở cửa.')
        await axiosClient.post('/knowledge-graph/operating/proposals', {
          entityId, sourceUrl: source, locator: 'Giờ và quyền tham quan', sourceCheckedAt: `${checkedAt}:00+07:00`, note,
          serviceScope: 'visiting', validFrom: validFrom ? `${validFrom}:00+07:00` : null, validTo: validTo ? `${validTo}:00+07:00` : null,
          hours: { pattern, timezone: 'Asia/Ho_Chi_Minh', tier, noSeparateLastAdmission, windows: pattern === 'weekly' ? days.map(d => windowFor(d, opening, closing, lastEntry)) : [] },
          admission: { visitorAccess, conditions: conditions || null },
          operationalStatus: operationalStatus || null,
          statusObservedAt: operationalStatus && statusObservedAt ? `${statusObservedAt}:00+07:00` : null,
          exceptions: exceptionDate ? [{ localDate: exceptionDate, kind: exceptionKind, priority: 100, noSeparateLastAdmission: exceptionNoCutoff,
            windows: exceptionKind === 'custom' ? [windowFor(null, exceptionOpen, exceptionClose)] : [] }] : [],
        }); await load(); setMessage('Đã lưu đề xuất. Chọn các trường và ghi lý do duyệt ở bên dưới.')
      }) }}>
        <label className="block text-sm">Trang nguồn HTTPS<input required type="url" className="input w-full mt-1" value={source} maxLength={1000} onChange={e => setSource(e.target.value)} /></label>
        <label className="block text-sm">Đã đối chiếu lúc (giờ Việt Nam)<input required type="datetime-local" className="input block mt-1" value={checkedAt} onChange={e => setCheckedAt(e.target.value)} /></label>
        <label className="block text-sm">Nội dung đối chiếu và giới hạn xác minh<textarea required className="input w-full mt-1" rows={3} maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
        <div className="flex flex-wrap gap-3">
          <label className="text-sm">Loại lịch<select className="input block mt-1" value={pattern} onChange={e => setPattern(e.target.value)}>{Object.entries(patterns).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
          <label className="text-sm">Phạm vi lịch<select className="input block mt-1" value={tier} onChange={e => setTier(e.target.value)}><option value="weekly">Lịch tuần thông thường</option><option value="date_range">Lịch áp dụng trong khoảng ngày</option></select></label>
        </div>
        {pattern === 'weekly' && <fieldset className="space-y-2"><legend className="text-sm">Các thứ được nguồn xác nhận (bỏ chọn là không mở trong lịch tuần này)</legend>
          <div className="flex flex-wrap gap-3">{[1, 2, 3, 4, 5, 6, 0].map(d => <label key={d} className="text-sm"><input type="checkbox" checked={days.includes(d)} onChange={e => setDays(e.target.checked ? [...days, d] : days.filter(x => x !== d))} /> {d === 0 ? 'Chủ nhật' : `Thứ ${d + 1}`}</label>)}</div>
          <div className="flex flex-wrap gap-3"><label className="text-sm">Mở cửa<input required type="time" className="input block mt-1" value={opening} onChange={e => setOpening(e.target.value)} /></label>
            <label className="text-sm">Đóng cửa<input required type="time" className="input block mt-1" value={closing} onChange={e => setClosing(e.target.value)} /></label>
            <label className="text-sm">Nhận khách cuối (nếu có)<input type="time" className="input block mt-1" value={lastEntry} onChange={e => { setLastEntry(e.target.value); if (e.target.value) setNoSeparateLastAdmission(false) }} /></label></div>
          <p className="text-xs text-text-secondary">Giờ đóng không muộn hơn giờ mở được hiểu là ngày hôm sau. Chỉ đánh dấu đủ tuần khi nguồn xác nhận lịch của cả tuần.</p>
        </fieldset>}
        <label className="flex items-start gap-2 text-sm"><input type="checkbox" checked={noSeparateLastAdmission} disabled={!!lastEntry && pattern === 'weekly'} onChange={e => setNoSeparateLastAdmission(e.target.checked)} /><span>Nguồn xác nhận không có hạn nhận khách riêng trước giờ đóng cửa</span></label>
        <div className="flex flex-wrap gap-3"><label className="text-sm">Hiệu lực từ (theo nguồn)<input type="datetime-local" className="input block mt-1" value={validFrom} onChange={e => setValidFrom(e.target.value)} /></label>
          <label className="text-sm">Hết hiệu lực trước (theo nguồn)<input type="datetime-local" className="input block mt-1" value={validTo} onChange={e => setValidTo(e.target.value)} /></label></div>
        <p className="text-xs text-text-secondary">Để trống nếu nguồn không nêu. Ngày đối chiếu không phải ngày bắt đầu hiệu lực.</p>
        <label className="block text-sm">Quyền tham quan<select className="input block mt-1" value={visitorAccess} onChange={e => setVisitorAccess(e.target.value)}>{Object.entries(accessNames).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select></label>
        <label className="block text-sm">Điều kiện tiếp đón<textarea className="input w-full mt-1" value={conditions} maxLength={1000} onChange={e => setConditions(e.target.value)} required={visitorAccess === 'restricted'} /></label>
        <label className="block text-sm">Tình trạng hoạt động được nguồn xác nhận<select className="input block mt-1" value={operationalStatus} onChange={e => setOperationalStatus(e.target.value)}><option value="">Chưa bổ sung</option><option value="unknown">Chưa xác định</option><option value="operating">Đang hoạt động</option><option value="temporarily_closed">Đóng cửa tạm</option><option value="permanently_closed">Đóng cửa vĩnh viễn</option></select></label>
        {operationalStatus && <label className="block text-sm">Thời điểm nguồn ghi nhận trạng thái (khác ngày đọc trang)<input required type="datetime-local" className="input block mt-1" value={statusObservedAt} onChange={e => setStatusObservedAt(e.target.value)} /></label>}
        <details><summary className="cursor-pointer text-sm">Thêm một ngày ngoại lệ</summary><div className="flex flex-wrap gap-3 mt-2">
          <label className="text-sm">Ngày<input type="date" className="input block" value={exceptionDate} onChange={e => setExceptionDate(e.target.value)} /></label>
          <label className="text-sm">Áp dụng<select className="input block" value={exceptionKind} onChange={e => setExceptionKind(e.target.value)}><option value="closed">Đóng cửa</option><option value="custom">Giờ riêng</option></select></label>
          {exceptionKind === 'custom' && <><label className="text-sm">Mở<input type="time" className="input block" value={exceptionOpen} onChange={e => setExceptionOpen(e.target.value)} /></label><label className="text-sm">Đóng<input type="time" className="input block" value={exceptionClose} onChange={e => setExceptionClose(e.target.value)} /></label><label className="text-sm"><input type="checkbox" checked={exceptionNoCutoff} onChange={e => setExceptionNoCutoff(e.target.checked)} /> Nguồn xác nhận ngày ngoại lệ không có hạn nhận khách riêng</label></>}
        </div></details>
        <button className="btn-primary" disabled={busy}>Lưu đề xuất để duyệt</button>
      </form>
    </details>
    <div className="space-y-3">
      {rows.length === 0 && <p className="text-sm text-text-secondary">Địa điểm chưa có đề xuất giờ hoặc quyền tham quan.</p>}
      {rows.map(row => <article key={row.versionId} className="border-t border-border pt-3 space-y-2">
        <a href={row.draft.sourceUrl} target="_blank" rel="noopener noreferrer" className="underline text-sm break-all">{row.draft.sourceUrl}</a>
        <p className="text-xs text-text-secondary">Đối chiếu: {inVietnam(row.draft.sourceCheckedAt)} · Hiệu lực: {row.draft.validFrom ? inVietnam(row.draft.validFrom) : 'chưa biết'} → {row.draft.validTo ? inVietnam(row.draft.validTo) : 'chưa biết'}</p>
        <p className="text-sm whitespace-pre-wrap">{row.draft.note}</p>
        {!!row.draft.referenceFacts?.length && <div className="space-y-1 text-sm"><p className="font-medium">Nội dung tham khảo được đối chiếu cùng hồ sơ</p>{row.draft.referenceFacts.map((fact,i)=><p key={i}>{fact.text}</p>)}</div>}
        {row.draft.reportedHours && <p className="text-sm">Khung giờ được nguồn hiển thị: {clock(row.draft.reportedHours.startMinute)}–{clock(row.draft.reportedHours.endMinute)}. {row.draft.reportedHours.scopeNote}</p>}
        <details><summary className="cursor-pointer text-sm">Xem lịch và điều kiện đề xuất</summary><div className="text-sm space-y-1 mt-2">
          <p>Phạm vi dịch vụ: {row.draft.serviceScope}</p>
          {row.draft.hours && <><p>{patterns[row.draft.hours.pattern]} · {row.draft.hours.timezone} · {row.draft.hours.tier === 'date_range' ? 'Theo khoảng ngày' : 'Lịch tuần'}</p>{row.draft.hours.windows.map((w, i) => <p key={i}>{w.weekday === 0 ? 'CN' : `Thứ ${(w.weekday ?? 0) + 1}`}: {clock(w.startMinute)}–{clock(w.endMinute)}{w.lastAdmissionMinute !== null ? ` · nhận cuối ${clock(w.lastAdmissionMinute)}` : ''}</p>)}<p>{row.draft.hours.noSeparateLastAdmission ? 'Nguồn xác nhận không có hạn nhận khách riêng.' : 'Hạn nhận khách chỉ được xác định khi có giờ nhận cuối trong khung giờ.'}</p></>}
          {row.draft.admission && <p>Tham quan: {accessNames[row.draft.admission.visitorAccess]} — {row.draft.admission.conditions}</p>}
          {row.draft.operationalStatus && <p>Hoạt động: {operationNames[row.draft.operationalStatus]} · nguồn ghi nhận lúc {row.draft.statusObservedAt ? inVietnam(row.draft.statusObservedAt) : 'chưa biết'}</p>}
          {row.draft.exceptions?.map((x, i) => <div key={i}><p>Ngoại lệ {x.localDate}: {x.kind === 'closed' ? 'đóng cửa' : 'khung giờ riêng'} · ưu tiên {x.priority}</p>{x.windows.map((w, j) => <p key={j}>{clock(w.startMinute)}–{clock(w.endMinute)}{w.lastAdmissionMinute !== null ? ` · nhận cuối ${clock(w.lastAdmissionMinute)}` : x.noSeparateLastAdmission ? ' · không có hạn nhận riêng theo nguồn' : ' · chưa rõ hạn nhận khách'}</p>)}</div>)}
        </div></details>
        <div className="space-y-1">{row.fields.filter(f => f.state !== 'superseded').map(f => <label key={f.assertionId} className="flex items-start gap-2 text-sm">
          <input className="mt-1" type="checkbox" disabled={busy || f.state !== 'pending'} checked={!!selected[f.assertionId]} onChange={e => setSelected({ ...selected, [f.assertionId]: e.target.checked })} />
          <span>{fieldNames[f.field] || f.field} · {stateNames[f.state] || f.state}</span>
        </label>)}</div>
        {row.fields.some(f => f.state === 'pending') && <>
          {row.blockers.map(b => <p key={b} className="text-sm text-danger">{b}</p>)}
          <label className="block text-sm">Lý do duyệt/từ chối<textarea className="input w-full mt-1" maxLength={1000} value={reviewNotes[row.versionId] || ''} onChange={e => setReviewNotes({ ...reviewNotes, [row.versionId]: e.target.value })} /></label>
          <div className="flex flex-wrap gap-2">{(['approve', 'reject'] as const).map(decision => <button type="button" key={decision} className={decision === 'approve' ? 'btn-primary' : 'btn-secondary'}
            disabled={busy || !reviewNotes[row.versionId]?.trim() || !row.fields.some(f => f.state === 'pending' && selected[f.assertionId]) || decision === 'approve' && row.blockers.length > 0}
            onClick={() => task(async () => {
              await axiosClient.post('/knowledge-graph/operating/review', { versionId: row.versionId, revision: row.revision, decision,
                note: reviewNotes[row.versionId], assertionIds: row.fields.filter(f => f.state === 'pending' && selected[f.assertionId]).map(f => f.assertionId) })
              await load(); setSelected({}); setCheck(null); setMessage(decision === 'approve' ? 'Đã duyệt các trường đã chọn theo phạm vi nguồn.' : 'Đã ghi nhận từ chối các trường đã chọn.')
            })}>{decision === 'approve' ? 'Duyệt trường đã chọn' : 'Từ chối trường đã chọn'}</button>)}</div>
        </>}
      </article>)}
    </div>
    <form className="border-t border-border pt-3 space-y-3" onSubmit={e => { e.preventDefault(); task(async () => {
      setCheck(await axiosClient.post<Check>(`/knowledge-graph/operating/entities/${entityId}/validate-visit`, { arrival: `${arrival}:00+07:00`, durationMinutes: duration, exitBufferMinutes: buffer, serviceScope: 'visiting' }))
    }) }}>
      <h4 className="font-medium">Kiểm tra một lượt tham quan</h4>
      <div className="flex flex-wrap gap-3"><label className="text-sm">Ngày giờ đến (Việt Nam)<input required type="datetime-local" className="input block mt-1" value={arrival} onChange={e => { setArrival(e.target.value); setCheck(null) }} /></label>
        <label className="text-sm">Tham quan (phút)<input required type="number" min={1} max={1440} className="input block w-32 mt-1" value={duration} onChange={e => { setDuration(Number(e.target.value)); setCheck(null) }} /></label>
        <label className="text-sm">Rời điểm (phút)<input required type="number" min={0} max={240} className="input block w-32 mt-1" value={buffer} onChange={e => { setBuffer(Number(e.target.value)); setCheck(null) }} /></label></div>
      <button className="btn-secondary" disabled={busy}>Kiểm tra giờ và quyền tham quan</button>
    </form>
    {check && <div role="status" className="text-sm space-y-2">
      <p className="font-semibold">{statusNames[check.result.status]}</p>
      <dl className="space-y-1">{[['Giờ tham quan', check.result.hoursStatus], ['Quyền tham quan', check.result.admissionStatus], ['Tình trạng hoạt động', check.result.operationStatus]].map(([label, value]) => <div key={label} className="flex flex-wrap gap-2"><dt>{label}:</dt><dd>{statusNames[value]}</dd></div>)}</dl>
      <ul className="list-disc pl-5">{check.result.reasons.map(r => <li key={r}>{reasons[r] || r}</li>)}</ul>
      {check.result.openingWindows.map((w, i) => <p key={i}>Khoảng đã kiểm tra: {inVietnam(w.start)} → {inVietnam(w.end)}{w.lastAdmission ? ` · Nhận cuối: ${inVietnam(w.lastAdmission)}` : ''}</p>)}
      {check.references.length > 0 && <details><summary className="cursor-pointer">Nguồn dùng để kiểm tra</summary>{Array.from(new Set(check.references.map(r => r.referenceUrl).filter((url): url is string => !!url && url.startsWith('https://')))).map(url => <a key={url} href={url} target="_blank" rel="noopener noreferrer" className="block underline break-all mt-1">{url}</a>)}</details>}
      <p className="text-text-secondary">{check.notice}</p>
    </div>}
  </section>
}
