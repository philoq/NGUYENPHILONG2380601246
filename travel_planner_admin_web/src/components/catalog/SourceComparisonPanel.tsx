'use client'

import { useEffect, useState } from 'react'
import Link from 'next/link'
import axiosClient from '@/lib/axiosClient'
import { catalogApi, type CatalogEntry } from '@/lib/locationCatalog'
import type { PlannerReadinessRow } from './KnowledgePlannerReadinessPanel'
import { addressProposalReasons, type AddressProposalItem } from './AddressProposalPreview'
import { qualityLabel, differenceLabels, type QualityDetail, type QualityQueue, type QualityTask } from './KnowledgeQualityPanel'
import { fieldText, readableValue, sourceUpdateReasons, type SourceUpdatePage, type SourceUpdateRow } from './KnowledgeUpdatesPanel'
import PhotonFieldReview from './PhotonFieldReview'

const addressPath = '/knowledge-graph/quality/address-discovery'
const filters = {
  all: 'Tất cả',
  missing: 'Thiếu bằng chứng',
  review: 'Có đề xuất',
  conflict: 'Mâu thuẫn nguồn',
} as const
type Filter = keyof typeof filters
type AddressTask = { catalogId: number; name: string; due: boolean; supported: boolean; nextAt?: string | null; gaps: string[] }
type PlaceRow = {
  id: number
  name: string
  quality?: QualityTask
  address?: AddressTask
  proposal?: AddressProposalItem
  updates: SourceUpdateRow[]
  readiness?: PlannerReadinessRow
  state: Exclude<Filter, 'all'>
}

const conflicts = new Set([
  'address_conflict', 'existing_component_conflict', 'reviewed_address_difference', 'branch_identity_requires_review',
  'identity_conflict', 'multiple_candidates', 'kind_mismatch', 'entity_scope_difference',
  'source_identity_conflict', 'source_candidates_ambiguous', 'published_identity_caution', 'revision_content_conflict',
])
const searchKey = (text: string) => text.toLowerCase().replace(/đ/g, 'd').normalize('NFD').replace(/[\u0300-\u036f]/g, '')

export function mergePlaces(quality: QualityTask[], addresses: AddressTask[], proposals: AddressProposalItem[], updates: SourceUpdateRow[], readiness: PlannerReadinessRow[] = []) {
  const places = new Map<number, PlaceRow>()
  function row(id: number, name: string) {
    let place = places.get(id)
    if (!place) {
      place = { id, name, updates: [], state: 'missing' }
      places.set(id, place)
    }
    return place
  }
  quality.filter(item => item.state !== 'unchanged').forEach(item => { row(item.catalogId, item.name).quality = item })
  addresses.forEach(item => { row(item.catalogId, item.name).address = item })
  proposals.filter(item => item.group !== 'applied' && item.group !== 'covered')
    .forEach(item => { row(item.catalogId, item.name).proposal = item })
  updates.forEach(item => {
    if (item.catalogId && item.status !== 'unchanged') row(item.catalogId, item.label || `Địa điểm #${item.catalogId}`).updates.push(item)
  })
  readiness.filter(item => item.holdReason || item.identityCaution || [item.hours, item.price, item.access].some(value => value !== 'valid'))
    .forEach(item => { row(item.catalogId, item.name).readiness = item })
  const rows = Array.from(places.values())
  for (const place of rows) {
    const hasConflict = [...(place.proposal?.reasons ?? []), ...(place.quality?.issues ?? []),
      place.quality?.difference?.category ?? '', ...place.updates.flatMap(update => update.reasons)].some(reason => conflicts.has(reason)) ||
      place.updates.some(update => update.fields.some(field => field.status === 'conflicted'))
    if (hasConflict) place.state = 'conflict'
    else if (place.proposal?.group === 'review' || place.quality?.state === 'needs_review' ||
      place.updates.some(update => update.status === 'review_changes')) place.state = 'review'
  }
  const order = { conflict: 0, review: 1, missing: 2 }
  return rows.sort((a, b) => order[a.state] - order[b.state] || a.id - b.id)
}

async function sourceUpdates(signal: AbortSignal) {
  const items: SourceUpdateRow[] = []
  let after: string | undefined
  for (let index = 0; index < 10; index++) {
    const page = await axiosClient.get<SourceUpdatePage>('/knowledge-graph/updates/preview', { params: { after, limit: 30 }, signal })
    items.push(...page.items)
    if (!page.hasNext) return { items, partial: false }
    if (!page.nextCursor || page.nextCursor === after) break
    after = page.nextCursor
  }
  return { items, partial: true }
}

export default function SourceComparisonPanel({ readiness = [] }: { readiness?: PlannerReadinessRow[] }) {
  const [rows, setRows] = useState<PlaceRow[] | null>(null)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  const [busy, setBusy] = useState(true)
  const [filter, setFilter] = useState<Filter>('all')
  const [query, setQuery] = useState('')
  const [selected, setSelected] = useState<number | null>(null)
  const reload = () => setRefresh(value => value + 1)

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    setBusy(true)
    setError('')
    Promise.allSettled([
      axiosClient.get<QualityQueue>('/knowledge-graph/quality/tasks', { params: { pageSize: 200 }, signal }),
      axiosClient.get<{ items: AddressTask[] }>(addressPath + '/queue', { signal }),
      axiosClient.get<{ items: AddressProposalItem[] }>(addressPath + '/proposal-preview', { signal }),
      sourceUpdates(signal),
    ]).then(([quality, address, proposals, updates]) => {
      if (signal.aborted) return
      const incomplete = [quality, address, proposals, updates].some(result => result.status === 'rejected') ||
        (updates.status === 'fulfilled' && updates.value.partial) ||
        (quality.status === 'fulfilled' && quality.value.total > quality.value.items.length)
      setRows(mergePlaces(
        quality.status === 'fulfilled' ? quality.value.items : [],
        address.status === 'fulfilled' ? address.value.items : [],
        proposals.status === 'fulfilled' ? proposals.value.items : [],
        updates.status === 'fulfilled' ? updates.value.items : [],
      ))
      if (incomplete) setError('Một phần dữ liệu chưa tải được hoặc vượt giới hạn hiển thị. Tải lại hoặc xem danh sách đầy đủ trong Công cụ nâng cao.')
      setBusy(false)
    })
    return () => controller.abort()
  }, [refresh])

  const readinessById = new Map(mergePlaces([], [], [], [], readiness).map(row => [row.id, row]))
  const combined = rows?.map(row => ({ ...row, readiness: readinessById.get(row.id)?.readiness })) ?? []
  const existingIds = new Set(combined.map(row => row.id))
  const visible = rows && [...combined, ...Array.from(readinessById.values()).filter(row => !existingIds.has(row.id))].filter(row => (filter === 'all' || row.state === filter) &&
    searchKey(`${row.name} #${row.id}`).includes(searchKey(query.trim())))
  return <section className="card space-y-4 p-4 sm:p-5">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 className="text-lg font-semibold">Địa điểm cần xử lý</h2>
      <button type="button" className="btn-secondary text-sm" disabled={busy} onClick={reload}>Tải lại</button>
    </div>
    <div className="flex flex-wrap gap-2">
      <input className="input min-w-0 flex-1" aria-label="Lọc theo tên hoặc mã địa điểm" placeholder="Tên hoặc mã địa điểm"
        value={query} onChange={event => setQuery(event.target.value)} />
      <select className="input" aria-label="Lọc theo trạng thái" value={filter} onChange={event => setFilter(event.target.value as Filter)}>
        {Object.entries(filters).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
      </select>
    </div>
    {busy && <p role="status" className="text-sm text-text-secondary">Đang tải hồ sơ đối chiếu…</p>}
    {error && <p role="alert" className="text-sm text-danger">{error}</p>}
    {!busy && visible?.length === 0 && !error && <p className="text-sm text-text-secondary">Chưa có hồ sơ phù hợp.</p>}
    {!!visible?.length && <ul className="divide-y divide-border">
      {visible.map(row => <li key={row.id} className="space-y-3 py-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div><p className="font-semibold">{row.name}</p><p className="text-sm text-text-secondary">{filters[row.state]}</p></div>
          <button type="button" className="btn-secondary text-sm" aria-expanded={selected === row.id} aria-controls={`source-place-${row.id}`}
            onClick={() => setSelected(current => current === row.id ? null : row.id)}>{selected === row.id ? 'Đóng hồ sơ' : 'Mở hồ sơ'}</button>
        </div>
        {selected === row.id && <>
          {row.readiness && <p className="text-sm text-text-secondary">
            {[
              row.readiness.hours !== 'valid' && 'Giờ mở cửa chưa đủ bằng chứng phù hợp',
              row.readiness.price !== 'valid' && 'Giá chưa đủ bằng chứng phù hợp',
              row.readiness.access !== 'valid' && 'Lối vào chưa đủ bằng chứng phù hợp',
              row.readiness.holdReason && 'Địa điểm đang được giữ lại khi lập lịch',
              row.readiness.identityCaution && 'Cần đối chiếu danh tính địa điểm',
            ].filter(Boolean).join(' · ')}
          </p>}
          <PlaceComparison row={row} reload={reload} />
        </>}
      </li>)}
    </ul>}
  </section>
}

function PlaceComparison({ row, reload }: { row: PlaceRow; reload: () => void }) {
  const [entry, setEntry] = useState<CatalogEntry | null>(null)
  const [staging, setStaging] = useState<QualityDetail | null>(null)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const [finding, setFinding] = useState(false)
  const [loading, setLoading] = useState(true)
  const stagingId = row.quality?.stagingRunId

  useEffect(() => {
    let active = true
    setLoading(true)
    setError('')
    setStaging(null)
    Promise.allSettled([
      catalogApi.entry(row.id),
      stagingId ? axiosClient.get<QualityDetail>(`/knowledge-graph/supplemental/osm/staging/${stagingId}`) : Promise.resolve(null),
    ]).then(([catalog, source]) => {
      if (!active) return
      setEntry(catalog.status === 'fulfilled' ? catalog.value : null)
      setStaging(source.status === 'fulfilled' ? source.value : null)
      if (catalog.status === 'rejected' || source.status === 'rejected') setError('Chưa tải được một phần hồ sơ.')
      setLoading(false)
    })
    return () => { active = false }
  }, [row.id, stagingId])

  async function findSource() {
    setFinding(true)
    setError('')
    setMessage('')
    try {
      const response = await axiosClient.post<{ processed: number }>(addressPath + '/run',
        { catalogIds: [row.id], limit: 1 }, { timeout: 180000 })
      setMessage(response.processed ? 'Đã đối chiếu nguồn cho địa điểm này.' : 'Đang dùng kết quả đối chiếu gần nhất.')
      reload()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Chưa tìm được bằng chứng.')
    } finally {
      setFinding(false)
    }
  }

  const { proposal } = row
  const currentHouseNumber = proposal?.currentHouseNumber || entry?.draft.houseNumber
  const currentStreet = proposal?.currentStreet || entry?.draft.street
  const details = Array.from(new Set(proposal?.reasons.map(reason => addressProposalReasons[reason]).filter(Boolean)))
  const gaps = Array.from(new Set([...(row.address?.gaps ?? []), ...(row.quality?.issues ?? [])]))
  return <div id={`source-place-${row.id}`} className="space-y-3 rounded-xl border border-border bg-background p-3 text-sm sm:p-4">
    {loading && <p role="status">Đang tải hồ sơ…</p>}
    {error && <p role="alert" className="text-danger">{error}</p>}
    {message && <p role="status">{message}</p>}
    <dl className="grid gap-3 sm:grid-cols-2">
      <div><dt className="font-semibold">Đang có</dt>
        <dd>{proposal?.currentAddress || entry?.draft.address || (loading ? 'Đang tải…' : 'Chưa có địa chỉ để hiển thị.')}</dd>
        {(currentHouseNumber || currentStreet) && <dd className="text-text-secondary">{currentHouseNumber && `Số nhà ${currentHouseNumber}`}{currentHouseNumber && currentStreet && ' · '}{currentStreet}</dd>}
        {entry?.draft.sourceUrl.startsWith('https://') && <dd><a className="underline" href={entry.draft.sourceUrl} target="_blank" rel="noreferrer">Nguồn của danh mục</a></dd>}
      </div>
      <div><dt className="font-semibold">Nguồn đề xuất</dt>
        <dd>{proposal?.proposed?.address || (proposal?.sources.length ? 'Xem các địa chỉ được nguồn ghi bên dưới.' : 'Chưa có đề xuất địa chỉ đủ điều kiện.')}</dd>
        {proposal?.proposed?.houseNumber && <dd className="text-text-secondary">Số nhà {proposal.proposed.houseNumber} · {proposal.proposed.street}</dd>}
        {proposal?.proposed && <dd><a className="underline" href={proposal.proposed.url} target="_blank" rel="noreferrer">Mở nguồn đề xuất</a></dd>}
      </div>
    </dl>
    {!!gaps.length && <p className="text-text-secondary">{gaps.map(gap => gap === 'address_not_reviewed' ? 'Địa chỉ chưa được đối chiếu' : qualityLabel(gap)).join(' · ')}</p>}
    {!!details.length && <ul className="list-disc space-y-1 pl-5">{details.map(detail => <li key={detail}>{detail}</li>)}</ul>}
    {!!proposal?.sources.length && <ul className="space-y-2 border-t border-border pt-3">
      {proposal.sources.map((source, index) => <li key={`${source.url}-${index}`}>
        <a className="underline" href={source.url} target="_blank" rel="noreferrer">{source.name}</a>
        <p>{source.role === 'approach_road_reference' ? `Đường tiếp cận tham khảo · ${source.street}` : source.address}</p>
      </li>)}
    </ul>}
    {staging && <details className="border-t border-border pt-2">
      <summary className="cursor-pointer font-semibold">{row.quality?.state === 'needs_review' ? 'Xem đề xuất từ Photon' : 'So sánh với Photon'}</summary>
      {staging.readable && staging.report ? <div className="space-y-2 pt-2">
        <a className="underline" href={staging.report.licenseUrl} target="_blank" rel="noreferrer">{staging.report.attribution}</a>
        {staging.difference && <p>{differenceLabels[staging.difference.category]}</p>}
        {!staging.proposals.length && <p>Chưa tìm được ứng viên phù hợp.</p>}
        {staging.proposals.map(candidate => <div key={candidate.id} className="space-y-2 border-t border-border pt-2">
          <a className="underline" href={candidate.body.candidate.source.sourceUrl} target="_blank" rel="noreferrer">{candidate.body.candidate.source.name}</a>
          {candidate.body.changes.map(change => <p key={change.field}>{qualityLabel(change.field)} · {change.before || 'Chưa có'} → {change.proposed || 'Nguồn chưa ghi'}</p>)}
          {row.quality?.state === 'needs_review' && <PhotonFieldReview proposalId={candidate.id} catalogId={row.id} />}
        </div>)}
      </div> : <p className="pt-2">Bằng chứng hết hạn hoặc chưa đủ quyền đọc.</p>}
    </details>}
    {row.updates.map(update => <details key={update.externalId} className="border-t border-border pt-2">
      <summary className="cursor-pointer font-semibold">Thay đổi từ Wikidata · {update.externalId}</summary>
      {!!update.reasons.length && <p className="mt-2">{sourceUpdateReasons(update.reasons)}</p>}
      {update.fields.filter(field => field.status !== 'unchanged').map(field => <p key={field.field} className="mt-2">
        <strong>{fieldText[field.field] || field.field}</strong> · {field.before.map(readableValue).join(' · ') || 'Chưa có'} → {field.after.map(readableValue).join(' · ') || 'Nguồn chưa ghi'}
        {field.status === 'conflicted' && <span className="text-danger"> · Mâu thuẫn</span>}
      </p>)}
      {/^Q\d+$/.test(update.externalId) && <a className="mt-2 inline-block underline" href={`https://www.wikidata.org/wiki/${update.externalId}`} target="_blank" rel="noreferrer">Mở Wikidata</a>}
    </details>)}
    <div className="flex flex-wrap items-center gap-2 border-t border-border pt-3">
      {proposal?.group === 'review' ? <Link className="btn-primary inline-flex text-sm"
        href={`/catalog?addressProposal=${encodeURIComponent(proposal.runId)}#catalog-edit-form`}>Mở đề xuất để duyệt</Link>
        : row.address?.due ? <button type="button" className="btn-primary text-sm" onClick={findSource} disabled={finding}>
          {finding ? 'Đang tìm bằng chứng…' : 'Tìm bằng chứng'}
        </button> : null}
      {proposal?.group !== 'review' && row.address && !row.address.due && <span className="text-text-secondary">
        {!row.address.supported ? 'Chưa có nguồn phù hợp để tìm tự động.' : row.address.nextAt
          ? `Có thể tìm lại từ ${new Date(/(?:Z|[+-]\d\d:\d\d)$/i.test(row.address.nextAt) ? row.address.nextAt : row.address.nextAt + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}.`
          : 'Tìm bằng chứng chưa khả dụng.'}
      </span>}
      <Link className="btn-secondary inline-flex text-sm" href={`/catalog#catalog-entry-${row.id}`}>Mở hồ sơ duyệt</Link>
    </div>
  </div>
}
