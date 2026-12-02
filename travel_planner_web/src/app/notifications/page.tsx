'use client'
import { useState, useEffect } from 'react'
import { Check, X, Bell } from 'lucide-react'
import toast from 'react-hot-toast'
import AppLayout from '@/components/layout/AppLayout'
import { Avatar } from '@/components/ui/Avatar'
import { itineraryApi, notificationApi } from '@/lib/api'
import type { Invitation, Notification as AppNotification } from '@/types'
import { useRouter } from 'next/navigation'

export default function NotificationsPage() {
  const router = useRouter()
  const [invitations, setInvitations] = useState<Invitation[]>([])
  const [notifications, setNotifications] = useState<AppNotification[]>([])
  const [loading, setLoading]         = useState(true)
  const [processing, setProcessing]   = useState<Set<number>>(new Set())

  useEffect(() => {
    Promise.all([
      itineraryApi.getInvitations().then(res => setInvitations(res as any)),
      notificationApi.getMyNotifications().then(res => setNotifications(res as any))
    ]).catch(() => toast.error('Không tải được thông báo'))
      .finally(() => setLoading(false))
  }, [])

  async function handleMarkAllRead() {
    try {
      await notificationApi.markAllAsRead()
      setNotifications(prev => prev.map(n => ({ ...n, isRead: true })))
      window.dispatchEvent(new Event('notifications-read'))
    } catch {}
  }

  async function handleMarkAsRead(id: number) {
    try {
      await notificationApi.markAsRead(id)
      setNotifications(prev => prev.map(n => n.notificationId === id ? { ...n, isRead: true } : n))
      window.dispatchEvent(new Event('notifications-read'))
    } catch {}
  }

  async function accept(id: number) {
    setProcessing(s => new Set(s).add(id))
    try {
      await itineraryApi.acceptInvitation(id)
      setInvitations(inv => inv.filter(i => i.itineraryId !== id))
      toast.success('Đã tham gia chuyến đi!')
    } catch { toast.error('Có lỗi xảy ra') }
    finally { setProcessing(s => { const n = new Set(s); n.delete(id); return n }) }
  }

  async function decline(id: number) {
    setProcessing(s => new Set(s).add(id))
    try {
      await itineraryApi.declineInvitation(id)
      setInvitations(inv => inv.filter(i => i.itineraryId !== id))
      toast('Đã từ chối lời mời')
    } catch { toast.error('Có lỗi xảy ra') }
    finally { setProcessing(s => { const n = new Set(s); n.delete(id); return n }) }
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto px-4 py-6">
        {/* Topbar */}
        <div className="flex flex-wrap items-center justify-between gap-3 mb-4">
          <h1 className="text-2xl font-black text-text-primary">Thông báo</h1>
          {invitations.length > 0 && (
            <span className="badge bg-danger/15 text-danger">{invitations.length} mới</span>
          )}
        </div>

        {loading && (
          <div className="flex justify-center py-16">
            <span className="w-8 h-8 rounded-full animate-spin" />
          </div>
        )}

        {!loading && invitations.length === 0 && notifications.length === 0 && (
          <div className="text-center py-20">
            <Bell className="w-12 h-12 text-text-secondary/30 mx-auto mb-3" />
            <p className="font-bold text-text-primary">Không có thông báo mới</p>
            <p className="text-sm text-text-secondary mt-1">Bạn đã xử lý hết rồi!</p>
          </div>
        )}

        {invitations.length > 0 && (
          <div className="card overflow-hidden">
            <div className="px-4 py-3">
              <p className="text-sm font-bold text-text-secondary uppercase tracking-wide">
                Lời mời tham gia chuyến đi
              </p>
            </div>
            <div className="divide-y divide-border">
              {invitations.map(inv => {
                const busy = processing.has(inv.itineraryId)
                return (
                  <div key={inv.itineraryId} className="flex items-center gap-3 px-4 py-4">
                    <div className="w-10 h-10 rounded-[8px] bg-primary-50 flex items-center justify-center shrink-0">
                      ✈️
                    </div>
                    <div className="flex-1 min-w-0">
                      <p className="text-sm font-bold truncate">{inv.itineraryTitle}</p>
                      <p className="text-xs text-text-secondary mt-0.5">
                        Mời bởi <strong>{inv.inviterName}</strong>
                      </p>
                    </div>
                    {busy ? (
                      <span className="w-5 h-5 rounded-full animate-spin shrink-0" />
                    ) : (
                      <div className="flex items-center gap-2 shrink-0">
                        <button
                          onClick={() => decline(inv.itineraryId)}
                          className="w-9 h-9 rounded-lg flex items-center justify-center text-text-secondary hover:bg-bg">
                          <X className="w-4 h-4" />
                        </button>
                        <button
                          onClick={() => accept(inv.itineraryId)}
                          className="w-9 h-9 rounded-lg bg-success text-white flex items-center justify-center hover:bg-emerald-600">
                          <Check className="w-4 h-4" />
                        </button>
                      </div>
                    )}
                  </div>
                )
              })}
            </div>
          </div>
        )}

        {/* --- DANH SÁCH THÔNG BÁO CHUNG --- */}
        {notifications.length > 0 && (
          <div className="card overflow-hidden mt-6">
            <div className="px-4 py-3 flex justify-between items-center">
              <p className="text-sm font-bold text-text-secondary uppercase tracking-wide">
                Thông báo khác
              </p>
              {notifications.some(n => !n.isRead) && (
                <button onClick={handleMarkAllRead} className="text-xs font-medium text-primary-600 hover:underline">
                  Đánh dấu đã đọc tất cả
                </button>
              )}
            </div>
            <div className="divide-y divide-border">
              {notifications.map(n => (
                <div 
                  key={n.notificationId} 
                  onClick={async () => {
                    if (!n.isRead) await handleMarkAsRead(n.notificationId);
                    if (n.relatedId) {
                      router.push(`/post/${n.relatedId}`);
                    }
                  }}
                  className={`flex items-center gap-3 px-4 py-4 cursor-pointer transition-colors ${n.isRead ? 'bg-bg opacity-70' : 'bg-primary-50/50 hover:bg-primary-50'}`}
                >
                  <div className={`w-10 h-10 rounded-[8px] flex items-center justify-center shrink-0 ${n.isRead ? 'bg-surface' : 'bg-primary-200 text-primary-600'}`}>
                    <Bell className="w-5 h-5" />
                  </div>
                  <div className="flex-1 min-w-0">
                    <p className={`text-sm ${n.isRead ? 'text-text-secondary' : 'text-text-primary font-bold'}`}>
                      {n.content}
                    </p>
                    <p className="text-xs text-text-secondary mt-0.5">
                      {new Date(n.createdAt).toLocaleString('vi-VN')}
                    </p>
                  </div>
                  {!n.isRead && (
                    <div className="w-2.5 h-2.5 rounded-full bg-primary-600 shrink-0"></div>
                  )}
                </div>
              ))}
            </div>
          </div>
        )}
      </div>
    </AppLayout>
  )
}
