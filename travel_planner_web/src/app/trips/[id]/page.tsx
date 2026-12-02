'use client'
import { useState, useEffect, useCallback } from 'react'
import { flushSync } from 'react-dom'
import { ArrowLeft, Map, Users, Receipt, Loader2, Share2, Copy, MessageCircle, Download, FileText, Calendar as CalendarIcon } from 'lucide-react'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import useSWR from 'swr'
import AppLayout from '@/components/layout/AppLayout'
import DaysTab from '@/components/trips/DaysTab'
import PrintableItinerary, { type PrintableTrip } from '@/components/trips/PrintableItinerary'
import SavedPlanningPlaces from '@/components/trips/PlanningPlaces'
import { buildItineraryCalendar } from '@/lib/itineraryCalendar'
import MembersTab from '@/components/trips/MembersTab'
import ExpensesTab from '@/components/trips/ExpensesTab'
import ChatTab from '@/components/trips/ChatTab'
import { cn } from '@/lib/utils'
import { fetcher, getUserId, itineraryApi } from '@/lib/api'
import type { Member } from '@/types'

const TABS = [
  { key: 'days',    label: 'Lịch trình', icon: Map     },
  { key: 'members', label: 'Thành viên', icon: Users   },
  { key: 'expense', label: 'Chi tiêu',   icon: Receipt },
  { key: 'chat',    label: 'Thảo luận',  icon: MessageCircle },
] as const

type TabKey = typeof TABS[number]['key']

export default function TripDetailPage({ params }: { params: { id: string } }) {
  const router  = useRouter()
  const [isMounted, setIsMounted] = useState(false)
  const tripId  = parseInt(params.id, 10)
  const myId    = getUserId()
  const [tab, setTab] = useState<TabKey>('days')
  const [exportMenuOpen, setExportMenuOpen] = useState(false)
  const [exportingICS, setExportingICS] = useState(false)
  const [exportingPDF, setExportingPDF] = useState(false)
  const [printSnapshot, setPrintSnapshot] = useState<PrintableTrip>()
  const { data: printableTrip, mutate: updatePrintableTrip } = useSWR<PrintableTrip>(tripId ? `/Itineraries/full/${tripId}` : null, fetcher)

  useEffect(() => setIsMounted(true), [])

  const { data: trip, mutate: refreshTrip, isLoading, error } = useSWR(
    tripId ? `/Itineraries/${tripId}` : null,
    fetcher
  )

  const { data: members = [], mutate: refreshMembers } = useSWR<Member[]>(
    tripId ? `/ItineraryMembers/by-itinerary/${tripId}` : null,
    (url: string) => fetcher(url).catch(() => [])
  )

  const myRole: 'Owner' | 'Deputy' | 'Member' | 'None' = (() => {
    if (!trip) return 'None'
    if (trip.ownerId === myId || trip.OwnerId === myId) return 'Owner'
    const me = members.find(m => m.userId === myId && m.status === 'Accepted')
    if (!me) return 'None'
    return me.role as 'Deputy' | 'Member'
  })()

  const canEdit = myRole === 'Owner' || myRole === 'Deputy'
  const ownerId = trip?.ownerId ?? trip?.OwnerId ?? 0
  const title   = trip?.title ?? trip?.Title ?? 'Chuyến đi'

  function copyLink() {
    navigator.clipboard.writeText(window.location.href)
    toast.success('Đã sao chép link!')
  }

  async function exportPDF() {
    if (exportingPDF) return
    setExportMenuOpen(false)
    setExportingPDF(true)
    try {
      const snapshot = await fetcher(`/Itineraries/full/${tripId}`) as PrintableTrip
      await updatePrintableTrip(snapshot, false)
      // Commit the coherent snapshot before the browser captures its print document.
      flushSync(() => setPrintSnapshot(snapshot))
      await document.fonts.ready
      await new Promise<void>(resolve => requestAnimationFrame(() => resolve()))
      window.print()
    } catch (error: unknown) {
      toast.error(error instanceof Error ? error.message : 'Chưa tải đủ lịch trình để in. Vui lòng thử lại.')
    } finally { setExportingPDF(false); setPrintSnapshot(undefined) }
  }

  async function exportICS() {
    setExportMenuOpen(false)
    setExportingICS(true)
    const tId = toast.loading('Đang tạo file ICS...')
    try {
      // Export one coherent server snapshot, including the access-controlled planning context.
      const full = await fetcher(`/Itineraries/full/${tripId}`)
      const calendarDays = (full.itineraryDays as PrintableTrip['itineraryDays']).map(day =>
        ({ date: day.date, dayNumber: day.dayNumber, destinations: day.itineraryDestinations.filter(item => !item.isCancelled) }))
      const calendar = buildItineraryCalendar(full.title || title, calendarDays, new Date(), full.aiPlanningContext)
      const blob = new Blob([calendar.content], { type: 'text/calendar;charset=utf-8' })
      const link = document.createElement('a')
      link.href = URL.createObjectURL(blob)
      link.download = `chuyendi_${tripId}.ics`
      document.body.appendChild(link)
      link.click()
      document.body.removeChild(link)
      URL.revokeObjectURL(link.href)
      if (calendar.missingDuration || calendar.skipped)
        toast(`Đã xuất ICS: ${calendar.missingDuration} hoạt động chưa có giờ kết thúc; ${calendar.skipped} hoạt động thiếu/sai giờ không được xuất.`, { id: tId })
      else toast.success('Đã tải xuống file ICS', { id: tId })
    } catch (e) {
      toast.error('Lỗi khi tạo file ICS', { id: tId })
    } finally {
      setExportingICS(false)
    }
  }

  if (!isMounted) return <div className="min-h-screen bg-bg"></div>

  if (isLoading) return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="flex items-center justify-center h-full">
        <Loader2 className="w-8 h-8 text-primary-600 animate-spin" />
      </div>
    </AppLayout>
  )

  // @ts-ignore
  if (error?.response?.status === 403 || error?.response?.status === 401) {
    return (
      <AppLayout maxWidth="max-w-[800px]">
        <div className="flex flex-col items-center justify-center h-full gap-3">
          <p className="text-text-secondary font-semibold">Bạn không có quyền truy cập chuyến đi này</p>
          <button onClick={() => router.replace('/trips')} className="btn-primary">Về danh sách</button>
        </div>
      </AppLayout>
    )
  }

  if (!trip) return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="flex flex-col items-center justify-center h-full gap-3">
        <p className="text-text-secondary font-semibold">Không tìm thấy chuyến đi</p>
        <button onClick={() => router.back()} className="btn-outline">Quay lại</button>
      </div>
    </AppLayout>
  )

  const isPublic = trip.isPublic || trip.IsPublic
  if (myRole === 'None' && !isPublic) {
    return (
      <AppLayout maxWidth="max-w-[800px]">
        <div className="flex flex-col items-center justify-center h-full gap-3">
          <p className="text-text-secondary font-semibold">Bạn không có quyền truy cập chuyến đi này</p>
          <button onClick={() => router.replace('/trips')} className="btn-primary">Về danh sách</button>
        </div>
      </AppLayout>
    )
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto w-full relative print:hidden">
        <button 
          onClick={() => router.back()} 
          className="absolute -left-12 top-2.5 p-2 btn-ghost rounded-[8px] hover:bg-gray-100 dark:hover:bg-gray-800 transition-colors hidden md:flex print:hidden"
        >
          <ArrowLeft className="w-5 h-5" />
        </button>

        <div className="flex items-center gap-3 px-4 py-4 print:px-0">
          <button 
            onClick={() => router.back()} 
            className="btn-ghost p-2 -ml-2 rounded-[8px] shrink-0 hover:bg-gray-100 dark:hover:bg-gray-800 transition-colors md:hidden"
          >
            <ArrowLeft className="w-5 h-5" />
          </button>
          <div className="flex-1 min-w-0 md:pl-2">
            <h1 className="text-[1.125rem] font-black truncate">{title}</h1>
            <div className="flex items-center gap-2 mt-0.5 flex-wrap">
              {myRole !== 'None' && (
                <span className={cn(
                  'text-xs font-bold px-2 py-0.5 rounded-full',
                  myRole === 'Owner'  ? 'bg-amber-50 text-amber-600'
                  : myRole === 'Deputy' ? 'bg-primary-50 text-primary-600'
                  : 'bg-bg text-text-secondary'
                )}>
                  {myRole === 'Owner' ? '👑 Trưởng nhóm'
                    : myRole === 'Deputy' ? '🛡 Phó nhóm'
                    : '👤 Thành viên'}
                </span>
              )}
              {trip.isTemplate && (
                <span className="text-xs font-bold px-2 py-0.5 rounded-full bg-success/15 text-success-dark">
                  Lịch trình mẫu
                </span>
              )}
            </div>
          </div>
          <div className="relative print:hidden">
            <button disabled={exportingPDF || exportingICS} onClick={() => setExportMenuOpen(!exportMenuOpen)} className="btn-outline h-9 px-4 rounded-[8px] shrink-0 flex items-center gap-1.5 hover:bg-gray-50 dark:hover:bg-gray-800 transition-all shadow-sm font-semibold" title="Xuất lịch trình">
              {exportingICS || exportingPDF ? <Loader2 className="w-4 h-4 animate-spin" /> : <Download className="w-4 h-4" />}
              <span className="hidden sm:inline">Xuất</span>
            </button>
            {exportMenuOpen && (
              <>
                <div className="fixed inset-0 z-40" onClick={() => setExportMenuOpen(false)} />
                <div className="absolute right-0 top-full mt-1.5 w-40 bg-surface rounded-[8px] shadow-elevated overflow-hidden z-50">
                  <button onClick={exportPDF} className="w-full flex items-center gap-2 px-4 py-2.5 text-sm font-semibold hover:bg-bg text-text-primary">
                    <FileText className="w-4 h-4" /> Xuất PDF
                  </button>
                  <button onClick={exportICS} className="w-full flex items-center gap-2 px-4 py-2.5 text-sm font-semibold hover:bg-bg text-text-primary">
                    <CalendarIcon className="w-4 h-4" /> Lưu Calendar
                  </button>
                </div>
              </>
            )}
          </div>
          <button onClick={copyLink} className="btn-outline h-9 w-9 p-0 rounded-[8px] shrink-0 hover:bg-gray-50 dark:hover:bg-gray-800 transition-all shadow-sm print:hidden" title="Sao chép link">
            <Copy className="w-4 h-4" />
          </button>
        </div>

        <div className="flex bg-white dark:bg-surface rounded-[8px] p-1 gap-1 mx-4 print:hidden mb-6">
          {TABS.map(t => {
            const Icon   = t.icon
            const active = tab === t.key
            return (
              <button
                key={t.key}
                onClick={() => setTab(t.key)}
                className={cn(
                  'flex-1 flex items-center justify-center gap-1.5 py-2.5 rounded-[8px] text-sm font-bold transition-all duration-300 interactive',
                  active
                    ? 'text-gray-900 dark:text-white bg-primary-200 dark:bg-primary-500/20'
                    : 'text-text-secondary hover:text-text-primary hover:bg-black/5 dark:hover:bg-white/10'
                )}
              >
                <Icon className="w-4 h-4" />
                <span className="hidden sm:inline">{t.label}</span>
              </button>
            )
          })}
        </div>
      </div>

      <div className="max-w-[768px] mx-auto px-4 py-5 print:hidden">
        {tab === 'days' && <div className="space-y-4"><SavedPlanningPlaces itineraryId={tripId} /><DaysTab itineraryId={tripId} canEdit={canEdit} /></div>}
        {tab === 'members' && (
          <MembersTab
            itineraryId={tripId}
            members={members}
            myRole={myRole}
            ownerId={ownerId}
            onRefresh={() => refreshMembers()}
          />
        )}
        {tab === 'expense' && <ExpensesTab itineraryId={tripId} members={members} myRole={myRole} ownerId={ownerId} />}
        {tab === 'chat' && <ChatTab itineraryId={tripId} />}
      </div>
      <PrintableItinerary trip={printSnapshot || printableTrip} />
    </AppLayout>
  )
}
