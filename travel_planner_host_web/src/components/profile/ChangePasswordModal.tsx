'use client'
import { useState } from 'react'
import { X, Eye, EyeOff, Lock, Shield } from 'lucide-react'
import toast from 'react-hot-toast'
import { userApi } from '@/lib/api'
import { passwordStrength } from '@/lib/utils'

interface Props { open: boolean; onClose: () => void }

export default function ChangePasswordModal({ open, onClose }: Props) {
  const [old, setOld]       = useState('')
  const [next, setNext]     = useState('')
  const [conf, setConf]     = useState('')
  const [show, setShow]     = useState({ old: false, next: false, conf: false })
  const [loading, setLoad]  = useState(false)

  const strength = passwordStrength(next)
  const barColors = ['bg-border', 'bg-red-500', 'bg-amber-500', 'bg-lime-500', 'bg-emerald-500']

  function reset() { setOld(''); setNext(''); setConf('') }

  async function submit() {
    if (!old)            { toast.error('Nhập mật khẩu hiện tại'); return }
    if (next.length < 8 || next.length > 128) { toast.error('Mật khẩu mới phải có từ 8 đến 128 ký tự'); return }
    if (next !== conf)   { toast.error('Mật khẩu không khớp'); return }
    if (next === old)    { toast.error('Mật khẩu mới phải khác mật khẩu cũ'); return }

    setLoad(true)
    try {
      await userApi.changePassword(old, next)
      toast.success('Đổi mật khẩu thành công!')
      reset(); onClose()
    } catch (e: any) {
      toast.error(e.message ?? 'Đổi mật khẩu thất bại')
    } finally { setLoad(false) }
  }

  function tog(k: keyof typeof show) { setShow(s => ({ ...s, [k]: !s[k] })) }

  if (!open) return null

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40"
      onClick={e => { if (e.target === e.currentTarget) onClose() }}>
      <div className="w-full max-w-sm bg-surface text-text-primary border border-border rounded-modal shadow-2xl overflow-hidden">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-4">
          <div className="flex items-center gap-2">
            <div className="w-8 h-8 rounded-lg bg-primary-50 flex items-center justify-center">
              <Lock className="w-4 h-4 text-primary-600" />
            </div>
            <h2 className="text-[15px] font-black">Đổi mật khẩu</h2>
          </div>
          <button onClick={onClose} className="p-1.5 rounded-lg hover:bg-bg">
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="p-5 space-y-4">
          {/* Old password */}
          <div>
            <label className="block text-sm font-semibold text-text-secondary mb-1.5">Mật khẩu hiện tại</label>
            <div className="relative">
              <input
                className="w-full px-3 py-2.5 pr-10 rounded-lg bg-bg text-text-primary placeholder:text-text-secondary border border-border text-sm font-medium focus:outline-none focus:ring-2 focus:ring-primary-500/40"
                type={show.old ? 'text' : 'password'}
                placeholder="••••••••"
                value={old}
                onChange={e => setOld(e.target.value)}
                autoFocus
              />
              <button type="button" tabIndex={-1} onClick={() => tog('old')}
                className="absolute right-3 top-1/2 -translate-y-1/2 text-text-secondary hover:text-text-primary">
                {show.old ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
              </button>
            </div>
          </div>

          {/* New password */}
          <div>
            <label className="block text-sm font-semibold text-text-secondary mb-1.5">Mật khẩu mới</label>
            <div className="relative">
              <input
                className="w-full px-3 py-2.5 pr-10 rounded-lg bg-bg text-text-primary placeholder:text-text-secondary border border-border text-sm font-medium focus:outline-none focus:ring-2 focus:ring-primary-500/40"
                type={show.next ? 'text' : 'password'}
                placeholder="Từ 8 đến 128 ký tự"
                value={next}
                onChange={e => setNext(e.target.value)}
              />
              <button type="button" tabIndex={-1} onClick={() => tog('next')}
                className="absolute right-3 top-1/2 -translate-y-1/2 text-text-secondary hover:text-text-primary">
                {show.next ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
              </button>
            </div>
            {/* Strength */}
            {next && (
              <div className="mt-2">
                <div className="flex gap-1 mb-1">
                  {[1,2,3,4].map(i => (
                    <div key={i}
                      className={`h-1 flex-1 rounded-full transition-colors ${i <= strength.score ? barColors[strength.score] : 'bg-border'}`}
                    />
                  ))}
                </div>
                <div className="flex items-center justify-between">
                  <span className={`text-xs font-bold ${strength.color}`}>{strength.label}</span>
                  <div className="flex gap-2 text-xs text-text-secondary">
                    {[
                      { label: '8+', met: next.length >= 8 },
                      { label: 'A-Z', met: /[A-Z]/.test(next) },
                      { label: '0-9', met: /[0-9]/.test(next) },
                      { label: '!@#', met: /[^a-zA-Z0-9]/.test(next) },
                    ].map(h => (
                      <span key={h.label} className={h.met ? 'text-success font-bold' : ''}>{h.label}</span>
                    ))}
                  </div>
                </div>
              </div>
            )}
          </div>

          {/* Confirm */}
          <div>
            <label className="block text-sm font-semibold text-text-secondary mb-1.5">Xác nhận mật khẩu mới</label>
            <div className="relative">
              <input
                className="w-full px-3 py-2.5 pr-10 rounded-lg bg-bg text-text-primary placeholder:text-text-secondary border border-border text-sm font-medium focus:outline-none focus:ring-2 focus:ring-primary-500/40"
                type={show.conf ? 'text' : 'password'}
                placeholder="Nhập lại mật khẩu mới"
                value={conf}
                onChange={e => setConf(e.target.value)}
                onKeyDown={e => e.key === 'Enter' && submit()}
              />
              <button type="button" tabIndex={-1} onClick={() => tog('conf')}
                className="absolute right-3 top-1/2 -translate-y-1/2 text-text-secondary hover:text-text-primary">
                {show.conf ? <EyeOff className="w-4 h-4" /> : <Eye className="w-4 h-4" />}
              </button>
            </div>
            {conf && conf !== next && (
              <p className="text-xs text-danger font-semibold mt-1">Mật khẩu không khớp</p>
            )}
          </div>

          {/* Tip */}
          <div className="flex items-start gap-2 bg-primary-50 rounded-lg p-3">
            <Shield className="w-4 h-4 text-primary-600 shrink-0 mt-0.5" />
            <p className="text-xs text-primary-700 leading-relaxed">
              Không chia sẻ mật khẩu với bất kỳ ai. Sau khi đổi, hãy đăng nhập lại.
            </p>
          </div>

          <div className="flex gap-2 pt-1">
            <button onClick={() => { reset(); onClose() }}
              className="flex-1 h-11 rounded-xl text-sm font-bold hover:bg-bg">
              Huỷ
            </button>
            <button onClick={submit} disabled={loading}
              className="flex-1 h-11 rounded-xl bg-primary-600 text-white dark:text-stone-900 text-sm font-bold hover:bg-primary-700 disabled:opacity-40 flex items-center justify-center">
              {loading
                ? <span className="w-4 h-4 rounded-full border-2 border-current border-t-transparent animate-spin" />
                : 'Đổi mật khẩu'}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
