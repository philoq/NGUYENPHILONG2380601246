'use client'

import { useEffect, useRef, useState } from 'react'
import Link from 'next/link'
import { catalogApi, type CatalogPlace } from '@/lib/locationCatalog'
import axiosClient from '@/lib/axiosClient'
import KnowledgeIngestionPanel from './KnowledgeIngestionPanel'
import OpeningHoursDiscoveryPanel from './OpeningHoursDiscoveryPanel'
import KnowledgeOperatingPanel from './KnowledgeOperatingPanel'
import KnowledgePricingPanel from './KnowledgePricingPanel'
import KnowledgeAccessPanel from './KnowledgeAccessPanel'
import KnowledgeDisclosure from './KnowledgeDisclosure'
import AdvancedSourceTools from './AdvancedSourceTools'
import KnowledgeDecisionPanel from './KnowledgeDecisionPanel'
import KnowledgeControlledPublicationPanel from './KnowledgeControlledPublicationPanel'
import KnowledgeOperationsPanel from './KnowledgeOperationsPanel'
import KnowledgeRetentionPanel from './KnowledgeRetentionPanel'
import KnowledgePlannerReadinessPanel, { type PlannerReadinessRow } from './KnowledgePlannerReadinessPanel'
import KnowledgeDatanlaEvidencePanel from './KnowledgeDatanlaEvidencePanel'
import SourceComparisonPanel from './SourceComparisonPanel'
import AiOperationsPanel from './AiOperationsPanel'

type Status = { ready: boolean; contractVersion: string; ingestionAvailable?: boolean; entities?: number; bindings?: number; assertions?: number; evidenceFragments?: number; message?: string }
type Preview = { previewHash: string; catalogEntries: number; properties: number; newEntities: number; updatedEntities: number; unchangedEntities: number; uncataloguedLocations: number; catalogAuditRecords: number; catalogProposals: number; conflicts: string[] }
type ImportResult = { committed: boolean; preview: Preview; importedRecords: number; unchangedRecords: number }
type Entity = { id: string; name: string; typeCode: string; lifecycle?: string; legacyBindings?: { legacyTable: string; legacyId: number }[] }
type Assertion = { id: string; subjectId: string; predicateCode: string; objectId: string | null; scalarText: string | null; scalarInteger: number | null; unitCode: string | null; reviewState: string; recordedTo: string | null; knowledgeClass: string }
type Detail = { entity: Omit<Entity, 'name'>; displayName?: string; legacyBindings?: Entity['legacyBindings']; names: { entityId: string; text: string; nameKind?: string }[]; addresses: { entityId: string; displayText: string }[];
  positions?: { entityId: string; latitude: number; longitude: number; role: string }[];
  accessPoints?: { entityId: string; accessKind: string; status: string; mode: string }[];
  assertions: { assertion: Assertion; evidence: { evidenceId: string; basis: string; referenceUrl: string | null; legacyReviewedOn: string | null; reviewNoteJson?: string | null }[] }[]; warning: string }
const predicateNames: Record<string, string> = { NAMED_AS: 'Tên gọi', HAS_ADDRESS: 'Địa chỉ', HAS_POSITION: 'Tọa độ', HAS_ACCESS_POINT: 'Điểm tiếp cận', SERVES_BRANCH: 'Phục vụ chi nhánh', LEGACY_KIND: 'Phân loại ban đầu', PLANNING_AREA_LABEL: 'Khu vực gợi ý', SUGGESTED_VISIT_MINUTES: 'Thời lượng gợi ý' }

export default function KnowledgeGraphPanel() {
  const [readiness, setReadiness] = useState<PlannerReadinessRow[]>([])
  const [status, setStatus] = useState<Status | null>(null)
  const [preview, setPreview] = useState<Preview | null>(null)
  const [entities, setEntities] = useState<Entity[] | null>(null)
  const [places, setPlaces] = useState<CatalogPlace[]>([])
  const [selectedPlace, setSelectedPlace] = useState<CatalogPlace | null>(null)
  const [unlinked, setUnlinked] = useState(false)
  const [detail, setDetail] = useState<Detail | null>(null)
  const [detailView, setDetailView] = useState<'info' | 'hours' | 'pricing' | 'access'>('info')
  const detailRef = useRef<HTMLDivElement>(null)
  const [query, setQuery] = useState('')
  const [city, setCity] = useState('')
  const [destinations, setDestinations] = useState<string[]>([])
  const [destinationError, setDestinationError] = useState('')
  const [browse, setBrowse] = useState<{ city: string; page: number; hasNext: boolean } | null>(null)
  useEffect(() => {
    let active = true
    axiosClient.get<string[]>('/location-catalog/search-destinations')
      .then(rows => { if (active) setDestinations(rows) })
      .catch((e: Error) => { if (active) setDestinationError(e.message) })
    return () => { active = false }
  }, [])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [bridgeError, setBridgeError] = useState('')
  const [message, setMessage] = useState('')
  useEffect(() => {
    if (detail) { detailRef.current?.scrollIntoView({ block: 'start' }); detailRef.current?.focus({ preventScroll: true }) }
  }, [detail])
  useEffect(() => {
    let active = true
    axiosClient.get<Status>('/knowledge-graph/status').then(result => { if (active) setStatus(result) })
      .catch((e: Error) => { if (active) setError(e.message) })
    return () => { active = false }
  }, [])
  useEffect(() => {
    let active = true
    const reload = async () => {
      try {
        const current = await axiosClient.get<Status>('/knowledge-graph/status')
        if (active) { setStatus(current); setEntities(null); setPlaces([]); setBrowse(null); setSelectedPlace(null); setUnlinked(false); setDetail(null); setPreview(null) }
      } catch (e) { if (active) setError((e as Error).message) }
    }
    window.addEventListener('catalog-changed', reload)
    return () => { active = false; window.removeEventListener('catalog-changed', reload) }
  }, [])
  async function task(work: () => Promise<void>, onError = setError) {
    setBusy(true); onError('')
    try { await work() } catch (e) { onError((e as Error).message) } finally { setBusy(false) }
  }
  async function browseDestination(destination: string, page: number) {
    const result = await axiosClient.get<{ items: CatalogPlace[]; page: number; hasNext: boolean }>('/location-catalog/browse-destination', { params: { city: destination, page } })
    setDetail(null)
    setSelectedPlace(null)
    setUnlinked(false)
    setEntities([])
    setPlaces(result.items)
    setBrowse({ city: destination, page: result.page, hasNext: result.hasNext })
  }

  const current = detail?.assertions.filter(row => row.assertion.subjectId === detail.entity.id && !row.assertion.recordedTo) ?? []
  const addresses = detail?.addresses.filter(address => current.some(({ assertion }) =>
    assertion.predicateCode === 'HAS_ADDRESS' && assertion.objectId === address.entityId)) ?? []
  const approvedAddressIds = new Set(current.filter(({ assertion }) =>
    assertion.predicateCode === 'HAS_ADDRESS' && assertion.reviewState === 'validated').map(row => row.assertion.objectId))
  const names = detail?.names.filter(name => current.some(({ assertion }) =>
    assertion.predicateCode === 'NAMED_AS' && assertion.objectId === name.entityId)) ?? []
  const displayedName = names.find(name => name.nameKind === 'primary' && name.text === detail?.displayName) ??
    names.find(name => name.nameKind === 'primary')
  const detailName = displayedName?.text || detail?.displayName || 'Thông tin địa điểm'
  const named = displayedName && current.some(({ assertion }) => assertion.predicateCode === 'NAMED_AS' &&
    assertion.reviewState === 'validated' && assertion.objectId === displayedName.entityId)
  const sources = Array.from(new Set(current
    .filter(row => row.assertion.predicateCode === 'NAMED_AS' || row.assertion.predicateCode === 'HAS_ADDRESS')
    .flatMap(row => row.evidence.map(evidence => evidence.referenceUrl))
    .filter((url): url is string => !!url?.startsWith('https://'))))
  function syncCatalog(commit: boolean) {
    setMessage('')
    task(async () => {
      const result = await axiosClient.post<ImportResult>('/knowledge-graph/bridge',
        commit ? { commit, previewHash: preview?.previewHash } : { commit })
      setPreview(commit ? null : result.preview)
      if (commit) {
        setDetail(null)
        setEntities(null)
        setMessage(`Đã đồng bộ ${result.importedRecords} bản ghi. ${result.unchangedRecords} bản ghi giữ nguyên.`)
        setStatus(await axiosClient.get<Status>('/knowledge-graph/status'))
      }
    }, value => {
      setBridgeError(value)
      if (value) setPreview(null)
    })
  }
  const canSearch = query.trim().length >= 2 || (!!city && !query.trim())
  return <>
    <section id="catalog-search" aria-labelledby="knowledge-search-title" className="card space-y-4 p-4 sm:p-6">
    <h2 id="knowledge-search-title" className="text-lg font-semibold">Tìm địa điểm trong database</h2>
    {error && <p role="alert" className="text-danger text-sm">{error}</p>}
    {status && !status.ready && <p role="status" className="text-sm text-text-secondary">{status.message || 'Kho tri thức chưa sẵn sàng. Mở Quản lý dữ liệu để kiểm tra.'}</p>}
    {destinationError && <p role="status" className="text-sm text-text-secondary">Chưa tải được bộ lọc điểm đến. {destinationError}</p>}
    <form className="grid gap-2 sm:grid-cols-[minmax(0,12rem)_minmax(0,1fr)_auto]" onSubmit={e => {
      e.preventDefault()
      if (busy || !canSearch) return
      task(async () => {
        setDetail(null)
        setEntities(null)
        setPlaces([])
        setSelectedPlace(null)
        setUnlinked(false)
        setBrowse(null)
        const term = query.trim()
        if (city) {
          if (!term) await browseDestination(city, 1)
          else {
            setPlaces(await catalogApi.search(term, city))
            setEntities([])
          }
          return
        }
        const [catalog, knowledge] = await Promise.allSettled([
          catalogApi.search(term),
          status?.ready
            ? axiosClient.get<Entity[]>('/knowledge-graph/entities', { params: { query: term, limit: 30 } })
            : Promise.resolve([] as Entity[]),
        ])
        if (catalog.status === 'fulfilled') setPlaces(catalog.value)
        if (knowledge.status === 'fulfilled') setEntities(knowledge.value)
        const failed = [
          catalog.status === 'rejected' && 'danh mục',
          (knowledge.status === 'rejected' || !status?.ready) && 'Kho tri thức',
        ].filter(Boolean)
        if (failed.length) setError('Chưa đọc được kết quả từ ' + failed.join(' và ') + '.')
      })
    }}>
      <select aria-label="Điểm đến" className="input" disabled={busy} value={city} onChange={e => setCity(e.target.value)}>
        <option value="">Tất cả điểm đến</option>
        {destinations.map(destination => <option key={destination}>{destination}</option>)}
      </select>
      <input aria-label="Tên hoặc địa chỉ" className="input min-w-0 flex-1" minLength={2} maxLength={200} placeholder="Nhập tên, tên thay thế hoặc địa chỉ" disabled={busy} value={query} onChange={e => setQuery(e.target.value)} />
      <button className="btn-primary whitespace-nowrap" disabled={busy || !canSearch}>Tìm địa điểm</button>
    </form>
    {entities?.length === 0 && places.length === 0 && !error && <p role="status" className="text-sm text-text-secondary">Chưa thấy địa điểm phù hợp. Bạn có thể thử tên khác hoặc vào Thêm địa điểm → Thêm tự động.</p>}
    {!!places.length && <ul className="divide-y divide-border">
      {places.map(place => <li key={place.catalogId} className="flex flex-wrap items-center justify-between gap-2 py-2">
        <div><p className="font-medium">{place.name}</p><p className="text-sm text-text-secondary">{place.address || place.city}</p></div>
        <button type="button" className="btn-secondary text-sm" disabled={busy} onClick={() => task(async () => {
          setSelectedPlace(place)
          setUnlinked(false)
          setDetail(null)
          setDetailView('info')
          try {
            const record = await axiosClient.get<Detail>('/knowledge-graph/legacy/LocationCatalogEntries/' + place.catalogId)
            setDetail({ ...record, displayName: place.name })
          } catch (e) {
            if ((e as Error).message === 'Bản ghi này chưa được ánh xạ sang đồ thị.') setUnlinked(true)
            else throw e
          }
        })}>Mở hồ sơ</button>
      </li>)}
    </ul>}
    {browse && <nav aria-label="Phân trang địa điểm" className="flex flex-wrap items-center gap-3">
      <button type="button" className="btn-outline" disabled={busy || browse.page === 1} onClick={() => task(() => browseDestination(browse.city, browse.page - 1))}>Trang trước</button>
      <span className="text-sm" role="status">{browse.city} · Trang {browse.page}</span>
      <button type="button" className="btn-outline" disabled={busy || !browse.hasNext} onClick={() => task(() => browseDestination(browse.city, browse.page + 1))}>Trang sau</button>
    </nav>}
    {!!entities?.length && <ul className="divide-y divide-border">
      {entities.filter(entity => !entity.legacyBindings?.some(binding => places.some(place =>
        (binding.legacyTable === 'LocationCatalogEntries' && binding.legacyId === place.catalogId) ||
        (binding.legacyTable === 'Locations' && binding.legacyId === place.locationId)))).map(entity => <li key={entity.id} className="py-2 flex flex-wrap items-center justify-between gap-2">
        <div><p className="font-medium">{entity.name || 'Chưa có tên'}{entity.lifecycle === 'retired' && <span className="text-xs text-text-secondary ml-2">Hồ sơ đã ngừng sử dụng</span>}</p>
          <p className="text-xs text-text-secondary">{entity.typeCode === 'BusinessBranch' ? 'Cơ sở / chi nhánh' : 'Địa điểm'}</p></div>
        <button type="button" className="btn-secondary text-sm" disabled={busy} onClick={() => task(async () => {
          setDetail(null)
          setDetailView('info')
          const record = await axiosClient.get<Detail>(`/knowledge-graph/entities/${entity.id}`)
          setSelectedPlace(null)
          setUnlinked(false)
          setDetail({ ...record, displayName: entity.name })
        })}>Mở hồ sơ</button>
      </li>)}
    </ul>}
    {selectedPlace && <div className="space-y-2 border-t border-border pt-3 text-sm">
      <h3 className="font-semibold">Hồ sơ danh mục</h3>
      <p>{selectedPlace.name} · {selectedPlace.address || selectedPlace.city}</p>
      <p>{selectedPlace.verificationScope === 'name_address' ? 'Đã đối chiếu tên và địa chỉ' : 'Đã đối chiếu tên'}</p>
      <div className="flex flex-wrap gap-3">
        <a className="underline" href={selectedPlace.sourceUrl} target="_blank" rel="noopener noreferrer">Nguồn danh mục</a>
        <Link className="underline" href={'/catalog#catalog-entry-' + selectedPlace.catalogId}>Mở hồ sơ duyệt</Link>
      </div>
      {unlinked && <p role="status">Chưa liên kết với Kho tri thức.</p>}
    </div>}
    {detail && <div ref={detailRef} tabIndex={-1} aria-label={detailName} className="border-t border-border pt-3 space-y-3 scroll-mt-24">
      <h3 className="font-semibold">{detailName}</h3>
      <nav aria-label="Nhóm thông tin địa điểm" className="flex flex-wrap gap-2">
        <button type="button" className={detailView === 'info' ? 'btn-primary text-sm' : 'btn-secondary text-sm'} aria-pressed={detailView === 'info'} onClick={() => setDetailView('info')}>Thông tin và nguồn</button>
        {detail.entity.typeCode === 'Place' && <button type="button" className={detailView === 'hours' ? 'btn-primary text-sm' : 'btn-secondary text-sm'} aria-pressed={detailView === 'hours'} onClick={() => setDetailView('hours')}>Giờ tham quan</button>}
        {['Place', 'BusinessBranch'].includes(detail.entity.typeCode) && <>
          <button type="button" className={detailView === 'pricing' ? 'btn-primary text-sm' : 'btn-secondary text-sm'} aria-pressed={detailView === 'pricing'} onClick={() => setDetailView('pricing')}>Giá và ngân sách</button>
          <button type="button" className={detailView === 'access' ? 'btn-primary text-sm' : 'btn-secondary text-sm'} aria-pressed={detailView === 'access'} onClick={() => setDetailView('access')}>Lối vào và tuyến</button>
        </>}
      </nav>
      {detailView === 'hours' && detail.entity.typeCode === 'Place' && <KnowledgeOperatingPanel key={detail.entity.id} entityId={detail.entity.id} />}
      {detailView === 'pricing' && ['Place', 'BusinessBranch'].includes(detail.entity.typeCode) && <KnowledgePricingPanel key={`pricing:${detail.entity.id}`} entityId={detail.entity.id} />}
      {detailView === 'access' && ['Place', 'BusinessBranch'].includes(detail.entity.typeCode) && <KnowledgeAccessPanel key={`access:${detail.entity.id}`} entityId={detail.entity.id} />}
      {detailView === 'info' && <>
      {(selectedPlace?.catalogId === 7 || detail.legacyBindings?.some(binding =>
        binding.legacyTable === 'LocationCatalogEntries' && binding.legacyId === 7)) &&
        <KnowledgeDisclosure title="Bằng chứng bổ sung"><KnowledgeDatanlaEvidencePanel /></KnowledgeDisclosure>}
      <dl className="space-y-2 text-sm">
        <div><dt className="font-semibold">Tên địa điểm</dt><dd>{named ? 'Đã duyệt tên trong hồ sơ.' : 'Tên chưa được duyệt trong hồ sơ.'}</dd></div>
        <div><dt className="font-semibold">Địa chỉ trong hồ sơ</dt>
          <dd>{addresses.length ? <ul className="space-y-1">{addresses.map(address => <li key={address.entityId}>
            {address.displayText}<span className="block text-xs text-text-secondary">{approvedAddressIds.has(address.entityId) ? 'Đã duyệt địa chỉ' : 'Địa chỉ chưa được duyệt'}</span>
          </li>)}</ul> : 'Chưa có địa chỉ hiện hành.'}</dd>
        </div>
        <div><dt className="font-semibold">Nguồn tham khảo</dt><dd>{sources.length ? <ul className="space-y-1">
          {sources.slice(0, 4).map(url => <li key={url}><a className="break-all underline" href={url} target="_blank" rel="noopener noreferrer">
            {url.replace(/^https:\/\//, '')}
          </a></li>)}
        </ul> : 'Chưa có liên kết nguồn hiện hành.'}</dd></div>
      </dl>
      {!!detail.accessPoints?.some(p => p.status === 'unknown') && <p className="text-sm text-text-secondary">Có điểm tiếp cận ứng viên chưa xác minh. Các điểm này chưa được dùng như cổng vào hoặc bãi đỗ ô tô đã kiểm chứng.</p>}
      <details className="space-y-2">
      <summary className="cursor-pointer text-sm font-semibold">Xem bằng chứng và trạng thái xác minh</summary>
      <p className="text-sm text-text-secondary">{detail.warning}</p>
      <div className="overflow-x-auto"><table className="w-full text-sm text-left">
        <thead><tr className="border-b border-border"><th className="p-2">Thông tin</th><th className="p-2">Giá trị</th><th className="p-2">Trạng thái</th><th className="p-2">Nguồn</th></tr></thead>
        <tbody>{detail.assertions.map(({ assertion: a, evidence }) => {
          const value = a.scalarText ?? (a.scalarInteger !== null ? `${a.scalarInteger} ${a.unitCode === 'minute' ? 'phút' : a.unitCode || ''}` :
            detail.names.find(n => n.entityId === a.objectId)?.text || detail.addresses.find(n => n.entityId === a.objectId)?.displayText ||
            (() => { const p = detail.positions?.find(p => p.entityId === a.objectId); return p ? `${p.latitude}, ${p.longitude} · ${p.role === 'centroid' ? 'Tâm vùng hiển thị' : p.role === 'viewpoint' ? 'Điểm ngắm cảnh' : p.role === 'entrance' ? 'Lối vào' : 'Điểm địa lý'}` : null })() ||
            (detail.accessPoints?.some(p => p.entityId === a.objectId) ? 'Điểm tiếp cận — xem thông tin liên kết bên dưới' : 'Nút liên kết'))
          return <tr key={a.id} className="border-b border-border align-top">
            <td className="p-2">{predicateNames[a.predicateCode] || a.predicateCode}</td><td className="p-2">{value}</td>
            <td className="p-2">{a.recordedTo ? 'Phiên bản cũ' : a.knowledgeClass === 'planning_assumption' ? 'Giả định lập lịch' : a.reviewState === 'validated' ? 'Giữ phạm vi duyệt cũ' : 'Chưa xác minh'}<br /><span className="text-xs text-text-secondary">Chưa công bố cho AI</span></td>
            <td className="p-2">{evidence.map(e => <div key={e.evidenceId} className="space-y-1"><span>{e.basis === 'manual_source_review' ? 'Ghi nhận đối chiếu của biên tập viên' : 'Bản ghi nội bộ'}</span>{e.referenceUrl?.startsWith('https://') && <a className="underline block" href={e.referenceUrl} target="_blank" rel="noopener noreferrer">Trang tham khảo</a>}
              {e.reviewNoteJson && <details><summary className="cursor-pointer underline">Xem vai trò điểm, nguồn và giới hạn xác minh</summary><pre className="whitespace-pre-wrap break-words text-xs max-w-lg">{e.reviewNoteJson}</pre></details>}</div>)}</td>
          </tr>
        })}</tbody>
      </table></div></details></>}
    </div>}
    </section>
    <KnowledgeDisclosure title="Quản lý dữ liệu" initiallyOpen>
      <KnowledgeDisclosure title="Dữ liệu cần xử lý" initiallyOpen>
        <SourceComparisonPanel readiness={readiness} />
        <KnowledgeDisclosure title="Kiểm tra dữ liệu cho lập lịch">
          <KnowledgePlannerReadinessPanel onRows={setReadiness} />
        </KnowledgeDisclosure>
        <KnowledgeDisclosure title="Công cụ nâng cao">
          <AdvancedSourceTools />
        </KnowledgeDisclosure>
      </KnowledgeDisclosure>
      <KnowledgeDisclosure title="Đề xuất liên kết nguồn">
        {status?.ready && status.ingestionAvailable && <KnowledgeDisclosure title="Đối chiếu hồ sơ từ Wikidata">
          <KnowledgeIngestionPanel />
        </KnowledgeDisclosure>}
        <KnowledgeDisclosure title="Công bố theo lô">
          <KnowledgeDecisionPanel />
          <KnowledgeControlledPublicationPanel />
        </KnowledgeDisclosure>
      </KnowledgeDisclosure>
      <KnowledgeDisclosure title="Vận hành dữ liệu" anchor="ai-operations">
        <KnowledgeOperationsPanel />
        <KnowledgeDisclosure title="Tìm nguồn giờ mở cửa">
          <OpeningHoursDiscoveryPanel />
        </KnowledgeDisclosure>
        <details className="card space-y-3 p-4">
          <summary className="cursor-pointer font-semibold">Vận hành AI</summary>
          <AiOperationsPanel />
        </details>
        <KnowledgeDisclosure title="Thời hạn lưu dữ liệu">
          <KnowledgeRetentionPanel />
        </KnowledgeDisclosure>
        <KnowledgeDisclosure title="Đồng bộ danh mục">
        {status?.ready && <p className="text-sm text-text-secondary">
          {status.entities} nút dữ liệu · {status.bindings} liên kết danh mục · {status.assertions} khẳng định · {status.evidenceFragments} bằng chứng
        </p>}
        <section className="card space-y-3 p-4">
          {bridgeError && <p role="alert" className="text-sm text-danger">{bridgeError}</p>}
          {message && <p role="status" className="text-sm text-primary-600">{message}</p>}
          <div className="flex flex-wrap gap-2">
            <button type="button" className="btn-secondary" disabled={busy || !status?.ready} onClick={() => syncCatalog(false)}>Xem trước đồng bộ</button>
            <button type="button" className="btn-primary" disabled={busy || !status?.ready || !preview || preview.conflicts.length > 0} onClick={() => syncCatalog(true)}>Đồng bộ bản đã xem trước</button>
          </div>
          {preview && <div className="space-y-1 rounded-xl border border-border p-3 text-sm">
            <p>{preview.catalogEntries} hồ sơ địa điểm · {preview.properties} cơ sở lưu trú.</p>
            <p>Danh tính: {preview.newEntities} mới · {preview.updatedEntities} cập nhật · {preview.unchangedEntities} giữ nguyên.</p>
            <p>Lịch sử: {preview.catalogAuditRecords} bản ghi duyệt · {preview.catalogProposals} đề xuất.</p>
            <p className="text-text-secondary">{preview.uncataloguedLocations} địa điểm ngoài danh mục đang nằm trong dữ liệu cũ.</p>
            {preview.conflicts.map(conflict => <p className="text-danger" key={conflict}>{conflict}</p>)}
          </div>}
        </section>
        </KnowledgeDisclosure>
      </KnowledgeDisclosure>
    </KnowledgeDisclosure>
  </>
}
