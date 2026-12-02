'use client'
import { useState } from 'react'
import axiosClient from '@/lib/axiosClient'
export default function PlaceProposal() {
  const [name, setName] = useState(''); const [address, setAddress] = useState(''); const [city, setCity] = useState('Đà Lạt'); const [kind, setKind] = useState('attraction'); const [source, setSource] = useState(''); const [busy, setBusy] = useState(false); const [message, setMessage] = useState('')
  async function submit(event: React.FormEvent) {
    event.preventDefault(); setBusy(true); setMessage('')
    try {
      await axiosClient.post('/location-catalog/proposals', { draft: { name, address, city, kind, area: '', aliases: [], sourceUrl: source, sourceReviewedOn: new Date().toLocaleDateString('en-CA'), verificationScope: 'name_only' } })
      setMessage('Đã gửi đề xuất để quản trị viên đối chiếu. Địa điểm chưa được công bố.'); setName(''); setAddress(''); setSource('')
    } catch (e) { setMessage((e as Error).message) } finally { setBusy(false) }
  }
  return <details className="card p-4"><summary className="cursor-pointer font-semibold">Đề xuất địa điểm còn thiếu</summary><form onSubmit={submit} className="space-y-3 mt-4">
    <p className="text-sm text-text-secondary">Bạn có thể gửi thông tin có nguồn tham khảo; việc duyệt được thực hiện trên Web Admin.</p>
    <label className="label block">Tên địa điểm<input required maxLength={255} className="input w-full mt-1" value={name} onChange={e => setName(e.target.value)} /></label>
    <label className="label block">Địa chỉ<input maxLength={500} className="input w-full mt-1" value={address} onChange={e => setAddress(e.target.value)} /></label>
    <label className="label block">Điểm đến<input required maxLength={100} className="input w-full mt-1" value={city} onChange={e => setCity(e.target.value)} /></label>
    <label className="label block">Loại địa điểm<select className="input w-full mt-1" value={kind} onChange={e => setKind(e.target.value)}><option value="attraction">Tham quan</option><option value="cafe">Cà phê</option><option value="restaurant">Ăn uống</option><option value="hotel">Lưu trú</option><option value="transport">Đón/trả khách</option></select></label>
    <label className="label block">Nguồn HTTPS<input required type="url" pattern="https://.*" maxLength={1000} className="input w-full mt-1" value={source} onChange={e => setSource(e.target.value)} /></label>
    <button className="btn-primary" disabled={busy}>{busy ? 'Đang gửi…' : 'Gửi đề xuất'}</button>{message && <p role="status" className="text-sm">{message}</p>}
  </form></details>
}
