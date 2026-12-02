'use client'
import { useState, useEffect, useRef } from 'react'
import {
  Crown, Shield, User, UserPlus, MoreHorizontal,
  UserMinus, ArrowUp, ArrowDown, Loader2, Clock, X
} from 'lucide-react'
import toast from 'react-hot-toast'
import { Avatar } from '@/components/ui/Avatar'
import { memberApi, userApi, fetcher, BASE_URL } from '@/lib/api'
import { cn } from '@/lib/utils'
import type { Member } from '@/types'

interface Props {
  itineraryId: number
  members: Member[]
  myRole: 'Owner' | 'Deputy' | 'Member' | 'None'
  ownerId: number
  onRefresh: () => void
}

const ROLE_CONFIG = {
  Owner: { label: 'Trưởng nhóm', icon: Crown, color: 'text-amber-500  bg-amber-50' },
  Deputy: { label: 'Phó nhóm', icon: Shield, color: 'text-primary-600 bg-primary-50' },
  Member: { label: 'Thành viên', icon: User, color: 'text-text-secondary bg-bg' },
}

export default function MembersTab({ itineraryId, members, myRole, ownerId, onRefresh }: Props) {
  const [inviteOpen, setInviteOpen] = useState(false)
  const [inviteId, setInviteId] = useState('')
  const [inviting, setInviting] = useState(false)
  const [suggestions, setSuggestions] = useState<any[]>([])
  const [showSuggestions, setShowSuggestions] = useState(false)
  const [selectedUsers, setSelectedUsers] = useState<any[]>([])
  const [showInput, setShowInput] = useState(true)

  useEffect(() => {
    if (!inviteId.trim() || !inviteOpen) {
      setSuggestions([])
      setShowSuggestions(false)
      return
    }
    const timer = setTimeout(async () => {
      try {
        const results = await userApi.searchUsers(inviteId)
        setSuggestions(results)
        setShowSuggestions(true)
      } catch (e) {}
    }, 300)
    return () => clearTimeout(timer)
  }, [inviteId, inviteOpen])
  const [menuFor, setMenuFor] = useState<number | null>(null)
  const [processing, setProcessing] = useState<Set<number>>(new Set())

  // Split: accepted vs pending
  const accepted = members.filter(m => m.status === 'Accepted')
  const pending = members.filter(m => m.status === 'Pending')

  const canManage = myRole === 'Owner' || myRole === 'Deputy'

  async function invite() {
    const targets: (number | string)[] = selectedUsers.length > 0 ? selectedUsers.map(u => u.userId) : (inviteId.trim() ? [inviteId.trim()] : [])
    if (targets.length === 0) { toast.error('Vui lòng chọn hoặc nhập Tên người dùng'); return }
    setInviting(true)
    try {
      await Promise.all(targets.map(target => memberApi.invite(itineraryId, target)))
      toast.success('Đã gửi lời mời!')
      setInviteId('')
      setSelectedUsers([])
      setShowInput(true)
      setInviteOpen(false)
      onRefresh()
    } catch (e: any) { toast.error(e.message || 'Có lỗi xảy ra') }
    finally { setInviting(false) }
  }

  async function kick(userId: number) {
    if (!confirm('Gỡ thành viên này khỏi chuyến đi?')) return
    busy(userId, async () => {
      await memberApi.kick(itineraryId, userId)
      toast.success('Đã gỡ thành viên')
      onRefresh()
    })
  }

  async function promote(userId: number) {
    busy(userId, async () => {
      await memberApi.promote(itineraryId, userId)
      toast.success('Đã thăng chức thành Phó nhóm!')
      onRefresh()
    })
  }

  async function demote(userId: number) {
    busy(userId, async () => {
      await memberApi.demote(itineraryId, userId)
      toast.success('Đã giáng chức về Thành viên')
      onRefresh()
    })
  }

  async function busy(userId: number, fn: () => Promise<void>) {
    setProcessing(s => new Set(s).add(userId))
    setMenuFor(null)
    try { await fn() }
    catch (e: any) { toast.error(e.message) }
    finally { setProcessing(s => { const n = new Set(s); n.delete(userId); return n }) }
  }

  function RoleBadge({ role }: { role: 'Owner' | 'Deputy' | 'Member' }) {
    const cfg = ROLE_CONFIG[role]
    const Icon = cfg.icon
    return (
      <span className={cn('flex items-center gap-1 px-2 py-0.5 rounded-full text-xs font-bold', cfg.color)}>
        <Icon className="w-3 h-3" />{cfg.label}
      </span>
    )
  }

  function MemberRow({ m }: { m: Member }) {
    const name = m.username ?? `User #${m.userId}`
    const isOwner = m.userId === ownerId
    const roleStr = m.role ? m.role.trim() : 'Member'
    const role = isOwner ? 'Owner' : (roleStr === 'Deputy' ? 'Deputy' : 'Member')
    const busy = processing.has(m.userId)
    const isMenu = menuFor === m.userId

    // What actions are available?
    const canKick = canManage && !isOwner && !(myRole === 'Owner' && role === 'Owner') && !(myRole === 'Deputy' && role === 'Deputy')
    const canPromote = myRole === 'Owner' && role === 'Member'
    const canDemote = myRole === 'Owner' && role === 'Deputy'
    const hasMenu = canKick || canPromote || canDemote

    return (
      <div className="flex items-center gap-3 px-4 py-3 group">
        <Avatar name={m.user?.username || name} src={m.user?.avatarUrl ? (m.user.avatarUrl.startsWith('http') ? m.user.avatarUrl : `${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}${m.user.avatarUrl}`) : undefined} size="sm" />
        <div className="flex-1 min-w-0">
          <p className="text-sm font-bold truncate">{m.user?.fullName || m.user?.username || name}</p>
          {m.user?.username && <p className="text-xs text-text-secondary truncate">@{m.user.username}</p>}
        </div>
        <RoleBadge role={role} />

        {hasMenu && (
          <div className="relative">
            {busy ? (
              <Loader2 className="w-4 h-4 animate-spin text-text-secondary" />
            ) : (
              <>
                <button
                  onClick={() => setMenuFor(isMenu ? null : m.userId)}
                  className="p-1.5 rounded-lg text-text-secondary hover:bg-bg opacity-0 group-hover:opacity-100 transition-opacity">
                  <MoreHorizontal className="w-4 h-4" />
                </button>
                {isMenu && (
                  <>
                    <div className="fixed inset-0 z-10" onClick={() => setMenuFor(null)} />
                    <div className="absolute right-0 bottom-8 z-20 w-48 bg-surface rounded-[8px] shadow-elevated overflow-hidden">
                      {canPromote && (
                        <button onClick={() => promote(m.userId)}
                          className="w-full flex items-center gap-2.5 px-4 py-2.5 text-sm font-semibold hover:bg-bg text-primary-600">
                          <ArrowUp className="w-4 h-4" /> Thăng chức
                        </button>
                      )}
                      {canDemote && (
                        <button onClick={() => demote(m.userId)}
                          className="w-full flex items-center gap-2.5 px-4 py-2.5 text-sm font-semibold hover:bg-bg">
                          <ArrowDown className="w-4 h-4" /> Giáng chức
                        </button>
                      )}
                      {canKick && (
                        <button onClick={() => kick(m.userId)}
                          className="w-full flex items-center gap-2.5 px-4 py-2.5 text-sm font-semibold hover:bg-bg text-danger">
                          <UserMinus className="w-4 h-4" /> Gỡ khỏi nhóm
                        </button>
                      )}
                    </div>
                  </>
                )}
              </>
            )}
          </div>
        )}
      </div>
    )
  }

  return (
    <div className="space-y-4">
      {/* Header + invite button */}
      <div className="flex items-center justify-between">
        <div>
          <p className="font-bold text-text-primary">{accepted.length} thành viên</p>
          {pending.length > 0 && (
            <p className="text-xs text-text-secondary">{pending.length} lời mời đang chờ</p>
          )}
        </div>
        {canManage && (
          <button onClick={() => setInviteOpen(o => !o)} className="btn-primary h-9 px-4">
            <UserPlus className="w-4 h-4" /> Mời thành viên
          </button>
        )}
      </div>

      {/* Invite form */}
      {inviteOpen && (
        <div className="card p-4 space-y-3">
          <p className="text-sm font-bold">Chọn người dùng hoặc nhập tên / ID để mời</p>
          <div className="flex flex-col gap-2">
            <div className="flex flex-col gap-2">
              {selectedUsers.map(u => (
                <div key={u.userId} className="flex-1 flex items-center gap-3 px-3 py-1.5 rounded-[8px] bg-primary-500/5">
                  <Avatar name={u.username} src={u.avatarUrl} size="sm" />
                  <div className="flex-1 min-w-0">
                    <p className="text-sm font-bold text-text-primary truncate">{u.fullName || u.username}</p>
                    <p className="text-xs text-text-secondary truncate">@{u.username}</p>
                  </div>
                  <button onClick={() => setSelectedUsers(prev => prev.filter(x => x.userId !== u.userId))} className="p-1.5 text-text-secondary hover:text-danger rounded-full hover:bg-danger/10 transition-colors">
                    <X className="w-4 h-4" />
                  </button>
                </div>
              ))}
            </div>
            
            <div className="flex gap-2">
              {(showInput || selectedUsers.length === 0) ? (
                <div className="flex-1 relative">
                  <input
                    className="input w-full"
                    type="text"
                    placeholder="VD: 42 hoặc hieu_nguyen"
                    value={inviteId}
                    onChange={e => {
                      setInviteId(e.target.value);
                      setShowSuggestions(true);
                    }}
                    onKeyDown={e => e.key === 'Enter' && invite()}
                    autoFocus
                  />
                  {showSuggestions && suggestions.length > 0 && (
                    <div className="absolute top-full left-0 right-0 mt-1 bg-surface rounded-[8px] shadow-elevated z-50 overflow-hidden max-h-64 overflow-y-auto">
                      {suggestions.map(s => (
                        <div key={s.userId} 
                             className="flex items-center gap-3 p-3 hover:bg-bg cursor-pointer transition-colors"
                             onClick={() => {
                               if (!selectedUsers.find(x => x.userId === s.userId)) {
                                 setSelectedUsers(prev => [...prev, s]);
                               }
                               setInviteId('');
                               setShowSuggestions(false);
                               setShowInput(false);
                             }}>
                          <Avatar name={s.username} src={s.avatarUrl} size="sm" />
                          <div className="flex-1 min-w-0">
                            <p className="text-sm font-bold text-text-primary truncate">{s.fullName || s.username}</p>
                            <p className="text-xs text-text-secondary truncate">@{s.username}</p>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              ) : (
                <button onClick={() => setShowInput(true)} className="flex-1 btn-outline h-10 text-text-secondary hover:text-primary-600 transition-colors">
                  <UserPlus className="w-4 h-4 mr-2" /> Mời thêm người khác
                </button>
              )}
            </div>
            
            <div className="flex gap-2 mt-2">
              <button onClick={invite} disabled={inviting || (selectedUsers.length === 0 && !inviteId.trim())} className="flex-1 btn-primary h-10 px-5">
                {inviting ? <Loader2 className="w-4 h-4 animate-spin mx-auto" /> : `Gửi lời mời ${selectedUsers.length > 0 ? `(${selectedUsers.length})` : ''}`}
              </button>
              <button onClick={() => { setInviteOpen(false); setInviteId(''); setSelectedUsers([]); setShowInput(true); }}
                className="btn-outline h-10 px-4 shrink-0">Huỷ</button>
            </div>
          </div>
          <p className="text-xs text-text-secondary">
            💡 Người dùng sẽ thấy lời mời trong trang Thông báo
          </p>
        </div>
      )}

      {/* Accepted members */}
      <div className="card">
        <p className="px-4 py-2.5 text-xs font-bold text-text-secondary uppercase tracking-wider">
          Thành viên ({accepted.length})
        </p>
        {accepted.length === 0 ? (
          <p className="text-center text-sm text-text-secondary py-6">Chưa có thành viên nào</p>
        ) : (
          accepted.map(m => <MemberRow key={m.userId} m={m} />)
        )}
      </div>

      {/* Pending invitations */}
      {pending.length > 0 && (
        <div className="card">
          <p className="px-4 py-2.5 text-xs font-bold text-text-secondary uppercase tracking-wider flex items-center gap-2">
            <Clock className="w-3.5 h-3.5" /> Đang chờ xác nhận ({pending.length})
          </p>
          {pending.map(m => {
            const name = m.username ?? `User #${m.userId}`
            return (
              <div key={m.userId} className="flex items-center gap-3 px-4 py-3">
                <Avatar name={name} size="sm" />
                <div className="flex-1">
                  <p className="text-sm font-bold">{name}</p>
                  <p className="text-xs text-text-secondary">Đã mời · Chờ xác nhận</p>
                </div>
                <span className="badge bg-amber-50 text-amber-600">Đang chờ</span>
              </div>
            )
          })}
        </div>
      )}

      {/* Role guide */}
      <div className="card p-4">
        <p className="text-xs font-bold text-text-secondary mb-3 uppercase tracking-wider">Phân quyền</p>
        <div className="space-y-2.5">
          {[
            { role: 'Owner' as const, desc: 'Toàn quyền: mời, gỡ, thăng/giáng chức, xoá chuyến đi' },
            { role: 'Deputy' as const, desc: 'Mời & gỡ thành viên thường, chỉnh sửa lịch trình' },
            { role: 'Member' as const, desc: 'Xem và chat nhóm, không chỉnh sửa' },
          ].map(({ role, desc }) => {
            const cfg = ROLE_CONFIG[role]
            const Icon = cfg.icon
            return (
              <div key={role} className="flex items-start gap-2.5">
                <span className={cn('flex items-center gap-1 px-2 py-0.5 rounded-full text-xs font-bold shrink-0', cfg.color)}>
                  <Icon className="w-3 h-3" />{cfg.label}
                </span>
                <p className="text-xs text-text-secondary">{desc}</p>
              </div>
            )
          })}
        </div>
      </div>
    </div>
  )
}
