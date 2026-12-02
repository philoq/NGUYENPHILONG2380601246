'use client'
import { useState } from 'react'
import { ArrowLeft } from 'lucide-react'
import useSWR from 'swr'
import { useRouter } from 'next/navigation'
import AppLayout from '@/components/layout/AppLayout'
import PostCard from '@/components/feed/PostCard'
import { fetcher, getUserId } from '@/lib/api'
import type { Post } from '@/types'

export default function PostDetailPage({ params }: { params: { id: string } }) {
  const router = useRouter()
  const postId = parseInt(params.id, 10)
  const myId = getUserId() || 0

  const { data: post, error, mutate } = useSWR<Post>(`/Posts/${postId}`, fetcher)

  return (
    <AppLayout>
      <div className="sticky top-0 z-30 bg-surface px-6 py-3 flex items-center gap-3">
        <button onClick={() => router.back()} className="btn-ghost p-1.5 rounded-lg">
          <ArrowLeft className="w-5 h-5" />
        </button>
        <h1 className="text-lg font-black flex-1">Bài viết</h1>
      </div>

      <div className="max-w-2xl mx-auto px-4 py-5">
        {!post && !error && (
          <div className="flex justify-center py-16">
            <span className="w-8 h-8 rounded-full animate-spin" />
          </div>
        )}

        {error && (
          <div className="text-center py-16 text-text-secondary">
            <p>Bài viết không tồn tại hoặc đã bị xóa.</p>
            <button onClick={() => router.push('/feed')} className="btn-primary mt-4">Quay lại Bảng tin</button>
          </div>
        )}

        {post && (
          <PostCard 
            post={post}
            currentUserId={myId}
            onEdited={mutate}
            onDeleted={() => router.push('/feed')}
          />
        )}
      </div>
    </AppLayout>
  )
}
