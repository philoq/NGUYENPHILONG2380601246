'use client'
import { useState, useEffect, useRef } from 'react'
import { Plus, Plane, Map, Users, Trash2, Calendar, ChevronRight, MoreHorizontal, Edit2, Copy } from 'lucide-react'
import { useRouter } from 'next/navigation'
import useSWR from 'swr'
import toast from 'react-hot-toast'
import AppLayout from '@/components/layout/AppLayout'
import ProvinceSelect from '@/components/trips/ProvinceSelect'
import { fetcher, itineraryApi, getUserId } from '@/lib/api'
import { cn, formatDate } from '@/lib/utils'
import type { Itinerary } from '@/types'
import dynamic from 'next/dynamic'

const TripsOnboardingTour = dynamic(() => import('@/components/onboarding/TripsOnboardingTour'), { ssr: false })

function TripMenu({ onEdit, onDelete, onClone, isOwner }: { onEdit: () => void, onDelete: () => void, onClone: () => void, isOwner: boolean }) {
  const [show, setShow] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) setShow(false)
    }
    if (show) document.addEventListener('mousedown', handleClickOutside)
    return () => document.removeEventListener('mousedown', handleClickOutside)
  }, [show])

  return (
    <div ref={menuRef} className={cn("relative shrink-0 h-fit", show && "z-50")} onClick={e => e.stopPropagation()}>
      <button 
        onClick={() => setShow(s => !s)} 
        className="p-1.5 rounded-[8px] text-text-secondary hover:text-text-primary hover:bg-surface/50 transition-colors opacity-0 group-hover:opacity-100"
      >
        <MoreHorizontal className="w-5 h-5" />
      </button>
      {show && (
        <div className="absolute right-[14px] top-8 w-40 drop-shadow-[0_0_15px_rgba(0,0,0,0.1)] dark:drop-shadow-[0_0_15px_rgba(0,0,0,0.3)]">
          <div className="absolute -top-[10px] right-0 w-0 h-0 border-b-[10px] border-b-white dark:border-b-surface border-l-[12px] border-l-transparent" />
          <div className="relative bg-white dark:bg-surface rounded-[8px] rounded-tr-none overflow-hidden flex flex-col">
            {isOwner && (
              <button
                onClick={() => { setShow(false); onEdit(); }}
                className="w-full flex items-center gap-3 px-4 py-3 text-[0.8125rem] font-bold hover:bg-bg/80 transition-colors text-text-primary"
              >
                <Edit2 className="w-4 h-4 text-primary-500" /> Chỉnh sửa
              </button>
            )}
            <button
              onClick={() => { setShow(false); onClone(); }}
              className="w-full flex items-center gap-3 px-4 py-3 text-[0.8125rem] font-bold hover:bg-bg/80 transition-colors text-text-primary"
            >
              <Copy className="w-4 h-4 text-success" /> Bản sao
            </button>
            {isOwner && (
              <button
                onClick={() => { setShow(false); onDelete(); }}
                className="w-full flex items-center gap-3 px-4 py-3 text-[0.8125rem] font-bold hover:bg-danger/10 transition-colors text-danger"
              >
                <Trash2 className="w-4 h-4" /> Xoá
              </button>
            )}
          </div>
        </div>
      )}
    </div>
  )
}

export default function TripsPage() {
  const router  = useRouter()
  const [isMounted, setIsMounted] = useState(false)
  const [createOpen, setCreate] = useState(false)
  const [newTitle, setTitle]    = useState('')
  const [newProvince, setNewProvince] = useState('')
  const [creating, setCreating] = useState(false)

  const [editOpen, setEditOpen] = useState(false)
  const [editId, setEditId] = useState<number | null>(null)
  const [editTitle, setEditTitle] = useState('')
  const [editProvince, setEditProvince] = useState('')

  const { data: myTrips, mutate: refreshMine } = useSWR<Itinerary[]>('/Itineraries', fetcher)

  useEffect(() => setIsMounted(true), [])

  const trips = myTrips ?? []

  async function create() {
    if (!newTitle.trim()) { toast.error('Vui lòng nhập tên chuyến đi'); return }
    if (!newProvince) { toast.error('Vui lòng chọn tỉnh/thành phố'); return }
    setCreating(true)
    try {
      await itineraryApi.create(newTitle.trim(), newProvince)
      toast.success('Đã tạo chuyến đi!')
      setTitle(''); setNewProvince(''); setCreate(false)
      refreshMine()
    } catch { toast.error('Tạo thất bại') }
    finally { setCreating(false) }
  }

  async function del(id: number) {
    if (!confirm('Xoá vĩnh viễn chuyến đi này?')) return
    try {
      await itineraryApi.delete(id)
      toast.success('Đã xoá chuyến đi')
      refreshMine()
    } catch { toast.error('Xoá thất bại') }
  }

  function openEdit(it: Itinerary) {
    setEditId(it.itineraryId)
    setEditTitle(it.title || '')
    setEditProvince(it.provinceCode ?? '')
    setEditOpen(true)
  }

  async function saveEdit() {
    if (!editId || !editTitle.trim()) return
    const tId = toast.loading('Đang lưu...')
    try {
      const target = trips.find(t => t.itineraryId === editId)
      if (target) {
        await itineraryApi.update(editId, { title: editTitle.trim(), provinceCode: editProvince || undefined })
        toast.success('Đã cập nhật chuyến đi!', { id: tId })
        refreshMine()
        setEditOpen(false)
      }
    } catch { toast.error('Cập nhật chuyến đi thất bại', { id: tId }) }
  }

  async function cloneItinerary(it: Itinerary) {
    const tId = toast.loading('Đang nhân bản...')
    try {
      await itineraryApi.clone(it.itineraryId, { title: it.title + ' (Bản sao)' })
      toast.success('Đã tạo bản sao!', { id: tId })
      refreshMine()
    } catch {
      toast.error('Nhân bản thất bại', { id: tId })
    }
  }



  const roleBadge = (it: Itinerary) => {
    const currentUserId = getUserId();
    let roleName = 'Thành viên';
    let roleClass = 'bg-gray-100 text-gray-600 dark:bg-white/10 dark:text-gray-300';

    if (it.ownerId === currentUserId) {
      roleName = 'Trưởng nhóm';
      roleClass = 'bg-amber-100 text-amber-700 dark:bg-amber-500/20 dark:text-amber-400';
    } else {
      const myMemberRecord = it.itineraryMembers?.find((m: any) => m.userId === currentUserId);
      if (myMemberRecord) {
        if (myMemberRecord.role?.toLowerCase() === 'editor') {
          roleName = 'Người chỉnh sửa';
          roleClass = 'bg-blue-100 text-blue-700 dark:bg-blue-500/20 dark:text-blue-400';
        } else if (myMemberRecord.role?.toLowerCase() === 'viewer') {
          roleName = 'Người xem';
        }
      }
    }

    return <span className={cn("badge normal-case px-2 py-0.5 text-[0.625rem]", roleClass)}>{roleName}</span>
  }

  if (!isMounted) return <div className="min-h-screen bg-bg"></div>

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <TripsOnboardingTour />
      <div className="max-w-[768px] mx-auto px-4 py-6">
        {/* Topbar */}
        <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
          <h1 className="text-2xl font-black text-text-primary">Chuyến đi của bạn</h1>
          <div className="flex flex-wrap gap-2">
            <button id="tour-trips-ai" onClick={() => router.push('/ai-planner')} className="bg-primary-600 hover:bg-primary-700 text-white h-9 px-4 rounded-[8px] shadow-sm hover:shadow-md transition-all font-bold">
              ✨ Tạo bằng AI
            </button>
            <button id="tour-trips-manual" onClick={() => setCreate(true)} className="btn-primary h-9 px-4 rounded-[8px]">
              <Plus className="w-4 h-4" /> Tạo thủ công
            </button>
          </div>
        </div>
        {trips.length === 0 && (
          <div className="text-center py-20">
            <p className="text-4xl mb-3">🧳</p>
            <p className="font-bold text-text-primary">
              Bạn chưa có chuyến đi nào
            </p>
            <p className="text-sm text-text-secondary mt-1">
              Nhấn + để tạo chuyến đi đầu tiên!
            </p>
            <button onClick={() => setCreate(true)} className="btn-primary mt-4">
              <Plus className="w-4 h-4" /> Tạo chuyến đi
            </button>
          </div>
        )}

        <div className="space-y-3">
          {trips.map(it => (
            <div key={it.itineraryId}
              className="card interactive p-4 flex items-center gap-3 transition-colors cursor-pointer group"
              onClick={() => router.push(`/trips/${it.itineraryId}`)}>
              <div className="w-12 h-12 rounded-[8px] bg-primary-50 flex items-center justify-center shrink-0">
                <Plane className="w-6 h-6 text-primary-600" />
              </div>
              <div className="flex-1 min-w-0">
                <p className="font-bold text-text-primary truncate">{it.title}</p>
                <div className="flex items-center gap-3 mt-1.5 flex-wrap">
                  {(it.totalDays ?? 0) > 0 && (
                    <span className="chip">
                      <Calendar className="w-3 h-3" /> {it.totalDays} ngày
                    </span>
                  )}
                  {(it.memberCount ?? 0) > 0 && (
                    <span className="chip">
                      <Users className="w-3 h-3" /> {it.memberCount} thành viên
                    </span>
                  )}
                  {roleBadge(it)}
                  {(it.startDate || it.endDate) && (
                    <span className="badge normal-case px-2 py-0.5 text-[0.625rem] bg-primary-50 text-primary-600 dark:bg-primary-500/20 dark:text-primary-400">
                      {
                        [it.startDate, it.endDate].map(d => {
                          if (!d) return '?'
                          const p = d.split('T')[0].split('-')
                          return p.length === 3 ? `${p[2]}/${p[1]}/${p[0]}` : '?'
                        }).join(' - ')
                      }
                    </span>
                  )}
                </div>
              </div>
              <div className="flex items-center gap-1">
                <TripMenu 
                  isOwner={it.ownerId === getUserId()} 
                  onEdit={() => openEdit(it)} 
                  onDelete={() => del(it.itineraryId)} 
                  onClone={() => cloneItinerary(it)} 
                />
              </div>
            </div>
          ))}
        </div>
      </div>

      {createOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
          onClick={e => { if (e.target === e.currentTarget) setCreate(false) }}>
          <div className="w-full max-w-sm bg-surface rounded-modal shadow-elevated overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4">
              <h2 className="text-[0.9375rem] font-black">Tạo chuyến đi mới</h2>
              <button onClick={() => setCreate(false)} className="btn-ghost p-1">✕</button>
            </div>
            <div className="p-5 space-y-4">
              <div>
                <label className="label">Tên chuyến đi</label>
                <input
                  className="input"
                  placeholder="VD: Khám phá quận 1 cuối tuần"
                  value={newTitle}
                  onChange={e => setTitle(e.target.value)}
                  onKeyDown={e => e.key === 'Enter' && create()}
                  autoFocus
                />
              </div>
              <ProvinceSelect id="trip-create-province" value={newProvince} onChange={setNewProvince} />
              <div className="flex gap-2">
                <button onClick={() => setCreate(false)} className="btn-outline flex-1">Huỷ</button>
                <button onClick={create} disabled={creating || !newProvince} className="btn-primary flex-1">
                  {creating ? <span className="w-4 h-4 rounded-full animate-spin" /> : 'Tạo'}
                </button>
              </div>
            </div>
          </div>
        </div>
      )}

      {editOpen && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
          onClick={e => { if (e.target === e.currentTarget) setEditOpen(false) }}>
          <div className="w-full max-w-sm bg-surface rounded-modal shadow-elevated overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4">
              <h2 className="text-[0.9375rem] font-black">Chỉnh sửa chuyến đi</h2>
              <button onClick={() => setEditOpen(false)} className="btn-ghost p-1">✕</button>
            </div>
            <div className="p-5 space-y-4">
              <div>
                <label className="label">Tên chuyến đi mới</label>
                <input
                  className="input"
                  value={editTitle}
                  onChange={e => setEditTitle(e.target.value)}
                  onKeyDown={e => e.key === 'Enter' && saveEdit()}
                  autoFocus
                />
              </div>
              <ProvinceSelect id="trip-edit-province" value={editProvince} onChange={setEditProvince} />
              <div className="flex gap-2">
                <button onClick={() => setEditOpen(false)} className="btn-outline flex-1">Huỷ</button>
                <button onClick={saveEdit} className="btn-primary flex-1">Lưu</button>
              </div>
            </div>
          </div>
        </div>
      )}
    </AppLayout>
  )
}
