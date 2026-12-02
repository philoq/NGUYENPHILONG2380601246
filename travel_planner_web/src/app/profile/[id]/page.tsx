'use client'
import { useState } from 'react'
import { ArrowLeft, Grid3X3, Map } from 'lucide-react'
import useSWR from 'swr'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import AppLayout from '@/components/layout/AppLayout'
import { Avatar } from '@/components/ui/Avatar'
import { fetcher, userApi, getUserId, BASE_URL } from '@/lib/api'
import { cn } from '@/lib/utils'
import type { User, Post } from '@/types'

export default function OtherProfilePage({ params }: { params: { id: string } }) {
  const router   = useRouter()
  const targetId = parseInt(params.id, 10)
  const myId     = getUserId()

  const [tab, setTab] = useState<'posts' | 'trips'>('posts')

  const { data: profile, mutate } = useSWR<User>(`/Users/${targetId}/profile`, fetcher)
  const [following, setFollowing] = useState<boolean | null>(null)
  const [toggling, setToggling]   = useState(false)

  const isFollowing = following !== null ? following : (profile?.isFollowing ?? false)
  const posts: Post[] = (profile?.posts ?? []) as Post[]

  async function toggleFollow() {
    if (toggling) return
    const prev = isFollowing
    setFollowing(!prev)
    setToggling(true)
    try {
      const res = await userApi.toggleFollow(targetId)
      setFollowing(res.isFollowing)
      mutate()
    } catch {
      setFollowing(prev)
      toast.error('Có lỗi xảy ra')
    } finally { setToggling(false) }
  }

  if (!profile) return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="flex items-center justify-center h-full">
        <span className="w-8 h-8 rounded-full animate-spin border-4 border-primary-500 border-t-transparent" />
      </div>
    </AppLayout>
  )

  if (targetId === myId) {
    router.replace('/profile')
    return null
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto px-4 py-6 md:py-10 relative">
        <button onClick={() => router.back()} className="hidden md:flex absolute -left-4 xl:-left-12 top-6 md:top-10 btn-ghost p-2 rounded-xl hover:bg-black/5 dark:hover:bg-white/10 transition-colors text-text-secondary hover:text-text-primary">
          <ArrowLeft className="w-6 h-6" />
        </button>
        <button onClick={() => router.back()} className="md:hidden btn-ghost p-2 -ml-2 mb-4 rounded-xl hover:bg-black/5 dark:hover:bg-white/10 transition-colors text-text-secondary hover:text-text-primary">
          <ArrowLeft className="w-5 h-5" />
        </button>
        <div className="card p-6 mb-5">
          <div className="flex flex-col md:flex-row md:items-center gap-5 md:gap-8">
            <Avatar name={profile.username} src={profile.avatarUrl} size="xl" className="w-24 h-24 md:w-28 md:h-28 text-3xl shrink-0" />
            <div className="flex-1">
              <h2 className="text-2xl font-black">{profile.fullName || profile.username}</h2>
              <p className="text-base text-text-secondary mt-0.5">@{profile.username}</p>
              {profile.bio && (
                <p className="text-sm mt-3 leading-relaxed text-text-secondary">{profile.bio}</p>
              )}
            </div>
            
            <div className="flex items-center gap-2 mt-4 md:mt-0">
              <button
                onClick={toggleFollow}
                disabled={toggling}
                className={isFollowing
                  ? 'bg-black/10 dark:bg-white/10 hover:bg-black/20 dark:hover:bg-white/20 text-text-primary h-10 px-6 font-bold text-sm rounded-xl w-full md:w-auto min-w-[120px] transition-colors'
                  : 'btn-primary h-10 px-6 font-bold text-sm w-full md:w-auto min-w-[120px]'
                }>
                {toggling
                  ? <span className="inline-block w-4 h-4 rounded-full animate-spin border-2 border-current border-t-transparent" />
                  : isFollowing ? '✓ Đang theo dõi' : 'Theo dõi'}
              </button>
            </div>
          </div>
          {/* Stats */}
          <div className="grid grid-cols-3 gap-3 mt-5">
            {[
              { label: 'Bài viết',       val: profile.postCount ?? 0 },
              { label: 'Người theo dõi', val: profile.followerCount ?? 0 },
              { label: 'Đang theo dõi',  val: profile.followingCount ?? 0 },
            ].map(s => (
              <div key={s.label} className="text-center py-3 bg-black/10 dark:bg-white/10 rounded-xl">
                <p className="text-2xl font-black">{s.val}</p>
                <p className="text-xs text-text-secondary mt-0.5">{s.label}</p>
              </div>
            ))}
          </div>
        </div>

        {/* Tabs */}
        <div className="flex mb-4 border-b border-border">
          {(['posts', 'trips'] as const).map(t => (
            <button
              key={t}
              onClick={() => setTab(t)}
              className={cn(
                'flex items-center gap-2 px-5 py-3 text-sm font-bold -mb-px transition-colors border-b-2',
                tab === t
                  ? 'text-primary-600 border-primary-600'
                  : 'text-text-secondary border-transparent hover:text-text-primary'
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
    </AppLayout>
  )
}