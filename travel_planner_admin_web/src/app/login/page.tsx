'use client'
import { useState } from 'react'
import { useRouter } from 'next/navigation'
import axiosClient from '@/lib/axiosClient'
import { clearAuth, saveToken } from '@/lib/auth'
import { catalogApi } from '@/lib/locationCatalog'

export default function Login() {
  const router = useRouter(); const [username, setUsername] = useState(''); const [password, setPassword] = useState(''); const [busy, setBusy] = useState(false); const [error, setError] = useState('')
  async function submit(event: React.FormEvent) {
    event.preventDefault(); setBusy(true); setError('')
    try {
      const result = await axiosClient.post<{ token: string }>('/Users/login', { Username: username.trim(), PasswordHash: password })
      saveToken(result.token)
      if (!(await catalogApi.capabilities()).isEditor) { clearAuth(); setError('Tài khoản chưa được cấp quyền quản trị.'); return }
      const next = new URLSearchParams(window.location.search).get('next') || '/knowledge'
      router.replace(/^\/(catalog|knowledge|ai)(?:[?/#]|$)/.test(next) ? next : '/knowledge')
    } catch (e) { clearAuth(); setError((e as Error).message) }
    finally { setBusy(false); setPassword('') }
  }
  return <main className="min-h-screen flex items-center justify-center px-5 py-12"><div className="w-full max-w-md border border-border bg-surface rounded-xl p-7 space-y-6">
    <div><p className="text-primary-700 font-semibold text-sm">TRAVEL PLANNER / ADMIN</p><h1 className="text-3xl font-display mt-3">Đăng nhập quản trị</h1><p className="text-sm text-text-secondary mt-3">Quản lý danh mục, bằng chứng nguồn và vận hành kho tri thức.</p></div>
    <form onSubmit={submit} className="space-y-4">
      <label className="label block">Tên đăng nhập<input required autoComplete="username" className="input w-full mt-2" value={username} onChange={e => setUsername(e.target.value)} /></label>
      <label className="label block">Mật khẩu<input required type="password" autoComplete="current-password" className="input w-full mt-2" value={password} onChange={e => setPassword(e.target.value)} /></label>
      {error && <p role="alert" className="text-danger text-sm">{error}</p>}
      <button className="btn-primary w-full" disabled={busy}>{busy ? 'Đang kiểm tra…' : 'Đăng nhập'}</button>
    </form><p className="text-xs text-text-secondary">Phiên Admin tách riêng với web User và Host trên cùng máy.</p>
  </div></main>
}
