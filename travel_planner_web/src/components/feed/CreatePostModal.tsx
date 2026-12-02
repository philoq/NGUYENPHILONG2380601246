'use client'
import { useState, useRef, useEffect } from 'react'
import { X, Image as ImageIcon, Plane, XCircle, MapPin } from 'lucide-react'
import toast from 'react-hot-toast'
import { Avatar } from '@/components/ui/Avatar'
import { postApi, locationApi } from '@/lib/api'
import type { Itinerary } from '@/types'

interface CreatePostModalProps {
  open: boolean
  onClose: () => void
  onPosted: () => void
  username: string
  avatarUrl?: string
  itineraries: Itinerary[]
}

export default function CreatePostModal({ open, onClose, onPosted, username, avatarUrl, itineraries }: CreatePostModalProps) {
  const [content, setContent]     = useState('')
  const [images, setImages]       = useState<File[]>([])
  const [previews, setPreviews]   = useState<string[]>([])
  const [itinId, setItinId]       = useState<number | undefined>()
  const [locationId, setLocationId] = useState<number | undefined>()
  const [locationQuery, setLocationQuery] = useState('')
  const [locationResults, setLocationResults] = useState<any[]>([])
  const [loading, setLoading]     = useState(false)
  const fileRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (locationQuery.trim() && !locationId) {
      const delay = setTimeout(() => {
        locationApi.search(locationQuery).then(setLocationResults)
      }, 500)
      return () => clearTimeout(delay)
    } else {
      setLocationResults([])
    }
  }, [locationQuery, locationId])

  useEffect(() => {
    if (open) document.body.style.overflow = 'hidden'
    else document.body.style.overflow = 'unset'
    return () => { document.body.style.overflow = 'unset' }
  }, [open])

  function pickImage(e: React.ChangeEvent<HTMLInputElement>) {
    const files = Array.from(e.target.files || [])
    if (files.length === 0) return
    setImages(prev => [...prev, ...files])
    const newPreviews = files.map(f => URL.createObjectURL(f))
    setPreviews(prev => [...prev, ...newPreviews])
    if (fileRef.current) fileRef.current.value = ''
  }

  function removeImage(index: number) {
    setImages(prev => prev.filter((_, i) => i !== index))
    setPreviews(prev => prev.filter((_, i) => i !== index))
  }

  async function submit() {
    if (!content.trim() && images.length === 0) {
      toast.error('Vui lòng nhập nội dung hoặc chọn ảnh!')
      return
    }
    setLoading(true)
    try {
      await postApi.createPost(content, images.length > 0 ? images : undefined, itinId, locationId)
      toast.success('Đăng bài thành công!')
      setContent(''); setImages([]); setPreviews([]); setItinId(undefined); setLocationId(undefined); setLocationQuery('')
      onPosted(); onClose()
    } catch (error: unknown) {
      toast.error(error instanceof Error ? error.message : 'Đăng bài thất bại')
    }
    finally { setLoading(false) }
  }

  if (!open) return null

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
      onClick={e => { if (e.target === e.currentTarget) onClose() }}
    >
      <div className="w-full max-w-lg bg-surface rounded-modal shadow-elevated">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-4">
          <h2 className="text-[15px] font-black">Bài viết mới</h2>
          <div className="flex items-center gap-2">
            <button
              onClick={submit}
              disabled={loading}
              className="btn-primary h-8 px-4 text-sm">
              {loading
                ? <span className="w-4 h-4 rounded-full animate-spin" />
                : 'Đăng'}
            </button>
            <button onClick={onClose} className="btn-ghost p-1 rounded-lg">
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        <div className="p-5 space-y-4">
          {/* Header (Avatar & Name) */}
          <div className="flex items-center gap-3">
            <Avatar name={username} src={avatarUrl} size="sm" />
            <p className="font-bold text-sm tracking-tight">{username}</p>
          </div>

          {/* Attachments */}
          <div className="grid grid-cols-2 gap-4">
            <div>
              <label className="label flex items-center gap-1.5">
                <MapPin className="w-3.5 h-3.5 text-danger" /> Đang ở đâu?
              </label>
              <div className="relative">
                <input
                  type="text"
                  className="input"
                  placeholder="Tìm địa điểm..."
                  value={locationQuery}
                  onChange={e => { setLocationQuery(e.target.value); setLocationId(undefined) }}
                />
                {locationResults.length > 0 && !locationId && (
                  <div className="absolute top-full left-0 w-full mt-1 bg-surface rounded-xl shadow-lg z-10 max-h-40 overflow-y-auto">
                    {locationResults.map(loc => (
                      <button
                        key={loc.locationId}
                        onClick={() => { setLocationId(loc.locationId); setLocationQuery(loc.name); setLocationResults([]) }}
                        className="w-full text-left px-4 py-2 text-sm hover:bg-bg"
                      >
                        {loc.name}
                      </button>
                    ))}
                  </div>
                )}
              </div>
            </div>

            <div>
              <label className="label flex items-center gap-1.5">
                <Plane className="w-3.5 h-3.5 text-primary-600" /> Đính kèm lịch trình
              </label>
              <select
                className="input"
                value={itinId ?? ''}
                onChange={e => setItinId(e.target.value ? Number(e.target.value) : undefined)}
              >
                <option value="">Không đính kèm</option>
                {itineraries.map(it => (
                  <option key={it.itineraryId} value={it.itineraryId}>
                    {it.title}
                  </option>
                ))}
              </select>
            </div>
          </div>

          {/* Compose area */}
          <div className="flex gap-3">
            <textarea
              className="flex-1 bg-transparent resize-none text-sm leading-relaxed placeholder:text-text-secondary focus:outline-none min-h-[100px]"
              placeholder="Bạn muốn chia sẻ điều gì về chuyến đi?"
              value={content}
              onChange={e => setContent(e.target.value)}
              autoFocus
            />
          </div>

          {/* Image preview */}
          {previews.length > 0 && (
            <div className="mt-2 w-full">
              {previews.length === 1 ? (
                <div className="relative rounded-xl overflow-hidden">
                  <img src={previews[0]} alt="Preview" className="w-full max-h-[400px] object-cover" />
                  <button
                    onClick={() => removeImage(0)}
                    className="absolute top-2 right-2 w-8 h-8 rounded-full bg-black/50 text-white flex items-center justify-center hover:bg-black/70">
                    <XCircle className="w-5 h-5" />
                  </button>
                </div>
              ) : (
                <div className={`grid gap-1 rounded-xl overflow-hidden ${(previews.length === 2 || previews.length === 4) ? 'grid-cols-2' : 'grid-cols-3'}`}>
                  {previews.slice(0, 6).map((previewUrl, idx) => {
                    const extraCount = previews.length - 6;
                    const isLast = idx === 5;
                    return (
                      <div key={idx} className="relative aspect-square w-full">
                        <img src={previewUrl} alt="Preview" className="w-full h-full object-cover" />
                        <button
                          onClick={() => removeImage(idx)}
                          className="absolute top-1 right-1 w-6 h-6 rounded-full bg-black/50 text-white flex items-center justify-center hover:bg-black/70 z-10">
                          <XCircle className="w-4 h-4" />
                        </button>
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

          {/* Toolbar */}
          <div className="flex items-center gap-1 pt-2">
            <button
              onClick={() => fileRef.current?.click()}
              className="flex items-center gap-2 px-3 py-2 rounded-lg text-sm font-semibold text-success hover:bg-success/10">
              <ImageIcon className="w-4 h-4" /> Thêm ảnh
            </button>
            <input ref={fileRef} type="file" multiple accept="image/*" className="hidden" onChange={pickImage} />
          </div>


        </div>
      </div>
    </div>
  )
}
