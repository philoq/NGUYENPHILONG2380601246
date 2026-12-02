'use client'
import { useState, useEffect, useRef } from 'react'
import { X, User, Mail, Save, FileText, Camera, AtSign, Users } from 'lucide-react'
import toast from 'react-hot-toast'
import { userApi, saveAuth, getToken, getUserId, BASE_URL } from '@/lib/api'
import { Avatar } from '@/components/ui/Avatar'

interface Props {
  open: boolean
  onClose: () => void
  currentEmail: string
  currentFullName: string
  currentBio?: string
  currentUsername: string
  currentGender?: string
  currentAvatar?: string
  onSaved: () => void
}

export default function EditProfileModal({
  open, onClose, currentEmail, currentFullName, currentBio = '', currentUsername, currentGender = '', currentAvatar = '', onSaved,
}: Props) {
  const [email, setEmail]       = useState(currentEmail)
  const [fullName, setFullName] = useState(currentFullName)
  const [bio, setBio]           = useState(currentBio)
  const [username, setUsername] = useState(currentUsername)
  const [gender, setGender]     = useState(currentGender)
  const [avatarPreview, setAvatarPreview] = useState(currentAvatar)
  const [avatarFile, setAvatarFile] = useState<File | null>(null)
  
  const [loading, setLoading]   = useState(false)
  const fileInputRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (open) {
      setEmail(currentEmail)
      setFullName(currentFullName)
      setBio(currentBio)
      setUsername(currentUsername)
      setGender(currentGender)
      setAvatarPreview(currentAvatar)
      setAvatarFile(null)
    }
  }, [open, currentEmail, currentFullName, currentBio, currentUsername, currentGender, currentAvatar])

  const changed =
    email !== currentEmail ||
    fullName !== currentFullName ||
    bio !== currentBio ||
    username !== currentUsername ||
    gender !== currentGender ||
    avatarFile !== null

  const handleAvatarChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    if (file) {
      setAvatarFile(file)
      setAvatarPreview(URL.createObjectURL(file))
    }
  }

  async function save() {
    if (!email.includes('@')) { toast.error('Email không hợp lệ'); return }
    if (!username.match(/^[a-zA-Z0-9._]{1,30}$/)) {
      toast.error('Tên người dùng từ 1-30 ký tự, chỉ gồm chữ, số, dấu chấm, gạch dưới')
      return
    }

    setLoading(true)
    try {
      if (avatarFile) {
        await userApi.uploadAvatar(avatarFile)
      }

      await userApi.updateProfile({
        Email: email.trim(),
        FullName: fullName.trim(),
        Bio: bio.trim(),
        Username: username.trim(),
        Gender: gender || undefined,
      })
      
      if (username.trim() !== currentUsername) {
        saveAuth(getToken(), getUserId(), username.trim())
      }

      toast.success('Cập nhật thành công!')
      onSaved()
      onClose()
    } catch (e: any) {
      toast.error(e.message ?? 'Cập nhật thất bại')
    } finally { setLoading(false) }
  }

  if (!open) return null

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40 overflow-y-auto"
      onClick={e => { if (e.target === e.currentTarget) onClose() }}
    >
      <div className="w-full max-w-md bg-surface rounded-modal shadow-elevated overflow-hidden my-8">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-4 sticky top-0 bg-surface z-10">
          <h2 className="text-[15px] font-black text-text-primary">Chỉnh sửa thông tin</h2>
          <button onClick={onClose} className="btn-ghost p-1.5 rounded-lg">
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5 space-y-4 max-h-[70vh] overflow-y-auto">
          {/* Avatar Upload */}
          <div className="flex flex-col items-center gap-3">
            <div className="relative group cursor-pointer" onClick={() => fileInputRef.current?.click()}>
              <Avatar src={avatarPreview ? (avatarPreview.startsWith('blob:') ? avatarPreview : `${BASE_URL.replace('/api', '')}${avatarPreview}`) : undefined} name={fullName || username || 'U'} size="xl" />
              <div className="absolute inset-0 bg-black/40 rounded-full flex items-center justify-center opacity-0 group-hover:opacity-100 transition-opacity">
                <Camera className="w-6 h-6 text-white" />
              </div>
            </div>
            <p className="text-xs text-text-secondary">Nhấn để thay đổi ảnh</p>
            <input type="file" accept="image/*" hidden ref={fileInputRef} onChange={handleAvatarChange} />
          </div>

          {/* Họ và tên */}
          <div>
            <label className="label flex items-center gap-1.5">
              <User className="w-3.5 h-3.5" /> Họ và tên
            </label>
            <input className="input" placeholder="Nhập họ và tên" value={fullName} onChange={e => setFullName(e.target.value)} autoFocus />
          </div>

          {/* Tên người dùng */}
          <div>
            <label className="label flex items-center gap-1.5">
              <AtSign className="w-3.5 h-3.5" /> Tên người dùng
            </label>
            <input className="input" placeholder="Tên duy nhất" value={username} onChange={e => setUsername(e.target.value)} />
            <p className="text-xs text-text-secondary mt-1">Chỉ dùng chữ, số, dấu chấm (.), gạch dưới (_).</p>
          </div>

          {/* Giới tính */}
          <div>
            <label className="label flex items-center gap-1.5">
              <Users className="w-3.5 h-3.5" /> Giới tính
            </label>
            <select className="input" value={gender} onChange={e => setGender(e.target.value)}>
              <option value="">Không tiết lộ</option>
              <option value="Nam">Nam</option>
              <option value="Nữ">Nữ</option>
              <option value="Khác">Khác</option>
            </select>
          </div>

          {/* Email */}
          <div>
            <label className="label flex items-center gap-1.5">
              <Mail className="w-3.5 h-3.5" /> Email
            </label>
            <input className="input" type="email" placeholder="example@email.com" value={email} onChange={e => setEmail(e.target.value)} />
          </div>

          {/* Bio */}
          <div>
            <label className="label flex items-center gap-1.5">
              <FileText className="w-3.5 h-3.5" /> Tiểu sử
            </label>
            <textarea className="input resize-none min-h-[80px]" placeholder="Chia sẻ một chút về bản thân..." value={bio} onChange={e => setBio(e.target.value)} maxLength={200} />
            <p className="text-xs text-text-secondary mt-1 text-right">{bio.length}/200</p>
          </div>
        </div>

        {/* Buttons */}
        <div className="p-5 bg-surface sticky bottom-0 z-10">
          <div className="flex gap-2">
            <button onClick={onClose} className="btn-outline flex-1 h-11">Huỷ</button>
            <button onClick={save} disabled={!changed || loading} className="btn-primary flex-1 h-11">
              {loading ? <span className="w-4 h-4 rounded-full animate-spin mx-auto block" /> : <><Save className="w-4 h-4 inline mr-2" /> {changed ? 'Lưu thay đổi' : 'Chưa thay đổi'}</>}
            </button>
          </div>
        </div>

      </div>
    </div>
  )
}