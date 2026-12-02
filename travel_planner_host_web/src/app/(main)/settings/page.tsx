'use client'
import { useState, useEffect } from 'react'
import { User, Lock, Bell, LogOut, ChevronRight, Globe, Type, Settings } from 'lucide-react'
import { useRouter } from 'next/navigation'
import AppLayout from '@/components/layout/AppLayout'
import EditProfileModal from '@/components/profile/EditProfileModal'
import ChangePasswordModal from '@/components/profile/ChangePasswordModal'
import { clearAuth, getUserId } from '@/lib/api'
import { fetcher } from '@/lib/api'
import useSWR from 'swr'
import toast from 'react-hot-toast'
import type { User as UserType } from '@/types'

export default function SettingsPage() {
  const router   = useRouter()
  const userId   = getUserId()
  const { data: profile, mutate } = useSWR<UserType>(`/Users/${userId}/profile`, fetcher)
  const [editOpen, setEdit] = useState(false)
  const [passOpen, setPass] = useState(false)
  const defaultNotifs = { invites: true, likes: true, followers: false }

  const [savedLang, setSavedLang] = useState('vi')
  const [savedFont, setSavedFont] = useState('inter')
  const [savedNotifs, setSavedNotifs] = useState(defaultNotifs)

  const [lang, setLang] = useState('vi')
  const [font, setFont] = useState('inter')
  const [notifs, setNotifs] = useState(defaultNotifs)

  const isDirty = lang !== savedLang || font !== savedFont || JSON.stringify(notifs) !== JSON.stringify(savedNotifs)

  useEffect(() => {
    const l = localStorage.getItem('appLang') || 'vi'
    const f = localStorage.getItem('appFont') || 'inter'
    const n = localStorage.getItem('appNotifs')
    setSavedLang(l)
    setSavedFont(f)
    setLang(l)
    setFont(f)

    if (n) {
      try {
        const parsed = JSON.parse(n)
        setSavedNotifs(parsed)
        setNotifs(parsed)
      } catch (e) {}
    }
  }, [])

  useEffect(() => {
    document.documentElement.setAttribute('data-font', font)
  }, [font])

  const handleLangChange = (e: React.ChangeEvent<HTMLSelectElement>) => {
    setLang(e.target.value)
  }

  const handleFontChange = (e: React.ChangeEvent<HTMLSelectElement>) => {
    setFont(e.target.value)
  }

  const handleSave = () => {
    localStorage.setItem('appLang', lang)
    localStorage.setItem('appFont', font)
    localStorage.setItem('appNotifs', JSON.stringify(notifs))
    setSavedLang(lang)
    setSavedFont(font)
    setSavedNotifs(notifs)
    toast.success('Cài đặt đã được lưu thành công.')
  }

  const handleCancel = () => {
    setLang(savedLang)
    setFont(savedFont)
    setNotifs(savedNotifs)
    document.documentElement.setAttribute('data-font', savedFont)
  }

  const handleReset = () => {
    setLang('vi')
    setFont('inter')
    setNotifs(defaultNotifs)
  }

  function logout() {
    if (!confirm('Đăng xuất khỏi Travel Planner?')) return
    clearAuth()
    router.replace('/login')
  }

  const sections = [
    {
      title: 'Tài khoản',
      items: [
        {
          icon: <User className="w-4 h-4" />,
          label: 'Chỉnh sửa thông tin',
          sub: profile?.email ?? '',
          action: () => setEdit(true),
          color: 'text-primary-600 bg-primary-50',
        },
        {
          icon: <Lock className="w-4 h-4" />,
          label: 'Đổi mật khẩu',
          sub: 'Cập nhật mật khẩu bảo mật',
          action: () => setPass(true),
          color: 'text-violet-600 bg-violet-50',
        },
      ],
    },
  ]

  return (
    <AppLayout>
      <div className="max-w-2xl mx-auto px-4 py-6 relative">
        
        {/* Header */}
        <div className="mb-6 flex items-center gap-3">
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-xl bg-primary-50 dark:bg-primary-500/10 flex items-center justify-center shrink-0">
              <Settings className="w-5 h-5 text-primary-600 dark:text-primary-400" />
            </div>
            <div>
              <h1 className="text-2xl font-black text-text-primary">Cài đặt</h1>
              <p className="text-sm text-text-secondary font-medium">Quản lý tài khoản, thông báo và tuỳ chỉnh hiển thị</p>
            </div>
          </div>
        </div>

        <div className="space-y-5">
        {sections.map(sec => (
          <div key={sec.title} className="card overflow-hidden">
            <p className="px-4 pt-3 pb-2 text-xs font-bold text-text-secondary uppercase tracking-wider">
              {sec.title}
            </p>
            {sec.items.map((item, i) => (
              <button
                key={i}
                onClick={item.action}
                className="w-full flex items-center gap-3 px-4 py-3.5 hover:bg-bg transition-colors text-left">
                <div className={`w-9 h-9 rounded-xl flex items-center justify-center shrink-0 ${item.color}`}>
                  {item.icon}
                </div>
                <div className="flex-1 min-w-0">
                  <p className="text-sm font-bold">{item.label}</p>
                  {item.sub && <p className="text-xs text-text-secondary truncate">{item.sub}</p>}
                </div>
                <ChevronRight className="w-4 h-4 text-text-secondary shrink-0" />
              </button>
            ))}
          </div>
        ))}

        {/* Notifications */}
        <div className="card overflow-hidden">
          <div className="flex items-center gap-2 px-4 pt-3 pb-2">
            <Bell className="w-4 h-4 text-text-secondary" />
            <p className="text-xs font-bold text-text-secondary uppercase tracking-wider">Thông báo</p>
          </div>
          {[
            { key: 'invites',   label: 'Lời mời tham gia chuyến đi' },
            { key: 'likes',     label: 'Like và bình luận'           },
            { key: 'followers', label: 'Người theo dõi mới'          },
          ].map(({ key, label }) => (
            <div key={key}
              className="flex items-center justify-between px-4 py-3.5">
              <span className="text-sm font-semibold">{label}</span>
              <label className="relative inline-flex items-center cursor-pointer">
                <input
                  type="checkbox"
                  className="sr-only peer"
                  checked={notifs[key as keyof typeof notifs]}
                  onChange={() => setNotifs(n => ({ ...n, [key]: !n[key as keyof typeof notifs] }))}
                />
                <div className="w-11 h-6 bg-border rounded-full peer peer-checked:bg-primary-600 transition-colors after:content-[''] after:absolute after:top-[2px] after:left-[2px] after:bg-white after:rounded-full after:h-5 after:w-5 after:transition-all peer-checked:after:translate-x-5" />
              </label>
            </div>
          ))}
        </div>

        {/* Hiển thị */}
        <div className="card overflow-hidden">
          <p className="px-4 pt-3 pb-2 text-xs font-bold text-text-secondary uppercase tracking-wider">
            Hiển thị & Ngôn ngữ
          </p>
          <div className="flex items-center justify-between px-4 py-3.5">
            <div className="flex items-center gap-3">
              <div className="w-9 h-9 rounded-xl flex items-center justify-center shrink-0 text-blue-600 bg-blue-50 dark:bg-blue-900/30">
                <Globe className="w-4 h-4" />
              </div>
              <p className="text-sm font-bold">Ngôn ngữ</p>
            </div>
            <select
              value={lang}
              onChange={handleLangChange}
              className="bg-bg rounded-lg px-3 py-1.5 text-sm font-medium focus:outline-none"
            >
              <option value="vi">Tiếng Việt</option>
              <option value="en">English</option>
            </select>
          </div>
          <div className="flex items-center justify-between px-4 py-3.5">
            <div className="flex items-center gap-3">
              <div className="w-9 h-9 rounded-xl flex items-center justify-center shrink-0 text-pink-600 bg-pink-50 dark:bg-pink-900/30">
                <Type className="w-4 h-4" />
              </div>
              <p className="text-sm font-bold">Phông chữ</p>
            </div>
            <select
              value={font}
              onChange={handleFontChange}
              className="bg-bg rounded-lg px-3 py-1.5 text-sm font-medium focus:outline-none"
            >
              <option value="inter">Inter (Mặc định)</option>
              <option value="roboto">Roboto (Cứng cáp)</option>
              <option value="quicksand">Quicksand (Tròn trịa)</option>
            </select>
          </div>
        </div>

        {/* Nút hành động */}
        <div className="flex items-center gap-3 pt-2">
          <button onClick={handleReset} className="btn-ghost text-xs text-text-secondary hover:text-text-primary px-3 py-2">
            Đặt lại mặc định
          </button>
          <div className="flex-1"></div>
          <button onClick={handleCancel} className="btn-outline px-4 py-2" disabled={!isDirty}>
            Hủy
          </button>
          <button onClick={handleSave} className="btn-primary px-4 py-2" disabled={!isDirty}>
            Lưu thay đổi
          </button>
        </div>

        {/* Logout */}
        <div className="flex justify-center pt-2 pb-4">
          <button
            onClick={logout}
            className="flex items-center justify-center gap-2 w-[240px] py-2.5 bg-surface rounded-xl hover:bg-danger/10 transition-colors text-danger group border border-border hover:border-danger/30 shadow-sm">
            <LogOut className="w-4 h-4" />
            <span className="text-sm font-bold">Đăng xuất</span>
          </button>
        </div>
      </div>
      </div>

      <EditProfileModal
        open={editOpen}
        onClose={() => setEdit(false)}
        currentEmail={profile?.email ?? ''}
        currentFullName={profile?.fullName ?? ''}
        currentBio={profile?.bio ?? ''}
        currentUsername={profile?.username ?? ''}
        currentGender={profile?.gender ?? ''}
        currentAvatar={profile?.avatarUrl ?? ''}
        onSaved={() => mutate()}
      />
      <ChangePasswordModal open={passOpen} onClose={() => setPass(false)} />
    </AppLayout>
  )
}