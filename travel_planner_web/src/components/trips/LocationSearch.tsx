'use client'
import { useState, useRef, useEffect } from 'react'
import { Search, MapPin, Loader2 } from 'lucide-react'
import axiosClient from '@/lib/axiosClient'
import type { LocationSuggestion } from '@/types'

interface Props {
  value: string
  onChange: (name: string) => void
  onSelect?: (loc: LocationSuggestion) => void
  placeholder?: string
  className?: string
}

export default function LocationSearch({
  value, onChange, onSelect, placeholder = 'Nhập tên địa điểm...', className,
}: Props) {
  const [suggestions, setSuggestions] = useState<LocationSuggestion[]>([])
  const [loading, setLoading]         = useState(false)
  const [open, setOpen]               = useState(false)
  const timer  = useRef<ReturnType<typeof setTimeout>>()
  const requestId = useRef(0)
  useEffect(() => () => { requestId.current++; clearTimeout(timer.current) }, [])
  const wrapper = useRef<HTMLDivElement>(null)

  // Click outside → close
  useEffect(() => {
    const handler = (e: MouseEvent) => {
      if (!wrapper.current?.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [])

  function handleInput(val: string) {
    onChange(val)
    clearTimeout(timer.current)
    const current = ++requestId.current
    setSuggestions([]); setOpen(false)
    if (val.trim().length < 2) { setLoading(false); return }

    timer.current = setTimeout(async () => {
      setLoading(true)
      try {
        const newSuggestions = await axiosClient.get<LocationSuggestion[]>('/location-catalog/search', { params: { query: val } })
        if (requestId.current !== current) return
        setSuggestions(newSuggestions)
        setOpen(newSuggestions.length > 0)
      } catch { if (requestId.current === current) setSuggestions([]) }
      finally { if (requestId.current === current) setLoading(false) }
    }, 500)
  }

  function pick(loc: LocationSuggestion) {
    requestId.current++
    onChange(loc.name)
    setSuggestions([])
    setOpen(false)
    onSelect?.(loc)
  }

  return (
    <div ref={wrapper} className={`relative ${className ?? ''}`}>
      <div className="relative">
        <Search className="w-4 h-4 absolute left-3 top-1/2 -translate-y-1/2 text-text-secondary pointer-events-none" />
        <input
          className="w-full px-3 py-2.5 pl-9 pr-9 rounded-lg bg-bg text-sm font-medium placeholder:text-text-secondary placeholder:font-normal focus:outline-none focus:ring-2 focus:ring-primary-600/10"
          placeholder={placeholder}
          value={value}
          onChange={e => handleInput(e.target.value)}
          onFocus={() => suggestions.length > 0 && setOpen(true)}
          autoComplete="off"
        />
        {loading && (
          <Loader2 className="w-4 h-4 absolute right-3 top-1/2 -translate-y-1/2 text-text-secondary animate-spin" />
        )}
      </div>

      {open && suggestions.length > 0 && (
        <div className="absolute top-full left-0 right-0 mt-1 z-50 bg-surface rounded-[8px] shadow-elevated overflow-hidden">
          {suggestions.map(loc => (
            <button
              key={loc.locationId}
              type="button"
              onClick={() => pick(loc)}
              className="w-full flex items-start gap-2.5 px-3 py-2.5 hover:bg-bg text-left transition-colors"
            >
              <MapPin className="w-4 h-4 text-primary-600 shrink-0 mt-0.5" />
              <div className="min-w-0">
                <p className="text-sm font-semibold text-text-primary truncate">{loc.name}</p>
                {loc.address && loc.address !== 'Chưa có địa chỉ' && (
                  <p className="text-xs text-text-secondary truncate">{loc.address}</p>
                )}
              </div>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
