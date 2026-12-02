'use client'
import { useState, useEffect } from 'react'
import Link from 'next/link'
import { Plus, Building2, MapPin, DollarSign, Star, Trash2, Users, BedDouble, Bath, Edit, Power, PowerOff } from 'lucide-react'
import { propertyApi } from '@/lib/api'
import toast from 'react-hot-toast'
import useSWR from 'swr'

export default function HostPropertiesPage() {
  const { data: properties, error, isLoading, mutate } = useSWR('/Properties/Host', propertyApi.getHostProperties)

  if (isLoading) return <div className="p-8 text-center text-text-secondary"><span className="animate-spin inline-block w-6 h-6 rounded-full" /></div>
  if (error) return <div className="p-8 text-center text-danger">Lỗi tải dữ liệu: {error.message}</div>

  const handleToggleStatus = async (id: number | string, currentStatus: boolean) => {
    try {
      const res = await propertyApi.togglePropertyStatus(id);
      toast.success(res.message);
      mutate();
    } catch (err: any) {
      toast.error(err.message || 'Lỗi khi đổi trạng thái');
    }
  }

  return (
    <div className="p-4 sm:p-6 lg:p-8 space-y-6">
      <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-black text-text-primary">Quản lý cho thuê</h1>
          <p className="text-text-secondary text-sm mt-1">Quản lý danh sách các phòng/nhà bạn đang cho thuê.</p>
        </div>
        <Link href="/properties/new" className="btn-primary flex items-center gap-2">
          <Plus className="w-5 h-5" />
          Đăng cho thuê mới
        </Link>
      </div>

      {!properties || properties.length === 0 ? (
        <div className="bg-surface rounded-3xl p-12 text-center shadow-sm">
          <div className="w-20 h-20 bg-primary-50 rounded-full flex items-center justify-center mx-auto mb-4">
            <Building2 className="w-10 h-10 text-primary-500" />
          </div>
          <h3 className="text-lg font-bold text-text-primary">Chưa có nhà/phòng nào</h3>
          <p className="text-text-secondary mt-2 mb-6">Bạn chưa đăng thông tin cho thuê nào. Hãy đăng ngay để tiếp cận khách hàng!</p>
          <Link href="/properties/new" className="btn-primary inline-flex items-center gap-2">
            <Plus className="w-5 h-5" />
            Đăng cho thuê mới
          </Link>
        </div>
      ) : (
        <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
          {properties.map((property: any) => (
            <div key={property.propertyId} className="bg-surface rounded-2xl overflow-hidden shadow-sm hover:shadow-md transition-shadow group">
              <div className="aspect-[4/3] relative bg-border">
                {property.propertyImages && property.propertyImages.length > 0 ? (
                  // eslint-disable-next-line @next/next/no-img-element
                  <img src={property.propertyImages[0].imageUrl.startsWith('http') ? property.propertyImages[0].imageUrl : `${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}${property.propertyImages[0].imageUrl}`} alt={property.name} className="w-full h-full object-cover group-hover:scale-105 transition-transform duration-500" />
                ) : (
                  <div className="w-full h-full flex items-center justify-center text-text-tertiary">
                    <Building2 className="w-12 h-12" />
                  </div>
                )}
                <div className="absolute top-3 right-3 bg-white/90 dark:bg-black/80 px-2.5 py-1 rounded-full flex items-center gap-1 text-sm font-bold shadow-sm">
                  <Star className="w-4 h-4 text-warning fill-warning" />
                  <span>{property.rating || 'Mới'}</span>
                </div>
              </div>
              
              <div className="p-4 space-y-3">
                <h3 className="font-bold text-lg text-text-primary line-clamp-1">{property.name}</h3>
                <div className="flex items-center gap-2 text-xs font-medium text-primary-600 dark:text-primary-400 bg-primary-50 dark:bg-primary-900/30 w-fit px-2 py-0.5 rounded-md">
                  {property.propertyType || 'Căn hộ'}
                </div>
                {property.isActive === false && (
                  <div className="flex items-center gap-2 text-xs font-medium text-danger bg-danger/10 w-fit px-2 py-0.5 rounded-md mt-1">
                    Ngưng cho thuê
                  </div>
                )}
                <div className="flex items-center gap-3 text-text-secondary text-xs my-2">
                  <span className="flex items-center gap-1"><Users className="w-3.5 h-3.5" /> {property.maxGuests || 1} khách</span>
                  <span className="w-1 h-1 rounded-full bg-border" />
                  <span className="flex items-center gap-1"><Building2 className="w-3.5 h-3.5" /> {property.totalRooms || 1} phòng</span>
                  <span className="w-1 h-1 rounded-full bg-border" />
                  <span className="flex items-center gap-1"><BedDouble className="w-3.5 h-3.5" /> {property.bedrooms || 1} PN</span>
                  <span className="w-1 h-1 rounded-full bg-border" />
                  <span className="flex items-center gap-1"><Bath className="w-3.5 h-3.5" /> {property.bathrooms || 1} PT</span>
                </div>
                <div className="flex items-start gap-2 text-text-secondary text-sm">
                  <MapPin className="w-4 h-4 shrink-0 mt-0.5 text-primary-500" />
                  <span className="line-clamp-2">{property.address}</span>
                </div>
                <div className="flex items-center justify-between pt-2 mt-3">
                  <div className="font-black text-primary-600 text-lg">
                    {new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(property.pricePerNight)}
                    <span className="text-xs text-text-tertiary font-medium"> / đêm</span>
                  </div>
                  
                  <div className="flex items-center gap-2">
                    <button 
                      onClick={() => handleToggleStatus(property.propertyId, property.isActive)}
                      className={`p-2 rounded-lg transition-colors ${property.isActive !== false ? ' text-text-secondary hover:bg-danger/10 hover:text-danger ' : ' text-success hover:bg-success/10'}`}
                      title={property.isActive !== false ? "Ngưng cho thuê" : "Mở cho thuê lại"}
                    >
                      {property.isActive !== false ? <PowerOff className="w-4 h-4" /> : <Power className="w-4 h-4" />}
                    </button>
                    <Link href={`/properties/edit/${property.propertyId}`} className="p-2 rounded-lg text-text-secondary hover:bg-primary-50 hover:text-primary-600 transition-colors" title="Sửa thông tin">
                      <Edit className="w-4 h-4" />
                    </Link>
                  </div>
                </div>
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  )
}
