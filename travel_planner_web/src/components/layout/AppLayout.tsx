'use client'
import { ReactNode, useState, useEffect, Suspense } from 'react'
import Link from 'next/link'
import { usePathname, useRouter, useSearchParams } from 'next/navigation'
import { Home, Map, Bell, User, Settings, LogOut, Search, Bookmark, UserPlus, Building2, Wallet, History, BarChart3, BookOpen } from 'lucide-react'
import { Avatar } from '@/components/ui/Avatar'
import { getUserId, clearAuth, getToken, notificationApi, userApi, fetcher, getIsHost } from '@/lib/api'
import useSWR from 'swr'
import { cn } from '@/lib/utils'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import toast from 'react-hot-toast'
import { ThemeToggle } from '@/components/ThemeToggle'
import { WeatherWidget } from '@/components/weather/WeatherWidget'

interface Props {
  children: ReactNode
  maxWidth?: string
}

export default function AppLayout({ children, maxWidth }: Props) {
  return (
    <Suspense fallback={<div className="min-h-screen bg-bg"></div>}>
      <AppLayoutInner maxWidth={maxWidth}>{children}</AppLayoutInner>
    </Suspense>
  )
}

function AppLayoutInner({ children, maxWidth }: Props) {
  const pathname = usePathname()
  const router = useRouter()
  const searchParams = useSearchParams()
  const [isMounted, setIsMounted] = useState(false)
  const [unreadCount, setUnreadCount] = useState(0)
  const myId = getUserId()
  const { data: myProfile } = useSWR(myId ? `profile-${myId}` : null, () => userApi.getProfile(myId!))
  const { data: suggestedUsers } = useSWR<any[]>('/Users/suggested', fetcher)

  const [searchText, setSearchText] = useState('')

  useEffect(() => {
    if (searchParams) {
      setSearchText(searchParams.get('search') || '')
    }
  }, [searchParams])



  const handleSearchKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Enter') {
      const params = new URLSearchParams(searchParams?.toString() || '')
      if (searchText.trim()) {
        params.set('search', searchText.trim())
      } else {
        params.delete('search')
      }
      router.push(`/feed?${params.toString()}`)
    }
  }

  useEffect(() => {
    setIsMounted(true)
    const token = getToken()
    if (!token) return

    const refreshUnread = () => notificationApi.getMyNotifications().then(data => {
      setUnreadCount(data.filter((n: any) => !n.isRead).length)
    }).catch(console.error)
    void refreshUnread()
    window.addEventListener('notifications-read', refreshUnread)

    const connection = new HubConnectionBuilder()
        .withUrl(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/notificationHub`, {
        accessTokenFactory: getToken
        })
        .configureLogging(LogLevel.Information)
        .withAutomaticReconnect()
        .build()

    connection.start().then(() => {
      connection.on('ReceiveNotification', (notification) => {
        toast.success(notification.content, { icon: '🔔' })
        setUnreadCount(prev => prev + 1)
      })
    }).catch(console.error)

    return () => {
      window.removeEventListener('notifications-read', refreshUnread)
      void connection.stop()
    }
  }, [])

  const navs = [
    { name: 'Bảng tin', href: '/feed', icon: Home, tourId: 'tour-feed' },
    { name: 'Chuyến đi', href: '/trips', icon: Map, tourId: 'tour-trips' },
    { name: 'Khách sạn', href: '/properties', icon: Building2, tourId: 'tour-properties' },
    { name: 'Địa điểm', href: '/catalog', icon: Search, tourId: 'tour-catalog' },
    { name: 'Đã lưu', href: '/saved', icon: Bookmark, tourId: 'tour-saved' },
    { name: 'Thông báo', href: '/notifications', icon: Bell, tourId: 'tour-notifications' },
  ]

  function handleLogout() {
    if (confirm('Bạn có chắc chắn muốn đăng xuất?')) {
      clearAuth()
      router.replace('/login')
    }
  }

  if (!isMounted) return <div className="min-h-screen bg-bg"></div>

  return (
    <div className="min-h-screen bg-bg flex flex-col transition-colors duration-300">
      {/* ── 1. HEADER NGANG QUA NHƯ FACEBOOK ── */}
      <header className="fixed top-0 inset-x-0 h-[64px] bg-white dark:bg-surface border-b border-gray-200 dark:border-white/5 z-50 flex items-center justify-between px-4 sm:px-6 print:hidden">
        {/* Nhóm Trái: Logo & Tìm kiếm */}
        <div className="flex items-center gap-4 w-1/3">
          <Link href="/feed" className="flex items-center gap-3 group">
            <div className="w-10 h-10 flex items-center justify-center shrink-0 transition-all duration-300 group- group-hover:scale-110">
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img 
                src="/logo.png" 
                alt="TravelPlanner Logo" 
                className="w-10 h-10 object-contain drop-shadow-sm" 
                onError={(e) => { e.currentTarget.style.display = 'none'; }} 
              />
            </div>
            <span className="hidden xl:block text-2xl font-black text-primary-500 tracking-tight">
              Travel<span className="text-primary-800 dark:text-primary-200">Planner</span>
            </span>
          </Link>
          <div className="hidden md:flex items-center bg-bg dark:bg-white/10 dark:hover:bg-white/20 rounded-full px-4 py-2 w-[240px] focus-within:ring-2 focus-within:ring-primary-500/20 transition-all duration-300 interactive cursor-text">
            <Search className="w-4 h-4 text-muted" />
            <input 
              type="text" 
              placeholder="Khám phá..." 
              value={searchText}
              onChange={(e) => setSearchText(e.target.value)}
              onKeyDown={handleSearchKeyDown}
              className="bg-transparent outline-none text-sm ml-3 w-full text-text-primary placeholder:text-muted font-medium"
            />
          </div>
        </div>

        {/* Nhóm Giữa: Để trống để ép 2 bên ra mép, hoặc sau này có thể thêm icon Video, Group vào đây */}
        <div className="hidden md:flex items-center justify-center w-1/3">
        </div>

        {/* Nhóm Phải: Nút tiện ích */}
        <div className="flex items-center justify-end gap-3 w-1/3">
          <WeatherWidget />
          <ThemeToggle />
          <Link href="/settings" id="tour-settings" className="w-10 h-10 rounded-full bg-bg/80 hover:bg-surface flex items-center justify-center transition-all duration-300 hover:shadow-sm">
            <Settings className="w-5 h-5 text-text-secondary" />
          </Link>
          <button onClick={handleLogout} className="w-10 h-10 rounded-full bg-danger/10 text-danger hover:bg-danger hover:text-white flex items-center justify-center transition-all duration-300 hover:shadow-sm hover:shadow-danger/30">
            <LogOut className="w-5 h-5" />
          </button>
        </div>
      </header>

      {/* ── CONTAINER CHÍNH CỦA TRANG ── */}
      <div className="flex flex-1 pt-[60px]">
        
        {/* ── 2. MENU CÁC MỤC SÁT MÉP TRÁI ── */}
        <aside className="hidden md:flex flex-col fixed left-0 top-[64px] bottom-0 w-[224px] xl:w-[256px] bg-transparent p-4 z-40 print:hidden overflow-hidden">
          <nav className="space-y-2 flex-[7] overflow-y-auto hover:scrollbar-thin pr-2">
            {/* Lối tắt vào trang cá nhân (Giống FB) */}
            <Link href={`/profile/${myId}`} className={cn(
              'flex items-center gap-3 px-4 py-3 rounded-[8px] transition-all duration-300 group',
              pathname.startsWith(`/profile`) ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white shadow-sm  ' : 'hover:bg-surface hover:shadow-sm  '
            )}>
              <Avatar 
                name={myProfile?.fullName || myProfile?.username || ''} 
                src={myProfile?.avatarUrl} 
                className="w-9 h-9 text-sm" 
              />
              <span className="font-bold text-text-primary">
                {myProfile?.fullName || myProfile?.username || 'Trang cá nhân'}
              </span>
            </Link>

            {/* Các menu chính */}
            {navs.map(item => {
              const isActive = pathname.startsWith(item.href)
              const Icon = item.icon
              return (
                <Link key={item.name} href={item.href} id={item.tourId}
                  className={cn(
                    'flex items-center gap-3 px-4 py-3 rounded-[8px] font-bold transition-all duration-300 group interactive',
                    isActive 
                      ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white shadow-sm  ' 
                      : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10  '
                  )}>
                  <div className="relative">
                    <Icon className={cn(
                      'w-7 h-7 p-1 transition-transform duration-300', 
                      isActive ? 'text-primary-500 fill-primary-500/20' : 'text-text-secondary group-hover:scale-110 group-hover:text-primary-400'
                    )} />
                    {item.name === 'Thông báo' && unreadCount > 0 && (
                      <span className="absolute -top-1 -right-1 w-5 h-5 bg-danger text-white text-[0.625rem] font-black rounded-full flex items-center justify-center shadow-sm animate-pulse">
                        {unreadCount > 9 ? '9+' : unreadCount}
                      </span>
                    )}
                  </div>
                  <span className="text-[0.9375rem]">{item.name}</span>
                </Link>
              )
            })}
          </nav>

          {/* Gợi ý kết bạn */}
            <div className="flex-[3] mt-4 pt-4 overflow-y-auto hover:scrollbar-thin pr-2">
              <h3 className="font-black text-[0.9375rem] text-text-primary mb-4 flex items-center gap-2">
                <UserPlus className="w-5 h-5 text-primary-500" />
                Gợi ý kết bạn
              </h3>
              
              {!suggestedUsers && (
                <div className="space-y-4">
                  {[1, 2, 3].map(i => (
                    <div key={i} className="flex items-center gap-3 animate-pulse">
                      <div className="w-10 h-10 bg-border rounded-full" />
                      <div className="flex-1 space-y-2">
                        <div className="h-3 bg-border rounded w-2/3" />
                        <div className="h-2 bg-border rounded w-1/2" />
                      </div>
                    </div>
                  ))}
                </div>
              )}

              {suggestedUsers && suggestedUsers.length === 0 && (
                <p className="text-sm text-text-secondary text-center py-4">Không có gợi ý nào lúc này.</p>
              )}

              {suggestedUsers && suggestedUsers.length > 0 && (
                <div className="space-y-4">
                  {suggestedUsers.map((user) => (
                    <div key={user.userId} className="flex items-center justify-between gap-2 group">
                      <div className="flex items-center gap-3 overflow-hidden cursor-pointer" onClick={() => window.location.href = `/profile/${user.userId}`}>
                        <Avatar name={user.username} src={user.avatarUrl} size="sm" />
                        <div className="truncate">
                          <p className="text-sm font-bold text-text-primary truncate hover:text-primary-600 transition-colors">
                            {user.fullName || user.username}
                          </p>
                          <p className="text-xs text-text-tertiary">
                            {user.followerCount} người theo dõi
                          </p>
                        </div>
                      </div>
                      <button className="btn-secondary px-3 py-1.5 text-xs font-bold rounded-lg shrink-0 opacity-0 group-hover:opacity-100 transition-opacity">
                        Xem
                      </button>
                    </div>
                  ))}
                </div>
              )}
              <div className="mt-5 pt-4">
                <button className="w-full text-sm font-bold text-primary-600 hover:text-primary-700 transition-colors">
                  Xem tất cả gợi ý
                </button>
              </div>
            </div>
        </aside>

        {/* ── 3. BẢNG TIN VÀ CHUYẾN ĐI (Ở GIỮA) ── */}
        <main className="flex-1 md:ml-[224px] xl:ml-[256px] flex justify-center w-full print:ml-0">
          <div className={cn("w-full min-h-screen", maxWidth || "max-w-[840px]")}>
            {children}
          </div>
        </main>

        {/* ── 4. CỘT BÊN PHẢI (Ẩn đi nếu màn nhỏ, giữ Bảng tin luôn ở giữa) ── */}
        <aside className="hidden lg:block w-[224px] xl:w-[256px] shrink-0 p-4 print:hidden">
          {/* Vùng này để dành cho Danh sách bạn bè đang online, Lời mời kết bạn, Quảng cáo (Giống FB) */}
        </aside>
      </div>

      {/* ── MOBILE TAB BAR ── */}
      <nav className="md:hidden print:hidden fixed bottom-0 inset-x-0 glass flex items-center justify-around h-[68px] z-50 px-2 pb-safe shadow-[0_-4px_20px_rgba(0,0,0,0.05)] dark:shadow-[0_-4px_20px_rgba(0,0,0,0.4)]">
        {navs.map(item => {
          const isActive = pathname.startsWith(item.href)
          const Icon = item.icon
          return (
            <Link key={item.name} href={item.href} id={`${item.tourId}-mobile`}
              className={cn(
                'relative flex flex-col items-center justify-center w-full h-full space-y-1 transition-all duration-300',
                isActive ? 'text-primary-500' : 'text-text-secondary hover:text-primary-400'
              )}>
              {isActive && (
                <span className="absolute top-0 inset-x-0 mx-auto w-10 h-1 bg-gradient-primary rounded-b-full shadow-glow"></span>
              )}
              <div className="relative mt-1">
                <Icon className={cn('w-6 h-6 p-0.5 transition-transform', isActive && 'fill-primary-500/20 scale-110')} />
                {item.name === 'Thông báo' && unreadCount > 0 && (
                  <span className="absolute -top-1 -right-2 w-4 h-4 bg-danger text-white text-[0.625rem] font-bold rounded-full flex items-center justify-center animate-bounce">
                    {unreadCount > 9 ? '9+' : unreadCount}
                  </span>
                )}
              </div>
              <span className={cn("text-[0.625rem] font-bold", isActive ? "opacity-100" : "opacity-0 translate-y-1")}>{item.name}</span>
            </Link>
          )
        })}
      </nav>
    </div>
  )
}
