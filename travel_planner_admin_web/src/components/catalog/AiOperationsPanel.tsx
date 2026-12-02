'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
type Config = { provider: string; model: string | null; configured: boolean; timeoutSeconds: number }
export default function AiOperationsPanel() {
  const [config, setConfig] = useState<Config | null>(null); const [busy, setBusy] = useState(false); const [error, setError] = useState('')
  async function load() { setBusy(true); setError(''); try { setConfig(await axiosClient.get<Config>('/admin/ai/configuration')) } catch (e) { setError((e as Error).message) } finally { setBusy(false) } }
  return <div className="space-y-4"><p>Mô hình AI tạo lịch cho web người dùng thông qua API.</p><button className="btn-primary" disabled={busy} onClick={load}>{busy ? 'Đang đọc…' : 'Đọc cấu hình AI'}</button>{error && <p role="alert" className="text-danger">{error}</p>}{config && <dl className="card p-5 space-y-3"><div><dt className="text-text-secondary">Provider</dt><dd>{config.provider}</dd></div><div><dt className="text-text-secondary">Mô hình</dt><dd>{config.model || 'Chưa cấu hình'}</dd></div><div><dt className="text-text-secondary">Cấu hình kết nối</dt><dd>{config.configured ? 'Đã có cấu hình phía API' : 'Chưa cấu hình'}</dd></div><div><dt className="text-text-secondary">Thời gian chờ</dt><dd>{config.timeoutSeconds} giây</dd></div></dl>}<p className="text-sm text-text-secondary">Chưa kiểm tra kết nối thực tế. Cấu hình được quản lý trên máy chủ API.</p></div>
}

