type DestinationNotes = { notes?: string | null; location?: { name?: string | null }; locationName?: string | null }

const normalize = (text: string) => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').toLowerCase()

// Extract existing advice only: do not turn conditional rain advice into a forecast.
export function extractDayReminders(destinations: DestinationNotes[]): { text: string; locations: string[] }[] {
  const reminders = new Map<string, { text: string; locations: string[] }>()
  for (const destination of destinations) {
    if (!destination.notes) continue
    const cleanNotes = destination.notes.replace(/Lưu ý nguồn tham khảo,/g, '\nLưu ý nguồn tham khảo,').split(/[\r\n]+/).filter(line =>
      !/^\s*(Kiểm tra KG khi lưu:|Gợi ý tùy chọn:|Nguồn địa danh:)/i.test(line) &&
      !/Đây chỉ là gợi ý chưa xếp vào lịch/i.test(line)).join('\n')
    const sentences = cleanNotes.split(/(?<=[.!?])\s+|[\r\n]+/)
    for (const sentence of sentences) {
      const text = sentence.replace(/^\s*[-•*]\s*/, '').trim()
      const plain = normalize(text)
      // Allocation diagnostics belong to leg details, not actionable day advice.
      if (/^(gom them \d+ phut (?:lam tron\/)?dem chuyen tiep\b|phan bo du tru:|khoang nghi\/chuan bi\b|khoang du phong\b|chay xe uoc luong\b|khung da danh theo dau tren\b)/.test(plain)) continue
      if (/^(du phong|danh khoang nay|danh thoi gian nghi|thoi luong la du tru)/.test(plain)) continue
      const actionable = /\b(nen|can|hay|nho|luu y|chu y|tranh|mang|dem|chuan bi|kiem tra|dat truoc|dat ve|mua ve|dat cho|gio mo cua|gio dong cua|khong duoc|khong nen|can than)\b/.test(plain)
      const relevant = /\b(mua|nang|ao mua|du|o|kem chong nang|nuoc|giay|mu|non|ao khoac|thoi tiet|ve|dat cho|dat ban|gio|dong cua|mo cua|an toan|tron|tre em|giay to|tien mat|han che|cam|bao|lu|song|boi|thuoc|di ung|chong muoi|trang phuc)\b/.test(plain)
      const sourceCaution = plain.startsWith('luu y nguon tham khao,')
      if ((!sourceCaution && (!actionable || !relevant)) || text.length < 10) continue
      const key = plain.replace(/[^a-z0-9]+/g, ' ').trim()
      const location = destination.location?.name || destination.locationName
      const existing = reminders.get(key)
      if (existing) {
        if (location && !existing.locations.includes(location)) existing.locations.push(location)
      } else {
        reminders.set(key, { text, locations: location ? [location] : [] })
      }
    }
  }
  return Array.from(reminders.values())
}
