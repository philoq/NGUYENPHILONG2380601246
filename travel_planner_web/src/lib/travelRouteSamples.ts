// Search inputs for a manual demo, not verified routes or travel-time claims.
export const travelRouteSamples = [
  { id: 'cafe-waterfall', from: 'Cafe Tùng, Đà Lạt', to: 'Thác Datanla, Đà Lạt', minutes: 30, purpose: 'Kiểm tra chặng từ trung tâm tới điểm tham quan' },
  { id: 'tight-budget', from: 'Cafe Tùng, Đà Lạt', to: 'Thác Datanla, Đà Lạt', minutes: 5, purpose: 'Thử cảnh báo khi dành quá ít thời gian' },
  { id: 'return-trip', from: 'Thác Datanla, Đà Lạt', to: 'Cafe Tùng, Đà Lạt', minutes: 30, purpose: 'Kiểm tra chiều trở về' },
  { id: 'station-pagoda', from: 'Ga Đà Lạt', to: 'Chùa Linh Phước, Đà Lạt', minutes: 30, purpose: 'Thử một cặp địa điểm khác' },
] as const
