type Evidence = { assertionId: string; predicate: string; sourceUrl: string; policyVersion: string; modelAllowed: boolean }
export type KnowledgeSelection = { version: string; status: string; selectionMethod: string; retrievedAt: string; candidateHash: string;
  candidateCount: number; selectedCatalogIds: number[]; notes: string[];
  candidates: { catalogId: number; entityId?: string | null; name: string; cluster: string; hasCoordinates: boolean;
    identityRisk: boolean; operationRisk?: boolean; candidateRank?: number | null; modelRank?: number | null; decision?: string | null; decisionReason?: string | null;
    schedulerSteps?: { dayNumber: number; stage: string; code: string; reason: string }[] | null;
    modelEligible: boolean; reasons: string[]; evidence: Evidence[] }[] }

export default function KnowledgeSelectionPanel({ selection, saved = false, outdated = false }: {
  selection?: KnowledgeSelection | null; saved?: boolean; outdated?: boolean
}) {
  if (!selection) return null
  const chosen=selection.candidates.filter(c=>selection.selectedCatalogIds.includes(c.catalogId))
  const unchosen=selection.candidates.filter(c=>!selection.selectedCatalogIds.includes(c.catalogId))
  const clusters: Record<string,string>={center:'Trung tâm',south:'Phía nam',east:'Phía đông',north:'Phía bắc',west:'Phía tây',outlying:'Ngoài cụm hỗ trợ',unknown:'Chưa xác định'}
  const row=(c:KnowledgeSelection['candidates'][number])=><li key={c.catalogId} className="space-y-1">
    <strong>{c.name}</strong>
    <p className="text-xs text-text-secondary">Danh mục #{c.catalogId} · {clusters[c.cluster] || c.cluster}{c.candidateRank ? ' · Vị trí trong tập xếp hạng: #'+c.candidateRank : ''}</p>
    <p>{c.decisionReason || (selection.selectedCatalogIds.includes(c.catalogId) ? 'Đang có trong phương án này; bản cũ chưa ghi lý do chọn cụ thể.' : 'Không được chọn; bản này chưa ghi lý do loại cụ thể.')}</p>
    <p className="text-xs text-text-secondary">{c.modelRank != null ? 'Thứ hạng Ollama đã trả: #'+c.modelRank : c.modelEligible ? 'Đủ điều kiện gửi Ollama; chưa có thứ hạng mô hình được ghi trong bản này.' : 'Không đủ điều kiện gửi Ollama trong bản này.'}</p>
    {!!c.schedulerSteps?.length && <details className="text-xs text-text-secondary"><summary className="cursor-pointer">Các bước xét điểm đã ghi</summary>
      <ol className="list-decimal pl-5 mt-1 space-y-1">{c.schedulerSteps.map((step,index)=><li key={index}>Ngày {step.dayNumber} · {({filter:'Sàng lọc',selection:'Xếp lịch',capacity:'Số điểm trong ngày',estimate:'Kiểm tra di chuyển',verification:'Kiểm tra KG'} as Record<string,string>)[step.stage] || step.stage}: {step.reason}</li>)}</ol>
    </details>}
    <details className="text-xs text-text-secondary"><summary className="cursor-pointer">Căn cứ xếp hạng và bằng chứng</summary>
      <ul className="list-disc pl-5">{c.reasons.map((r,i)=><li key={i}>{r}</li>)}</ul>
      {c.evidence.map((e,i)=><p key={i}>{e.sourceUrl.startsWith('https://') ? <a href={e.sourceUrl} target="_blank" rel="noopener noreferrer" className="underline">Nguồn tham khảo</a> : 'Nguồn chưa có liên kết phù hợp'} · {e.predicate} · {e.policyVersion}</p>)}
    </details>
  </li>
  return <details className="rounded-[8px] border border-border bg-surface p-4 text-sm">
    <summary className="cursor-pointer font-semibold">Lý do chọn và bỏ địa điểm</summary>
    <p className="text-text-secondary mt-2">{saved ? 'Bản giải thích tại thời điểm lưu, không bảo đảm dữ liệu nguồn còn hiện hành.' :
      selection.selectionMethod === 'openrouter_bounded_rerank' ? 'OpenRouter hỗ trợ xếp hạng các địa điểm đã duyệt.' :
      selection.selectionMethod === 'ollama_bounded_rerank' ? 'Ollama hỗ trợ xếp hạng trong tập địa điểm cho phép; giờ và chi phí do bộ tính kiểm tra.' :
      'Xếp hạng theo quy tắc từ danh mục và bằng chứng KG đọc được; chưa sử dụng kết quả xếp hạng Ollama.'}</p>
    <p className="text-xs text-text-secondary mt-1">Đã xét {selection.candidateCount} ứng viên; hiển thị {selection.candidates.length} mục trong bản giải thích. Có bằng chứng danh tính không có nghĩa giờ mở cửa, giá hoặc tuyến đã được xác minh.</p>
    {outdated && <p role="status" className="mt-2">Lịch đã thay đổi; bản giải thích cũ chỉ dùng để tham khảo.</p>}
    {saved && <p className="text-xs text-text-secondary mt-2">Lúc lưu chỉ kiểm tra lại dữ liệu và lịch hiện tại. Xem lịch sử lúc tạo để đối chiếu xếp hạng Ollama ban đầu.</p>}
    <h4 className="font-semibold mt-3">Có trong lịch ({chosen.length})</h4>
    <ul className="space-y-3 mt-2">{chosen.map(row)}</ul>
    <details className="mt-3"><summary className="cursor-pointer font-semibold">Không được chọn / giữ lại ({unchosen.length})</summary>
      <ul className="space-y-3 mt-3">{unchosen.map(row)}</ul>
    </details>
    {!!selection.notes.length && <details className="mt-3"><summary className="cursor-pointer">Ghi chú phạm vi</summary><ul className="list-disc pl-5 text-xs text-text-secondary mt-3">{selection.notes.map((n,i)=><li key={i}>{n}</li>)}</ul></details>}
  </details>
}
