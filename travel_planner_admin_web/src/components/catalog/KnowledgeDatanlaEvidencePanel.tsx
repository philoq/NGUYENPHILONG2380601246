'use client'

import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'

const path = '/knowledge-graph/operating/datanla-evidence'
type Observation = { value: string; url: string; locator: string }
type Finding = { field: string; scope: string; status: string; missing: string[]; observations: Observation[] }
type Result = {
  enabled: boolean
  status: string
  checkedAt: string | null
  recordedAt: string | null
  error: string | null
  report: { catalogId: number; sources: { url: string; status: string }[]; findings: Finding[] } | null
}

const states: Record<string, string> = {
  not_run: 'Chưa có lượt tìm', queued: 'Đang chờ Worker', running: 'Đang đọc nguồn',
  completed: 'Đã thu thập đề xuất', partial: 'Đã đọc được một phần nguồn', failed: 'Lượt tìm gặp lỗi',
  disabled: 'Tác vụ đang tắt', cooldown: 'Vừa tìm gần đây, hãy xem kết quả hiện có'
}
const scopes: Record<string, string> = {
  site: 'Toàn khu Datanla', falls_1: 'Tham quan Thác 1',
  'xe-truot-thac-1-mot-chieu': 'Xe trượt Thác 1 một chiều',
  'xe-truot-thac-1-khu-hoi': 'Xe trượt Thác 1 khứ hồi',
  'xe-truot-thac-3-khu-hoi': 'Xe trượt Thác 3 khứ hồi', 'zipline-1500m': 'Zipline 1500 m',
}
const fields: Record<string, string> = {
  opening_hours: 'Giờ mở cửa', admission_window: 'Khung nhận khách',
  price_adult: 'Vé người lớn', price_child: 'Vé trẻ em', price_guest: 'Vé mỗi khách',
  walking_access: 'Đường đi bộ', entrance_reference: 'Cổng được nhắc đến', taxi_dropoff: 'Điểm trả khách taxi',
}
const missing: Record<string, string> = {
  effective_dates: 'ngày hiệu lực', weekly_schedule: 'ngày trong tuần và ngoại lệ', last_admission: 'giờ nhận khách cuối',
  participant_rules: 'điều kiện khách và hạng vé', tax_and_fees: 'thuế và phụ phí',
  coordinates: 'tọa độ', taxi_dropoff: 'xác nhận điểm trả khách taxi', access_conditions: 'điều kiện tiếp cận',
}
const sourceStates: Record<string, string> = {
  read: 'Đã đọc', structure_unrecognized: 'Chưa nhận diện được cấu trúc', robots_disallowed: 'Nguồn chặn thu thập',
  source_backoff: 'Đang chờ thử lại', source_http_error: 'Trang nguồn trả lỗi',
}

function displayValue(field: string, value: string) {
  return field.startsWith('price_') ? `${Number(value).toLocaleString('vi-VN')} đ` : value
}

export default function KnowledgeDatanlaEvidencePanel() {
  const [result, setResult] = useState<Result | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const active = result?.status === 'queued' || result?.status === 'running'

  async function load() {
    setResult(await axiosClient.get<Result>(path))
  }

  useEffect(() => {
    if (!active) return
    const timer = setTimeout(() => void load().catch(() => setMessage('Chưa đọc được trạng thái Worker. Bấm “Xem kết quả” để thử lại.')), 3000)
    return () => clearTimeout(timer)
  }, [active, result])

  async function act(queue: boolean) {
    setBusy(true)
    setMessage('')
    try {
      if (queue) {
        const response = await axiosClient.post<{ status: string }>(path)
        if (response.status === 'cooldown') setMessage(states.cooldown)
      }
      await load()
    } catch {
      setMessage('Chưa thực hiện được thao tác. Kiểm tra kết nối API và cấu hình Worker.')
    } finally {
      setBusy(false)
    }
  }

  return <section className="card p-4 sm:p-6 space-y-3" aria-labelledby="datanla-evidence">
    <h2 className="text-lg font-semibold" id="datanla-evidence">Đối chiếu nguồn Datanla</h2>
    <p className="text-sm text-text-secondary">Thác Datanla #7 · Worker đọc ba trang Dalattourist theo yêu cầu. Các mục bên dưới chờ đối chiếu trước khi dùng trong lịch.</p>
    <div className="flex flex-wrap gap-2">
      <button type="button" className="btn-primary" disabled={busy || active || result?.enabled === false}
        onClick={() => void act(true)}>Tìm bằng chứng Datanla</button>
      <button type="button" className="btn-secondary" disabled={busy} onClick={() => void act(false)}>Xem kết quả</button>
    </div>
    {message && <p role="alert" className="text-sm">{message}</p>}
    {result && <p role="status" className="text-sm">
      {states[result.status] || result.status}
      {result.checkedAt && ` · Lượt đọc có dữ liệu gần nhất ${new Date(/Z$|[+-]\d{2}:\d{2}$/.test(result.checkedAt) ? result.checkedAt : result.checkedAt + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}`}
    </p>}
    {result?.report && <>
      <ul className="list-disc pl-5 text-sm">{result.report.sources.map(source => <li key={source.url}>
        <a className="underline" href={source.url} target="_blank" rel="noreferrer">{new URL(source.url).pathname}</a>
        {' · '}{sourceStates[source.status] || source.status}
      </li>)}</ul>
      <div className="overflow-x-auto">
        <table className="w-full text-left text-sm">
          <thead><tr className="border-b border-border">
            <th scope="col" className="p-2">Thông tin</th><th scope="col" className="p-2">Bằng chứng</th><th scope="col" className="p-2">Cần đối chiếu</th>
          </tr></thead>
          <tbody>{result.report.findings.map(finding => <tr key={finding.scope + ':' + finding.field} className="border-b border-border align-top">
            <th scope="row" className="p-2 font-semibold">{fields[finding.field] || finding.field}
              <span className="block font-normal text-text-secondary">{scopes[finding.scope] || finding.scope}</span></th>
            <td className="p-2">
              {finding.status === 'conflict' && <p className="font-semibold">Nguồn cùng phạm vi ghi khác nhau</p>}
              {finding.observations.length === 0 && 'Chưa xác định'}
              {finding.observations.map(item => <p key={item.url + item.locator + item.value}>
                {displayValue(finding.field, item.value)}{' · '}
                <a href={item.url} target="_blank" rel="noreferrer" className="underline" title={item.locator}>Nguồn</a>
              </p>)}
            </td>
            <td className="p-2">{finding.missing.map(key => missing[key] || key).join(', ')}</td>
          </tr>)}</tbody>
        </table>
      </div>
      <p className="text-sm text-text-secondary">Sau khi đối chiếu nguồn, dùng các mục Giờ tham quan, Giá và ngân sách hoặc Lối vào và tuyến trong hồ sơ này.</p>
    </>}
  </section>
}
