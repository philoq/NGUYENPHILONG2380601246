'use client'
import { useState, FormEvent, useRef } from 'react'
import { useRouter } from 'next/navigation'
import Link from 'next/link'
import { ArrowLeft, Building2, MapPin, DollarSign, Save, Image as ImageIcon, Users, BedDouble, Bath, Plus, Minus, X, Check, Home, Key, Map } from 'lucide-react'
import { propertyApi } from '@/lib/api'
import toast from 'react-hot-toast'

const AMENITIES_LIST = [
  { id: 'wifi', label: 'Wi-Fi miễn phí' },
  { id: 'ac', label: 'Điều hòa nhiệt độ' },
  { id: 'kitchen', label: 'Bếp nấu ăn' },
  { id: 'parking', label: 'Chỗ đỗ xe' },
  { id: 'tv', label: 'TV / Smart TV' },
  { id: 'washer', label: 'Máy giặt' },
  { id: 'pool', label: 'Hồ bơi' },
  { id: 'gym', label: 'Phòng gym' },
  { id: 'pet', label: 'Cho phép thú cưng' },
]

export default function CreatePropertyPage() {
  const router = useRouter()
  const fileInputRef = useRef<HTMLInputElement>(null)
  const [loading, setLoading] = useState(false)

  // Form State
  const [form, setForm] = useState({
    name: '',
    description: '',
    address: '',
    pricePerNight: '',
    latitude: '',
    longitude: '',
    propertyType: 'Căn hộ',
    maxGuests: 2,
    bedrooms: 1,
    beds: 1,
    totalRooms: 1,
    bathrooms: 1,
    area: '',
    checkInTime: '14:00',
    checkOutTime: '12:00',
    depositPercentage: 0,
    isFreeCancellation: true,
  })

  const [selectedAmenities, setSelectedAmenities] = useState<string[]>([])
  const [googleMapsLink, setGoogleMapsLink] = useState('')
  const [images, setImages] = useState<File[]>([])
  const [imagePreviews, setImagePreviews] = useState<string[]>([])

  const handleChange = (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) => {
    const { name, value } = e.target
    setForm(prev => ({ ...prev, [name]: value }))
  }

  const handleGoogleMapsLinkChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const link = e.target.value
    setGoogleMapsLink(link)
    
    const regexList = [
      /@(-?\d+\.\d+),(-?\d+\.\d+)/,
      /q=(-?\d+\.\d+),(-?\d+\.\d+)/,
      /ll=(-?\d+\.\d+),(-?\d+\.\d+)/
    ];

    for (const regex of regexList) {
      const match = link.match(regex);
      if (match) {
        setForm(prev => ({
          ...prev,
          latitude: match[1],
          longitude: match[2]
        }))
        toast.success('Đã xác định toạ độ thành công!')
        break;
      }
    }
  }

  const handleCounter = (field: keyof typeof form, increment: number) => {
    setForm(prev => {
      const current = Number(prev[field]) || 0
      const newValue = Math.max(1, current + increment)
      return { ...prev, [field]: newValue }
    })
  }

  const toggleAmenity = (id: string) => {
    setSelectedAmenities(prev => 
      prev.includes(id) ? prev.filter(a => a !== id) : [...prev, id]
    )
  }

  const handleImageChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (e.target.files) {
      const filesArray = Array.from(e.target.files)
      setImages(prev => [...prev, ...filesArray])
      
      const newPreviews = filesArray.map(file => URL.createObjectURL(file))
      setImagePreviews(prev => [...prev, ...newPreviews])
    }
  }

  const removeImage = (index: number) => {
    setImages(prev => prev.filter((_, i) => i !== index))
    setImagePreviews(prev => prev.filter((_, i) => i !== index))
  }

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault()
    if (!form.name || !form.address || !form.pricePerNight || !form.propertyType) {
      toast.error('Vui lòng điền đủ thông tin bắt buộc (Tên, Địa chỉ, Giá, Loại)')
      return
    }

    setLoading(true)
    try {
      const formData = new FormData()
      formData.append('Name', form.name)
      formData.append('Description', form.description)
      formData.append('Address', form.address)
      formData.append('PricePerNight', form.pricePerNight)
      formData.append('PropertyType', form.propertyType)
      formData.append('MaxGuests', form.maxGuests.toString())
      formData.append('Bedrooms', form.bedrooms.toString())
      formData.append('Beds', form.beds.toString())
      formData.append('TotalRooms', form.totalRooms.toString())
      formData.append('Bathrooms', form.bathrooms.toString())
      
      if (form.area) formData.append('Area', form.area)
      if (form.checkInTime) formData.append('CheckInTime', form.checkInTime)
      if (form.checkOutTime) formData.append('CheckOutTime', form.checkOutTime)
      if (form.latitude) formData.append('Latitude', form.latitude)
      if (form.longitude) formData.append('Longitude', form.longitude)
      formData.append('DepositPercentage', form.depositPercentage.toString())
      formData.append('IsFreeCancellation', form.isFreeCancellation.toString())
      if (selectedAmenities.length > 0) {
        formData.append('Amenities', selectedAmenities.join(','))
      }

      images.forEach(image => {
        formData.append('Images', image)
      })
      
      await propertyApi.createProperty(formData)
      toast.success('Đăng cho thuê thành công!')
      router.push('/properties')
    } catch (err: any) {
      toast.error(err.message || 'Đăng cho thuê thất bại')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="p-4 sm:p-6 lg:p-8 max-w-4xl mx-auto space-y-6">
      <div className="flex items-center justify-between gap-4 bg-surface/80 p-4 rounded-2xl sticky top-4 z-10 shadow-sm">
        <div className="flex items-center gap-4">
          <button onClick={() => router.back()} className="p-2 hover:bg-surface rounded-full transition-colors text-text-secondary hover:text-text-primary">
            <ArrowLeft className="w-5 h-5" />
          </button>
          <div>
            <h1 className="text-xl font-black text-text-primary">Đăng phòng/nhà mới</h1>
            <p className="text-text-secondary text-xs">Cung cấp thông tin chi tiết để thu hút khách.</p>
          </div>
        </div>
        <button onClick={handleSubmit} disabled={loading} className="btn-primary flex items-center gap-2 px-6">
          {loading ? (
            <span className="w-4 h-4 rounded-full animate-spin" />
          ) : (
            <><Save className="w-4 h-4" /> Lưu & Đăng bài</>
          )}
        </button>
      </div>

      <form onSubmit={handleSubmit} className="space-y-6">
        
        {/* SECTION 1: CƠ BẢN */}
        <div className="bg-surface rounded-2xl p-6 shadow-sm space-y-5">
          <h2 className="text-lg font-bold text-primary-600 flex items-center gap-2 mb-4 pb-2">
            <Home className="w-5 h-5" /> Thông tin cơ bản
          </h2>
          
          <div className="grid grid-cols-1 md:grid-cols-2 gap-5">
            <div className="md:col-span-2">
              <label className="label">Tiêu đề bài đăng <span className="text-danger">*</span></label>
              <input name="name" value={form.name} onChange={handleChange} placeholder="Ví dụ: Căn hộ Studio Quận 1 View Thành phố..." className="input" required />
            </div>

            <div>
              <label className="label">Loại chỗ ở <span className="text-danger">*</span></label>
              <select name="propertyType" value={form.propertyType} onChange={handleChange} className="input" required>
                <option value="Căn hộ">Căn hộ</option>
                <option value="Khách sạn">Khách sạn</option>
                <option value="Phòng trọ">Phòng trọ</option>
                <option value="Homestay">Homestay</option>
                <option value="Biệt thự">Biệt thự</option>
                <option value="Nhà nguyên căn">Nhà nguyên căn</option>
                <option value="Khác">Khác</option>
              </select>
            </div>

            <div>
              <label className="label">Giá mỗi đêm (VNĐ) <span className="text-danger">*</span></label>
              <div className="relative">
                <DollarSign className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-text-tertiary" />
                <input name="pricePerNight" type="number" min="0" value={form.pricePerNight} onChange={handleChange} placeholder="Ví dụ: 500000" className="input pl-10" required />
              </div>
            </div>

            <div className="md:col-span-2">
              <label className="label">Địa chỉ cụ thể <span className="text-danger">*</span></label>
              <div className="relative">
                <MapPin className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-text-tertiary" />
                <input name="address" value={form.address} onChange={handleChange} placeholder="Số nhà, đường, phường, quận..." className="input pl-10" required />
              </div>
            </div>

            <div className="md:col-span-2">
              <label className="label">Mô tả chi tiết</label>
              <textarea name="description" value={form.description} onChange={handleChange} placeholder="Mô tả không gian, phong cách thiết kế, tiện ích xung quanh..." className="input min-h-[120px] py-3" />
            </div>
          </div>
        </div>

        {/* SECTION 2: KHÔNG GIAN & SỨC CHỨA */}
        <div className="bg-surface rounded-2xl p-6 shadow-sm space-y-5">
          <h2 className="text-lg font-bold text-primary-600 flex items-center gap-2 mb-4 pb-2">
            <Users className="w-5 h-5" /> Sức chứa & Không gian
          </h2>
          
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-6">
            <div className="flex flex-col items-center p-4 bg-bg rounded-xl">
              <Users className="w-6 h-6 text-text-secondary mb-2" />
              <span className="text-sm font-medium mb-3">Số khách tối đa</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('maxGuests', -1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Minus className="w-4 h-4" /></button>
                <span className="font-bold w-4 text-center">{form.maxGuests}</span>
                <button type="button" onClick={() => handleCounter('maxGuests', 1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Plus className="w-4 h-4" /></button>
              </div>
            </div>
            <div className="flex flex-col items-center p-4 bg-bg rounded-xl">
              <Building2 className="w-6 h-6 text-text-secondary mb-2" />
              <span className="text-sm font-medium mb-3">Số phòng ngủ</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('bedrooms', -1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Minus className="w-4 h-4" /></button>
                <span className="font-bold w-4 text-center">{form.bedrooms}</span>
                <button type="button" onClick={() => handleCounter('bedrooms', 1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Plus className="w-4 h-4" /></button>
              </div>
            </div>
            <div className="flex flex-col items-center p-4 bg-bg rounded-xl">
              <BedDouble className="w-6 h-6 text-text-secondary mb-2" />
              <span className="text-sm font-medium mb-3">Số giường</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('beds', -1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Minus className="w-4 h-4" /></button>
                <span className="font-bold w-4 text-center">{form.beds}</span>
                <button type="button" onClick={() => handleCounter('beds', 1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Plus className="w-4 h-4" /></button>
              </div>
            </div>
            <div className="flex flex-col items-center p-4 bg-bg rounded-xl">
              <Bath className="w-6 h-6 text-text-secondary mb-2" />
              <span className="text-sm font-medium mb-3">Phòng tắm</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('bathrooms', -1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Minus className="w-4 h-4" /></button>
                <span className="font-bold w-4 text-center">{form.bathrooms}</span>
                <button type="button" onClick={() => handleCounter('bathrooms', 1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Plus className="w-4 h-4" /></button>
              </div>
            </div>
            <div className="flex flex-col items-center p-4 bg-bg rounded-xl">
              <Building2 className="w-6 h-6 text-text-secondary mb-2" />
              <span className="text-sm font-medium mb-3">Số lượng phòng</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('totalRooms', -1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Minus className="w-4 h-4" /></button>
                <span className="font-bold w-4 text-center">{form.totalRooms}</span>
                <button type="button" onClick={() => handleCounter('totalRooms', 1)} className="p-1 bg-surface rounded-full shadow-sm hover:bg-border/50 text-text-primary"><Plus className="w-4 h-4" /></button>
              </div>
            </div>
          </div>
          
          <div className="w-full md:w-1/2 mt-4">
             <label className="label">Diện tích (m²)</label>
             <input name="area" type="number" min="0" value={form.area} onChange={handleChange} placeholder="Ví dụ: 45" className="input" />
          </div>
        </div>

        {/* SECTION 3: TIỆN ÍCH */}
        <div className="bg-surface rounded-2xl p-6 shadow-sm space-y-5">
          <h2 className="text-lg font-bold text-primary-600 flex items-center gap-2 mb-4 pb-2">
            <Check className="w-5 h-5" /> Tiện ích cung cấp
          </h2>
          <div className="grid grid-cols-2 md:grid-cols-3 gap-4">
            {AMENITIES_LIST.map(amenity => (
              <div key={amenity.id} onClick={() => toggleAmenity(amenity.id)} className={`flex items-center gap-3 p-3 rounded-xl cursor-pointer transition-colors ${selectedAmenities.includes(amenity.id) ? ' bg-primary-50 dark:bg-primary-900/30' : ' hover:bg-bg'}`}>
                <div className={`w-5 h-5 rounded flex items-center justify-center ${selectedAmenities.includes(amenity.id) ? 'bg-primary-600 ' : ''}`}>
                  {selectedAmenities.includes(amenity.id) && <Check className="w-3 h-3 text-white" />}
                </div>
                <span className={`text-sm font-medium ${selectedAmenities.includes(amenity.id) ? 'text-primary-700 dark:text-primary-400' : 'text-text-primary'}`}>{amenity.label}</span>
              </div>
            ))}
          </div>
        </div>

        {/* SECTION 4: QUY ĐỊNH & TOẠ ĐỘ */}
        <div className="bg-surface rounded-2xl p-6 shadow-sm space-y-5">
          <h2 className="text-lg font-bold text-primary-600 flex items-center gap-2 mb-4 pb-2">
            <Key className="w-5 h-5" /> Quy định & Vị trí Bản đồ
          </h2>
          <div className="grid grid-cols-1 md:grid-cols-2 gap-5">
            <div>
              <label className="label">Giờ nhận phòng (Check-in)</label>
              <input name="checkInTime" type="time" value={form.checkInTime} onChange={handleChange} className="input" />
            </div>
            <div>
              <label className="label">Giờ trả phòng (Check-out)</label>
              <input name="checkOutTime" type="time" value={form.checkOutTime} onChange={handleChange} className="input" />
            </div>
            <div>
              <label className="label">Phần trăm tiền cọc (%)</label>
              <input name="depositPercentage" type="number" min="0" max="100" value={form.depositPercentage} onChange={handleChange} className="input" />
            </div>
            <div>
              <label className="label">Chính sách hủy cọc</label>
              <select name="isFreeCancellation" value={form.isFreeCancellation.toString()} onChange={(e) => setForm(prev => ({ ...prev, isFreeCancellation: e.target.value === 'true' }))} className="input">
                <option value="true">Miễn phí hủy</option>
                <option value="false">Không hoàn tiền</option>
              </select>
            </div>
            <div className="md:col-span-2 pt-4">
              <p className="text-sm text-text-secondary mb-3 flex items-center gap-1"><Map className="w-4 h-4"/> Tuỳ chọn ghim vị trí chính xác trên bản đồ</p>
              <div className="w-full">
                <label className="label">Link Google Maps</label>
                <input 
                  type="text" 
                  value={googleMapsLink} 
                  onChange={handleGoogleMapsLinkChange} 
                  placeholder="Dán link Google Maps (VD: https://www.google.com/maps/place/.../@10.762622,106.660172,...)" 
                  className="input" 
                />
                {(form.latitude && form.longitude) ? (
                  <p className="text-sm mt-2 text-green-600 font-medium">
                    ✓ Đã xác định toạ độ: {form.latitude}, {form.longitude}
                  </p>
                ) : null}
              </div>
            </div>
          </div>
        </div>

        {/* SECTION 5: HÌNH ẢNH */}
        <div className="bg-surface rounded-2xl p-6 shadow-sm space-y-5">
          <h2 className="text-lg font-bold text-primary-600 flex items-center gap-2 mb-4 pb-2">
            <ImageIcon className="w-5 h-5" /> Hình ảnh chỗ ở
          </h2>
          <p className="text-sm text-text-secondary mb-4">Tải lên ít nhất 1 hình ảnh mặt tiền, phòng ngủ, phòng tắm để khách hàng dễ hình dung.</p>
          
          <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 gap-4">
            {imagePreviews.map((preview, idx) => (
              <div key={idx} className="relative aspect-square rounded-xl overflow-hidden group">
                <img src={preview} alt={`Preview ${idx}`} className="w-full h-full object-cover" />
                <button type="button" onClick={() => removeImage(idx)} className="absolute top-2 right-2 p-1 bg-black/50 text-white rounded-full opacity-0 group-hover:opacity-100 transition-opacity hover:bg-danger">
                  <X className="w-4 h-4" />
                </button>
              </div>
            ))}
            
            <button 
              type="button" 
              onClick={() => fileInputRef.current?.click()}
              className="aspect-square rounded-xl bg-primary-50 dark:bg-primary-900/10 hover:bg-primary-200/50 flex flex-col items-center justify-center gap-2 text-primary-600 dark:text-primary-400 transition-colors"
            >
              <Plus className="w-8 h-8" />
              <span className="text-sm font-bold">Thêm ảnh</span>
            </button>
          </div>
          
          <input 
            type="file" 
            ref={fileInputRef} 
            onChange={handleImageChange} 
            accept="image/*" 
            multiple 
            className="hidden" 
          />
        </div>

      </form>
    </div>
  )
}
