'use client'
import { useEffect, useState } from 'react'
import PlaceDiscoveryPanel from './PlaceDiscoveryPanel'

import { catalogApi, CatalogDraft, CatalogEntry, ImportPreview, AddressProposalForm } from '@/lib/locationCatalog'
import axiosClient from '@/lib/axiosClient'
import CatalogSyncNotice, { catalogChanged, CatalogSyncResult } from '@/components/catalog/CatalogSyncNotice'
import CatalogSupplementFields from '@/components/catalog/CatalogSupplementFields'

const emptyDraft = (): CatalogDraft => ({ name: '', address: '', city: 'Đà Lạt', kind: 'attraction', area: '', aliases: [], sourceUrl: '', sourceReviewedOn: new Date().toLocaleDateString('en-CA'), verificationScope: 'name_only' })
const kindNames: Record<string, string> = { attraction: 'Tham quan', restaurant: 'Ăn uống', cafe: 'Cà phê', hotel: 'Lưu trú', transport: 'Đón/trả khách' }
const attractionTypes = { public_space: 'Không gian công cộng', museum_palace: 'Bảo tàng / dinh thự', religious_site: 'Cơ sở tôn giáo', managed_attraction: 'Khu du lịch có quản lý' }
const statusNames: Record<string, string> = { pending: 'Chờ duyệt', approved: 'Đã duyệt', rejected: 'Từ chối', archived: 'Đã lưu trữ' }
const evidenceFieldNames: Record<string, string> = {
  site_address: 'Địa chỉ công trình',
  visitor_entrance: 'Cổng đón khách',
  visiting_hours: 'Giờ tham quan tham khảo',
  guided_service_hours: 'Giờ thuyết minh tham khảo',
  opening_notice_hours: 'Thông báo cũ · khác giờ công bố hiện tại',
}

export default function CatalogWorkspace({ mode }: { mode: 'add' | 'review' }) {
  const [editor, setEditor] = useState(false)
  const [entries, setEntries] = useState<CatalogEntry[]>([])
  const [draft, setDraft] = useState<CatalogDraft>(emptyDraft)
  const [editing, setEditing] = useState<CatalogEntry | null>(null)
  const [addressProposal, setAddressProposal] = useState<AddressProposalForm | null>(null)
  const [sourceConfirmed, setSourceConfirmed] = useState(false)
  const [branchConfirmed, setBranchConfirmed] = useState(false)
  const formLocked = !!addressProposal
  const [importText, setImportText] = useState('')
  const [format, setFormat] = useState<'json' | 'csv'>('json')
  const [preview, setPreview] = useState<ImportPreview | null>(null)
  const [reviewNotes, setReviewNotes] = useState<Record<number, string>>({})
  const [reviewErrors, setReviewErrors] = useState<Record<number, string>>({})
  const [sync, setSync] = useState<CatalogSyncResult | null>(null)
  const [filter, setFilter] = useState('pending')
  const [focusCatalogId, setFocusCatalogId] = useState<number | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  useEffect(() => {
    if (!editor || mode !== 'review') return
    const runId = new URLSearchParams(window.location.search).get('addressProposal')
    if (!runId) return
    let active = true
    setBusy(true); setError('')
    catalogApi.addressProposalForm(runId).then(form => {
      if (!active) return
      setAddressProposal(form); setSourceConfirmed(false); setBranchConfirmed(false); setDraft(form.draft)
      setEditing({ id: form.catalogId, locationId: form.locationId, revision: form.revision, status: 'approved', isActive: true, draft: form.before })
      setMessage('Đã nạp đề xuất vào biểu mẫu. Mở nguồn và xác nhận đối chiếu trước khi lưu chờ duyệt.')
    }).catch((e: Error) => { if (active) setError(e.message) }).finally(() => { if (active) setBusy(false) })
    return () => { active = false }
  }, [editor, mode])
  useEffect(() => {
    if (addressProposal) document.getElementById('catalog-edit-form')?.scrollIntoView({ block: 'start' })
  }, [addressProposal])
  useEffect(() => {
    if (focusCatalogId === null) return
    const element = document.getElementById(`catalog-entry-${focusCatalogId}`)
    if (element) { element.scrollIntoView({ block: 'start' }); element.focus(); setFocusCatalogId(null) }
  }, [focusCatalogId, filter, entries])
  useEffect(() => {
    let active = true
    catalogApi.capabilities().then(async value => {
      if (active) setEditor(value.isEditor)
      if (value.isEditor && mode === 'review') {
        const match = /^#catalog-entry-(\d+)$/.exec(window.location.hash)
        const list = await catalogApi.entries()
        if (!active) return
        setEntries(list)
        if (match) {
          const id = Number(match[1])
          const entry = list.find(row => row.id === id) ?? await catalogApi.entry(id)
          if (!active) return
          if (!list.some(row => row.id === id)) setEntries([entry, ...list])
          setFilter(entry.status)
          setFocusCatalogId(id)
        }
      }
    }).catch(e => { if (active) setError((e as Error).message) })
    return () => { active = false }
  }, [mode])
  async function task(work: () => Promise<void>) {
    setBusy(true); setError(''); setMessage('')
    try { await work() } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  async function reviewEntry(entry: CatalogEntry, action: string) {
    setBusy(true); setError(''); setMessage(''); setReviewErrors(old => ({ ...old, [entry.id]: '' }))
    try {
      const result = await catalogApi.review(entry, action, reviewNotes[entry.id] || '')
      setSync(result.sync ?? null); catalogChanged()
      setEntries(await catalogApi.entries()); setMessage(`Đã cập nhật trạng thái của ${entry.draft.name} và lưu lịch sử.`)
    } catch (e) {
      setReviewErrors(old => ({ ...old, [entry.id]: (e as Error).message }))
    } finally { setBusy(false) }
  }
  useEffect(() => {
    if (!editor || mode !== 'review') return
    let active = true
    const reload = () => catalogApi.entries().then(value => { if (active) setEntries(value) }).catch(e => { if (active) setError((e as Error).message) })
    window.addEventListener('catalog-changed', reload)
    return () => { active = false; window.removeEventListener('catalog-changed', reload) }
  }, [editor, mode])
  async function importRows(commit: boolean) {
    await task(async () => {
      let result: ImportPreview
      if (format === 'csv') result = await catalogApi.csv(importText, commit)
      else {
        const data = JSON.parse(importText)
        result = await catalogApi.import(Array.isArray(data) ? data : data.items, commit)
      }
      setPreview(result)
      if (result.committed) { catalogChanged(); setMessage(`Đã nhập ${result.newCount} địa điểm ở trạng thái chờ duyệt.`) }
    })
  }
  const textField = (label: string, field: 'name' | 'address' | 'city' | 'area' | 'sourceUrl' | 'houseNumber' | 'street') => <label className="label block">{label}
    <input className="input w-full mt-1" value={draft[field] || ''} maxLength={field === 'sourceUrl' ? 1000 : field === 'address' ? 500 : field === 'name' ? 255 : field === 'houseNumber' ? 40 : field === 'street' || field === 'area' ? 200 : 100} disabled={busy || formLocked}
      onChange={e => setDraft(old => ({ ...old, [field]: e.target.value }))} /></label>
  return <div className="space-y-6">
    {error && <p role="alert" className="text-danger">{error}</p>}
    {message && <p role="status" className="text-primary-600">{message}</p>}
    {mode === 'add' && <PlaceDiscoveryPanel />}
    {(mode === 'add' || editing) && <section id="catalog-edit-form" className="card p-4 space-y-4">
      <h2 className="font-semibold">{editing ? 'Chỉnh sửa và gửi duyệt lại' : 'Thêm thủ công'}</h2>
      {addressProposal && <div className="border border-border rounded-lg p-3 space-y-2 text-sm">
        <p className="font-semibold">Đề xuất địa chỉ cho #{addressProposal.catalogId} · chưa lưu</p>
        <p>Trước: {addressProposal.before.address || 'chưa có địa chỉ'}</p>
        <p>Sau: {draft.address} · số nhà: {draft.houseNumber || 'chưa xác định'} · đường: {draft.street || 'chưa xác định'}</p>
        <p>{addressProposal.addressPreserved ? 'Giữ nguyên địa chỉ đầy đủ hiện có; chỉ điền thành phần còn trống và thông tin nguồn.' : 'Đề xuất thay địa chỉ khái quát hoặc còn thiếu bằng địa chỉ nguồn ghi.'}</p>
        <a className="underline" href={addressProposal.source.url} target="_blank" rel="noopener noreferrer">Mở nguồn đối chiếu</a>
        <p className="text-text-secondary break-all">Biên bản: {addressProposal.runId} · {addressProposal.source.locator} · Hash: {addressProposal.source.documentHash}</p>
        <p className="text-text-secondary">Ngày đối chiếu trong biểu mẫu là ngày bạn xác nhận, không phải ngày nguồn có hiệu lực. Tên, tọa độ và điểm tiếp cận giữ nguyên.</p>
        <label className="flex gap-2 items-start"><input type="checkbox" checked={sourceConfirmed} disabled={busy} onChange={e => setSourceConfirmed(e.target.checked)} />Tôi đã mở nguồn và đối chiếu địa chỉ đề xuất. Việc này chưa xác nhận giờ, giá hoặc cổng vào.</label>
        {addressProposal.branchConfirmationRequired && <label className="flex gap-2 items-start"><input type="checkbox" checked={branchConfirmed} disabled={busy} onChange={e => setBranchConfirmed(e.target.checked)} />Tôi xác nhận hồ sơ #{addressProposal.catalogId} thuộc chi nhánh {addressProposal.source.name}, tại {addressProposal.source.address}. Xác nhận này không xác minh tọa độ; nếu chưa rõ, hãy hủy để đối chiếu riêng.</label>}
        <p className="text-text-secondary">Lưu sẽ chuyển hồ sơ về chờ duyệt. Địa chỉ dùng chung có thể xuất hiện trong chuyến cũ; không viết lại lịch hoạt động hoặc snapshot.</p>
      </div>}
      <div className="grid sm:grid-cols-2 gap-3">
        {textField('Tên địa điểm', 'name')}{textField('Địa chỉ', 'address')}{textField('Điểm đến / khu vực phục vụ', 'city')}{textField('Khu vực', 'area')}
        {textField('Số nhà (nếu có nguồn)', 'houseNumber')}{textField('Tên đường (nếu có nguồn)', 'street')}
        <label className="label">Loại địa điểm<select className="input w-full mt-1" disabled={busy || formLocked} value={draft.kind} onChange={e => setDraft({ ...draft, kind: e.target.value, attractionType: e.target.value === 'attraction' ? draft.attractionType : null })}>{Object.entries(kindNames).map(([key, name]) => <option key={key} value={key}>{name}</option>)}</select></label>
        {draft.kind === 'attraction' && <label className="label">Loại tham quan chi tiết
          <select className="input w-full mt-1" disabled={busy || formLocked} value={draft.attractionType ?? ''} onChange={e => setDraft({ ...draft, attractionType: e.target.value || null })}>
            <option value="">Chưa phân loại</option>
            {Object.entries(attractionTypes).map(([key, name]) => <option key={key} value={key}>{name}</option>)}
          </select>
        </label>}
        <label className="label">Tên thay thế, ngăn bằng dấu |<input className="input w-full mt-1" disabled={busy || formLocked} value={draft.aliases.join(' | ')} onChange={e => setDraft({ ...draft, aliases: e.target.value.split('|').map(v => v.trim()).filter(Boolean) })} /></label>
        {textField('Nguồn HTTPS', 'sourceUrl')}
        <label className="label">Ngày đối chiếu nguồn<input type="date" className="input w-full mt-1" disabled={busy || formLocked} value={draft.sourceReviewedOn} onChange={e => setDraft({ ...draft, sourceReviewedOn: e.target.value })} /></label>
        <label className="label">Phạm vi đã đối chiếu<select className="input w-full mt-1" disabled={busy || formLocked} value={draft.verificationScope} onChange={e => setDraft({ ...draft, verificationScope: e.target.value })}><option value="name_only">Tên địa điểm</option><option value="name_address">Tên và địa chỉ</option></select></label>
        {(['latitude', 'longitude'] as const).map(field => <label key={field} className="label">{field === 'latitude' ? 'Vĩ độ (có thể để trống)' : 'Kinh độ (có thể để trống)'}<input type="number" step="any" className="input w-full mt-1" disabled={busy || formLocked} value={draft[field] ?? ''} onChange={e => setDraft({ ...draft, [field]: e.target.value === '' ? null : Number(e.target.value) })} /></label>)}
      </div>
      <p className="text-xs text-text-secondary">Chỉ nhập thông tin có quyền sử dụng. Tọa độ nhập ở đây chưa được coi là cổng vào đã xác minh. Chỉnh sửa hồ sơ đã duyệt sẽ chuyển về chờ duyệt.</p>
      <button type="button" className="btn-primary" disabled={busy || !draft.name || !draft.sourceUrl || !!addressProposal && (!sourceConfirmed || !!addressProposal.branchConfirmationRequired && !branchConfirmed)} onClick={() => task(async () => {
        if (editing) await catalogApi.update(editing, draft, addressProposal?.runId, sourceConfirmed, branchConfirmed)
        else if (editor) {
          const imported = await catalogApi.import([draft], true)
          if (!imported.committed || imported.newCount === 0) throw new Error(imported.rows.find(row => row.error)?.error || 'Địa điểm đã có; hãy chỉnh sửa hồ sơ hiện hữu.')
        }
        else await axiosClient.post('/location-catalog/proposals', { draft })
        setMessage('Đã lưu ở trạng thái chờ duyệt.'); setDraft(emptyDraft()); setEditing(null)
        if (addressProposal) { setReviewNotes(old => ({ ...old, [addressProposal.catalogId]: addressProposal.reviewNote })); setAddressProposal(null); setSourceConfirmed(false); setFilter('pending'); setFocusCatalogId(addressProposal.catalogId); window.history.replaceState(null, '', '/catalog') }
        if (editor && mode === 'review') setEntries(await catalogApi.entries())
      })}>{editing ? 'Lưu và gửi duyệt lại' : editor ? 'Thêm bản nháp' : 'Gửi đề xuất'}</button>
      {editing && <button type="button" className="btn-outline ml-2" disabled={busy} onClick={() => { setEditing(null); setDraft(emptyDraft()); setAddressProposal(null); setSourceConfirmed(false); window.history.replaceState(null, '', '/catalog') }}>Hủy chỉnh sửa</button>}
    </section>}
    {mode === 'add' && editor && <section className="card p-4 space-y-3">
        <h2 className="font-semibold">Thêm hàng loạt</h2>
        <p className="text-xs text-text-secondary">Tối đa 100 địa điểm mỗi lần. Xem trước để kiểm tra lỗi và trùng; nhập thành công vẫn cần duyệt riêng.</p>
        <div className="flex flex-wrap gap-2"><button className="btn-outline" disabled={busy} onClick={() => task(async () => { const seed = await catalogApi.seed(); setImportText(JSON.stringify(seed, null, 2)); setFormat('json'); setPreview(null) })}>Nạp tập Đà Lạt có nguồn</button>
          <input aria-label="Tải JSON hoặc CSV" type="file" accept=".json,.csv" disabled={busy} onChange={e => { const file = e.target.files?.[0]; if (file) task(async () => { if (file.size > 250000) throw new Error('Tập tin vượt 250 KB.'); setImportText(await file.text()); setFormat(file.name.toLowerCase().endsWith('.csv') ? 'csv' : 'json'); setPreview(null) }) }} />
        </div>
        <label className="label">Định dạng<select className="input ml-2" value={format} disabled={busy} onChange={e => { setFormat(e.target.value as 'json' | 'csv'); setPreview(null) }}><option value="json">JSON</option><option value="csv">CSV</option></select></label>
        <textarea aria-label="Nội dung nhập" className="input w-full h-44 font-mono text-xs" maxLength={250000} disabled={busy} value={importText} onChange={e => { setImportText(e.target.value); setPreview(null) }} />
        <div className="flex gap-2"><button className="btn-outline" disabled={busy || !importText} onClick={() => importRows(false)}>Xem trước</button>
          <button className="btn-primary" disabled={busy || !preview || preview.errors > 0 || preview.committed || preview.newCount === 0} onClick={() => importRows(true)}>Nhập các bản ghi mới</button></div>
        {preview && <div className="text-sm"><p>{preview.newCount} bản ghi mới · {preview.errors} lỗi</p><ul className="max-h-60 overflow-auto">{preview.rows.map((row, i) => <li key={i}>{row.name}: {row.status === 'new' ? 'Mới' : row.status === 'duplicate' ? `Đã có #${row.existingId}` : row.error}</li>)}</ul></div>}
      </section>}
    {mode === 'review' && editor && <section className="card p-4 space-y-3">
        {sync && <CatalogSyncNotice key={sync.runId ?? sync.message} result={sync} />}
        <p className="text-sm text-text-secondary">{entries.filter(e => e.status === 'pending').length} hồ sơ chờ duyệt · {entries.filter(e => e.status === 'approved').length} đã duyệt trong danh sách đang tải. Danh sách này riêng với hàng chờ Wikidata phía trên.</p>
        <div className="flex gap-2"><select aria-label="Lọc trạng thái" className="input" value={filter} onChange={e => setFilter(e.target.value)}><option value="">Tất cả</option>{Object.entries(statusNames).map(([key, value]) => <option key={key} value={key}>{value}</option>)}</select>
          <button className="btn-outline" disabled={busy} onClick={() => task(async () => setEntries(await catalogApi.entries()))}>Tải lại</button>
          <button className="btn-outline" disabled={busy} onClick={() => task(async () => { setFilter(''); setEntries(await catalogApi.entries()) })}>Hiện tất cả trạng thái</button></div>
        {entries.filter(e => !filter || e.status === filter).map(entry => {
          const { accessVehicle, accessLatitude, accessLongitude, accessSourceUrl } = entry.draft
          const footEntranceSource = accessVehicle === 'foot' && accessLatitude != null &&
            accessLongitude != null && entry.reviewEvidence?.entranceAddress ? accessSourceUrl : null
          return <article id={`catalog-entry-${entry.id}`} tabIndex={-1} key={entry.id} className="border-t border-border py-4 space-y-2">
          <h3 className="font-semibold">#{entry.id} · {entry.draft.name} · {statusNames[entry.status]}</h3>
          {entry.status === 'approved' && <CatalogSupplementFields catalogId={entry.id} />}
          <p className="text-sm">{entry.draft.address || 'Chưa có địa chỉ chi tiết'} · {entry.draft.city}</p>
          <p className="text-xs text-text-secondary">{entry.draft.verificationScope === 'name_address' ? 'Nguồn tên và địa chỉ' : 'Nguồn chỉ xác nhận tên'} · {entry.draft.sourceReviewedOn}{footEntranceSource ? ' · giờ và giá cần xác nhận riêng' : ' · giờ, giá và lối vào cần xác nhận riêng'}</p>
          <a className="underline text-sm" href={entry.draft.sourceUrl} target="_blank" rel="noopener noreferrer">Mở nguồn để đối chiếu</a>
          {entry.reviewEvidence && (
            <details className="rounded-lg border border-border p-3 text-sm">
              <summary className="cursor-pointer font-medium">{entry.status === 'pending' ? 'Bằng chứng chờ duyệt' : 'Bằng chứng tham khảo'}</summary>
              <p className="mt-2 text-xs text-text-secondary">
                Đối chiếu ngày {new Date(entry.reviewEvidence.checkedAt).toLocaleDateString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}.
                Giờ tham quan để tham khảo. Điểm đón/trả taxi chưa xác định.
              </p>
              {footEntranceSource ? (
                <p className="mt-2">
                  Cửa đón khách đi bộ tại {entry.reviewEvidence.entranceAddress} · {accessLatitude}, {accessLongitude}
                  {' · '}<a className="underline" href={footEntranceSource} target="_blank" rel="noopener noreferrer">Nguồn tọa độ</a>
                  {footEntranceSource.startsWith('https://www.openstreetmap.org/') && <> · <a className="underline" href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">© OpenStreetMap contributors</a></>}
                </p>
              ) : <p className="mt-2">{entry.reviewEvidence.entranceAddress ? 'Tọa độ cửa đón khách chưa xác định.' : 'Cổng đón khách chưa xác định.'}</p>}
              <dl className="mt-2 space-y-2">
                {entry.reviewEvidence.observations.map(observation => (
                  <div key={observation.field}>
                    <dt className="font-medium">{evidenceFieldNames[observation.field] ?? observation.field}</dt>
                    <dd>{observation.value}</dd>
                    <dd><a className="underline text-xs" href={observation.sourceUrl} target="_blank" rel="noopener noreferrer">
                      Nguồn · {observation.locator}
                    </a></dd>
                  </div>
                ))}
              </dl>
            </details>
          )}
          <label className="label block">Ghi chú đối chiếu cho {entry.draft.name}
            <input className="input w-full mt-1" maxLength={1000} disabled={busy} value={reviewNotes[entry.id] || ''}
              onChange={e => setReviewNotes(old => ({ ...old, [entry.id]: e.target.value }))} placeholder="Nguồn đã kiểm tra, thông tin nào được xác nhận…" />
          </label>
          {!reviewNotes[entry.id]?.trim() && <p className="text-xs text-text-secondary">Nhập ghi chú đối chiếu ở trên để bật nút duyệt.</p>}
          {reviewErrors[entry.id] && <p role="alert" className="text-danger text-sm">{reviewErrors[entry.id]} Nếu dữ liệu đã thay đổi, bấm “Tải lại” trước khi duyệt lại.</p>}
          <div className="flex flex-wrap gap-2"><button className="btn-outline" disabled={busy || formLocked} onClick={() => { setDraft(entry.draft); setEditing(entry); setMessage('Đã tải địa điểm vào biểu mẫu chỉnh sửa phía trên.') }}>Chỉnh sửa</button>
            {['approve', 'reject', 'archive'].map(action => <button key={action} className="btn-outline" disabled={busy || formLocked || !reviewNotes[entry.id]?.trim()} onClick={() => reviewEntry(entry, action)}>{action === 'approve' ? 'Duyệt phạm vi nguồn' : action === 'reject' ? 'Từ chối' : 'Lưu trữ'}</button>)}
          </div>
        </article>
        })}
      </section>}
  </div>
}
