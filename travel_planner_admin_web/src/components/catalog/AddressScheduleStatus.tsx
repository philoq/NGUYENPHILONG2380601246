'use client'
import { useEffect, useState } from 'react'
import axiosClient from '@/lib/axiosClient'

type Status = { options: { enabled: boolean; intervalMinutes: number; batchSize: number; applyEligibleFills: boolean; error: string | null }; discoveryEnabled: boolean;
  runtime?: string; heartbeatRecent?: boolean; heartbeat?: { lastHeartbeatAt: string; outcome: string } | null;
  monitor?: { status: string; nextRetryAt: string | null; attempt: number | null; databaseAvailable: boolean;
    lastFailure: { code: string; exitCode: number; at: string } | null };
  state: { lastTickAt: string; lastSuccessAt: string | null; nextDueAt: string; outcome: string; lastBlockCode: string | null; cursor: string | null } | null }
const outcomes: Record<string, string> = { running: 'Đang xử lý hoặc chờ phục hồi sau gián đoạn', completed: 'Hoàn tất lượt xử lý', completed_with_holds: 'Hoàn tất, có trường giữ lại để đối chiếu', failed: 'Lượt xử lý lỗi, chờ thử lại', authority_unavailable: 'Tài khoản chạy lịch chưa có quyền', configuration_changed: 'Cấu hình đổi, chờ kiểm tra lại' }
const workerStates: Record<string, string> = {
  active: 'Đang hoạt động', starting: 'Đang khởi động', retry_wait: 'Đang chờ thử lại',
  exhausted: 'Đã hết lượt thử', stopped: 'Đã dừng', degraded: 'Vòng xử lý báo lỗi',
  unknown: 'Chưa xác định được trạng thái',
}
function time(value: string) { return new Date(/(?:Z|[+-]\d{2}:\d{2})$/i.test(value) ? value : value + 'Z').toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) }
export default function AddressScheduleStatus({ disabled = false }: { disabled?: boolean }) {
  const [status, setStatus] = useState<Status | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [refresh, setRefresh] = useState(0)
  useEffect(() => {
    if (!refresh || disabled) return
    const controller = new AbortController()
    let timer: ReturnType<typeof setTimeout>
    async function load(manual: boolean) {
      if (manual) setBusy(true)
      try {
        const result = await axiosClient.get<Status>('/knowledge-graph/quality/address-discovery/schedule', { signal: controller.signal })
        if (!controller.signal.aborted) { setStatus(result); setError('') }
      } catch {
        if (!controller.signal.aborted) { setStatus(null); setError('Chưa đọc được lịch chạy. Kiểm tra API và quyền quản lý.') }
      } finally {
        if (!controller.signal.aborted) {
          setBusy(false)
          timer = setTimeout(() => void load(false), 5000)
        }
      }
    }
    void load(true)
    return () => { controller.abort(); clearTimeout(timer) }
  }, [disabled, refresh])
  return <div className="border border-border rounded-lg p-3 space-y-2">
    <h4 className="font-semibold">Lịch bổ sung dữ liệu</h4>
    <button type="button" className="btn-secondary" disabled={disabled || busy} onClick={() => setRefresh(value => value + 1)}>{busy ? 'Đang kiểm tra…' : 'Kiểm tra lịch chạy'}</button>
    {error && <p role="status">{error}</p>}
    {status && <>
      {status.monitor && <>
        <p role="status"><strong>Worker</strong> · {workerStates[status.monitor.status] || workerStates.unknown}
          {status.monitor.status === 'retry_wait' && status.monitor.nextRetryAt && ` · thử lại lần ${(status.monitor.attempt ?? 0) + 1}/3 lúc ${time(status.monitor.nextRetryAt)}`}.</p>
        {!status.monitor.databaseAvailable && <p>API chưa đọc được SQL. Kiểm tra kết nối cơ sở dữ liệu.</p>}
        {status.monitor.lastFailure && <p className="text-text-secondary">Lỗi tiến trình gần nhất lúc {time(status.monitor.lastFailure.at)} · {status.monitor.lastFailure.code === 'launch_failed' ? 'Không thể mở tiến trình' : 'Worker thoát lỗi'} (mã {status.monitor.lastFailure.exitCode}). {status.monitor.status !== 'active' && 'Xem worker.stderr.log và launcher.log trong thư mục runtime của Worker.'}</p>}
      </>}
      {status.heartbeat && <p className="text-text-secondary">Heartbeat lịch địa chỉ gần nhất lúc {time(status.heartbeat.lastHeartbeatAt)}{!status.heartbeatRecent && ' · đã quá 2 phút'}.</p>}
      <p>{status.options.enabled && status.discoveryEnabled && !status.options.error ? 'Cấu hình cho phép chạy nền' : 'Lịch chạy đang tắt hoặc cấu hình chưa hợp lệ'} · mỗi {status.options.intervalMinutes} phút · tối đa {status.options.batchSize} hồ sơ tìm nguồn/lượt.</p>
      <p className="text-text-secondary">{status.options.applyEligibleFills ? 'Cho phép tự bổ sung tối đa 10 hồ sơ đủ bằng chứng theo quy tắc hiện có.' : 'Chỉ thu thập bằng chứng, chưa tự bổ sung.'} Không đổi tên, tọa độ, chi nhánh hoặc tự công bố địa điểm.</p>
      {status.state ? <>
        <p>{outcomes[status.state.outcome] || 'Chờ kiểm tra trạng thái'} · kiểm tra lúc {time(status.state.lastTickAt)}.</p>
        {status.state.lastSuccessAt && <p>Lượt hoàn tất gần nhất: {time(status.state.lastSuccessAt)}.</p>}
        {status.options.enabled && !status.options.error && status.discoveryEnabled && <p>Dự kiến kiểm tra tiếp: {time(status.state.nextDueAt)}. Có thể hoãn khi Worker dừng hoặc nguồn lỗi.</p>}
        {status.state.cursor && <p>Lượt hoàn tất gần nhất · tìm nguồn / tự bổ sung / bỏ qua: {status.state.cursor.split('/').join(' / ')} hồ sơ.</p>}
        {status.state.lastBlockCode && <p>Lỗi lịch gần nhất · {status.state.lastBlockCode}. Kiểm tra log Worker và cấu hình nguồn.</p>}
      </> : <p>Chưa ghi nhận lượt chạy nền.</p>}
    </>}
    <p className="text-text-secondary">Bật/tắt tại KnowledgeGraph:AddressDiscovery:Schedule:Enabled trong cấu hình API. Trạng thái cấu hình không xác nhận worker đang chạy hoặc dữ liệu nguồn đã chính xác.</p>
  </div>
}
