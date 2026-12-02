'use client'
import { useState } from 'react'
import { ArrowLeft, Grid3X3 } from 'lucide-react'
import useSWR from 'swr'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import AppLayout from '@/components/layout/AppLayout'
import { Avatar } from '@/components/ui/Avatar'
import { fetcher, userApi, getUserId, BASE_URL } from '@/lib/api'
import type { User, Post } from '@/types'

export default function OtherProfilePage({ params }: { params: { id: string } }) {
  const router   = useRouter()
  const targetId = parseInt(params.id, 10)
  const myId     = getUserId()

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
        <span className="w-8 h-8 rounded-full animate-spin" />
      </div>
    </AppLayout>
  )

  if (targetId === myId) {
    router.replace('/profile')
    return null
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      {/* Topbar */}
      <div className="sticky top-0 z-30 bg-surface px-6 py-3 flex items-center gap-3">
        <button onClick={() => router.back()} className="btn-ghost p-1.5 rounded-lg">
          <ArrowLeft className="w-4 h-4" />
        </button>
        <h1 className="text-lg font-black flex-1">{profile.username}</h1>
      </div>

      <div className="max-w-[768px] mx-auto px-4 py-5">
        <div className="card p-6 mb-5">
          <div className="flex items-center gap-5">
            <Avatar name={profile.username} src={profile.avatarUrl} size="xl" />
            <div className="flex-1">
              <h2 className="text-xl font-black">{profile.fullName || profile.username}</h2>
              <p className="text-sm text-text-secondary mt-0.5">@{profile.username}</p>
              {profile.bio && (
                <p className="text-sm mt-2">{profile.bio}</p>
              )}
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
          {/* Follow btn */}
          <button
            onClick={toggleFollow}
            disabled={toggling}
            className={isFollowing
              ? 'w-full mt-4 h-10 rounded-xl   bg-bg text-text-primary font-bold text-sm hover:bg-border/50 transition-colors disabled:opacity-50'
              : 'w-full mt-4 h-10 rounded-xl bg-primary-600 text-white font-bold text-sm hover:bg-primary-700 transition-colors disabled:opacity-50'
            }>
            {toggling
              ? <span className="inline-block w-4 h-4 rounded-full animate-spin" />
              : isFollowing ? '✓ Đang theo dõi' : 'Theo dõi'}
          </button>
        </div>

        {/* Posts grid */}
        <div className="flex items-center gap-2 mb-3">
          <Grid3X3 className="w-4 h-4 text-text-secondary" />
          <span className="text-sm font-bold text-text-secondary">Bài viết</span>
        </div>
        {posts.length === 0
          ? <div className="text-center py-12 text-text-secondary text-sm">Chưa có bài viết nào</div>
          : <div className="grid grid-cols-3 gap-1">
              {posts.map(p => {
                const img = p.imageUrl
                  ? (p.imageUrl.startsWith('http') ? p.imageUrl : `${BASE_URL.replace('/api', '')}${p.imageUrl}`)
                  : null
                return (
                  <div key={p.postId}
                    className="aspect-square bg-bg rounded-none overflow-hidden flex items-center justify-center cursor-pointer hover:opacity-90">
                    {img
                      // eslint-disable-next-line @next/next/no-img-element
                      ? <img src={img} alt="" className="w-full h-full object-cover" />
                      : <span className="p-2 text-xs text-center text-text-secondary leading-tight line-clamp-3">{p.content}</span>}
                  </div>
                )
              })}
            </div>
        }
      </div>
    </AppLayout>
  )
}