'use client'
import { useState, useEffect } from 'react'
import useSWR from 'swr'
import { Bookmark, ArrowLeft } from 'lucide-react'
import Link from 'next/link'
import AppLayout from '@/components/layout/AppLayout'
import PostCard from '@/components/feed/PostCard'
import { fetcher, getUserId } from '@/lib/api'
import type { Post } from '@/types'

export default function SavedPostsPage() {
  const [isMounted, setIsMounted] = useState(false)
  
  useEffect(() => {
    setIsMounted(true)
  }, [])

  const currentUserId = getUserId()

  const { data: posts, isLoading, mutate } = useSWR<Post[]>('/Posts/saved', fetcher)

  if (!isMounted) return <div className="min-h-screen bg-bg"></div>

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto px-4 py-6 relative">
        
        {/* Header */}
        <div className="mb-4 flex items-center gap-3">
          <div className="flex items-center gap-3">
            <div className="w-10 h-10 rounded-[8px] bg-primary-50 flex items-center justify-center shrink-0">
              <Bookmark className="w-5 h-5 text-primary-600 fill-current" />
            </div>
            <div>
              <h1 className="text-2xl font-black text-text-primary">Bài viết đã lưu</h1>
              <p className="text-sm text-text-secondary font-medium">Bạn có thể xem lại các hành trình yêu thích tại đây</p>
            </div>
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
            <div className="w-20 h-20 bg-surface rounded-full flex items-center justify-center mb-4">
              <Bookmark className="w-8 h-8 text-text-tertiary" />
            </div>
            <p className="font-black text-lg text-text-primary">Bạn chưa lưu bài viết nào</p>
            <p className="text-sm text-text-secondary mt-1">Các bài viết bạn đã lưu sẽ hiển thị ở đây để dễ dàng tìm lại.</p>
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
              onSavedChange={(id, saved) => {
                if (!saved) void mutate(current => current?.filter(item => item.postId !== id), { revalidate: false })
              }}
            />
          ))}
        </div>
      </div>
    </AppLayout>
  )
}
