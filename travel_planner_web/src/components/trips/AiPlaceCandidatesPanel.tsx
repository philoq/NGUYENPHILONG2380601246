export type PlaceCandidate = {
  name: string; address: string; city: string; latitude: number | null; longitude: number | null
  provider: string; matchBasis: string; sourceUrl: string; catalogId: number | null; verificationScope: string; addressComparison: string
}
type Lookup = { status: string; items: PlaceCandidate[]; message: string; checkedAt: string }
type CurrentPlace = { locationName: string; address?: string; latitude?: number | null; longitude?: number | null }

function placeText(value?: string) {
  return (value ?? '').normalize('NFC').trim().replace(/\s+/g, ' ').toLocaleLowerCase('vi')
}

function sameCoordinate(a?: number | null, b?: number | null) {
  return a == null || b == null ? a == null && b == null : Math.abs(a - b) <= 0.0000001
}

export default function AiPlaceCandidatesPanel({ lookup, currentPlace, onPreview, disabled = false }: { lookup?: Lookup | null; currentPlace?: CurrentPlace; onPreview?: (candidate: PlaceCandidate) => void; disabled?: boolean }) {
  if (!lookup) return null
  const items = lookup.items.filter(item => !currentPlace ||
    placeText(item.name) !== placeText(currentPlace.locationName) ||
    placeText(item.address) !== placeText(currentPlace.address) ||
    !sameCoordinate(item.latitude, currentPlace.latitude) ||
    !sameCoordinate(item.longitude, currentPlace.longitude))
  if (!items.length) return null
  const hasPhoton = items.some(item => item.provider === 'photon')
  return <details className="mt-3 rounded-lg border border-border p-3 text-sm">
    <summary className="cursor-pointer font-semibold">
      Xem địa điểm đề xuất
    </summary>
    <p className="mt-2 text-text-secondary">{lookup.message}</p>
    <ul className="mt-3 space-y-3">
      {items.map(item => <li key={`${item.provider}:${item.catalogId ?? item.sourceUrl}`} className="border-t border-border pt-2">
        <p className="font-semibold">{item.name}</p>
        <p>{item.address || 'Nguồn chưa có địa chỉ cụ thể'}</p>
        <p className="text-xs text-text-secondary">{item.city} · {item.provider === 'catalog' ? 'Danh mục nội bộ' : 'Photon / OpenStreetMap'}</p>
        <p className="text-xs text-text-secondary">{item.addressComparison === 'same' ? 'Tên thành phố và chuỗi địa chỉ khớp đầu vào.'
          : item.addressComparison === 'different_text' ? 'Chuỗi địa chỉ khác gợi ý AI; cần đối chiếu số nhà, tên đường và chi nhánh.'
          : item.addressComparison === 'missing_source_address' ? 'Nguồn chưa đủ địa chỉ để so sánh.' : 'Gợi ý AI chưa đủ địa chỉ để so sánh.'}</p>
        <p className="text-xs text-text-secondary">{item.provider === 'catalog'
          ? item.verificationScope === 'name_address' ? 'Hồ sơ có phạm vi duyệt tên và địa chỉ; chưa xác nhận đây là cùng cơ sở với gợi ý AI.' : 'Hồ sơ mới đối chiếu tên; địa chỉ còn cần xác nhận.'
          : 'Ứng viên từ nguồn ngoài, chưa được duyệt vào danh mục.'}</p>
        <p className="text-xs text-text-secondary">{item.latitude != null && item.longitude != null
          ? 'Có tọa độ đại diện; chưa xác minh cổng vào hoặc đường tiếp cận.' : 'Chưa có đủ tọa độ đại diện.'}</p>
        {item.sourceUrl.startsWith('https://') && <a href={item.sourceUrl} target="_blank" rel="noopener noreferrer" className="text-primary underline">Mở nguồn đối chiếu</a>}
        {onPreview && <button type="button" disabled={disabled} onClick={() => onPreview(item)} className="btn-outline mt-2 block text-sm">Xem trước thay đổi</button>}
      </li>)}
    </ul>
    {hasPhoton && <p className="mt-3 text-xs text-text-secondary"><a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer" className="underline">© OpenStreetMap contributors · ODbL</a>. Photon là dữ liệu geocoder, không xác nhận giờ mở cửa, giá hoặc trạng thái ngày đi.</p>}
    <p className="mt-2 text-xs text-text-secondary">Tìm lúc {new Date(lookup.checkedAt).toLocaleString('vi-VN')}. Đây là ứng viên để đối chiếu, chưa thay tên, tọa độ hoặc lịch trình hiện tại.</p>
  </details>
}
