'use client'
import { useState, FormEvent, useRef, useEffect } from 'react'
import { useRouter, useParams } from 'next/navigation'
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

export default function EditPropertyPage() {
  const router = useRouter()
  const params = useParams()
  const propertyId = params.id as string

  const fileInputRef = useRef<HTMLInputElement>(null)
  const [loading, setLoading] = useState(false)
  const [fetching, setFetching] = useState(true)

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
  
  // Existing Images from DB
  const [existingImages, setExistingImages] = useState<any[]>([])
  const [deletedImageIds, setDeletedImageIds] = useState<number[]>([])

  // New Images to upload
  const [images, setImages] = useState<File[]>([])
  const [imagePreviews, setImagePreviews] = useState<string[]>([])

  useEffect(() => {
    const fetchProperty = async () => {
      try {
        const properties = await propertyApi.getHostProperties()
        const property = properties.find((p: any) => p.propertyId.toString() === propertyId)
        if (property) {
          setForm({
            name: property.name || '',
            description: property.description || '',
            address: property.address || '',
            pricePerNight: property.pricePerNight?.toString() || '',
            latitude: property.latitude?.toString() || '',
            longitude: property.longitude?.toString() || '',
            propertyType: property.propertyType || 'Căn hộ',
            maxGuests: property.maxGuests || 2,
            bedrooms: property.bedrooms || 1,
            beds: property.beds || 1,
            totalRooms: property.totalRooms || 1,
            bathrooms: property.bathrooms || 1,
            area: property.area?.toString() || '',
            checkInTime: property.checkInTime || '14:00',
            checkOutTime: property.checkOutTime || '12:00',
            depositPercentage: property.depositPercentage || 0,
            isFreeCancellation: property.isFreeCancellation !== undefined ? property.isFreeCancellation : true,
          })
          if (property.amenities) {
            setSelectedAmenities(property.amenities.split(','))
          }
          if (property.propertyImages) {
            setExistingImages(property.propertyImages)
          }
        } else {
          toast.error('Không tìm thấy thông tin phòng')
          router.push('/properties')
        }
      } catch (err: any) {
        toast.error('Lỗi khi tải thông tin: ' + err.message)
      } finally {
        setFetching(false)
      }
    }
    fetchProperty()
  }, [propertyId, router])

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

  const removeNewImage = (index: number) => {
    setImages(prev => prev.filter((_, i) => i !== index))
    setImagePreviews(prev => prev.filter((_, i) => i !== index))
  }

  const removeExistingImage = (imageId: number) => {
    setDeletedImageIds(prev => [...prev, imageId])
    setExistingImages(prev => prev.filter(img => img.imageId !== imageId))
  }

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault()
    if (!form.name || !form.pricePerNight || !form.propertyType) {
      toast.error('Vui lòng điền đủ thông tin bắt buộc')
      return
    }

    setLoading(true)
    try {
      const formData = new FormData()
      formData.append('Name', form.name)
      formData.append('Description', form.description)
      formData.append('PricePerNight', form.pricePerNight)
      formData.append('PropertyType', form.propertyType)
      formData.append('MaxGuests', form.maxGuests.toString())
      formData.append('Bedrooms', form.bedrooms.toString())
      formData.append('Beds', form.beds.toString())
      formData.append('TotalRooms', form.totalRooms.toString())
      formData.append('Bathrooms', form.bathrooms.toString())
      
      if (form.checkInTime) formData.append('CheckInTime', form.checkInTime)
      if (form.checkOutTime) formData.append('CheckOutTime', form.checkOutTime)
      if (form.latitude) formData.append('Latitude', form.latitude)
      if (form.longitude) formData.append('Longitude', form.longitude)
      formData.append('DepositPercentage', form.depositPercentage.toString())
      formData.append('IsFreeCancellation', form.isFreeCancellation.toString())
      if (selectedAmenities.length > 0) {
        formData.append('Amenities', selectedAmenities.join(','))
      }

      deletedImageIds.forEach(id => {
        formData.append('DeletedImageIds', id.toString())
      })

      images.forEach(image => {
        formData.append('NewImages', image)
      })
      
      await propertyApi.updateProperty(propertyId, formData)
      toast.success('Cập nhật phòng thành công!')
      router.push('/properties')
    } catch (err: any) {
      toast.error(err.message || 'Cập nhật thất bại')
    } finally {
      setLoading(false)
    }
  }

  if (fetching) {
    return <div className="p-8 text-center"><span className="animate-spin inline-block w-6 h-6 rounded-full" /></div>
  }

  return (
    <div className="p-4 sm:p-6 lg:p-8 max-w-4xl mx-auto space-y-6">
      <div className="flex items-center justify-between gap-4 bg-surface/80 p-4 rounded-2xl sticky top-4 z-10 shadow-sm">
        <div className="flex items-center gap-4">
          <button onClick={() => router.back()} className="p-2 hover:bg-surface rounded-full transition-colors text-text-secondary hover:text-text-primary">
            <ArrowLeft className="w-5 h-5" />
          </button>
          <div>
            <h1 className="text-xl font-black text-text-primary">Sửa thông tin phòng</h1>
            <p className="text-text-secondary text-xs">Cập nhật thông tin chi tiết</p>
          </div>
        </div>
        <button onClick={handleSubmit} disabled={loading} className="btn-primary flex items-center gap-2 px-6">
          {loading ? (
            <span className="w-4 h-4 rounded-full animate-spin" />
          ) : (
            <><Save className="w-4 h-4" /> Lưu thông tin</>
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
              <label className="label text-text-tertiary">Địa chỉ cụ thể (Không được phép sửa)</label>
              <div className="relative opacity-60 pointer-events-none">
                <MapPin className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-text-tertiary" />
                <input name="address" value={form.address} readOnly className="input pl-10" />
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
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-4">
            
            <div className="rounded-xl p-4 flex flex-col items-center gap-3">
              <span className="text-sm font-medium text-text-secondary">Khách tối đa</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('maxGuests', -1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Minus className="w-4 h-4" /></button>
                <span className="text-lg font-bold w-4 text-center">{form.maxGuests}</span>
                <button type="button" onClick={() => handleCounter('maxGuests', 1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Plus className="w-4 h-4" /></button>
              </div>
            </div>

            <div className="rounded-xl p-4 flex flex-col items-center gap-3">
              <span className="text-sm font-medium text-text-secondary">Phòng ngủ</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('bedrooms', -1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Minus className="w-4 h-4" /></button>
                <span className="text-lg font-bold w-4 text-center">{form.bedrooms}</span>
                <button type="button" onClick={() => handleCounter('bedrooms', 1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Plus className="w-4 h-4" /></button>
              </div>
            </div>

            <div className="rounded-xl p-4 flex flex-col items-center gap-3">
              <span className="text-sm font-medium text-text-secondary">Giường</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('beds', -1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Minus className="w-4 h-4" /></button>
                <span className="text-lg font-bold w-4 text-center">{form.beds}</span>
                <button type="button" onClick={() => handleCounter('beds', 1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Plus className="w-4 h-4" /></button>
              </div>
            </div>

            <div className="rounded-xl p-4 flex flex-col items-center gap-3">
              <span className="text-sm font-medium text-text-secondary">Phòng tắm</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('bathrooms', -1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Minus className="w-4 h-4" /></button>
                <span className="text-lg font-bold w-4 text-center">{form.bathrooms}</span>
                <button type="button" onClick={() => handleCounter('bathrooms', 1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Plus className="w-4 h-4" /></button>
              </div>
            </div>

            <div className="rounded-xl p-4 flex flex-col items-center gap-3">
              <span className="text-sm font-medium text-text-secondary">Số lượng phòng</span>
              <div className="flex items-center gap-4">
                <button type="button" onClick={() => handleCounter('totalRooms', -1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Minus className="w-4 h-4" /></button>
                <span className="text-lg font-bold w-4 text-center">{form.totalRooms}</span>
                <button type="button" onClick={() => handleCounter('totalRooms', 1)} className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-bg transition-colors"><Plus className="w-4 h-4" /></button>
              </div>
            </div>

          </div>

          <div className="w-full max-w-[200px] mt-4">
            <label className="label text-text-tertiary">Diện tích (m²) (Cố định)</label>
            <input name="area" type="number" value={form.area} readOnly className="input opacity-60 pointer-events-none" />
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
              <p className="text-sm text-text-secondary mb-3 flex items-center gap-1"><Map className="w-4 h-4"/> Tuỳ chọn cập nhật vị trí chính xác trên bản đồ</p>
              <div className="w-full">
                <label className="label">Link Google Maps (Dán link mới để cập nhật)</label>
                <input 
                  type="text" 
                  value={googleMapsLink} 
                  onChange={handleGoogleMapsLinkChange} 
                  placeholder="Dán link Google Maps (VD: https://www.google.com/maps/place/.../@10.762622,106.660172,...)" 
                  className="input" 
                />
                {(form.latitude && form.longitude) ? (
                  <p className="text-sm mt-2 text-green-600 font-medium">
                    ✓ Toạ độ hiện tại: {form.latitude}, {form.longitude}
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
          <p className="text-sm text-text-secondary mb-4">Quản lý hình ảnh chỗ ở của bạn. Có thể xóa bớt ảnh cũ và tải thêm ảnh mới.</p>
          
          <input 
            type="file" 
            ref={fileInputRef} 
            onChange={handleImageChange} 
            multiple 
            accept="image/*" 
            className="hidden" 
          />
          
          <div className="grid grid-cols-2 sm:grid-cols-3 md:grid-cols-4 lg:grid-cols-5 gap-4">
            
            {/* CÁC ẢNH ĐÃ CÓ TỪ TRƯỚC */}
            {existingImages.map((img) => (
              <div key={img.imageId} className="relative aspect-square rounded-xl overflow-hidden group">
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img src={img.imageUrl.startsWith('http') ? img.imageUrl : `${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}${img.imageUrl}`} alt="Existing property" className="w-full h-full object-cover" />
                <button 
                  type="button" 
                  onClick={() => removeExistingImage(img.imageId)}
                  className="absolute top-2 right-2 p-1.5 bg-black/60 text-white rounded-full opacity-0 group-hover:opacity-100 transition-opacity hover:bg-danger"
                  title="Xóa ảnh này"
                >
                  <X className="w-4 h-4" />
                </button>
                <div className="absolute bottom-0 left-0 w-full p-1 bg-black/50 text-white text-[10px] text-center">Ảnh cũ</div>
              </div>
            ))}

            {/* CÁC ẢNH MỚI THÊM VÀO */}
            {imagePreviews.map((preview, index) => (
              <div key={index} className="relative aspect-square rounded-xl overflow-hidden group">
                {/* eslint-disable-next-line @next/next/no-img-element */}
                <img src={preview} alt="Preview" className="w-full h-full object-cover" />
                <button 
                  type="button" 
                  onClick={() => removeNewImage(index)}
                  className="absolute top-2 right-2 p-1.5 bg-black/60 text-white rounded-full opacity-0 group-hover:opacity-100 transition-opacity hover:bg-danger"
                >
                  <X className="w-4 h-4" />
                </button>
                <div className="absolute bottom-0 left-0 w-full p-1 bg-primary-600 text-white text-[10px] text-center">Ảnh mới</div>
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
        </div>
      </form>
    </div>
  )
}
