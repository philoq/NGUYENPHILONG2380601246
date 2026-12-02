import provinces from '@/lib/provinces.json'

export default function ProvinceSelect({ id, value, onChange, disabled }: {
  id: string; value: string; onChange: (code: string) => void; disabled?: boolean
}) {
  return (
    <div>
      <label htmlFor={id} className="label">Tỉnh/thành phố</label>
      <select id={id} className="input w-full" value={value} disabled={disabled} required
        onChange={event => onChange(event.target.value)}>
        <option value="" disabled>Chọn tỉnh/thành phố</option>
        {Object.entries(provinces).map(([code, name]) => <option key={code} value={code}>{name}</option>)}
      </select>
    </div>
  )
}
