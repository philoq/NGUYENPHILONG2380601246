import type { ApprovedPlaceProof } from '@/lib/locationCatalog'

export default function ApprovedSourceNote({ proofs, saved = false }: { proofs?: ApprovedPlaceProof[] | null; saved?: boolean }) {
  if (!proofs?.length) return null
  const sources = proofs.filter((p, i) => proofs.findIndex(other => other.sourceUrl === p.sourceUrl) === i)
  return <span className="block text-xs text-text-secondary">
    {saved ? 'Nguồn bổ sung đã dùng lúc lưu' : 'Đang dùng trường Photon đã duyệt'} · {proofs.some(p => p.field.includes('latitude')) ? 'tọa độ đại diện, chưa xác minh cổng vào' : 'địa chỉ có nguồn'}.
    {sources.map(p => <span key={p.sourceUrl} className="block">
      <a href={p.sourceUrl} target="_blank" rel="noopener noreferrer" className="underline">Nguồn địa điểm</a> · <a href={p.licenseUrl} target="_blank" rel="noopener noreferrer" className="underline">{p.attribution}</a>
    </span>)}
    {saved && <span className="block">Bằng chứng tại thời điểm lưu; không xác nhận nguồn còn hiệu lực hiện tại.</span>}
  </span>
}
