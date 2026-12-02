type PriceReferences = {
  referenceHints?: { kind: string; status: string; text: string }[]
}

export function missingActivityPriceLabel(check?: PriceReferences | null): string {
  return check?.referenceHints?.some(h => h.kind === 'price' && h.status === 'reference_only' && h.text.trim())
    ? 'Có giá tham khảo · chưa tính được cho nhóm/ngày đi'
    : 'Chưa có dữ liệu giá'
}
