'use client'
import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'
export const supplementFieldNames: Record<string,string> = { 'photon.name': 'Tên nhận dạng', 'photon.housenumber': 'Số nhà', 'photon.street': 'Tên đường', 'photon.latitude': 'Vĩ độ đại diện', 'photon.longitude': 'Kinh độ đại diện' }
type Data = { catalogSequence: number; fields: { field: string; value: string | null; readable: boolean; decisionId: string; actorId: number; sourceUrl: string | null; attribution: string | null; licenseUrl: string | null }[] }
export default function CatalogSupplementFields({ catalogId, refresh = 0 }: { catalogId: number; refresh?: number }) {
  const [data, setData] = useState<Data | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  useEffect(() => { setData(null); setError('') }, [catalogId, refresh])
  async function load() {
    setBusy(true); setError('')
    try { setData(await axiosClient.get<Data>(`/location-catalog/entries/${catalogId}/supplemental-fields`)) }
    catch { setData(null); setError('Chưa đọc được các trường bổ sung được duyệt.') }
    finally { setBusy(false) }
  }
  return <div className="text-sm space-y-2"><button type="button" className="btn-secondary" disabled={busy} onClick={load}>Xem trường bổ sung đã chấp nhận</button>
    {error && <p role="alert" className="text-danger">{error}</p>}{data && <div className="space-y-2"><p>Lớp bổ sung có nguồn · phiên bản {data.catalogSequence}. Giữ nguyên giá trị gốc. Trường đủ điều kiện được dùng trong tìm kiếm và ước lượng theo khoảng cách khi chính sách sử dụng đang bật; không đưa nội dung nguồn vào Ollama.</p>
      {data.fields.length === 0 && <p>Chưa có trường bổ sung được chấp nhận.</p>}
      {data.fields.map(f => <div key={f.field} className="border border-border rounded-lg p-2"><p>{supplementFieldNames[f.field] || f.field}: {f.readable ? f.value : 'Tạm ẩn do nguồn hết hạn/mất quyền hoặc danh mục đã đổi'}</p>
        {f.readable && f.sourceUrl && <a className="underline" href={f.sourceUrl} target="_blank" rel="noopener noreferrer">Đối tượng OSM nguồn</a>}{f.readable && f.licenseUrl && <a className="block underline" href={f.licenseUrl} target="_blank" rel="noopener noreferrer">{f.attribution}</a>}
        <p className="text-xs text-text-secondary break-all">Quyết định {f.decisionId} · người duyệt #{f.actorId}</p>
      </div>)}
    </div>}
  </div>
}
