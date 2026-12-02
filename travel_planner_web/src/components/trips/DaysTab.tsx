'use client'
import { useState, useEffect, useRef } from 'react'
import {
  Plus, Trash2, MapPin, Clock, ChevronDown, ChevronRight,
  Calendar, Loader2, Edit2, Check, X, Map, Bot
} from 'lucide-react'
import toast from 'react-hot-toast'
import useSWR from 'swr'
import { cn } from '@/lib/utils'
import { dayApi, destinationApi, itineraryApi, BASE_URL, fetcher } from '@/lib/api'
import LocationSearch from './LocationSearch'
import DayReminders from './DayReminders'
import SavedActivityDetails from './SavedActivityDetails'
import { ActivityEstimatePrice, type TripEstimate } from './EstimatePanel'
import type { ItineraryDay, Destination } from '@/types'

interface Props {
  itineraryId: number
  canEdit: boolean
}

export default function DaysTab({ itineraryId, canEdit }: Props) {
  const { data: savedTrip, mutate: refreshTrip } = useSWR<{ aiPlanningContext?: { estimation?: TripEstimate | null } | null }>(
    `/Itineraries/full/${itineraryId}`, fetcher)
  const estimate = savedTrip?.aiPlanningContext?.estimation
  const [days, setDays]             = useState<ItineraryDay[]>([])
  const [loading, setLoading]       = useState(true)
  const [expanded, setExpanded]     = useState<Set<number>>(new Set())
  const [destMap, setDestMap]       = useState<Record<number, Destination[]>>({})
  const destinationRequests = useRef(new globalThis.Map<number, number>())
  const [destLoading, setDestLoad]  = useState<Set<number>>(new Set())

  // Add day form
  const [addDayOpen, setAddDayOpen]   = useState(false)
  const [newDate, setNewDate]         = useState('')
  const [addingDay, setAddingDay]     = useState(false)

  // Generate days form
  const [genOpen, setGenOpen]         = useState(false)
  const [genDays, setGenDays]         = useState(3)
  const [genStart, setGenStart]       = useState('')
  const [generating, setGenerating]   = useState(false)

  // Add destination inline
  const [addDestDay, setAddDestDay]   = useState<number | null>(null)
  const [newLocName, setNewLocName]   = useState('')
  const [newLocAddr, setNewLocAddr]   = useState('')
  const [newLocLat, setNewLocLat]     = useState<number>()
  const [newLocLng, setNewLocLng]     = useState<number>()
  const [newCatalogLocationId, setNewCatalogLocationId] = useState<number>()
  const [newTime, setNewTime]         = useState('08:00')
  const [newDuration, setNewDuration] = useState('60')
  const [addError, setAddError] = useState('')
  const [editError, setEditError] = useState('')
  const [scheduleWarnings, setScheduleWarnings] = useState<string[]>([])
  const [addingDest, setAddingDest]   = useState(false)
  const [mapLink, setMapLink]         = useState('')
  const [loadingMapLink, setLoadingMapLink] = useState(false)

  const handleMapLink = async (url: string) => {
    setMapLink(url)
    if (!url.includes('map') && !url.includes('goo.gl')) return
    
    setLoadingMapLink(true)
    try {
      const res = await fetch(`${BASE_URL}/Locations/parse-map-url`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json'
        },
        body: JSON.stringify({ url })
      })
      const data = await res.json()
      if (!res.ok) throw new Error(data.message)
      
      setNewLocName(data.name || '')
      setNewCatalogLocationId(undefined)
      setNewLocAddr(data.address || '')
      setNewLocLat(data.latitude)
      setNewLocLng(data.longitude)
      toast.success('Đã tự động điền thông tin từ link Google Maps!')
    } catch (err: any) {
      toast.error(err.message || 'Lỗi phân tích link')
    } finally {
      setLoadingMapLink(false)
    }
  }

  // Edit destination
  const [editDest, setEditDest]       = useState<Destination | null>(null)
  const [editLocName, setEditLocName] = useState('')
  const [editLocAddr, setEditLocAddr] = useState('')
  const [editLocLat, setEditLocLat]   = useState<number>()
  const [editLocLng, setEditLocLng]   = useState<number>()
  const [editCatalogLocationId, setEditCatalogLocationId] = useState<number>()
  const [editTime, setEditTime]       = useState('')
  const [editDuration, setEditDuration] = useState('')
  const [savingEdit, setSavingEdit]   = useState(false)

  // Edit Day
  const [editDayId, setEditDayId]     = useState<number | null>(null)
  const [editDayDate, setEditDayDate] = useState('')
  const [savingEditDay, setSavingEditDay] = useState(false)

  // AI Optimization
  const [optimizing, setOptimizing] = useState(false)
  const [optimizedData, setOptimizedData] = useState<any>(null)
  const [applyingOpt, setApplyingOpt] = useState(false)

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { fetchDays() }, [itineraryId])

  async function fetchDays() {
    setLoading(true)
    try {
      const data = await dayApi.getByItinerary(itineraryId)
      setDays(data)
      // Auto expand first day
      if (data.length > 0) {
        setExpanded(new Set([data[0].dayId]))
        loadDestinations(data[0].dayId)
      }
    } catch { toast.error('Không tải được lịch trình') }
    finally { setLoading(false) }
  }

  async function loadDestinations(dayId: number, refresh = false) {
    if (refresh) void refreshTrip()
    if (!refresh && destMap[dayId] !== undefined) return
    const request = (destinationRequests.current.get(dayId) ?? 0) + 1
    destinationRequests.current.set(dayId, request)
    setDestLoad(s => new Set(s).add(dayId))
    try {
      const data = await destinationApi.getByDay(dayId)
      if (destinationRequests.current.get(dayId) === request) setDestMap(m => ({ ...m, [dayId]: data }))
    } catch {
      if (destinationRequests.current.get(dayId) === request) {
        toast.error('Không tải được danh sách hoạt động. Bạn có thể đóng rồi mở lại ngày.')
        setDestMap(m => { const next = { ...m }; delete next[dayId]; return next })
      }
    } finally {
      if (destinationRequests.current.get(dayId) === request) {
        setDestLoad(s => { const next = new Set(s); next.delete(dayId); return next })
      }
    }
  }

  function toggleDay(dayId: number) {
    const n = new Set(expanded)
    if (n.has(dayId)) { n.delete(dayId) } else { n.add(dayId); loadDestinations(dayId) }
    setExpanded(n)
  }

  // ── Add Day ──────────────────────────────────────────────────
  async function addDay() {
    if (!newDate) { toast.error('Chọn ngày'); return }
    setAddingDay(true)
    try {
      const res = await dayApi.create(itineraryId, newDate)
      toast.success('Đã thêm ngày!')
      setNewDate('')
      setAddDayOpen(false)
      // Backend trả về list đã sắp xếp lại
      if (res.data) setDays(res.data)
      else fetchDays()
    } catch (e: any) { toast.error(e.message) }
    finally { setAddingDay(false) }
  }

  // ── Generate Days ────────────────────────────────────────────
  async function generateDays() {
    if (!genStart) { toast.error('Chọn ngày bắt đầu'); return }
    if (genDays < 1 || genDays > 30) { toast.error('Số ngày từ 1-30'); return }
    setGenerating(true)
    try {
      await dayApi.generate(itineraryId, genDays, genStart)
      toast.success(`Đã tạo ${genDays} ngày!`)
      setGenOpen(false)
      fetchDays()
    } catch (e: any) { toast.error(e.message) }
    finally { setGenerating(false) }
  }

  // ── Delete Day ───────────────────────────────────────────────
  async function deleteDay(dayId: number) {
    if (!confirm('Xoá ngày này và tất cả địa điểm bên trong?')) return
    try {
      await dayApi.delete(dayId)
      setDays(d => d.filter(x => x.dayId !== dayId))
      setDestMap(m => { const n = { ...m }; delete n[dayId]; return n })
      toast.success('Đã xoá ngày')
    } catch (e: any) { toast.error(e.message) }
  }

  // ── Edit Day ─────────────────────────────────────────────────
  function startEditDay(day: ItineraryDay, e: React.MouseEvent) {
    e.stopPropagation()
    setEditDayId(day.dayId)
    try {
      const dateStr = new Date(day.date).toISOString().split('T')[0]
      setEditDayDate(dateStr)
    } catch {
      setEditDayDate(day.date)
    }
  }

  async function saveEditDay(day: ItineraryDay, e: React.MouseEvent) {
    e.stopPropagation()
    if (!editDayDate) { toast.error('Chọn ngày'); return }
    setSavingEditDay(true)
    try {
      const res = await dayApi.update(day.dayId, day.dayNumber, editDayDate)
      toast.success('Đã cập nhật ngày!')
      setEditDayId(null)
      if (res.data) setDays(res.data)
      else fetchDays()
    } catch (e: any) { toast.error(e.message) }
    finally { setSavingEditDay(false) }
  }

  // ── Add Destination ──────────────────────────────────────────
  async function addDestination(dayId: number) {
    if (!newLocName.trim()) { toast.error('Nhập tên địa điểm'); return }
    if (newDuration && (!Number.isInteger(Number(newDuration)) || Number(newDuration) < 1 || Number(newDuration) > 1440)) { setAddError('Thời lượng phải từ 1 đến 1440 phút'); return }
    setAddError(''); setScheduleWarnings([])
    setAddingDest(true)
    try {
      const order = (destMap[dayId]?.length ?? 0) + 1
      const feedback = await destinationApi.create(dayId, newLocName.trim(), `${newTime}:00`, order, newLocAddr, newLocLat, newLocLng, newDuration ? Number(newDuration) : undefined, newCatalogLocationId)
      setScheduleWarnings(feedback?.warnings || [])
      toast.success('Đã thêm địa điểm!')
      setNewLocName('')
      setNewCatalogLocationId(undefined)
      setNewLocAddr('')
      setNewLocLat(undefined)
      setNewLocLng(undefined)
      setNewTime('08:00')
      setAddDestDay(null)
      await loadDestinations(dayId, true)
    } catch (e: any) { setAddError(e.message); toast.error(e.message) }
    finally { setAddingDest(false) }
  }

  // ── Delete Destination ───────────────────────────────────────
  async function deleteDest(dayId: number, destId: number) {
    try {
      await destinationApi.delete(destId)
      setDestMap(m => ({ ...m, [dayId]: (m[dayId] ?? []).filter(d => d.destinationId !== destId) }))
      toast.success('Đã xoá địa điểm')
      await loadDestinations(dayId, true)
    } catch (e: any) { toast.error(e.message) }
  }

  // ── Edit Destination ─────────────────────────────────────────
  function startEdit(dest: Destination) {
    setEditError(''); setScheduleWarnings([])
    setEditDest(dest)
    setEditLocName(dest.location?.name ?? '')
    setEditCatalogLocationId(undefined)
    setEditLocAddr(dest.location?.address ?? '')
    setEditLocLat(dest.location?.latitude)
    setEditLocLng(dest.location?.longitude)
    setEditTime(dest.expectedArrivalTime?.substring(0, 5) ?? '08:00')
    setEditDuration(dest.durationMinutes?.toString() ?? '')
  }

  async function saveEdit() {
    if (!editDest || !editLocName.trim()) return
    if (editDuration && (!Number.isInteger(Number(editDuration)) || Number(editDuration) < 1 || Number(editDuration) > 1440)) {
      setEditError('Thời lượng phải từ 1 đến 1440 phút'); toast.error('Thời lượng phải từ 1 đến 1440 phút'); return
    }
    setEditError(''); setScheduleWarnings([])
    setSavingEdit(true)
    try {
      const feedback = await destinationApi.update(
        editDest.destinationId,
        editLocName.trim(),
        `${editTime}:00`,
        editDest.visitOrder,
        editLocAddr,
        editLocLat,
        editLocLng,
        editDuration ? Number(editDuration) : undefined,
        editCatalogLocationId
      )
      setScheduleWarnings(feedback?.warnings || [])
      toast.success('Đã cập nhật địa điểm')
      setEditDest(null)
      await loadDestinations(editDest.dayId, true)
    } catch (e: any) { setEditError(e.message); toast.error(e.message) }
    finally { setSavingEdit(false) }
  }

  async function handleOptimize() {
    setOptimizing(true)
    try {
      const data = await itineraryApi.optimize(itineraryId)
      if (data.isAlreadyOptimized) {
        toast.success('Lịch trình hiện tại đã tối ưu!', { icon: '✨' })
        return
      }
      setOptimizedData(data)
    } catch (e: any) {
      toast.error(e.message)
    } finally {
      setOptimizing(false)
    }
  }

  async function handleApplyOptimized() {
    if (!optimizedData) return
    setApplyingOpt(true)
    try {
      await itineraryApi.applyOptimized(itineraryId, optimizedData)
      toast.success('Đã áp dụng lịch trình tối ưu!')
      setOptimizedData(null)
      fetchDays()
    } catch (e: any) {
      toast.error(e.message)
    } finally {
      setApplyingOpt(false)
    }
  }

  const formatDate = (d: string) => {
    try {
      return new Date(d).toLocaleDateString('vi-VN', { weekday: 'short', day: '2-digit', month: '2-digit' })
    } catch { return d }
  }

  function openGoogleMaps(dests: Destination[]) {
    if (dests.length === 0) return

    const getQuery = (d: Destination) => {
      if (d.location?.address && d.location.address !== 'Chưa có địa chỉ') {
        return encodeURIComponent(d.location.address)
      }
      if (d.location?.latitude && d.location?.longitude) {
        return `${d.location.latitude},${d.location.longitude}`
      }
      return encodeURIComponent(d.location?.name ?? 'Unknown')
    }

    if (dests.length === 1) {
      window.open(`https://www.google.com/maps/search/?api=1&query=${getQuery(dests[0])}`, '_blank')
      return
    }

    const origin = getQuery(dests[0])
    const destination = getQuery(dests[dests.length - 1])
    const waypoints = dests.slice(1, dests.length - 1).map(getQuery).join('|')

    let url = `https://www.google.com/maps/dir/?api=1&origin=${origin}&destination=${destination}`
    if (waypoints) {
      url += `&waypoints=${waypoints}`
    }

    window.open(url, '_blank')
  }

  if (loading) return (
    <div className="flex items-center justify-center py-20">
      <Loader2 className="w-8 h-8 text-primary-600 animate-spin" />
    </div>
  )

  return (
    <div className="space-y-3">
      {scheduleWarnings.length > 0 && <div role="status" className="rounded-lg border border-border p-3 text-sm"><p className="font-semibold">Đã lưu; kiểm tra thời gian còn thiếu dữ liệu</p><ul className="list-disc pl-5">{scheduleWarnings.map(w => <li key={w}>{w}</li>)}</ul></div>}
      {/* Toolbar */}
      {canEdit && (
        <div className="flex gap-2 flex-wrap">
          <button onClick={() => { setAddDayOpen(o => !o); setGenOpen(false) }}
            className="btn-outline h-9 px-4 text-sm">
            <Plus className="w-4 h-4" /> Thêm ngày
          </button>
          <button onClick={() => { setGenOpen(o => !o); setAddDayOpen(false) }}
            className="btn-outline h-9 px-4 text-sm">
            <Calendar className="w-4 h-4" /> Tạo loạt ngày
          </button>
          <button onClick={handleOptimize} disabled={optimizing}
            className="btn-primary h-9 px-4 text-sm bg-gradient-to-r from-indigo-500 to-purple-500 hover:from-indigo-600 hover:to-purple-600 flex items-center gap-2">
            {optimizing ? <Loader2 className="w-4 h-4 animate-spin" /> : <Bot className="w-4 h-4" />}
            Tối ưu bằng AI
          </button>
        </div>
      )}

      {/* Add single day form */}
      {addDayOpen && (
        <div className="card p-4 flex items-end gap-3 flex-wrap">
          <div className="flex-1 min-w-[180px]">
            <label className="label">Chọn ngày</label>
            <input type="date" className="input" value={newDate}
              onChange={e => setNewDate(e.target.value)} />
          </div>
          <button onClick={addDay} disabled={addingDay} className="btn-primary h-10 px-5">
            {addingDay ? <Loader2 className="w-4 h-4 animate-spin" /> : 'Thêm'}
          </button>
          <button onClick={() => setAddDayOpen(false)} className="btn-outline h-10 px-4">Huỷ</button>
        </div>
      )}

      {/* Generate days form */}
      {genOpen && (
        <div className="card p-4 flex items-end gap-3 flex-wrap">
          <div>
            <label className="label">Ngày bắt đầu</label>
            <input type="date" className="input" value={genStart}
              onChange={e => setGenStart(e.target.value)} />
          </div>
          <div className="w-28">
            <label className="label">Số ngày</label>
            <input type="number" min={1} max={30} className="input"
              value={genDays} onChange={e => setGenDays(Number(e.target.value))} />
          </div>
          <button onClick={generateDays} disabled={generating} className="btn-primary h-10 px-5">
            {generating ? <Loader2 className="w-4 h-4 animate-spin" /> : 'Tạo'}
          </button>
          <button onClick={() => setGenOpen(false)} className="btn-outline h-10 px-4">Huỷ</button>
        </div>
      )}

      {/* Empty state */}
      {days.length === 0 && (
        <div className="text-center py-16">
          <Calendar className="w-12 h-12 mx-auto text-text-secondary opacity-30 mb-3" />
          <p className="font-bold text-text-primary">Chưa có ngày nào</p>
          <p className="text-sm text-text-secondary mt-1">
            {canEdit ? 'Thêm ngày hoặc tạo loạt ngày để bắt đầu lên kế hoạch' : 'Lịch trình chưa có ngày nào'}
          </p>
        </div>
      )}

      {/* Day cards */}
      {days.map(day => {
        const isOpen  = expanded.has(day.dayId)
        const dests   = destMap[day.dayId] ?? []
        const activeDests = dests.filter(dest => !dest.isCancelled)
        const isLoadingDests = destLoading.has(day.dayId)

        return (
          <div key={day.dayId} className="bg-white dark:bg-surface rounded-[8px] overflow-hidden">
            {/* Day header */}
            <div
              className="flex items-center gap-3 px-4 py-3.5 cursor-pointer hover:bg-gray-50 dark:hover:bg-white/5 transition-colors select-none group"
              onClick={() => toggleDay(day.dayId)}
            >
              <div className="w-9 h-9 rounded-[8px] bg-primary-600 flex items-center justify-center shrink-0">
                <span className="text-white font-black text-sm">{day.dayNumber}</span>
              </div>
              
              {editDayId === day.dayId ? (
                <div className="flex-1 flex items-center gap-2" onClick={e => e.stopPropagation()}>
                  <input type="date" className="input text-sm h-8" value={editDayDate} onChange={e => setEditDayDate(e.target.value)} />
                  <button onClick={e => saveEditDay(day, e)} disabled={savingEditDay}
                    className="w-8 h-8 rounded-lg bg-success text-white flex items-center justify-center hover:bg-emerald-600">
                    {savingEditDay ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Check className="w-3.5 h-3.5" />}
                  </button>
                  <button onClick={() => setEditDayId(null)}
                    className="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-bg">
                    <X className="w-3.5 h-3.5" />
                  </button>
                </div>
              ) : (
                <div className="flex-1">
                  <p className="font-bold text-sm">{formatDate(day.date)}</p>
                  <p className="text-xs text-text-secondary">
                    {destMap[day.dayId] !== undefined
                      ? `${destMap[day.dayId].length} hoạt động`
                      : 'Nhấn để xem'}
                  </p>
                </div>
              )}

              {canEdit && editDayId !== day.dayId && (
                <div className="flex items-center opacity-0 group-hover:opacity-100 transition-opacity">
                  <button
                    onClick={e => startEditDay(day, e)}
                    className="p-2 rounded-lg text-text-secondary hover:text-primary-600 hover:bg-primary-50 transition-colors"
                  >
                    <Edit2 className="w-4 h-4" />
                  </button>
                  <button
                    onClick={e => { e.stopPropagation(); deleteDay(day.dayId) }}
                    className="p-2 rounded-lg text-text-secondary hover:text-danger hover:bg-danger/10 transition-colors"
                  >
                    <Trash2 className="w-4 h-4" />
                  </button>
                </div>
              )}
              {isOpen
                ? <ChevronDown className="w-4 h-4 text-text-secondary shrink-0" />
                : <ChevronRight className="w-4 h-4 text-text-secondary shrink-0" />}
            </div>

            {/* Destinations */}
            {isOpen && (
              <div className="">
                {isLoadingDests && (
                  <div className="flex justify-center py-6">
                    <Loader2 className="w-5 h-5 animate-spin text-primary-600" />
                  </div>
                )}

                {!isLoadingDests && activeDests.length > 0 && (
                  <div className="px-4 py-2 flex justify-end">
                    <button onClick={() => openGoogleMaps(activeDests)}
                      className="bg-bg dark:bg-white/5 hover:bg-gray-200 dark:hover:bg-white/10 text-text-primary h-8 px-4 text-xs font-bold rounded-full flex items-center gap-1.5 transition-colors">
                      <Map className="w-3.5 h-3.5" /> Xem trên bản đồ
                    </button>
                  </div>
                )}

                {!isLoadingDests && dests.length === 0 && (
                  <p className="text-center text-sm text-text-secondary py-5 px-4">
                    Chưa có địa điểm nào trong ngày này
                  </p>
                )}

                {!isLoadingDests && dests.map((dest, idx) => {
                  const isEditing = editDest?.destinationId === dest.destinationId
                  return (
                    <div key={dest.destinationId}
                      className="flex items-start gap-3 px-4 py-3 group">
                      {/* Timeline dot */}
                      <div className="flex flex-col items-center mt-1 shrink-0">
                        <div className={cn(
                          'w-2.5 h-2.5 rounded-full ',
                          idx === 0 ? 'bg-success '
                            : idx === dests.length - 1 ? 'bg-danger '
                            : 'bg-primary-600 '
                        )} />
                        {idx < dests.length - 1 && (
                          <div className="w-px h-8 bg-border mt-1" />
                        )}
                      </div>

                      {/* Content */}
                      {isEditing ? (
                        <div className="flex-1 space-y-2">
                          {editError && <p role="alert" className="text-sm text-danger">{editError}</p>}
                          <LocationSearch
                            value={editLocName}
                            onChange={name => { setEditLocName(name); setEditCatalogLocationId(undefined) }}
                            onSelect={loc => {
                              setEditCatalogLocationId(typeof loc.locationId === 'number' ? loc.locationId : undefined)
                              setEditLocAddr(loc.address)
                              setEditLocLat(loc.latitude)
                              setEditLocLng(loc.longitude)
                            }}
                            placeholder="Tên địa điểm"
                          />
                          <input
                            type="text"
                            placeholder="Địa chỉ chi tiết (tuỳ chọn)"
                            value={editLocAddr}
                            onChange={e => { setEditLocAddr(e.target.value); setEditCatalogLocationId(undefined) }}
                            className="input w-full text-xs h-8"
                          />
                          <div className="flex flex-wrap items-center gap-2">
                            <Clock className="w-4 h-4 text-text-secondary shrink-0" />
                            <input type="time" className="input w-36 text-sm"
                              value={editTime} onChange={e => setEditTime(e.target.value)} />
                            <label className="text-xs text-text-secondary">Phút
                              <input type="number" min={1} max={1440} className="input w-24 text-sm" value={editDuration}
                                placeholder="Chưa rõ" aria-label="Thời lượng phút; để trống giữ nguyên"
                                onChange={e => setEditDuration(e.target.value)} />
                            </label>
                            <button onClick={saveEdit} disabled={savingEdit}
                              className="w-8 h-8 rounded-lg bg-success text-white flex items-center justify-center hover:bg-emerald-600">
                              {savingEdit ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Check className="w-3.5 h-3.5" />}
                            </button>
                            <button onClick={() => setEditDest(null)}
                              className="w-8 h-8 rounded-lg flex items-center justify-center hover:bg-bg">
                              <X className="w-3.5 h-3.5" />
                            </button>
                          </div>
                        </div>
                      ) : (
                        <>
                          <div className="flex-1 min-w-0">
                            <div className="flex items-start justify-between gap-2">
                              <p className={`text-sm font-semibold leading-snug flex items-center gap-2 ${(dest.location?.name === 'Check in' || dest.location?.name === 'Check out') ? 'text-indigo-700 dark:text-indigo-400' : 'text-text-primary'}`}>
                                {(dest.location?.name === 'Check in' || dest.location?.name === 'Check out') && (
                                  <span className="bg-indigo-100 dark:bg-indigo-900/50 text-indigo-700 dark:text-indigo-300 px-1.5 py-0.5 rounded text-[0.625rem] font-bold uppercase tracking-wider">Khách sạn</span>
                                )}
                                {dest.location?.name ?? 'Địa điểm'}
                                {dest.isCancelled && <span className="rounded bg-danger/10 px-1.5 py-0.5 text-xs text-danger">Đã hủy</span>}
                              </p>
                              <div className={`flex items-center gap-1 transition-opacity shrink-0 ${dest.isCancelled ? '' : 'opacity-0 group-hover:opacity-100 focus-within:opacity-100'}`}>
                                {canEdit && (
                                  <>
                                    {!dest.isCancelled && (
                                      <button onClick={() => startEdit(dest)}
                                        className="p-1.5 rounded text-text-secondary hover:text-primary-600 hover:bg-primary-50">
                                        <Edit2 className="w-3.5 h-3.5" />
                                      </button>
                                    )}
                                    <button onClick={() => deleteDest(day.dayId, dest.destinationId)}
                                      aria-label={dest.isCancelled ? 'Xóa mục đã hủy' : 'Xóa địa điểm'}
                                      className="p-1.5 rounded text-text-secondary hover:text-danger hover:bg-danger/10">
                                      <Trash2 className="w-3.5 h-3.5" />
                                    </button>
                                  </>
                                )}
                              </div>
                            </div>
                            {!dest.isCancelled && (estimate
                              ? estimate.scheduleStatus !== 'outdated' && <ActivityEstimatePrice estimate={estimate} dayNumber={day.dayNumber} index={dest.visitOrder - 1} />
                              : dest.costEstimation != null && <p className="mt-1 text-xs text-text-secondary">Dự trù: {dest.costEstimation.toLocaleString('vi-VN')}đ / cả nhóm</p>)}
                            <SavedActivityDetails destination={dest} />
                          </div>
                          {dest.expectedArrivalTime && (
                            <span className="flex items-center gap-1 text-xs font-bold text-primary-600 text-right max-w-[150px] mt-0.5">
                              <Clock className="w-3 h-3" />
                              {dest.expectedArrivalTime.slice(0, 5)}{dest.durationMinutes != null && ` · ${dest.durationMinutes} phút`}
                            </span>
                          )}
                        </>
                      )}
                    </div>
                  )
                })}

                {!isLoadingDests && savedTrip && !savedTrip.aiPlanningContext && <DayReminders destinations={activeDests} />}

                {/* Add destination inline */}
                {canEdit && (
                  addDestDay === day.dayId ? (
                    <div className="px-4 py-3 bg-primary-50/50 space-y-2">
                      <div className="flex gap-2">
                        <div className="flex-1 relative">
                          <input
                            type="text"
                            placeholder="Dán link Google Maps vào đây (nếu có)..."
                            value={mapLink}
                            onChange={e => handleMapLink(e.target.value)}
                            className="input w-full text-xs h-9 pl-9"
                          />
                          <Map className="w-4 h-4 absolute left-3 top-2.5 text-blue-500" />
                          {loadingMapLink && (
                            <div className="absolute right-3 top-2.5">
                              <Loader2 className="w-4 h-4 animate-spin text-primary-500" />
                            </div>
                          )}
                        </div>
                      </div>
                      <LocationSearch
                        value={newLocName}
                        onChange={name => { setNewLocName(name); setNewCatalogLocationId(undefined) }}
                        onSelect={loc => {
                          setNewCatalogLocationId(typeof loc.locationId === 'number' ? loc.locationId : undefined)
                          setNewLocAddr(loc.address)
                          setNewLocLat(loc.latitude)
                          setNewLocLng(loc.longitude)
                        }}
                        placeholder="Tìm hoặc nhập tên địa điểm..."
                      />
                      <input
                        type="text"
                        placeholder="Địa chỉ chi tiết (tuỳ chọn)"
                        value={newLocAddr}
                        onChange={e => { setNewLocAddr(e.target.value); setNewCatalogLocationId(undefined) }}
                        className="input w-full text-xs h-8"
                      />
                      {addError && <p role="alert" className="text-sm text-danger">{addError}</p>}
                      <div className="flex flex-wrap items-center gap-2">
                        <Clock className="w-4 h-4 text-text-secondary shrink-0" />
                        <input type="time" className="input w-36 text-sm"
                          value={newTime} onChange={e => setNewTime(e.target.value)} />
                        <label className="text-xs text-text-secondary">Thời lượng dự kiến (phút)
                          <input type="number" min={1} max={1440} className="input w-24 text-sm" value={newDuration} placeholder="Chưa rõ" onChange={e => setNewDuration(e.target.value)} />
                        </label>
                        <button onClick={() => addDestination(day.dayId)} disabled={addingDest}
                          className="btn-primary h-9 px-4 text-sm">
                          {addingDest ? <Loader2 className="w-4 h-4 animate-spin" /> : 'Thêm'}
                        </button>
                        <button onClick={() => { 
                          setAddDestDay(null); setNewLocName(''); setNewLocAddr(''); setNewLocLat(undefined); setNewLocLng(undefined); setNewTime('08:00'); setMapLink('');
                        }}
                          className="btn-outline h-9 px-3 text-sm">
                          Huỷ
                        </button>
                      </div>
                    </div>
                  ) : (
                    <button
                      onClick={() => { setAddDestDay(day.dayId); setNewLocName(''); setNewCatalogLocationId(undefined); setNewTime('08:00'); setNewDuration('60'); setAddError(''); setScheduleWarnings([]) }}
                      className="w-full flex items-center gap-2 px-4 py-2.5 text-sm font-semibold text-primary-600 hover:bg-primary-50 transition-colors">
                      <Plus className="w-4 h-4" /> Thêm địa điểm
                    </button>
                  )
                )}
              </div>
            )}
          </div>
        )
      })}

      {/* AI Optimization Modal */}
      {optimizedData && (
        <>
          <div className="fixed inset-0 bg-black/60 z-40 transition-opacity" onClick={() => setOptimizedData(null)} />
          <div className="fixed top-1/2 left-1/2 -translate-x-1/2 -translate-y-1/2 w-[90%] max-w-2xl max-h-[85vh] bg-surface rounded-modal shadow-2xl z-50 flex flex-col overflow-hidden animate-in fade-in zoom-in duration-200">
            <div className="p-4 flex items-center justify-between bg-gradient-to-r from-indigo-50 to-purple-50 dark:from-indigo-900/20 dark:to-purple-900/20">
              <div>
                <h3 className="font-black text-indigo-900 dark:text-indigo-100 flex items-center gap-2 text-lg">
                  <Bot className="w-5 h-5 text-indigo-500" />
                  Gợi ý tối ưu từ AI
                </h3>
                <p className="text-xs font-medium text-indigo-700/70 dark:text-indigo-300/70 mt-1">Dựa trên thời tiết thực tế và logic di chuyển</p>
              </div>
              <button onClick={() => setOptimizedData(null)} className="p-2 hover:bg-black/5 dark:hover:bg-white/5 rounded-full transition-colors">
                <X className="w-5 h-5" />
              </button>
            </div>
            
            <div className="p-5 overflow-y-auto flex-1 bg-bg space-y-4">
              {optimizedData.days?.map((day: any, dIdx: number) => (
                <div key={dIdx} className="card p-4">
                  <h4 className="font-bold text-sm mb-3 flex items-center gap-2">
                    <span className="bg-indigo-100 text-indigo-700 dark:bg-indigo-900/50 dark:text-indigo-300 px-2.5 py-0.5 rounded-full text-xs">Ngày {day.dayNumber}</span>
                  </h4>
                  <div className="space-y-3 pl-2">
                    {day.destinations?.map((dest: any, idx: number) => {
                      const isHotel = dest.locationName === 'Check in' || dest.locationName === 'Check out';
                      return (
                        <div key={idx} className={`flex gap-3 items-start text-sm ${isHotel ? 'p-3 rounded-lg bg-indigo-50/80 dark:bg-indigo-900/20 ' : ''}`}>
                          <span className={`font-black shrink-0 w-12 pt-0.5 ${isHotel ? 'text-indigo-700 dark:text-indigo-300' : 'text-indigo-600 dark:text-indigo-400'}`}>
                            {dest.expectedArrivalTime?.substring(0,5)}
                          </span>
                          <div>
                            <p className={`font-bold flex items-center gap-2 ${isHotel ? 'text-indigo-800 dark:text-indigo-200' : 'text-text-primary'}`}>
                              {isHotel && <span className="bg-indigo-200 dark:bg-indigo-800 text-indigo-800 dark:text-indigo-200 px-1.5 py-0.5 rounded text-[0.625rem] uppercase tracking-wider">Khách sạn</span>}
                              {dest.locationName}
                            </p>
                            {dest.notes && <p className={`text-xs font-medium mt-1 italic pl-2 ${isHotel ? 'text-indigo-700/80 dark:text-indigo-300/80 ' : 'text-text-secondary '}`}>{dest.notes}</p>}
                          </div>
                        </div>
                      )
                    })}
                    {(!day.destinations || day.destinations.length === 0) && (
                      <p className="text-sm text-text-secondary italic">Không có lịch trình cho ngày này.</p>
                    )}
                  </div>
                </div>
              ))}
            </div>
            
            <div className="p-4 flex items-center justify-end gap-3 bg-surface">
              <button onClick={() => setOptimizedData(null)} className="btn-outline h-10 px-5 font-bold">
                Huỷ bỏ
              </button>
              <button onClick={handleApplyOptimized} disabled={applyingOpt} className="btn-primary h-10 px-6 font-bold bg-gradient-to-r from-indigo-500 to-purple-500 hover:from-indigo-600 hover:to-purple-600">
                {applyingOpt ? <Loader2 className="w-4 h-4 animate-spin" /> : 'Xác nhận thay đổi'}
              </button>
            </div>
          </div>
        </>
      )}
    </div>
  )
}
