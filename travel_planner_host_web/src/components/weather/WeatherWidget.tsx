'use client'
import { useState, useEffect } from 'react'
import { Cloud, Sun, CloudRain, Loader2 } from 'lucide-react'
import { fetcher } from '@/lib/api'
import useSWR from 'swr'

export function WeatherWidget() {
  const [location, setLocation] = useState<{lat: number, lon: number} | null>(null)
  const [dateStr, setDateStr] = useState<string>('')

  useEffect(() => {
    // Default to Hanoi if geolocation is not available immediately
    setLocation({ lat: 21.0285, lon: 105.8542 })
    setDateStr(new Date().toISOString().split('T')[0])

    if ('geolocation' in navigator) {
      navigator.geolocation.getCurrentPosition(
        (position) => {
          setLocation({ lat: position.coords.latitude, lon: position.coords.longitude })
        },
        (error) => {
          console.error("Error getting location", error)
        }
      )
    }
  }, [])

  // Call the weather API we built in the backend
  const apiUrl = location 
    ? `/weather/forecast?lat=${location.lat}&lon=${location.lon}&date=${dateStr}`
    : null

  const { data: weather, error, isLoading } = useSWR(apiUrl, fetcher)

  if (!location || isLoading) {
    return (
      <div className="flex items-center gap-2 px-3 py-1.5 bg-bg/80 rounded-full">
        <Loader2 className="w-4 h-4 animate-spin text-muted" />
        <span className="text-sm font-medium text-muted">Đang tải...</span>
      </div>
    )
  }

  if (error || !weather) {
    return (
      <div className="flex items-center gap-2 px-3 py-1.5 bg-bg/80 rounded-full">
        <Cloud className="w-4 h-4 text-muted" />
        <span className="text-sm font-medium text-muted">N/A</span>
      </div>
    )
  }

  // Choose icon based on condition
  let WeatherIcon = Cloud
  const condition = weather.condition?.toLowerCase() || ''
  if (condition.includes('sun') || condition.includes('clear')) WeatherIcon = Sun
  if (condition.includes('rain')) WeatherIcon = CloudRain

  return (
    <div className="flex items-center gap-2 px-3 py-1.5 bg-surface rounded-full shadow-sm hover:shadow-md transition-shadow cursor-default" title={`Thời tiết hiện tại: ${weather.condition}`}>
      <WeatherIcon className="w-5 h-5 text-primary-500" />
      <span className="text-sm font-bold text-text-primary">
        {weather.temperature}°C
      </span>
    </div>
  )
}
