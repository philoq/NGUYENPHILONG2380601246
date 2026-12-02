// Hide diagnostics that provide no decision for the traveller; retain actual cautions.
export function travellerNotes(notes?: string | null): string {
  return (notes || '').split(/\r?\n/).filter(line =>
    !/^\s*Kiểm tra KG khi lưu:\s*Chưa áp dụng kiểm tra KG cho loại hoạt động này\.?\s*$/.test(line)
  ).join('\n').trim().replace(/—\s*([^,\r\n]+),\s*\1(?=,|\.|$)/gi, '— $1')
}

// Display only: remove a repeated address suffix, preserving the original catalog values.
export function planningPlaceLabel(name: string, address: string): string {
  name = name.trim(); address = address.trim()
  if (!address) return name
  const lower = name.toLocaleLowerCase('vi')
  if (lower === address.toLocaleLowerCase('vi') || lower.endsWith(' — ' + address.toLocaleLowerCase('vi'))) return name
  const suffix = ' — ' + address.split(',')[0].trim()
  if (lower.endsWith(suffix.toLocaleLowerCase('vi'))) name = name.slice(0, -suffix.length).trim()
  return [name, address].filter(Boolean).join(' · ')
}

// Complete sentences only; the full note remains available in details.
export function activitySummary(notes?: string | null): string {
  const first = travellerNotes(notes).split(/\r?\n/).find(line => line.trim() &&
    !/^\s*(Kiểm tra KG khi lưu:|Nguồn địa danh:|Giá áp dụng:|Chi phí hoạt động:|Gợi ý tùy chọn:)/i.test(line))
  return first?.trim().split(/(?<=[.!?])\s+/).slice(0, 2).join(' ') || ''
}

export function activityDescription({
  summary, notes, condition, checkHours,
}: {
  summary?: string | null
  notes?: string | null
  condition?: string | null
  checkHours?: boolean
}): string {
  const sentences = new Map<string, string>()
  const actionable = /(?:^|\s)(?:nên|hãy|cần|mang|chuẩn bị|kiểm tra|xác nhận|đặt trước|liên hệ|tránh|tuân thủ|lưu ý)(?=\s|[,.!?]|$)|không (?:nên|được|tự)|chưa (?:xác định|xác minh)/i
  function append(text?: string | null, required = false) {
    for (const line of travellerNotes(text).split(/\r?\n/)) {
      if (/^\s*(Kiểm tra KG khi lưu:|Nguồn địa danh:|Giá áp dụng:|Chi phí hoạt động:|Gợi ý tùy chọn:)/i.test(line)) continue
      for (const part of line.trim().split(/(?<=[.!?])\s+|;\s+/)) {
        const sentence = part.trim()
        if (!sentence || (!required && !actionable.test(sentence))) continue
        const key = sentence.normalize('NFC').toLocaleLowerCase('vi').replace(/[.!?]+$/, '').replace(/\s+/g, ' ')
        if (!sentences.has(key)) sentences.set(key, /[.!?]$/.test(sentence) ? sentence : sentence + '.')
      }
    }
  }
  append(condition, true)
  append(summary)
  append(notes)
  const mentionsHoursCheck = Array.from(sentences.keys()).some(sentence =>
    /giờ (mở cửa|hoạt động|đón khách)/.test(sentence) && /kiểm tra|xác nhận|chưa|đối chiếu/.test(sentence))
  if (checkHours && !mentionsHoursCheck) append('Bạn nên xác nhận giờ mở cửa trước khi đi.')
  return Array.from(sentences.values()).slice(0, 2).join(' ')
}

export function calendarActivityNotes(notes?: string | null): string {
  return travellerNotes(notes).replace(/Lưu ý nguồn tham khảo,/g, '\nLưu ý nguồn tham khảo,').split(/\r?\n/).map(line =>
    /^\s*Kiểm tra KG khi lưu: Giờ chưa rõ; quyền tham quan chưa rõ; hoạt động chưa rõ; giá chưa rõ; tuyến chưa rõ\./i.test(line) &&
      !/không phù hợp|tạm dừng|ngừng|mâu thuẫn|đóng cửa|không được|nguy hiểm|cấm/i.test(line)
      ? 'Giờ mở cửa và giá ngày đi: chưa xác định; điều kiện tham quan chưa được xác minh.' : line
  ).join('\n').trim()
}
