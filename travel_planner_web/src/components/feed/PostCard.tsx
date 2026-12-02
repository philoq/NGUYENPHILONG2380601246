'use client'
import React, { useState } from 'react'
import Link from 'next/link'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import {
  Heart, MessageCircle, Share2, MoreHorizontal,
  Bookmark, Plane, Edit2, Trash2, Flag, ExternalLink, Copy
} from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import MentionText from '@/components/ui/MentionText'
import { cn, formatDate } from '@/lib/utils'
import { postApi, BASE_URL } from '@/lib/api'
import type { Post } from '@/types'
import CommentModal from './CommentModal'
import SnapshotModal from './SnapshotModal'

interface Props {
  post: Post
  currentUserId: number
  onDeleted: () => void
  onEdited: () => void
  onSavedChange?: (postId: number, saved: boolean) => void
}

// ── SỬA LỖI ĐƯỜNG DẪN ẢNH C# VÀ URL HOST ─────────────────────
function buildImageUrl(imageUrl?: string | null): string | null {
  if (!imageUrl) return null;
  if (imageUrl.startsWith('http://') || imageUrl.startsWith('https://')) return imageUrl;
  
  // 1. Chuyển đổi dấu gạch chéo ngược (Windows) thành gạch chéo tới (Web)
  let normalizedUrl = imageUrl.replace(/\\/g, '/');
  
  // 2. Đảm bảo có dấu / ở đầu chuỗi
  if (!normalizedUrl.startsWith('/')) {
    normalizedUrl = '/' + normalizedUrl;
  }

  // 3. Ghép với Base URL gốc (Bỏ đuôi /api đi nếu có)
  try {
    const apiOrigin = new URL(BASE_URL).origin; 
    // Trả về VD: http://localhost:5004/uploads/anh.jpg
    return `${apiOrigin}${normalizedUrl}`;
  } catch {
    return normalizedUrl;
  }
}

export default function PostCard({ post, currentUserId, onDeleted, onEdited, onSavedChange }: Props) {
  const router = useRouter()
  const [liked, setLiked]         = useState(post.isLikedByMe)
  const [likeCount, setLikeCount] = useState(post.likeCount)
  const [showMenu, setShowMenu]   = useState(false)
  const [showEdit, setShowEdit]   = useState(false)
  const [editContent, setEdit]    = useState(post.content)
  const [showComments, setShowComments] = useState(false)
  const [showSnapshotModal, setShowSnapshotModal] = useState(false)
  const [imgError, setImgError]   = useState(false)
  const [isSaved, setIsSaved]     = useState(post.isSavedByMe)
  const [savingPost, setSavingPost] = useState(false)

  // Clone state
  const [showCloneModal, setShowCloneModal] = useState(false)
  const [cloneTitle, setCloneTitle] = useState('')
  const [cloneDate, setCloneDate] = useState('')
  const [copyingTrip, setCopyingTrip] = useState(false)

  const menuRef = React.useRef<HTMLDivElement>(null)

  React.useEffect(() => {
    function handleClickOutside(event: MouseEvent) {
      if (menuRef.current && !menuRef.current.contains(event.target as Node)) {
        setShowMenu(false)
      }
    }
    if (showMenu) document.addEventListener('mousedown', handleClickOutside)
    return () => document.removeEventListener('mousedown', handleClickOutside)
  }, [showMenu])

  React.useEffect(() => {
    if (showEdit || showCloneModal) document.body.style.overflow = 'hidden'
    else document.body.style.overflow = 'unset'
    return () => { document.body.style.overflow = 'unset' }
  }, [showEdit, showCloneModal])

  const authorId = post.authorId ?? post.userId ?? 0
  const isMe     = authorId === currentUserId
  const name     = post.authorName ?? post.username ?? 'Người dùng'
  
  const imagesToRender = post.images && post.images.length > 0 ? post.images : (post.imageUrl ? [post.imageUrl] : [])
  const validImages = imagesToRender.map(buildImageUrl).filter(Boolean) as string[]

  async function toggleLike() {
    setLiked(l => !l)
    setLikeCount(c => liked ? c - 1 : c + 1)
    try { await postApi.toggleLike(post.postId) }
    catch { setLiked(l => !l); setLikeCount(c => liked ? c + 1 : c - 1) }
  }

  async function handleDelete() {
    if (!confirm('Xoá bài viết này?')) return
    try {
      await postApi.deletePost(post.postId)
      toast.success('Đã xoá bài viết')
      onDeleted()
    } catch { toast.error('Xoá thất bại') }
  }

  async function handleEdit() {
    try {
      await postApi.updatePost(post.postId, editContent)
      toast.success('Đã cập nhật bài viết')
      setShowEdit(false)
      onEdited()
    } catch { toast.error('Cập nhật thất bại') }
  }

  async function toggleSave() {
    if (savingPost) return
    setSavingPost(true)
    try {
      const res = await postApi.toggleSave(post.postId)
      setIsSaved(res.isSaved)
      onSavedChange?.(post.postId, res.isSaved)
      toast.success(res.message)
    } catch {
      toast.error('Không cập nhật được trạng thái lưu bài')
    } finally {
      setSavingPost(false)
    }
  }

  return (
    <>
      <article className="bg-white dark:bg-surface/80 overflow-hidden mb-6 rounded-[8px] shadow-sm">
        {/* ── Header ─────────────────────────────────────────── */}
        <div className="flex items-center gap-4 p-5 pb-2">
          {isMe
            ? <Avatar name={name} src={post.authorAvatarUrl} size="md" />
            : <Link href={`/profile/${authorId}`}><Avatar name={name} src={post.authorAvatarUrl} size="md" /></Link>}
          <div className="flex-1 min-w-0">
            {isMe
              ? <p className="text-base font-black tracking-tight">{name}</p>
              : <Link href={`/profile/${authorId}`} className="text-base font-black hover:text-primary-500 transition-colors tracking-tight">{name}</Link>}
            {post.locationName && (
               <p className="text-[15px] font-semibold text-text-primary">Đang ở <span className="text-primary-500">{post.locationName}</span></p>
            )}
            <p className="text-[15px] text-text-primary/80 font-semibold">
            {formatDate(post.createdAt)}</p>
          </div>

          {/* More menu */}
          <div ref={menuRef} className={cn("relative", showMenu && "z-50")}>
            <button onClick={() => setShowMenu(m => !m)} className="btn-ghost p-2 rounded-xl hover:bg-surface/50">
              <MoreHorizontal className="w-5 h-5" />
            </button>
            {showMenu && (
              <>
                <div className="absolute right-[18px] top-12 z-50 w-48 drop-shadow-[0_0_15px_rgba(0,0,0,0.1)] dark:drop-shadow-[0_0_15px_rgba(0,0,0,0.3)]">
                  {/* Arrow pointing up */}
                  <div className="absolute -top-[10px] right-0 w-0 h-0 border-b-[10px] border-b-white dark:border-b-surface border-l-[12px] border-l-transparent" />
                  
                  {/* Menu Box */}
                  <div className="relative bg-white dark:bg-surface rounded-xl rounded-tr-none overflow-hidden">
                  {isMe ? (
                    <>
                      <button
                        onClick={() => { setShowMenu(false); setShowEdit(true) }}
                        className="w-full flex items-center gap-3 px-5 py-3 text-sm font-bold hover:bg-bg/80 transition-colors text-text-primary">
                        <Edit2 className="w-4 h-4 text-primary-500" /> Chỉnh sửa
                      </button>
                      <button
                        onClick={() => { setShowMenu(false); handleDelete() }}
                        className="w-full flex items-center gap-3 px-5 py-3 text-sm font-bold hover:bg-danger/10 transition-colors text-danger">
                        <Trash2 className="w-4 h-4" /> Xoá bài
                      </button>
                    </>
                  ) : (
                    <button
                      onClick={() => { setShowMenu(false); toast.success('Đã gửi báo cáo!') }}
                      className="w-full flex items-center gap-3 px-5 py-3 text-sm font-bold hover:bg-warning/10 transition-colors text-warning">
                      <Flag className="w-4 h-4" /> Báo cáo
                    </button>
                  )}
                </div>
                </div>
              </>
            )}
          </div>
        </div>

        {/* ── Nội dung văn bản ───────────────────────────────── */}
        {post.content && (
          <p className="px-5 pt-3 pb-2 text-base leading-7 text-text-primary whitespace-pre-line font-semibold">
            <MentionText content={post.content} />
          </p>
        )}

        {/* ── Ảnh bài viết ───────────────────────────────────── */}
        {validImages.length > 0 && !imgError && (
          <div className="mt-3 w-full bg-bg">
            {validImages.length === 1 ? (
              <img
                src={validImages[0]}
                alt="Ảnh bài viết"
                className="w-full max-h-[600px] object-cover"
                onError={() => setImgError(true)}
              />
            ) : (
              <div className={`grid gap-1 ${(validImages.length === 2 || validImages.length === 4) ? 'grid-cols-2' : 'grid-cols-3'}`}>
                {validImages.slice(0, 6).map((imgUrl, idx) => {
                  const extraCount = validImages.length - 6;
                  const isLast = idx === 5;
                  return (
                    <div key={idx} className="relative aspect-square w-full">
                      <img
                        src={imgUrl}
                        alt="Ảnh bài viết"
                        className="w-full h-full object-cover"
                        onError={() => setImgError(true)}
                      />
                      {isLast && extraCount > 0 && (
                        <div className="absolute inset-0 bg-black/50 flex items-center justify-center text-white text-2xl font-bold">
                          +{extraCount}
                        </div>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>
        )}

        {/* Placeholder khi ảnh lỗi */}
        {validImages.length > 0 && imgError && (
          <div className="mt-3 mx-4 flex items-center justify-center h-24 bg-danger/10 rounded-xl text-xs font-medium text-danger gap-2">
            <span>⚠️</span> Không tải được ảnh đính kèm (Có thể là ảnh cũ hoặc url hỏng)
          </div>
        )}

        {/* ── Card lịch trình đính kèm ───────────────────────── */}
        {post.itinerarySnapshot && (
          <div className="mx-5 mt-4 rounded-2xl bg-primary-500/5 overflow-hidden group">
            <button
              onClick={() => setShowSnapshotModal(true)}
              className="w-full flex items-center gap-4 px-5 py-4 hover:bg-primary-500/10 transition-colors text-left"
            >
              <div className="w-12 h-12 rounded-2xl bg-gradient-primary flex items-center justify-center shrink-0 shadow-md group-hover:shadow-glow transition-all">
                <Plane className="w-6 h-6 text-white" />
              </div>
              <div className="flex-1 min-w-0">
                <p className="text-xs font-bold text-primary-600 uppercase tracking-wide mb-1">Lịch trình đính kèm</p>
                <p className="text-base font-black text-text-primary truncate">
                  {post.itinerarySnapshot.title}
                </p>
                {(post.itinerarySnapshot.totalDays ?? 0) > 0 && (
                  <p className="text-[13px] text-text-primary/80 font-semibold mt-1">
                    {post.itinerarySnapshot.totalDays} ngày khám phá
                  </p>
                )}
              </div>
              <ExternalLink className="w-5 h-5 text-primary-400 shrink-0 opacity-0 -translate-x-2 group-hover:opacity-100 group-hover:translate-x-0 transition-all" />
            </button>

            <div className="flex">
              <button
                onClick={() => setShowSnapshotModal(true)}
                className="flex-1 flex items-center justify-center gap-2 py-3 text-xs font-black text-primary-500 hover:bg-primary-500/10 transition-colors">
                <ExternalLink className="w-4 h-4" /> Xem chi tiết
              </button>
              {currentUserId > 0 && (
                <>
                  <div className="w-px bg-primary-500/10" />
                  <button
                    onClick={() => {
                      setCloneTitle('')
                      setCloneDate('')
                      setShowCloneModal(true)
                    }}
                    className="flex-1 flex items-center justify-center gap-2 py-3 text-xs font-black text-primary-500 hover:bg-primary-500/10 transition-colors">
                    <Copy className="w-4 h-4" /> Tạo bản sao
                  </button>
                </>
              )}
            </div>
          </div>
        )}

        {post.isItineraryDeleted && (
          <div className="mx-5 mt-4 flex items-center gap-3 bg-surface/50 rounded-2xl p-4 text-text-secondary text-sm font-medium">
            <span className="text-xl">🔗</span> Lịch trình đính kèm đã bị xoá
          </div>
        )}

        {/* ── Action buttons ──────────────────────────────────── */}
        <div className="flex items-center gap-2 px-4 py-3 mt-3 bg-surface/20">
          <button
            onClick={toggleLike}
            className={cn(
              'flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-bold hover:bg-danger/10 transition-all duration-300 group',
              liked ? 'text-danger' : 'text-text-primary hover:text-danger'
            )}>
            <Heart className={cn('w-5 h-5 transition-all duration-300 group-hover:scale-110', liked && 'fill-current text-danger scale-110')} />
            <span>{likeCount}</span>
          </button>
          <button
            onClick={() => setShowComments(true)}
            className="flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-bold text-text-primary hover:bg-primary-500/10 hover:text-primary-500 transition-all duration-300 group">
            <MessageCircle className="w-5 h-5 transition-transform duration-300 group-hover:scale-110" />
            <span>{post.commentCount}</span>
          </button>
          <button
            onClick={toggleSave}
            disabled={savingPost}
            className={cn(
              'flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-bold transition-all duration-300 group',
              isSaved ? 'text-primary-500' : 'text-text-primary hover:bg-primary-500/10 hover:text-primary-500'
            )}>
            <Bookmark className={cn('w-5 h-5 transition-transform duration-300 group-hover:scale-110', isSaved && 'fill-current')} />
          </button>
          <button
            onClick={() => {
              const postUrl = `${window.location.origin}/post/${post.postId}`
              navigator.clipboard.writeText(postUrl)
              toast.success('Đã sao chép link!')
            }}
            className="flex items-center gap-2 px-4 py-2 rounded-xl text-sm font-bold text-text-primary hover:bg-surface transition-all duration-300 ml-auto hover:shadow-sm">
            <Share2 className="w-4 h-4" /> Chia sẻ
          </button>
        </div>
      </article>

      {/* Modal Chỉnh sửa */}
      {showEdit && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
          onClick={e => { if (e.target === e.currentTarget) setShowEdit(false) }}>
          <div className="w-full max-w-md bg-surface rounded-modal shadow-elevated overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4">
              <h2 className="text-[15px] font-black">Chỉnh sửa bài viết</h2>
              <button onClick={() => setShowEdit(false)} className="btn-ghost p-1.5 rounded-lg text-lg">✕</button>
            </div>
            <div className="p-5">
              <textarea
                className="input min-h-[120px] resize-none"
                value={editContent}
                onChange={e => setEdit(e.target.value)}
                autoFocus
              />
              <div className="flex justify-end gap-2 mt-4">
                <button onClick={() => setShowEdit(false)} className="btn-outline">Huỷ</button>
                <button onClick={handleEdit} className="btn-primary">Lưu thay đổi</button>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Modal Clone Lịch trình */}
      {showCloneModal && (
        <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
          onClick={e => { if (e.target === e.currentTarget) setShowCloneModal(false) }}>
          <div className="w-full max-w-md bg-surface rounded-modal shadow-elevated overflow-hidden">
            <div className="flex items-center justify-between px-5 py-4">
              <h2 className="text-[15px] font-black text-text-primary">Sao chép lịch trình</h2>
              <button onClick={() => setShowCloneModal(false)} className="btn-ghost p-1.5 rounded-lg text-lg">✕</button>
            </div>
            <div className="p-5 space-y-4">
              <div>
                <label htmlFor={`copy-title-${post.postId}`} className="block text-sm font-bold text-text-primary mb-1">Tên chuyến đi mới (tùy chọn)</label>
                <input id={`copy-title-${post.postId}`} type="text" maxLength={255} className="input" placeholder={`${post.itinerarySnapshot?.title ?? ''} (Bản sao)`} value={cloneTitle} onChange={e => setCloneTitle(e.target.value)} />
              </div>
              <div>
                <label htmlFor={`copy-date-${post.postId}`} className="block text-sm font-bold text-text-primary mb-1">Ngày bắt đầu (bắt buộc)</label>
                <input id={`copy-date-${post.postId}`} required type="date" className="input" value={cloneDate} onChange={e => setCloneDate(e.target.value)} />
              </div>
              
              <div className="flex justify-end gap-2 mt-6">
                <button onClick={() => setShowCloneModal(false)} className="btn-outline">Huỷ</button>
                <button disabled={!cloneDate || copyingTrip} onClick={async () => {
                  if (!cloneDate || copyingTrip) return
                  setCopyingTrip(true)
                  try {
                    const res = await postApi.copySharedItinerary(post.postId, {
                      title: cloneTitle.trim() || undefined,
                      startDate: cloneDate
                    })
                    toast.success('Đã lưu lịch trình!')
                    setShowCloneModal(false)
                    router.push(`/trips/${res.newItineraryId}`)
                  } catch (error) {
                    toast.error(error instanceof Error ? error.message : 'Lưu thất bại')
                  } finally { setCopyingTrip(false) }
                }} className="btn-primary">{copyingTrip ? 'Đang lưu…' : 'Xác nhận'}</button>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Modal Bình luận */}
      <CommentModal
        open={showComments}
        postId={post.postId}
        currentUserId={currentUserId}
        onClose={() => setShowComments(false)}
      />

      {post.itinerarySnapshot && (
        <SnapshotModal
          open={showSnapshotModal}
          postId={post.postId}
          onClose={() => setShowSnapshotModal(false)}
        />
      )}
    </>
  )
}
