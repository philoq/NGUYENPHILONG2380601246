'use client'
import { useState, FormEvent } from 'react'
import Link from 'next/link'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import { Eye, EyeOff } from 'lucide-react'
import Image from 'next/image'
import { authApi, saveAuth } from '@/lib/api'
import { readPlannerDraft } from '@/lib/plannerDraft'

export default function LoginPage() {
  const router = useRouter()
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [show, setShow] = useState(false)
  const [loading, setLoading] = useState(false)

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (!username.trim() || !password) return
    setLoading(true)
    try {
      const data = await authApi.login(username.trim(), password)

      // Chặn tài khoản Host đăng nhập vào Web của User thường
      if (data.isHost) {
        setLoading(false)
        toast.error("Tài khoản này dành cho Chủ nhà. Vui lòng đăng nhập tại ứng dụng Quản Lý.")
        return
      }

      saveAuth(data.token, data.id, data.username ?? username, data.isHost)
      let hasDraft = false
      try { hasDraft = Boolean(readPlannerDraft(localStorage, data.id)) } catch {}
      router.replace(hasDraft ? '/ai-planner' : '/feed')
    } catch (err: any) {
      console.error("=== LỖI ĐĂNG NHẬP ===", err);
      toast.error(err.message ?? 'Đăng nhập thất bại')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="min-h-screen flex items-center justify-center bg-gradient-to-br from-teal-100 to-teal-200 relative overflow-hidden">

      {/* Clean Geometric Background (Anti-Slop) */}
      <div className="absolute -top-32 -right-32 w-96 h-96 bg-white/60 rounded-full pointer-events-none" />
      <div className="absolute -bottom-24 -left-24 w-72 h-72 bg-white/60 rounded-full pointer-events-none" />

      <div className="w-full max-w-sm px-4 z-10">
        {/* Logo */}
        <div className="mb-8 text-center flex flex-col items-center">
          <Image
            src="/logo.png" alt="TravelPlanner Logo" width={72} height={72}
            className="inline-block mb-4 hover:scale-105 transition-transform duration-300"
            style={{ filter: 'drop-shadow(0px 1px 0px white) drop-shadow(0px -1px 0px white) drop-shadow(1px 0px 0px white) drop-shadow(-1px 0px 0px white) drop-shadow(1px 1px 0px white) drop-shadow(-1px -1px 0px white) drop-shadow(1px -1px 0px white) drop-shadow(-1px 1px 0px white)' }}
            priority
          />
          <h1 className="text-4xl font-black leading-tight tracking-tight flex justify-center">
            <span className="text-teal-700 [-webkit-text-stroke:1.5px_currentColor]">Travel</span>
            <span className="text-teal-950 [-webkit-text-stroke:1.5px_currentColor]">Planner</span>
          </h1>
          <p className="mt-2 text-teal-900 text-sm font-bold">Make travel simple!</p>
        </div>

        {/* Card */}
        <div className="bg-white rounded-2xl border border-teal-400 p-7 shadow-2xl shadow-primary-900/20">
          <h2 className="text-2xl font-black text-gray-900 mb-6">Đăng nhập</h2>
          <form onSubmit={handleSubmit} className="space-y-5">
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Tên tài khoản</label>
              <input
                className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none"
                placeholder="Nhập tài khoản"
                value={username}
                onChange={e => setUsername(e.target.value)}
                autoFocus
                required
              />
            </div>
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Mật khẩu</label>
              <div className="relative">
                <input
                  className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none pr-10"
                  placeholder="Nhập mật khẩu"
                  type={show ? 'text' : 'password'}
                  value={password}
                  onChange={e => setPassword(e.target.value)}
                  required
                />
                <button
                  type="button"
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-gray-400 hover:text-primary-500 transition-colors"
                  onClick={() => setShow(s => !s)}
                  tabIndex={-1}
                >
                  {show ? <EyeOff className="w-5 h-5" /> : <Eye className="w-5 h-5" />}
                </button>
              </div>
            </div>
            <button
              type="submit"
              disabled={loading}
              className="btn-primary w-full h-12 mt-4 text-[15px]"
            >
              {loading
                ? <span className="w-5 h-5 rounded-full border-2 border-white border-t-transparent animate-spin" />
                : 'Đăng nhập'}
            </button>
          </form>
          <p className="mt-6 text-center text-sm font-medium text-gray-600">
            Chưa có tài khoản?{' '}
            <Link href="/register" className="text-primary-500 font-black hover:underline">
              Đăng ký ngay
            </Link>
          </p>
        </div>
      </div>
    </div>
  )
}
