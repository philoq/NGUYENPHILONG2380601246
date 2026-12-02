'use client'

import { useState, useEffect } from 'react'
import { Joyride, STATUS, Step, EventData } from 'react-joyride'
import { useTheme } from 'next-themes'
import { getToken } from '@/lib/api'
import { usePathname } from 'next/navigation'

export default function OnboardingTour() {
  const [run, setRun] = useState(false)
  const { theme, resolvedTheme } = useTheme()
  const pathname = usePathname()

  // Tùy chỉnh màu sắc dựa trên theme
  const isDark = resolvedTheme === 'dark' || theme === 'dark'

  useEffect(() => {
    // Chỉ hiển thị hướng dẫn nếu đã đăng nhập và không ở trang login/register
    const token = getToken()
    if (!token || pathname === '/login' || pathname === '/register') return

    // Kiểm tra xem đã hoàn thành hướng dẫn chưa
    const hasCompleted = localStorage.getItem('hasCompletedOnboarding')
    
    // Nếu chưa hoàn thành thì mới bật Tour
    if (!hasCompleted) {
      // Đợi một chút để UI render xong, sau đó mới bật Tour
      const timer = setTimeout(() => {
        setRun(true)
      }, 1000)
      return () => clearTimeout(timer)
    }
  }, [pathname])

  const steps: Step[] = [
    {
      target: 'body',
      placement: 'center',
      width: 500,
      skipBeacon: true,
      content: (
        <div className="flex flex-col items-center text-center py-4 px-2 w-full">
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src="/logo.png" alt="TravelPlanner Logo" className="w-24 h-24 object-contain drop-shadow-md mb-5" />
          <h2 className="text-3xl font-black tracking-tight mb-3">
            <span className="text-primary-500">Travel</span>
            <span className="text-primary-800 dark:text-primary-200">Planner</span>
          </h2>
          <h3 className="text-lg font-bold text-text-primary mb-2">Chào mừng bạn đến với hệ thống!</h3>
          <p className="text-text-secondary text-sm leading-relaxed">
            Hãy dành 1 phút để chúng tôi hướng dẫn bạn khám phá các tính năng chính giúp bạn lên lịch trình du lịch thông minh và tiện lợi nhất nhé!
          </p>
        </div>
      ),
    },
    {
      target: '#tour-feed',
      content: 'Đây là Bảng tin, nơi bạn có thể khám phá những lịch trình thú vị từ cộng đồng và lấy cảm hứng cho chuyến đi tiếp theo.',
      placement: 'right',
      skipBeacon: true,
      spotlightPadding: 8,
    },
    {
      target: '#tour-trips',
      content: 'Quản lý các chuyến đi của bạn tại đây. Bạn cũng có thể dùng trợ lý AI để lên lịch trình tự động từ mục này!',
      placement: 'right',
      skipBeacon: true,
      spotlightPadding: 8,
    },
    {
      target: '#tour-settings',
      content: 'Cuối cùng, bạn có thể thay đổi các cài đặt cá nhân ở đây. Chúc bạn có những chuyến đi tuyệt vời!',
      placement: 'left',
      skipBeacon: true,
      spotlightPadding: 8,
    }
  ]

  const handleJoyrideEvent = (data: EventData) => {
    const { status } = data
    const finishedStatuses: string[] = [STATUS.FINISHED, STATUS.SKIPPED]

    if (finishedStatuses.includes(status)) {
      // Đánh dấu đã hoàn thành và lưu vào localStorage
      localStorage.setItem('hasCompletedOnboarding', 'true')
      setRun(false)
    }
  }


  return (
    <Joyride
      beaconComponent={() => null}
      steps={steps}
      run={run}
      continuous
      scrollToFirstStep
      onEvent={handleJoyrideEvent}
      options={{
        primaryColor: '#0ea5e9', // primary-500
        textColor: isDark ? '#f1f5f9' : '#0f172a',
        backgroundColor: isDark ? '#1e293b' : '#ffffff',
        arrowColor: isDark ? '#1e293b' : '#ffffff',
        overlayColor: isDark ? 'rgba(0, 0, 0, 0.7)' : 'rgba(0, 0, 0, 0.5)',
        zIndex: 1000,
        showProgress: true,
        buttons: ['back', 'close', 'primary', 'skip'],
      }}
      styles={{
        beacon: {
          display: 'none',
        },
        buttonPrimary: {
          backgroundColor: '#0ea5e9',
          borderRadius: '8px',
          padding: '8px 16px',
          fontWeight: 600,
        },
        buttonBack: {
          color: isDark ? '#94a3b8' : '#64748b',
          marginRight: '8px',
        },
        buttonSkip: {
          color: isDark ? '#94a3b8' : '#64748b',
        }
      }}
      locale={{
        back: 'Quay lại',
        close: 'Đóng',
        last: 'Hoàn thành',
        next: 'Tiếp theo',
        skip: 'Bỏ qua',
      }}
    />
  )
}

