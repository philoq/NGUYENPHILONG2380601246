'use client'
import { useState, FormEvent } from 'react'
import Link from 'next/link'
import { useRouter } from 'next/navigation'
import toast from 'react-hot-toast'
import { Eye, EyeOff, ArrowLeft } from 'lucide-react'
import Image from 'next/image'
import { authApi } from '@/lib/api'
import { passwordStrength } from '@/lib/utils'

export default function RegisterPage() {
  const router = useRouter()
  const [form, setForm] = useState({ username: '', email: '', password: '', confirm: '' })
  const [show, setShow] = useState({ pass: false, confirm: false })
  const [loading, setLoading] = useState(false)
  const set = (k: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) =>
    setForm(f => ({ ...f, [k]: e.target.value }))

  const strength = passwordStrength(form.password)

  async function handleSubmit(e: FormEvent) {
    e.preventDefault()
    if (form.username.trim().length < 3) { toast.error('Tên tài khoản tối thiểu 3 ký tự'); return }
    if (!form.email.includes('@')) { toast.error('Email không hợp lệ'); return }
    if (form.password.length < 8 || form.password.length > 128) { toast.error('Mật khẩu phải có từ 8 đến 128 ký tự'); return }
    if (form.password !== form.confirm) { toast.error('Mật khẩu không khớp'); return }

    setLoading(true)
    try {
      await authApi.register(form.username.trim(), form.email.trim(), form.password, true)
      toast.success('Đăng ký thành công! Hãy đăng nhập.')
      router.push('/login')
    } catch (err: any) {
      toast.error(err.message ?? 'Đăng ký thất bại')
    } finally {
      setLoading(false)
    }
  }

  const strengthColors = ['bg-border', 'bg-danger', 'bg-warning', 'bg-lime-500', 'bg-success']

  return (
    <div className="min-h-screen flex items-center justify-center bg-gradient-to-br from-teal-100 to-teal-200 relative overflow-hidden">
      {/* Clean Geometric Background (Anti-Slop) */}
      <div className="absolute -top-32 -right-32 w-96 h-96 bg-white/60 rounded-full pointer-events-none" />
      <div className="absolute -bottom-24 -left-24 w-72 h-72 bg-white/60 rounded-full pointer-events-none" />

      <div className="w-full max-w-sm px-4 py-8 z-10">
        <button
          onClick={() => router.back()}
          className="flex items-center gap-2 text-teal-900 hover:text-teal-950 text-sm font-bold mb-6 transition-colors"
        >
          <ArrowLeft className="w-4 h-4" /> Quay lại
        </button>

        <div className="mb-6">
          <Image
            src="/logo.png" alt="TravelPlanner Logo" width={56} height={56}
            className="inline-block mb-4 hover:scale-105 transition-transform duration-300"
            style={{ filter: 'drop-shadow(0px 1px 0px white) drop-shadow(0px -1px 0px white) drop-shadow(1px 0px 0px white) drop-shadow(-1px 0px 0px white) drop-shadow(1px 1px 0px white) drop-shadow(-1px -1px 0px white) drop-shadow(1px -1px 0px white) drop-shadow(-1px 1px 0px white)' }}
            priority
          />
          <h1 className="text-3xl font-black text-teal-950 tracking-tight">Tạo tài khoản</h1>
          <p className="text-teal-900 text-sm mt-1 font-bold tracking-wider">For host users!</p>
        </div>

        <div className="bg-white rounded-2xl border border-teal-400 p-7 shadow-2xl shadow-primary-900/20">
          <form onSubmit={handleSubmit} className="space-y-4">
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Tên tài khoản</label>
              <input className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none" placeholder="Tối thiểu 3 ký tự"
                value={form.username} onChange={set('username')} required autoFocus />
            </div>
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Email</label>
              <input className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none" type="email" placeholder="example@email.com"
                value={form.email} onChange={set('email')} required />
            </div>
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Mật khẩu</label>
              <div className="relative">
                <input className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none pr-10" placeholder="Từ 8 đến 128 ký tự"
                  type={show.pass ? 'text' : 'password'}
                  value={form.password} onChange={set('password')} required />
                <button type="button" tabIndex={-1}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-gray-400 hover:text-primary-500 transition-colors"
                  onClick={() => setShow(s => ({ ...s, pass: !s.pass }))}>
                  {show.pass ? <EyeOff className="w-5 h-5" /> : <Eye className="w-5 h-5" />}
                </button>
              </div>
              {/* Strength bar */}
              {form.password && (
                <div className="mt-2">
                  <div className="flex gap-1 mb-1">
                    {[1, 2, 3, 4].map(i => (
                      <div key={i} className={`h-1 flex-1 rounded-full transition-colors ${i <= strength.score ? strengthColors[strength.score] : 'bg-gray-200'}`} />
                    ))}
                  </div>
                  <span className={`text-xs font-bold ${strength.color}`}>{strength.label}</span>
                </div>
              )}
            </div>
            <div>
              <label className="block text-sm font-bold text-gray-700 mb-2">Xác nhận mật khẩu</label>
              <div className="relative">
                <input className="w-full px-4 py-3 rounded-lg bg-gray-50 border border-teal-400 text-gray-900 text-sm font-medium placeholder:text-gray-400 focus:outline-none pr-10" placeholder="Nhập lại mật khẩu"
                  type={show.confirm ? 'text' : 'password'}
                  value={form.confirm} onChange={set('confirm')} required />
                <button type="button" tabIndex={-1}
                  className="absolute right-3 top-1/2 -translate-y-1/2 text-gray-400 hover:text-primary-500 transition-colors"
                  onClick={() => setShow(s => ({ ...s, confirm: !s.confirm }))}>
                  {show.confirm ? <EyeOff className="w-5 h-5" /> : <Eye className="w-5 h-5" />}
                </button>
              </div>
              {form.confirm && form.confirm !== form.password && (
                <p className="text-xs text-danger mt-1 font-semibold">Mật khẩu không khớp</p>
              )}
            </div>

            {/* Role selection removed - automatically host */}

            <button type="submit" disabled={loading} className="btn-primary w-full h-12 mt-4 text-[15px]">
              {loading
                ? <span className="w-5 h-5 rounded-full border-2 border-white border-t-transparent animate-spin" />
                : 'Tạo tài khoản'}
            </button>
          </form>
          <p className="mt-5 text-center text-sm font-medium text-gray-600">
            Đã có tài khoản?{' '}
            <Link href="/login" className="text-primary-500 font-black hover:underline">Đăng nhập</Link>
          </p>
        </div>
      </div>
    </div>
  )
}
