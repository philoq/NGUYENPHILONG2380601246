'use client'

import { useCallback, useEffect, useRef, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
import KnowledgePublicationPanel from './KnowledgePublicationPanel'
import KnowledgeDisclosure from './KnowledgeDisclosure'

type Source = { enabled: boolean; license: string; licenseUrl: string; scopeDescription: string; warning: string }
type Job = { mode?: string; job: { id: string; status: string; completedAt: string | null; nextAttemptAt: string | null; lastErrorCode: string | null }; total: number; processed: number; failed: number; quarantined: number; unchanged: number }
type Candidate = { id: string; externalId: string; sourceRevision: string; parserVersion: string; label: string; status: string; diagnosticsJson: string }
type Queue = { page: number; pageSize: number; total: number; items: Candidate[] }
type Fact = { fieldCode: string; language: string | null; valueJson: string; status: string; diagnosticsJson: string }
type Detail = { candidate: Candidate; extraction: { parserVersion: string; method: string }; source: { referenceUrl: string; fetchedAt: string | null; contentHash: string; licenseUrl: string };
  facts: { fact: Fact; locator: string; basis: string; sourceValue: string | null }[]; potentialMatches: { entityId: string; name: string; reason: string }[]; warning: string }
const states: Record<string, string> = { queued: 'Đang chờ', running: 'Đang thu thập', retry_wait: 'Chờ nguồn cho phép thử lại', completed: 'Đã hoàn tất', completed_with_errors: 'Hoàn tất, có mục lỗi', failed: 'Đã dừng do lỗi', cancelled: 'Đã dừng theo yêu cầu' }
const fields: Record<string, string> = { name: 'Tên', alias: 'Tên thay thế', address: 'Địa chỉ', coordinate: 'Tọa độ địa danh', instance_of: 'Phân loại theo nguồn' }
const issues: Record<string, string> = { missing_address: 'Chưa có địa chỉ', missing_coordinate: 'Chưa có tọa độ', missing_name: 'Chưa có tên', coordinate_outside_pilot_area: 'Tọa độ ngoài vùng thử nghiệm', coordinate_invalid: 'Tọa độ không hợp lệ', coordinate_unknown_globe: 'Chưa xác nhận hệ quy chiếu Trái Đất', multiple_current_coordinates: 'Có nhiều tọa độ cần đối chiếu', not_a_place: 'Có dấu hiệu không phải địa điểm', coordinate_invalid_precision: 'Độ chính xác chưa hợp lệ', alias_list_limited: 'Đã giới hạn danh sách tên quá dài' }
const errors: Record<string, string> = { rate_limited: 'Nguồn giới hạn lượt gọi', maxlag: 'Nguồn đang bận', network_error: 'Chưa kết nối được nguồn', fetch_timeout: 'Nguồn phản hồi quá chậm', parser_invalid_schema: 'Định dạng nguồn cần kiểm tra', unexpected_content_type: 'Nguồn không trả dữ liệu JSON', source_configuration_invalid: 'Cần kiểm tra cấu hình nguồn', policy_or_authority_revoked: 'Quyền nguồn hoặc quyền biên tập không còn phù hợp' }
function notes(json: string) { try { return (JSON.parse(json) as string[]).map(key => issues[key] || key).join(' · ') } catch { return 'Cần kiểm tra dữ liệu' } }
function utcTime(value: string | null) { if (!value) return ''; return new Date(/(Z|[+-]\d\d:\d\d)$/.test(value) ? value : value + 'Z').toLocaleString('vi-VN') }
function factValue(fact: Fact) {
  try {
    const value = JSON.parse(fact.valueJson)
    if (fact.fieldCode === 'coordinate') return `${value.latitude ?? '?'} , ${value.longitude ?? '?'} · chưa xác minh cổng vào`
    return value.text ?? value.qid ?? 'Chưa có giá trị'
  } catch { return 'Dữ liệu cần kiểm tra' }
}

export default function KnowledgeIngestionPanel() {
  const [source, setSource] = useState<Source | null>(null)
  const [jobs, setJobs] = useState<Job[]>([])
  const [queue, setQueue] = useState<Queue>({ page: 1, pageSize: 30, total: 0, items: [] })
  const [page, setPage] = useState(1)
  const [filter, setFilter] = useState('')
  const [history, setHistory] = useState(false)
  const [searchInput, setSearchInput] = useState('')
  const [nameQuery, setNameQuery] = useState('')
  const [detail, setDetail] = useState<Detail | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [pollFailures, setPollFailures] = useState(0)
  const mounted = useRef(false)
  const requestSerial = useRef(0)
  const refreshing = useRef(0)
  const refresh = useCallback(async (force = false) => {
    if (refreshing.current > 0 && !force) return
    refreshing.current++
    const serial = ++requestSerial.current
    try {
      const [info, runs, found] = await Promise.all([
        axiosClient.get<Source>('/knowledge-graph/ingestion/source'), axiosClient.get<Job[]>('/knowledge-graph/ingestion/jobs'),
        axiosClient.get<Queue>('/knowledge-graph/ingestion/staging', { params: { page, status: filter || undefined, includeHistory: history, query: nameQuery || undefined } }),
      ])
      if (mounted.current && serial === requestSerial.current) { setSource(info); setJobs(runs); setQueue(found); setPollFailures(0) }
    } finally { refreshing.current-- }
  }, [page, filter, history, nameQuery])
  useEffect(() => { mounted.current = true; return () => { mounted.current = false; requestSerial.current++ } }, [])
  useEffect(() => { refresh(true).catch((e: Error) => { if (mounted.current) setError(e.message) }) }, [refresh])
  const active = jobs.some(j => !j.job.completedAt)
  useEffect(() => {
    if (!active || pollFailures >= 3) return
    const timer = setInterval(() => refresh().catch((e: Error) => { if (mounted.current) { setError(e.message); setPollFailures(n => n + 1) } }), 3000)
    return () => clearInterval(timer)
  }, [active, pollFailures, refresh])
  async function task(work: () => Promise<void>) {
    setBusy(true); setError('')
    try { await work(); await refresh(true) } catch (e) { setError((e as Error).message) } finally { if (mounted.current) setBusy(false) }
  }
  function showAll() {
    const changed = page !== 1 || filter !== '' || history || nameQuery !== ''
    setPage(1); setFilter(''); setHistory(false); setSearchInput(''); setNameQuery(''); setDetail(null); setError('')
    if (!changed) task(async () => {})
  }
  return <div className="border-t border-b border-border py-5 space-y-4">
    {error && <p role="alert" className="text-danger text-sm">{error}</p>}
    {active && <p role="status" className="text-sm">Đang có đợt thu thập Wikidata.</p>}
    <KnowledgeDisclosure title="Thu thập dữ liệu Wikidata">
    <div>
      <p className="text-sm text-text-secondary mt-1">Thử nghiệm tối đa 30 địa điểm tại Đà Lạt mỗi đợt. Kết quả vào hàng chờ, chưa ghi đè danh mục và chưa dùng để lập lịch.</p>
      {source && <p className="text-xs text-text-secondary mt-2">{source.scopeDescription} <a className="underline" href={source.licenseUrl} target="_blank" rel="noopener noreferrer">{source.license}</a></p>}</div>
    <div className="flex flex-wrap gap-2">
      <button type="button" className="btn-primary" disabled={busy || active || !source?.enabled} onClick={() => task(async () => {
        await axiosClient.post('/knowledge-graph/ingestion/jobs', { limit: 30 })
      })}>{active ? 'Đợt thu thập đang chạy' : 'Bắt đầu thu thập'}</button>
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => { setPollFailures(0); task(async () => {}) }}>Tải lại tiến độ</button>
      <button type="button" className="btn-secondary" disabled={busy || active || queue.total === 0} onClick={() => task(async () => {
        await axiosClient.post('/knowledge-graph/ingestion/reprocess'); setDetail(null)
      })}>Trích xuất lại snapshot đã lưu</button>
    </div>
    {source && !source.enabled && <p className="text-sm text-text-secondary">Bộ thu thập đang tắt trên máy chủ.</p>}
    {jobs.slice(0, 3).map(run => <div key={run.job.id} className="border border-border rounded-xl p-3 flex flex-wrap justify-between items-center gap-3 text-sm">
      <div><p className="font-medium">{run.mode === 'snapshot_reparse' ? 'Trích xuất lại snapshot' : 'Thu thập nguồn'} · {states[run.job.status] || run.job.status} · {run.processed}/{run.total || 'đang tìm'} địa điểm</p>
        <p className="text-text-secondary">{run.unchanged} giữ nguyên · {run.quarantined} cần kiểm tra kỹ · {run.failed} lỗi</p>
        {run.job.nextAttemptAt && <p>Thử lại sau: {utcTime(run.job.nextAttemptAt)}</p>}
        {run.job.lastErrorCode && <p className="text-text-secondary">{errors[run.job.lastErrorCode] || run.job.lastErrorCode}</p>}</div>
      {!run.job.completedAt && <button type="button" className="btn-secondary" disabled={busy} onClick={() => task(async () => {
        await axiosClient.post(`/knowledge-graph/ingestion/jobs/${run.job.id}/cancel`)
      })}>Dừng đợt này</button>}
    </div>)}
    </KnowledgeDisclosure>
    <div className="flex flex-wrap items-center justify-between gap-3"><h4 className="font-medium">Dữ liệu chờ đối chiếu ({queue.total})</h4>
      <button type="button" className="btn-secondary" disabled={busy} onClick={showAll}>Hiện tất cả địa điểm</button>
      <select className="input" aria-label="Lọc dữ liệu nguồn" value={filter} disabled={busy} onChange={e => { setFilter(e.target.value); setPage(1); setDetail(null) }}>
        <option value="">Tất cả trạng thái</option><option value="pending">Chờ đối chiếu</option><option value="quarantined">Cần kiểm tra kỹ</option>
      </select></div>
    <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={history} disabled={busy} onChange={e => { setHistory(e.target.checked); setPage(1); setDetail(null) }} />Hiển thị cả lịch sử trích xuất</label>
    <form className="flex flex-wrap gap-2" onSubmit={e => { e.preventDefault(); setNameQuery(searchInput.trim()); setPage(1); setDetail(null) }}>
      <input aria-label="Tìm tên trong dữ liệu Wikidata" className="input flex-1 min-w-0" maxLength={200} value={searchInput}
        placeholder="Tên địa điểm, ví dụ Dinh I hoặc Dinh 1" onChange={e => setSearchInput(e.target.value)} />
      <button className="btn-secondary" disabled={busy}>Tìm trong hàng chờ</button>
      {nameQuery && <button type="button" className="btn-secondary" disabled={busy} onClick={() => { setSearchInput(''); setNameQuery(''); setPage(1); setDetail(null) }}>Xóa tìm kiếm</button>}
    </form>
    {(nameQuery || filter) && <p role="status" className="text-sm text-text-secondary">Đang lọc{ nameQuery ? ` theo tên “${nameQuery}”` : ''}{filter ? ` · ${filter === 'pending' ? 'Chờ đối chiếu' : 'Cần kiểm tra kỹ'}` : ''}. Bấm “Hiện tất cả địa điểm” để xem lại toàn bộ hàng chờ.</p>}
    {!history && <p className="text-xs text-text-secondary">Đang hiển thị bản trích xuất được ghi nhận gần nhất của mỗi địa điểm; các bản cũ vẫn được giữ trong lịch sử.</p>}
    {queue.items.length === 0 && <p className="text-sm text-text-secondary">{nameQuery ? 'Không có mục khớp tên và số thứ tự trong hàng chờ này.' : 'Chưa có dữ liệu trong bộ lọc này. Dữ liệu thiếu hoặc nguồn lỗi sẽ không được AI tự bổ sung.'}</p>}
    <ul className="divide-y divide-border">{queue.items.map(candidate => <li key={candidate.id} className="py-3 flex flex-wrap justify-between items-center gap-3">
      <div className="min-w-0"><p className="font-medium">{candidate.label}</p>
        <p className="text-xs text-text-secondary">{candidate.status === 'quarantined' ? 'Cần kiểm tra kỹ' : 'Chờ đối chiếu'} · {candidate.externalId} · phiên bản {candidate.sourceRevision} · {candidate.parserVersion}</p>
        <p className="text-xs text-text-secondary mt-1">{notes(candidate.diagnosticsJson)}</p></div>
      <button type="button" className="btn-secondary text-sm" disabled={busy} onClick={() => task(async () => {
        setDetail(await axiosClient.get<Detail>(`/knowledge-graph/ingestion/staging/${candidate.id}`))
      })}>Xem dữ liệu và bằng chứng</button>
    </li>)}</ul>
    {queue.total > queue.pageSize && <div className="flex items-center gap-3 text-sm">
      <button type="button" className="btn-secondary" disabled={busy || page <= 1} onClick={() => setPage(p => p - 1)}>Trước</button>
      <span>Trang {page}/{Math.ceil(queue.total / queue.pageSize)}</span>
      <button type="button" className="btn-secondary" disabled={busy || page * queue.pageSize >= queue.total} onClick={() => setPage(p => p + 1)}>Sau</button>
    </div>}
    {detail && <article className="border border-border rounded-xl p-4 space-y-3">
      <h4 className="font-semibold">{detail.candidate.label}</h4><p className="text-sm text-text-secondary">{detail.warning}</p>
      <p className="text-sm text-text-secondary">{notes(detail.candidate.diagnosticsJson)}</p>
      <p className="text-xs text-text-secondary">Đã tải: {utcTime(detail.source.fetchedAt)} · phiên bản {detail.candidate.sourceRevision} · {detail.extraction.parserVersion}</p>
      <a className="underline text-sm" href={`https://www.wikidata.org/w/index.php?title=${encodeURIComponent(detail.candidate.externalId)}&oldid=${encodeURIComponent(detail.candidate.sourceRevision)}`} target="_blank" rel="noopener noreferrer">Mở đúng phiên bản Wikidata đã trích xuất</a>
      {detail.potentialMatches.length > 0 && <div className="text-sm"><p className="font-medium">Tên giống trong kho hiện có — chưa xác nhận cùng địa điểm:</p>
        <ul className="list-disc pl-5">{detail.potentialMatches.map(match => <li key={`${match.entityId}:${match.name}`}>{match.name} · {match.entityId.slice(0, 8)}</li>)}</ul></div>}
      <div className="overflow-x-auto"><table className="w-full text-sm text-left">
        <thead><tr className="border-b border-border"><th className="p-2">Thông tin</th><th className="p-2">Giá trị trích xuất</th><th className="p-2">Bằng chứng trong dữ liệu gốc</th></tr></thead>
        <tbody>{detail.facts.map(({ fact, locator, sourceValue }, index) => <tr key={`${fact.fieldCode}:${index}`} className="border-b border-border align-top">
          <td className="p-2">{fields[fact.fieldCode] || fact.fieldCode}{fact.language && ` (${fact.language})`}</td>
          <td className="p-2 break-words">{factValue(fact)}<p className="text-xs text-text-secondary">{notes(fact.diagnosticsJson)}</p></td>
          <td className="p-2"><details><summary className="cursor-pointer underline">Xem đoạn nguồn</summary><pre className="whitespace-pre-wrap break-words text-xs mt-2 max-w-lg">{sourceValue || 'Chưa truy xuất được đoạn nguồn.'}</pre><p className="text-xs text-text-secondary break-all mt-1">{locator}</p></details></td>
        </tr>)}</tbody>
      </table></div>
    </article>}
    <KnowledgeDisclosure title="Đối chiếu và duyệt các mục trên trang">
      <KnowledgePublicationPanel key={`${page}:${filter}:${history}:${nameQuery}`} candidates={queue.items} />
    </KnowledgeDisclosure>
    <p className="text-xs text-text-secondary">Chưa thu thập giá, giờ mở cửa hoặc tình trạng hoạt động thực tế. Không tải ảnh, bài viết Wikipedia hay website được dẫn liên kết.</p>
  </div>
}
