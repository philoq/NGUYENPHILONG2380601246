import provinces from './provinces.json'

const provinceAliases: [string, string][] = [
  ['Đà Lạt', 'Lâm Đồng'], ['Bảo Lộc', 'Lâm Đồng'],
  ['Nha Trang', 'Khánh Hòa'], ['Cam Ranh', 'Khánh Hòa'],
  ['Hội An', 'Đà Nẵng'], ['Sài Gòn', 'Hồ Chí Minh'], ['TPHCM', 'Hồ Chí Minh'],
  ['Thừa Thiên Huế', 'Huế'], ['Hạ Long', 'Quảng Ninh'],
]

function normalize(value: string) {
  return value.toLowerCase().normalize('NFD').replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/g, 'd').replace(/[^a-z0-9]+/g, ' ').trim()
}

const names = [...Object.values(provinces).map(name => [name, name] as const), ...provinceAliases]
  .map(([name, province]) => [normalize(name), province] as const)

export function getProvinceName(code?: string | null) {
  return code && Object.prototype.hasOwnProperty.call(provinces, code)
    ? provinces[code as keyof typeof provinces]
    : undefined
}

export function getBookingProvinceMismatch(provinceCode?: string | null, address?: string) {
  const trip = getProvinceName(provinceCode)
  const addressParts = address?.split(/[,;\n]/).map(part =>
    normalize(part).replace(/^(tinh|thanh pho|tp) /, ''),
  ) ?? []
  const provinces = new Set(names.filter(([name]) => addressParts.includes(name)).map(([, province]) => province))
  const property = provinces.size === 1 ? Array.from(provinces)[0] : undefined
  return trip && property && trip !== property ? { trip, property } : undefined
}
