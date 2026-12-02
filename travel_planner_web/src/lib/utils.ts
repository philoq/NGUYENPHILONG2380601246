import { clsx, type ClassValue } from 'clsx'

export function cn(...inputs: ClassValue[]) {
  return clsx(inputs)
}

export function formatDate(raw?: string | null): string {
  if (!raw) return ''
  try {
    const timeString = (raw.includes('T') && !raw.endsWith('Z')) ? raw + 'Z' : raw
    const dt   = new Date(timeString)
    const now  = new Date()
    const diff = now.getTime() - dt.getTime()
    const mins = Math.floor(diff / 60000)
    if (mins < 1)   return 'Vừa xong'
    if (mins < 60)  return `${mins} phút trước`
    const hrs = Math.floor(mins / 60)
    if (hrs  < 24)  return `${hrs} giờ trước`
    const days = Math.floor(hrs / 24)
    if (days < 7)   return `${days} ngày trước`
    return `${dt.getDate()}/${dt.getMonth() + 1}/${dt.getFullYear()}`
  } catch {
    return raw?.substring(0, 10) ?? ''
  }
}

export const AVATAR_COLORS = [
  'bg-indigo-500', 'bg-amber-500', 'bg-emerald-500',
  'bg-pink-500',   'bg-violet-500','bg-teal-500',
  'bg-orange-500', 'bg-cyan-500',
]

export function avatarColor(name: string): string {
  if (!name) return AVATAR_COLORS[0]
  return AVATAR_COLORS[name.charCodeAt(0) % AVATAR_COLORS.length]
}

export function avatarInitial(name?: string | null): string {
  if (!name || !name.trim()) return 'U'
  return name.trim()[0].toUpperCase()
}

export function passwordStrength(p: string): { score: number; label: string; color: string } {
  if (!p) return { score: 0, label: '', color: '' }
  let s = 0
  if (p.length >= 8)                               s++
  if (/[A-Z]/.test(p))                             s++
  if (/[0-9]/.test(p))                             s++
  if (/[^a-zA-Z0-9]/.test(p))                      s++
  const labels = ['', 'Yếu', 'Trung bình', 'Khá mạnh', 'Mạnh']
  const colors = ['', 'text-red-500', 'text-amber-500', 'text-lime-600', 'text-emerald-600']
  return { score: s, label: labels[s], color: colors[s] }
}