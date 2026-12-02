'use client'
import { useEffect, useState } from 'react'
import Link from 'next/link'
import { usePathname, useRouter } from 'next/navigation'
import { catalogApi } from '@/lib/locationCatalog'
import { clearAuth, getToken } from '@/lib/auth'

export default function AppLayout({ children }: { children: React.ReactNode }) {
  const [state, setState] = useState<'checking' | 'allowed' | 'denied' | 'error'>('checking')
  const [attempt, setAttempt] = useState(0)
  const router = useRouter(); const pathname = usePathname()
  useEffect(() => {
    let active = true
    if (!getToken()) { router.replace(`/login?next=${encodeURIComponent(window.location.pathname + window.location.search)}`); return }
    setState('checking')
    catalogApi.capabilities().then(result => { if (active) setState(result.isEditor ? 'allowed' : 'denied') }).catch(() => { if (active) setState('error') })
    return () => { active = false }
  }, [attempt, router])
  return <div className="min-h-screen">
    <header className="border-b border-border bg-surface px-5 py-4 flex flex-wrap items-center justify-between gap-3">
      <Link href="/knowledge" className="font-display text-xl font-bold text-primary-700">Travel Planner <span className="text-text-secondary text-sm">/ Admin</span></Link>
      <div className="flex gap-4 text-sm"><a href={process.env.NEXT_PUBLIC_USER_WEB_URL || 'http://localhost:3000'}>Web người dùng</a><button type="button" onClick={() => { clearAuth(); router.replace('/login') }}>Đăng xuất Admin</button></div>
    </header>
    <div className="max-w-7xl mx-auto md:flex">
      <nav aria-label="Quản trị" className="md:w-56 shrink-0 p-5 space-y-3 border-b md:border-b-0 md:border-r border-border">
        {[['/places/add', 'Thêm địa điểm'], ['/catalog', 'Duyệt địa điểm'], ['/knowledge', 'Kho tri thức']].map(([url, label]) => <Link key={url} href={url} aria-current={pathname === url ? 'page' : undefined} className={`block rounded-lg px-3 py-2 ${pathname === url ? 'bg-primary-100 text-primary-800 font-semibold' : 'hover:bg-surface'}`}>{label}</Link>)}
        <p className="text-xs text-text-secondary pt-4">Dùng chung API và SQL. Chỉ tài khoản được cấp quyền quản lý mới truy cập được dữ liệu nội bộ.</p>
      </nav>
      <div className="flex-1 min-w-0">
        {state === 'allowed' ? children : <main className="p-8 space-y-4">
          <h1 className="font-display text-xl font-semibold">{state === 'checking' ? 'Đang kiểm tra quyền…' : state === 'denied' ? 'Không có quyền quản trị' : 'Chưa kiểm tra được quyền'}</h1>
          {state !== 'checking' && <><p>Kiểm tra kết nối API hoặc sử dụng tài khoản được cấp quyền quản lý danh mục.</p><button className="btn-secondary" onClick={() => setAttempt(n => n + 1)}>Kiểm tra lại</button></>}
        </main>}
      </div>
    </div>
  </div>
}

