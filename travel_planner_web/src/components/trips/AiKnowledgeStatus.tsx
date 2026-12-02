type Check = { identity: string; hours: string; admission: string; operation: string; price: string; route: string; transferMinutes?: number | null; messages?: string[]; sources?: string[]; referenceHints?: {kind:string;text:string;sourceUrl:string;checkedAt:string;status:string}[] }

export default function AiKnowledgeStatus({ check }: { check: Check }) {
  const fields = [['Giờ', check.hours], ['Quyền tham quan', check.admission], ['Tình trạng hoạt động', check.operation], ['Giá', check.price], ['Tuyến', check.route]]
  const passed = fields.filter(([, state]) => state === 'valid').length
  const failed = fields.some(([, state]) => state === 'invalid')
  const summary = failed ? 'Có kiểm tra không phù hợp' : passed === 0 ? check.referenceHints?.length ? 'Có thông tin tham khảo · chưa xác minh ngày đi' : 'Chưa đủ dữ liệu xác minh' : passed === fields.length && check.identity === 'valid' ? 'Các mục kiểm tra hiện tại đều đạt' : `Đã kiểm tra ${passed}/${fields.length} mục · còn thiếu dữ liệu`
  return <div className="mt-2 space-y-1 text-xs text-text-secondary">
    <p className={failed ? 'font-semibold text-danger' : ''}>{summary}</p>
    {check.referenceHints?.filter(h=>h.kind==='hours').slice(0,1).map(h=><p key={h.sourceUrl}>{h.text}</p>)}
    {check.referenceHints?.filter(h=>h.kind==='identity').slice(0,1).map(h=><p key={h.sourceUrl}>{h.text}</p>)}
    {check.referenceHints?.filter(h=>h.kind==='operation').slice(0,1).map(h=><p key={h.sourceUrl}>{h.text}</p>)}
    {check.transferMinutes != null && <p>Chặng nối: {check.transferMinutes} phút, gồm đi bộ và dự phòng.</p>}
    <details><summary className="cursor-pointer">Chi tiết kiểm tra và nguồn</summary>
      <dl className="mt-2 space-y-1">{fields.map(([label, state]) => <div key={label} className="flex flex-wrap gap-1"><dt>{label}:</dt><dd>{state === 'valid' ? 'đã kiểm tra' : state === 'invalid' ? 'không phù hợp' : 'chưa rõ'}</dd></div>)}</dl>
      {!!check.messages?.length && <ul className="list-disc pl-4 mt-2">{check.messages.map(message => <li key={message}>{message}</li>)}</ul>}
      {!!check.referenceHints?.length && <div className="mt-3 space-y-2"><p className="font-semibold">Thông tin nguồn đã đối chiếu, chưa phải xác nhận áp dụng ngày đi</p>{check.referenceHints.map((hint,index)=><div key={`${hint.sourceUrl}:${index}`}><p>{hint.text}</p><a className="underline" href={hint.sourceUrl} target="_blank" rel="noopener noreferrer">Nguồn · đối chiếu {new Date(hint.checkedAt).toLocaleDateString('vi-VN')}</a></div>)}</div>}
      {check.sources?.map((url, index) => <a className="underline block mt-1" href={url} key={url} target="_blank" rel="noopener noreferrer">Nguồn kiểm tra {index + 1}</a>)}
    </details>
  </div>
}
