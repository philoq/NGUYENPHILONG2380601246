'use client'
import { useEffect } from 'react'
import { useRouter } from 'next/navigation'
import { isLoggedIn, getIsHost } from '@/lib/api'

export default function Root() {
  const router = useRouter()
  useEffect(() => {
    if (isLoggedIn()) {
      router.replace(getIsHost() ? '/host/properties' : '/feed')
    } else {
      router.replace('/login')
    }
  }, [router])
  return (
    <div className="min-h-screen flex items-center justify-center bg-bg">
      <div className="w-8 h-8 rounded-full animate-spin" />
    </div>
  )
}