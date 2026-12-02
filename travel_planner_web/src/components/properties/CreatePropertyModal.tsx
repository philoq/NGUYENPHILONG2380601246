import React, { useState } from 'react'
import { X, Building2, MapPin, DollarSign, List, Loader2 } from 'lucide-react'
import toast from 'react-hot-toast'
import { getToken } from '@/lib/api'

interface Props {
  open: boolean
  onClose: () => void
  onSuccess: () => void
}

export default function CreatePropertyModal({ open, onClose, onSuccess }: Props) {
  const [formData, setFormData] = useState({
    name: '',
    description: '',
    address: '',
    pricePerNight: '',
    totalRooms: 1,
    amenities: '',
    latitude: 21.0285, // Default Hanoi
    longitude: 105.8542
  })
  const [isLoading, setIsLoading] = useState(false)

  if (!open) return null

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault()
    
    if (!formData.name || !formData.address || !formData.pricePerNight) {
      toast.error('Vui lòng điền đủ các trường bắt buộc (Tên, Địa chỉ, Giá)')
      return
    }

    setIsLoading(true)
    try {
      const token = getToken()
      const res = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/properties`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        },
        body: JSON.stringify({
          name: formData.name,
          description: formData.description,
          address: formData.address,
          pricePerNight: parseFloat(formData.pricePerNight),
          totalRooms: formData.totalRooms,
          amenities: formData.amenities,
          latitude: formData.latitude,
          longitude: formData.longitude
        })
      })

      if (!res.ok) {
        if (res.status === 403) {
          throw new Error('Bạn không có quyền Host để đăng bài.')
        }
        throw new Error('Đăng phòng thất bại.')
      }

      toast.success('Đăng khách sạn thành công!')
      onSuccess()
      onClose()
      setFormData({
        name: '', description: '', address: '', pricePerNight: '', totalRooms: 1, amenities: '', latitude: 21.0285, longitude: 105.8542
      })
    } catch (error: any) {
      toast.error(error.message || 'Có lỗi xảy ra')
    } finally {
      setIsLoading(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-4">
      <div className="absolute inset-0 bg-black/50" onClick={onClose}></div>
      <div className="relative bg-surface w-full max-w-lg rounded-modal shadow-2xl p-6 animate-in fade-in zoom-in-95 duration-200 overflow-hidden flex flex-col max-h-[90vh]">
        <div className="flex items-center justify-between mb-6">
          <h2 className="text-2xl font-black text-text-primary flex items-center gap-2">
            <Building2 className="w-6 h-6 text-primary-500" />
            Đăng Cho Thuê
          </h2>
          <button onClick={onClose} className="p-2 rounded-full hover:bg-bg transition-colors">
            <X className="w-5 h-5 text-text-secondary" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="flex-1 overflow-y-auto pr-2 space-y-4 hover:scrollbar-thin">
          <div>
            <label className="block text-sm font-bold text-text-primary mb-1">Tên khách sạn/homestay <span className="text-danger">*</span></label>
            <input 
              type="text" 
              value={formData.name}
              onChange={e => setFormData({...formData, name: e.target.value})}
              placeholder="VD: Sunshine Villa"
              className="w-full px-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium"
            />
          </div>

          <div>
            <label className="block text-sm font-bold text-text-primary mb-1">Địa chỉ <span className="text-danger">*</span></label>
            <div className="relative">
              <MapPin className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-muted" />
              <input 
                type="text" 
                value={formData.address}
                onChange={e => setFormData({...formData, address: e.target.value})}
                placeholder="VD: 123 Biển Xanh, Nha Trang"
                className="w-full pl-10 pr-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium"
              />
            </div>
          </div>

          <div className="flex gap-4">
            <div className="flex-1">
              <label className="block text-sm font-bold text-text-primary mb-1">Giá mỗi đêm ($) <span className="text-danger">*</span></label>
              <div className="relative">
                <DollarSign className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-muted" />
                <input 
                  type="number" 
                  min="0"
                  step="0.01"
                  value={formData.pricePerNight}
                  onChange={e => setFormData({...formData, pricePerNight: e.target.value})}
                  placeholder="VD: 50.00"
                  className="w-full pl-10 pr-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium"
                />
              </div>
            </div>
            <div className="flex-1">
              <label className="block text-sm font-bold text-text-primary mb-1">Số lượng phòng <span className="text-danger">*</span></label>
              <div className="relative">
                <Building2 className="absolute left-3 top-1/2 -translate-y-1/2 w-5 h-5 text-muted" />
                <input 
                  type="number" 
                  min="1"
                  step="1"
                  value={formData.totalRooms}
                  onChange={e => setFormData({...formData, totalRooms: parseInt(e.target.value) || 1})}
                  className="w-full pl-10 pr-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium"
                />
              </div>
            </div>
          </div>

          <div>
            <label className="block text-sm font-bold text-text-primary mb-1">Tiện ích (cách nhau bởi dấu phẩy)</label>
            <div className="relative">
              <List className="absolute left-3 top-3 w-5 h-5 text-muted" />
              <textarea 
                value={formData.amenities}
                onChange={e => setFormData({...formData, amenities: e.target.value})}
                placeholder="VD: WiFi, Hồ bơi, Bếp chung..."
                rows={2}
                className="w-full pl-10 pr-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium resize-none"
              />
            </div>
          </div>

          <div>
            <label className="block text-sm font-bold text-text-primary mb-1">Mô tả chi tiết</label>
            <textarea 
              value={formData.description}
              onChange={e => setFormData({...formData, description: e.target.value})}
              placeholder="Mô tả sơ lược về nơi lưu trú của bạn..."
              rows={3}
              className="w-full px-4 py-3 bg-bg rounded-[8px] outline-none focus:ring-2 focus:ring-primary-500 font-medium resize-none"
            />
          </div>
        </form>

        <div className="mt-6 pt-4 flex justify-end gap-3">
          <button type="button" onClick={onClose} className="px-6 py-2.5 rounded-[8px] font-bold bg-bg hover:bg-border/50 transition-colors">
            Hủy
          </button>
          <button 
            onClick={handleSubmit}
            disabled={isLoading}
            className="btn-primary px-8 py-2.5 rounded-[8px] font-bold flex items-center justify-center gap-2 min-w-[140px]"
          >
            {isLoading ? <Loader2 className="w-5 h-5 animate-spin" /> : 'Đăng tin'}
          </button>
        </div>
      </div>
    </div>
  )
}
