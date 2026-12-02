'use client'
import { useState } from 'react'
import { Grid3X3, Map, Edit, Settings } from 'lucide-react'
import useSWR from 'swr'
import AppLayout from '@/components/layout/AppLayout'
import { Avatar } from '@/components/ui/Avatar'
import EditProfileModal from '@/components/profile/EditProfileModal'
import ChangePasswordModal from '@/components/profile/ChangePasswordModal'
import { fetcher, getUserId, BASE_URL } from '@/lib/api'
import { cn } from '@/lib/utils'
import type { User, Post } from '@/types'

export default function ProfilePage() {
  const userId = getUserId()
  const [tab, setTab]         = useState<'posts' | 'trips'>('posts')
  const [editOpen, setEdit]   = useState(false)
  const [passOpen, setPass]   = useState(false)
  const [menuOpen, setMenu]   = useState(false)

  const { data: profile, mutate } = useSWR<User>(`/Users/${userId}/profile`, fetcher)

  const posts: Post[] = (profile?.posts ?? []) as Post[]

  if (!profile) return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="flex items-center justify-center h-full">
        <span className="w-8 h-8 rounded-full animate-spin" />
      </div>
    </AppLayout>
  )

  return (
    <AppLayout maxWidth="max-w-[800px]">


      <div className="max-w-[768px] mx-auto px-4 py-6 md:py-10">
        {/* Profile header */}
        <div className="card p-6 mb-5">
          <div className="flex flex-col md:flex-row md:items-center gap-5 md:gap-8">
            <Avatar name={profile.username} src={profile.avatarUrl} size="xl" className="w-24 h-24 md:w-28 md:h-28 text-3xl" />
            <div className="flex-1">
              <h2 className="text-2xl font-black">{profile.fullName || profile.username}</h2>
              <p className="text-base text-text-secondary mt-0.5">@{profile.username}</p>
              {profile.bio && (
                <p className="text-sm mt-3 leading-relaxed text-text-secondary">{profile.bio}</p>
              )}
            </div>
            <div className="flex items-center gap-2 mt-4 md:mt-0">
              <button onClick={() => setEdit(true)} className="btn-outline h-10 px-5 text-sm flex-1 md:flex-none">
                <Edit className="w-4 h-4 mr-1.5" /> Chỉnh sửa
              </button>
              <div className="relative">
                <button onClick={() => setMenu(m => !m)} className="btn-outline h-10 w-10 p-0 shrink-0">
                  <Settings className="w-4 h-4" />
                </button>
                {menuOpen && (
                  <>
                    <div className="fixed inset-0 z-10" onClick={() => setMenu(false)} />
                    <div className="absolute right-0 top-12 z-20 w-48 bg-surface rounded-xl shadow-elevated overflow-hidden">
                      <button onClick={() => { setMenu(false); setEdit(true) }}
                        className="w-full text-left px-4 py-3 text-sm font-semibold hover:bg-bg transition-colors">
                        Chỉnh sửa thông tin
                      </button>
                      <button onClick={() => { setMenu(false); setPass(true) }}
                        className="w-full text-left px-4 py-3 text-sm font-semibold hover:bg-bg transition-colors text-red-600 dark:text-red-400">
                        Đổi mật khẩu
                      </button>
                    </div>
                  </>
                )}
              </div>
            </div>
          </div>
          {/* Stats */}
          <div className="grid grid-cols-3 gap-3 mt-5">
            {[
              { label: 'Bài viết',       val: profile.postCount ?? 0 },
              { label: 'Người theo dõi', val: profile.followerCount ?? 0 },
              { label: 'Đang theo dõi',  val: profile.followingCount ?? 0 },
            ].map(s => (
              <div key={s.label} className="text-center py-3 bg-bg rounded-xl">
                <p className="text-2xl font-black">{s.val}</p>
                <p className="text-xs text-text-secondary mt-0.5">{s.label}</p>
              </div>
            ))}
          </div>
        </div>

        {/* Tabs */}
        <div className="flex mb-4">
          {(['posts', 'trips'] as const).map(t => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={cn(
                'flex items-center gap-2 px-5 py-3 text-sm font-bold  -mb-px transition-colors',
                tab === t
                  ? ' text-primary-600'
                  : ' text-text-secondary hover:text-text-primary'
              )}>
              {t === 'posts' ? <><Grid3X3 className="w-4 h-4" /> Bài viết</> : <><Map className="w-4 h-4" /> Chuyến đi</>}
            </button>
          ))}
        </div>

        {/* Posts grid */}
        {tab === 'posts' && (
          posts.length === 0
            ? <div className="text-center py-16 text-text-secondary">Chưa có bài viết nào</div>
            : <div className="grid grid-cols-3 gap-1">
                {posts.map(p => {
                  const img = p.imageUrl
                    ? (p.imageUrl.startsWith('http') ? p.imageUrl : `${BASE_URL.replace('/api', '')}${p.imageUrl}`)
                    : null
                  return (
                    <div key={p.postId}
                      className="aspect-square bg-bg rounded-none overflow-hidden flex items-center justify-center text-2xl cursor-pointer hover:opacity-90 transition-opacity">
                      {img
                        // eslint-disable-next-line @next/next/no-img-element
                        ? <img src={img} alt="" className="w-full h-full object-cover" />
                        : <span className="p-2 text-xs text-center text-text-secondary leading-tight line-clamp-3">{p.content}</span>}
                    </div>
                  )
                })}
              </div>
        )}

        {/* Trips tab placeholder */}
        {tab === 'trips' && (
          <div className="text-center py-16 text-text-secondary">
            <Map className="w-10 h-10 mx-auto mb-2 opacity-30" />
            <p className="font-bold">Chưa có chuyến đi nổi bật</p>
          </div>
        )}
      </div>

      <EditProfileModal
        open={editOpen}
        onClose={() => setEdit(false)}
        currentEmail={profile.email ?? ''}
        currentFullName={profile.fullName ?? ''}
        currentBio={profile.bio ?? ''}
        currentUsername={profile.username ?? ''}
        currentGender={profile.gender ?? ''}
        currentAvatar={profile.avatarUrl ?? ''}
        onSaved={() => mutate()}
      />
      <ChangePasswordModal open={passOpen} onClose={() => setPass(false)} />
    </AppLayout>
  )
}