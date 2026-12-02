'use client'
import { useState, useEffect, useRef } from 'react'
import { Send, X, Trash2, Heart, MessageCircle, Edit2, MoreHorizontal } from 'lucide-react'
import { toast } from 'react-hot-toast'
import { Avatar } from '@/components/ui/Avatar'
import { getUserId, getToken, postApi, BASE_URL } from '@/lib/api'
import { formatDate, cn } from '@/lib/utils'
import type { Comment } from '@/types'
import MentionText from '@/components/ui/MentionText'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'

interface Props {
  open: boolean
  postId: number
  currentUserId: number
  onClose: () => void
}

function CommentMenu({ onEdit, onDelete }: { onEdit: () => void, onDelete: () => void }) {
  const [show, setShow] = useState(false)
  const menuRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (menuRef.current && !menuRef.current.contains(e.target as Node)) {
        setShow(false)
      }
    }
    document.addEventListener('mousedown', handleClickOutside)
    return () => document.removeEventListener('mousedown', handleClickOutside)
  }, [])

  return (
    <div ref={menuRef} className={cn("relative shrink-0 h-fit", show && "z-50")}>
      <button 
        onClick={() => setShow(s => !s)} 
        className="p-1.5 rounded-xl text-text-secondary hover:text-text-primary hover:bg-surface/50 transition-colors"
      >
        <MoreHorizontal className="w-4 h-4" />
      </button>
      {show && (
        <div className="absolute right-[14px] top-8 z-50 w-40 drop-shadow-[0_0_15px_rgba(0,0,0,0.1)] dark:drop-shadow-[0_0_15px_rgba(0,0,0,0.3)]">
          <div className="absolute -top-[10px] right-0 w-0 h-0 border-b-[10px] border-b-white dark:border-b-surface border-l-[12px] border-l-transparent" />
          <div className="relative bg-white dark:bg-surface rounded-xl rounded-tr-none overflow-hidden flex flex-col">
            <button
              onClick={() => { setShow(false); onEdit(); }}
              className="w-full flex items-center gap-3 px-4 py-3 text-[13px] font-bold hover:bg-bg/80 transition-colors text-text-primary"
            >
              <Edit2 className="w-4 h-4 text-primary-500" /> Chỉnh sửa
            </button>
            <button
              onClick={() => { setShow(false); onDelete(); }}
              className="w-full flex items-center gap-3 px-4 py-3 text-[13px] font-bold hover:bg-danger/10 transition-colors text-danger"
            >
              <Trash2 className="w-4 h-4" /> Xoá
            </button>
          </div>
        </div>
      )}
    </div>
  )
}


export default function CommentModal({ open, postId, currentUserId, onClose }: Props) {
  const [comments, setComments] = useState<Comment[]>([])
  const [loading, setLoading]   = useState(false)
  const [loadingMore, setLoadingMore] = useState(false)
  const [page, setPage]         = useState(1)
  const [hasMore, setHasMore]   = useState(true)
  const [text, setText]         = useState('')
  const [sending, setSending]   = useState(false)
  const [replyTo, setReplyTo]   = useState<{ id: number, username: string } | null>(null)
  const [editingId, setEditingId] = useState<number | null>(null)
  const [editContent, setEditContent] = useState('')
  const bottomRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (open) document.body.style.overflow = 'hidden'
    else document.body.style.overflow = 'unset'
    return () => { document.body.style.overflow = 'unset' }
  }, [open])

  useEffect(() => {
    if (!open) return
    setLoading(true)
    postApi.getComments(postId, 1, 10)
      .then(data => {
        setComments(data)
        setPage(1)
        setHasMore(data.length >= 10) // Approx check
      })
      .catch(() => toast.error('Không tải được bình luận'))
      .finally(() => setLoading(false))

    // Set up SignalR
    const connection = new HubConnectionBuilder()
      .withUrl(BASE_URL.replace('/api', '/postHub'), { accessTokenFactory: getToken })
      .configureLogging(LogLevel.Information)
      .withAutomaticReconnect()
      .build()

    connection.onreconnected(() =>
      connection.invoke('JoinPostGroup', postId.toString()).catch(console.error))

    connection.start()
      .then(() => {
        return connection.invoke('JoinPostGroup', postId.toString())
      })
      .catch(err => console.error('SignalR Connection Error: ', err))

    connection.on('ReceiveNewComment', (newComment: Comment) => {
      setComments(prev => {
        // Prevent duplicates
        if (prev.find(c => c.commentId === newComment.commentId)) return prev;
        return [...prev, newComment]
      })
    })

    connection.on('ReceiveCommentLikeUpdate', (update: { commentId: number, likeCount: number }) => {
      setComments(prev => prev.map(c => c.commentId === update.commentId ? { ...c, likeCount: update.likeCount } : c))
    })

    return () => {
      if (connection.state === 'Connected') {
        connection.invoke('LeavePostGroup', postId.toString()).finally(() => connection.stop())
      } else {
        connection.stop()
      }
    }
  }, [open, postId])

  useEffect(() => {
    if (open && !loading && comments.length <= 10) bottomRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [comments, open, loading])

  async function loadMore() {
    if (loadingMore || !hasMore) return
    setLoadingMore(true)
    const nextPage = page + 1
    try {
      const data = await postApi.getComments(postId, nextPage, 10)
      if (data.length > 0) {
        setComments(prev => {
          const newMap = new Map(prev.map(c => [c.commentId, c]))
          data.forEach((d: Comment) => newMap.set(d.commentId, d))
          return Array.from(newMap.values())
        })
        setPage(nextPage)
        if (data.length < 10) setHasMore(false)
      } else {
        setHasMore(false)
      }
    } catch { toast.error('Lỗi tải thêm bình luận') }
    finally { setLoadingMore(false) }
  }

  function handleReply(rootId: number, username: string) {
    setReplyTo({ id: rootId, username })
    setText(`@${username} `)
  }

  async function send() {
    if (!text.trim()) return
    setSending(true)
    try {
      const newCmt = await postApi.addComment(postId, text.trim(), replyTo?.id)
      setComments(prev => {
        if (prev.find(c => c.commentId === newCmt.commentId)) return prev;
        return [...prev, newCmt]
      })
      setText('')
      setReplyTo(null)
    } catch { toast.error('Gửi thất bại') }
    finally { setSending(false) }
  }

  async function del(commentId: number) {
    try {
      await postApi.deleteComment(commentId)
      // Delete children as well
      setComments(c => c.filter(x => x.commentId !== commentId && x.parentCommentId !== commentId))
    } catch { toast.error('Xoá thất bại') }
  }

  async function toggleLike(commentId: number) {
    try {
      // Optimistic update
      setComments(c => c.map(x => {
        if (x.commentId === commentId) {
          const isLiked = !x.isLikedByMe
          return { ...x, isLikedByMe: isLiked, likeCount: (x.likeCount ?? 0) + (isLiked ? 1 : -1) }
        }
        return x
      }))
      await postApi.toggleLikeComment(commentId)
    } catch { toast.error('Lỗi like bình luận') }
  }

  async function saveEdit() {
    if (!editingId || !editContent.trim()) return
    try {
      await postApi.updateComment(editingId, editContent.trim())
      setComments(c => c.map(x => x.commentId === editingId ? { ...x, content: editContent.trim() } : x))
      setEditingId(null)
    } catch { toast.error('Sửa thất bại') }
  }

  if (!open) return null

  // Build tree
  const rootComments = comments.filter(c => !c.parentCommentId)
  
  return (
    <div
      className="fixed inset-0 z-50 flex items-end sm:items-center justify-center p-0 sm:p-4 bg-black/40"
      onClick={e => { if (e.target === e.currentTarget) onClose() }}
    >
      <div className="w-full sm:max-w-[800px] bg-surface sm:rounded-modal rounded-t-modal shadow-elevated flex flex-col max-h-[80vh]">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-4 shrink-0">
          <h2 className="text-[15px] font-black">Bình luận</h2>
          <button onClick={onClose} className="btn-ghost p-1 rounded-lg">
            <X className="w-4 h-4" />
          </button>
        </div>

        {/* List */}
        <div className="flex-1 overflow-y-auto px-4 py-3 space-y-4">
          {loading && (
            <div className="flex justify-center py-8">
              <span className="w-6 h-6 rounded-full animate-spin" />
            </div>
          )}
          {!loading && rootComments.length === 0 && (
            <p className="text-center text-sm text-text-secondary py-10">
              Chưa có bình luận nào. Hãy là người đầu tiên!
            </p>
          )}
          {rootComments.map(c => {
            const replies = comments.filter(r => r.parentCommentId === c.commentId)
            return (
              <div key={c.commentId} className="space-y-3">
                <div className="flex gap-3 relative group">
                  <Avatar name={c.username} src={c.avatarUrl} size="sm" />
                  <div className="flex-1 min-w-0">
                    <div className="bg-bg rounded-xl px-3 py-2">
                      <p className="text-sm font-bold">{c.username}</p>
                      <p className="text-sm text-text-primary leading-relaxed break-words">
                        <MentionText content={c.content} />
                      </p>
                    </div>
                    <div className="flex items-center gap-4 mt-1.5 pl-1">
                      <p className="text-[13px] font-medium text-text-secondary">{formatDate(c.createdAt)}</p>
                      <button onClick={() => toggleLike(c.commentId)} className={`text-[13px] font-bold flex items-center gap-1 transition-colors ${c.isLikedByMe ? 'text-danger' : 'text-text-secondary hover:text-text-primary'}`}>
                        {c.isLikedByMe ? <Heart className="w-3.5 h-3.5 fill-danger" /> : <Heart className="w-3.5 h-3.5" />}
                        {c.likeCount ? c.likeCount : 'Thích'}
                      </button>
                      <button onClick={() => handleReply(c.commentId, c.username)} className="text-[13px] font-bold text-text-secondary hover:text-text-primary flex items-center gap-1 transition-colors">
                        <MessageCircle className="w-3.5 h-3.5" /> Trả lời
                      </button>
                    </div>
                  </div>
                  {c.userId === currentUserId && (
                    <CommentMenu 
                      onEdit={() => { setEditingId(c.commentId); setEditContent(c.content) }}
                      onDelete={() => del(c.commentId)}
                    />
                  )}
                </div>

                {/* Edit Form */}
                {editingId === c.commentId && (
                  <div className="flex items-center gap-2 mt-2">
                    <input
                      autoFocus
                      className="input flex-1 h-9 text-sm"
                      value={editContent}
                      onChange={e => setEditContent(e.target.value)}
                      onKeyDown={e => { if (e.key === 'Enter') saveEdit(); else if (e.key === 'Escape') setEditingId(null); }}
                    />
                    <button onClick={saveEdit} className="text-sm font-bold text-primary-600">Lưu</button>
                    <button onClick={() => setEditingId(null)} className="text-sm text-text-secondary">Huỷ</button>
                  </div>
                )}

                {/* Replies */}
                {replies.length > 0 && (
                  <div className="pl-11 space-y-3">
                    {replies.map(r => (
                      <div key={r.commentId} className="space-y-2">
                        <div className="flex gap-3 relative group">
                          <Avatar name={r.username} src={r.avatarUrl} size="sm" />
                          <div className="flex-1 min-w-0">
                            <div className="bg-bg rounded-xl px-3 py-2">
                              <p className="text-sm font-bold">{r.username}</p>
                              <p className="text-sm text-text-primary leading-relaxed break-words">
                                <MentionText content={r.content} />
                              </p>
                            </div>
                            <div className="flex items-center gap-4 mt-1.5 pl-1">
                              <p className="text-[13px] font-medium text-text-secondary">{formatDate(r.createdAt)}</p>
                              <button onClick={() => toggleLike(r.commentId)} className={`text-[13px] font-bold flex items-center gap-1 transition-colors ${r.isLikedByMe ? 'text-danger' : 'text-text-secondary hover:text-text-primary'}`}>
                                {r.isLikedByMe ? <Heart className="w-3.5 h-3.5 fill-danger" /> : <Heart className="w-3.5 h-3.5" />}
                                {r.likeCount ? r.likeCount : 'Thích'}
                              </button>
                              <button onClick={() => handleReply(c.commentId, r.username)} className="text-[13px] font-bold text-text-secondary hover:text-text-primary flex items-center gap-1 transition-colors">
                                <MessageCircle className="w-3.5 h-3.5" /> Trả lời
                              </button>
                            </div>
                          </div>
                          {r.userId === currentUserId && (
                            <CommentMenu 
                              onEdit={() => { setEditingId(r.commentId); setEditContent(r.content) }}
                              onDelete={() => del(r.commentId)}
                            />
                          )}
                        </div>

                        {/* Edit Form cho reply */}
                        {editingId === r.commentId && (
                          <div className="flex items-center gap-2 mt-2 ml-11">
                            <input
                              autoFocus
                              className="input flex-1 h-9 text-sm"
                              value={editContent}
                              onChange={e => setEditContent(e.target.value)}
                              onKeyDown={e => { if (e.key === 'Enter') saveEdit(); else if (e.key === 'Escape') setEditingId(null); }}
                            />
                            <button onClick={saveEdit} className="text-sm font-bold text-primary-600">Lưu</button>
                            <button onClick={() => setEditingId(null)} className="text-sm text-text-secondary">Huỷ</button>
                          </div>
                        )}
                      </div>
                    ))}
                </div>
                )}
              </div>
            )
          })}
          
          {hasMore && !loading && (
            <div className="flex justify-center py-2">
              <button 
                onClick={loadMore} 
                disabled={loadingMore}
                className="text-sm font-bold text-primary-600 hover:text-primary-700 disabled:opacity-50"
              >
                {loadingMore ? 'Đang tải...' : 'Xem thêm bình luận'}
              </button>
            </div>
          )}

          <div ref={bottomRef} />
        </div>

        {/* Input */}
        <div className="flex flex-col shrink-0">
          {replyTo && (
            <div className="flex items-center justify-between px-4 py-2.5 bg-bg text-sm">
              <span className="text-text-secondary">Đang trả lời <span className="font-bold text-text-primary">{replyTo.username}</span></span>
              <button onClick={() => setReplyTo(null)} className="p-1 rounded-md text-text-secondary hover:text-text-primary hover:bg-surface">
                <X className="w-4 h-4" />
              </button>
            </div>
          )}
          <div className="flex items-center gap-2.5 px-4 py-3">
            <input
              className="input flex-1"
              placeholder={replyTo ? "Viết câu trả lời..." : "Viết bình luận..."}
              value={text}
              onChange={e => setText(e.target.value)}
              onKeyDown={e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); send() } }}
            />
            <button
              onClick={send}
              disabled={!text.trim() || sending}
              className="w-10 h-10 rounded-xl bg-primary-600 text-white flex items-center justify-center hover:bg-primary-700 disabled:opacity-50 shrink-0 transition-colors">
              {sending
                ? <span className="w-4 h-4 rounded-full animate-spin" />
                : <Send className="w-4 h-4" />}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
