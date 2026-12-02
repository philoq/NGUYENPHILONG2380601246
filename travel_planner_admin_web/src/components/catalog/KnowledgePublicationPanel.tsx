'use client'

import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import CatalogSyncNotice, { catalogChanged, CatalogSyncResult } from './CatalogSyncNotice'

type Preview = { candidateId: string; label: string; externalId: string; token: string;
  draft: { name: string; address: string; aliases: string[]; latitude: number | null; longitude: number | null; sourceUrl: string };
  matches: { id: number; name: string; distanceMeters: number | null; sameName: boolean; canLink: boolean;
    requiresApproval: boolean; reasons?: string[]; existingDraft?: { address: string; sourceUrl: string; verificationScope: string; latitude: number | null; longitude: number | null } }[];
  blockers: string[]; publishedCatalogId: number | null; publishedRevision: string | null }
type Choice = { selected: boolean; kind: string; targetId: number | null }

export default function KnowledgePublicationPanel({ candidates }: { candidates: { id: string; label: string }[] }) {
  const [rows, setRows] = useState<Preview[]>([])
  const [choices, setChoices] = useState<Record<string, Choice>>({})
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const [sync, setSync] = useState<CatalogSyncResult | null>(null)
  async function preview() {
    setBusy(true); setError(''); setMessage(''); setRows([]); setChoices({})
    try { setRows(await axiosClient.post<Preview[]>('/knowledge-graph/publication/preview', candidates.map(c => c.id))) }
    catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  function update(id: string, change: Partial<Choice>) {
    setChoices(current => ({ ...current, [id]: { ...(current[id] ?? { selected: false, kind: '', targetId: null }), ...change } }))
  }
  const selected = rows.filter(r => choices[r.candidateId]?.selected)
  return <section className="border border-border rounded-xl p-4 space-y-3">
    <h4 className="font-semibold">Đối chiếu và duyệt danh mục</h4>
    <p className="text-sm text-text-secondary">Xem trước, đối chiếu nguồn rồi chọn nhiều mục để duyệt cùng một lần. Hồ sơ cũ còn chờ duyệt có thể được duyệt và liên kết ngay tại đây; dữ liệu mâu thuẫn được giữ lại.</p>
    <button type="button" className="btn-secondary" disabled={busy || !candidates.length} onClick={preview}>Đối chiếu {candidates.length} mục trên trang</button>
    {rows.length > 0 && <button type="button" className="btn-secondary" disabled={busy} onClick={() => {
      setChoices(current => {
        const next = { ...current }
        rows.filter(r => !r.blockers.length && r.publishedCatalogId == null).forEach(r => {
          const eligible = r.matches.filter(m => m.canLink)
          if (eligible.length === 1) next[r.candidateId] = { selected: true, kind: '', targetId: eligible[0].id }
        })
        return next
      })
    }}>Chọn các hồ sơ khớp rõ ràng để duyệt và liên kết</button>}
    {error && <p role="alert" className="text-danger text-sm">{error}</p>}
    {message && <p role="status" className="text-sm">{message}</p>}
    <CatalogSyncNotice key={sync?.runId ?? sync?.message ?? 'initial'} result={sync} />
    {rows.map(row => {
      const choice = choices[row.candidateId]
      const blocked = row.blockers.length > 0 || row.publishedCatalogId != null || (row.matches.length > 0 && !row.matches.some(m => m.canLink))
      return <article key={row.candidateId} className="border-t border-border pt-3 space-y-2 text-sm">
        <label className="flex items-center gap-2 font-semibold"><input type="checkbox" disabled={busy || blocked}
          checked={choice?.selected || false} onChange={e => update(row.candidateId, { selected: e.target.checked })} />{row.label} · {row.externalId}</label>
        <p>{row.draft.address || 'Nguồn chưa có địa chỉ'} · {row.draft.latitude ?? '?'} , {row.draft.longitude ?? '?'}</p>
        {row.draft.aliases.length > 0 && <p className="text-text-secondary">Tên khác: {row.draft.aliases.join(' · ')}</p>}
        <a href={row.draft.sourceUrl} target="_blank" rel="noopener noreferrer" className="underline">Kiểm tra phiên bản nguồn</a>
        {row.blockers.map(reason => <p key={reason} className="text-danger">{reason}</p>)}
        {row.publishedCatalogId != null ? <div className="space-y-2"><p>Đã liên kết danh mục #{row.publishedCatalogId}. Không tạo bản sao khi duyệt lại.</p>
          <p className="text-text-secondary">Có thể thu hồi công bố trong danh sách danh mục bằng thao tác lưu trữ; lịch sử và dữ liệu chuyến đi cũ được giữ.</p></div> : <>
          {row.matches.length > 0 ? <div className="space-y-2">
            <p>Có thể trùng — cần đối chiếu tên, tọa độ và nguồn:</p>
            <ul className="space-y-3">{row.matches.map(m => <li key={m.id} className="border-l-2 border-border pl-3 space-y-1">
              <p className="font-medium">{m.name} · #{m.id} · {m.distanceMeters == null ? 'Chưa đủ tọa độ' : `Cách khoảng ${Math.round(m.distanceMeters)} m`}</p>
              {m.existingDraft ? <>
                <p>{m.existingDraft.address || 'Danh mục chưa có địa chỉ'} · {m.existingDraft.latitude ?? '?'} , {m.existingDraft.longitude ?? '?'}</p>
                <a href={m.existingDraft.sourceUrl} target="_blank" rel="noopener noreferrer" className="underline">Nguồn của hồ sơ danh mục</a>
                <p className="text-text-secondary">Phạm vi duyệt: {m.existingDraft.verificationScope === 'name_address' ? 'Tên và địa chỉ' : 'Tên địa điểm'}.</p>
              </> : <p className="text-danger">API đang dùng bản cũ. Khởi động lại API để xem chi tiết đối chiếu và dùng Duyệt và liên kết.</p>}
              {(m.reasons || []).map(reason => <p key={reason} className="text-danger">{reason}</p>)}
              {m.canLink && <p>{m.requiresApproval ? 'Đủ điều kiện xem xét duyệt và liên kết trong một lần.' : 'Đã duyệt, có thể liên kết nguồn.'}</p>}
            </li>)}</ul>
            <select aria-label={`Liên kết ${row.label}`} className="input" disabled={busy || blocked} value={choice?.targetId ?? ''}
              onChange={e => update(row.candidateId, { targetId: e.target.value ? Number(e.target.value) : null })}>
              <option value="">Chọn hồ sơ để liên kết hoặc duyệt và liên kết</option>
              {row.matches.filter(m => m.canLink).map(m => <option key={m.id} value={m.id}>{m.requiresApproval ? 'Duyệt và liên kết' : 'Liên kết'}: {m.name} (#{m.id})</option>)}
            </select><p className="text-text-secondary">Chọn “Duyệt và liên kết” là xác nhận thông tin hồ sơ danh mục theo phạm vi nguồn đang hiển thị. Liên kết bổ sung bằng chứng và giữ nguyên các trường dữ liệu đã có.</p>
          </div> : <label className="block">Loại địa điểm do người duyệt xác nhận
            <select className="input mt-1" disabled={busy || blocked} value={choice?.kind || ''} onChange={e => update(row.candidateId, { kind: e.target.value })}>
              <option value="">Chọn loại để tạo hồ sơ mới</option><option value="attraction">Tham quan</option><option value="cafe">Cà phê</option><option value="restaurant">Ăn uống</option><option value="hotel">Lưu trú</option><option value="transport">Giao thông</option>
            </select></label>}
        </>}
      </article>
    })}
    {rows.length > 0 && <div className="space-y-2 border-t border-border pt-3">
      <label className="block text-sm">Ghi chú đối chiếu cho các mục đã chọn<textarea className="input mt-1" maxLength={1000} value={note} disabled={busy} onChange={e => setNote(e.target.value)} placeholder="Đã đối chiếu tên, vị trí và nguồn; nêu thông tin cần kiểm tra thêm nếu có." /></label>
      <p className="text-xs text-text-secondary">Công bố tên, tên khác, địa chỉ và tọa độ nguồn. Tọa độ chưa xác nhận cổng vào; không có giá vé, giờ mở cửa hay xác nhận đang hoạt động.</p>
      <button type="button" className="btn-primary" disabled={busy || !note.trim() || !selected.length || selected.some(r => r.matches.length ? !choices[r.candidateId]?.targetId : !choices[r.candidateId]?.kind)} onClick={async () => {
        setBusy(true); setError(''); setMessage('')
        try {
          const result = await axiosClient.post<{ sync?: CatalogSyncResult }>('/knowledge-graph/publication/publish', { note, items: selected.map(r => ({ candidateId: r.candidateId, previewToken: r.token, kind: choices[r.candidateId].kind, targetId: choices[r.candidateId].targetId,
            approveTarget: r.matches.some(m => m.id === choices[r.candidateId].targetId && m.requiresApproval) })) })
          setSync(result.sync ?? null); setChoices({}); setMessage('Đã lưu kết quả duyệt và liên kết của các mục đã chọn.'); catalogChanged()
          setRows(await axiosClient.post<Preview[]>('/knowledge-graph/publication/preview', rows.map(r => r.candidateId)))
        } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
      }}>{busy ? 'Đang xử lý…' : `Duyệt ${selected.length} mục đã chọn`}</button>
    </div>}
  </section>
}
