'use client'
import { useState, useEffect, Suspense } from 'react'
import { useSearchParams } from 'next/navigation'
import useSWR from 'swr'
import useSWRInfinite from 'swr/infinite'
import toast from 'react-hot-toast'
import { Flame, Clock, Users, ImagePlus, Plane, Map as MapIcon } from 'lucide-react'
import AppLayout from '@/components/layout/AppLayout'
import PostCard from '@/components/feed/PostCard'
import CreatePostModal from '@/components/feed/CreatePostModal'
import { Avatar } from '@/components/ui/Avatar'
import { fetcher, getUserId, getUsername } from '@/lib/api'
import type { Post, Itinerary, User as UserType } from '@/types'

export default function FeedPage() {
  return (
    <Suspense fallback={<div className="min-h-screen bg-bg"></div>}>
      <FeedPageInner />
    </Suspense>
  )
}

function FeedPageInner() {
  const [isMounted, setIsMounted] = useState(false)
  
  useEffect(() => {
    setIsMounted(true)
  }, [])

  const currentUserId = getUserId()
  const username      = getUsername()

  const [sort, setSort] = useState('newest')
  const [filter, setFilter] = useState('all')

  const searchParams = useSearchParams()
  const search = searchParams ? searchParams.get('search') || '' : ''

  const getKey = (pageIndex: number, previousPageData: Post[] | null) => {
    if (previousPageData && !previousPageData.length) return null // reached the end
    return `/Posts/feed?sort=${sort}&filter=${filter}&search=${encodeURIComponent(search)}&page=${pageIndex + 1}&pageSize=10`
  }

  const { data, size, setSize, isLoading, mutate } = useSWRInfinite<Post[]>(getKey, fetcher)
  const posts = data ? data.flat() : []
  const isReachingEnd = data && data[data.length - 1]?.length < 10
  const isLoadingMore = isLoading || (size > 0 && data && typeof data[size - 1] === "undefined")

  useEffect(() => {
    const handleScroll = () => {
      if (window.innerHeight + window.scrollY >= document.body.offsetHeight - 500) {
        if (!isReachingEnd && !isLoadingMore) {
          setSize(size + 1)
        }
      }
    }
    window.addEventListener('scroll', handleScroll)
    return () => window.removeEventListener('scroll', handleScroll)
  }, [isReachingEnd, isLoadingMore, size, setSize])

  const { data: itins }                    = useSWR<Itinerary[]>('/Itineraries', fetcher)
  const { data: profile }                  = useSWR<UserType>(`/Users/${currentUserId}/profile`, fetcher)

  const [createOpen, setCreateOpen] = useState(false)

  if (!isMounted) return <div className="min-h-screen bg-bg"></div>

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto px-4 py-6">
        
        {/* CỘT CHÍNH (FEED) */}
        <div className="w-full">
          
          {/* Header Bảng tin & Thanh tìm kiếm */}
          <div className="mb-4 flex flex-col md:flex-row md:items-center justify-between gap-4">
            <h1 className="text-2xl font-black text-text-primary">Bảng tin</h1>
          </div>
        
        {/* Khung đăng bài (Compose shortcut) */}
        <div
          className="bg-surface p-4 mb-5 rounded-[8px] shadow-sm"
        >
          <div className="flex items-center gap-3">
            <Avatar name={username} src={profile?.avatarUrl} size="md" />
            <button type="button" onClick={() => setCreateOpen(true)}
              className="min-w-0 flex-1 bg-bg dark:bg-white/10 dark:hover:bg-white/15 rounded-md px-4 py-3 text-left transition-colors">
              <span className="text-[20px] font-medium text-text-primary">
                Bạn đang nghĩ gì thế?
              </span>
            </button>
          </div>
          <div className="flex flex-wrap items-center gap-1 pt-3">
            <button type="button" onClick={() => setCreateOpen(true)}
              className="text-text-primary text-sm font-semibold flex items-center gap-2 px-2 py-2 rounded-md hover:bg-primary-500/10 transition-colors">
              <ImagePlus aria-hidden="true" className="h-4 w-4 text-primary-600" /> Thêm ảnh
            </button>
            <button type="button" onClick={() => setCreateOpen(true)}
              className="text-text-primary text-sm font-semibold flex items-center gap-2 px-2 py-2 rounded-md hover:bg-primary-500/10 transition-colors">
              <Plane aria-hidden="true" className="h-4 w-4 text-primary-600" /> Đính kèm lịch trình
            </button>
            <button type="button" className="btn-primary ml-auto h-10 px-5 rounded-md font-bold" onClick={() => setCreateOpen(true)}>
              Đăng bài
            </button>
          </div>
          </div>

          {/* Bộ lọc & Sắp xếp */}
          <div className="flex flex-col gap-2 bg-surface p-2 rounded-[8px] mb-5 sm:flex-row sm:items-center">
            {/* Nhóm Sắp xếp (Trái) */}
            <div role="group" aria-label="Sắp xếp bài viết" className="flex items-center gap-1 shrink-0 border-b border-border pb-2 sm:border-b-0 sm:border-r sm:pb-0 sm:pr-2">
              <button
                onClick={() => setSort('newest')}
                aria-pressed={sort === 'newest'}
                className={`flex items-center gap-1.5 px-3 py-2 rounded-md text-sm font-semibold transition-colors ${sort === 'newest' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
              >
                <Clock className="w-4 h-4" /> Mới nhất
              </button>
              <button
                onClick={() => setSort('hot')}
                aria-pressed={sort === 'hot'}
                className={`flex items-center gap-1.5 px-3 py-2 rounded-md text-sm font-semibold transition-colors ${sort === 'hot' ? 'bg-red-100 dark:bg-red-500/20 text-red-600 dark:text-red-400' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
              >
                <Flame className="w-4 h-4" /> Đang Hot
              </button>
            </div>

            {/* Nhóm Lọc (Phải) */}
            <div role="group" aria-label="Lọc nội dung" className="flex flex-wrap items-center gap-1 sm:ml-auto">
              <button
                onClick={() => setFilter('all')}
                aria-pressed={filter === 'all'}
                className={`px-3 py-2 rounded-md text-sm font-semibold transition-colors ${filter === 'all' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
              >
                Tất cả
              </button>
              <button
                onClick={() => setFilter('following')}
                aria-pressed={filter === 'following'}
                className={`flex items-center gap-1.5 px-3 py-2 rounded-md text-sm font-semibold transition-colors ${filter === 'following' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
              >
                <Users className="w-4 h-4" /> Đang theo dõi
              </button>
              <button
                onClick={() => setFilter('has_itinerary')}
                aria-pressed={filter === 'has_itinerary'}
                className={`flex items-center gap-1.5 px-3 py-2 rounded-md text-sm font-semibold transition-colors ${filter === 'has_itinerary' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
              >
                <MapIcon className="w-4 h-4" /> Có lịch trình
              </button>
            </div>
          </div>

          {/* Danh sách bài viết */}
        {isLoading && (
          <div className="flex justify-center py-16">
            <span className="w-8 h-8 -[3px] rounded-full animate-spin" />
          </div>
        )}

        {!isLoading && (!posts || posts.length === 0) && (
          <div className="text-center py-20 flex flex-col items-center">
            <div className="w-20 h-20 bg-primary-50 rounded-full flex items-center justify-center mb-4">
              <span className="text-4xl">🌍</span>
            </div>
            <p className="font-black text-lg text-text-primary">Chưa có bài viết nào</p>
            <p className="text-sm text-text-secondary mt-1">Hãy là người đầu tiên chia sẻ hành trình của bạn!</p>
          </div>
        )}

        <div className="space-y-5">
          {posts?.map(post => (
            <PostCard
              key={post.postId}
              post={post}
              currentUserId={currentUserId}
              onDeleted={() => mutate()}
              onEdited={() => mutate()}
            />
          ))}
        </div>

        {isLoadingMore && posts.length > 0 && (
          <div className="flex justify-center py-6">
            <span className="w-6 h-6 rounded-full animate-spin" />
          </div>
        )}
        
        {!isLoadingMore && isReachingEnd && posts.length > 0 && (
          <div className="text-center py-6 text-sm text-text-secondary font-medium">
            Đã tải hết bài viết
          </div>
        )}
        </div>

      </div>

      <CreatePostModal
        open={createOpen}
        onClose={() => setCreateOpen(false)}
        onPosted={() => mutate()}
        username={username}
        avatarUrl={profile?.avatarUrl}
        itineraries={(itins ?? []).filter(trip => trip.ownerId === currentUserId || trip.isPublic)}
      />
    </AppLayout>
  )
}
