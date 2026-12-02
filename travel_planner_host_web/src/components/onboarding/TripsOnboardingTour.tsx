'use client'

import { useState, useEffect } from 'react'
import { Joyride, STATUS, Step, EventData } from 'react-joyride'
import { useTheme } from 'next-themes'
import { getToken } from '@/lib/api'

export default function TripsOnboardingTour() {
  const [run, setRun] = useState(false)
  const { theme, resolvedTheme } = useTheme()
  const isDark = resolvedTheme === 'dark' || theme === 'dark'

  useEffect(() => {
    const token = getToken()
    if (!token) return

    const hasCompletedTrips = localStorage.getItem('hasCompletedTripsOnboardingV6')
    
    if (!hasCompletedTrips) {
      const timer = setTimeout(() => {
        setRun(true)
      }, 1500)
      return () => clearTimeout(timer)
    }
  }, [])

  const steps: Step[] = [
    {
      target: '#tour-trips-ai',
      content: 'Bí quyết: Hãy thử để Trợ lý AI tự động lên lịch trình hoàn chỉnh cho bạn chỉ trong vài giây!',
      placement: 'bottom',
      skipBeacon: true,
      skipScroll: true,
      spotlightPadding: 8,
    },
    {
      target: '#tour-trips-manual',
      content: 'Hoặc bạn cũng có thể tự tạo chuyến đi thủ công để tự tay chăm chút từng chi tiết nhỏ nhất.',
      placement: 'bottom-end',
      skipBeacon: true,
      skipScroll: true,
      spotlightPadding: 8,
    }
  ]

  const handleJoyrideEvent = (data: EventData) => {
    const { status } = data
    const finishedStatuses: string[] = [STATUS.FINISHED, STATUS.SKIPPED]
    if (finishedStatuses.includes(status)) {
      localStorage.setItem('hasCompletedTripsOnboardingV6', 'true')
      setRun(false)
    }
  }

  return (
    <Joyride
      beaconComponent={() => null}
      steps={steps}
      run={run}
      continuous
      scrollToFirstStep={false}
      onEvent={handleJoyrideEvent}
      options={{
        primaryColor: '#0ea5e9',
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
