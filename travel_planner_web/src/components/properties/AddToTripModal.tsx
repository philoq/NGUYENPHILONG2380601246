import React, { useState, useEffect } from 'react'
import { X, Sparkles, Plus, AlertTriangle, Loader2 } from 'lucide-react'
import useSWR from 'swr'
import { fetcher, getToken } from '@/lib/api'
import toast from 'react-hot-toast'

interface AddToTripModalProps {
  bookingId: number
  propertyName: string
  propertyAddress: string
  onClose: () => void
  onSuccess: () => void
}

export default function AddToTripModal({ bookingId, propertyName, propertyAddress, onClose, onSuccess }: AddToTripModalProps) {
  const { data: myTrips, isLoading } = useSWR('/Itineraries', fetcher)
  const [selectedTripId, setSelectedTripId] = useState<number | ''>('')
  const [isWarning, setIsWarning] = useState(false)
  const [isAdding, setIsAdding] = useState(false)
  const [isAddingAi, setIsAddingAi] = useState(false)

  // Extract city from property address (simplified logic)
  const extractCity = (address: string) => {
    const popularCities = ['Đà Nẵng', 'Hà Nội', 'Hồ Chí Minh', 'Sài Gòn', 'Nha Trang', 'Đà Lạt', 'Phú Quốc', 'Vũng Tàu', 'Hội An', 'Huế', 'Hạ Long', 'Sapa', 'Quy Nhơn', 'Cần Thơ', 'Đồng Hới', 'Hải Phòng', 'Phan Thiết']
    const found = popularCities.find(c => address?.includes(c))
    if (found) return found
    
    if (address) {
      const parts = address.split(',').map(p => p.trim())
      if (parts.length > 1) {
        let targetCity = parts[parts.length - 2]
        if (targetCity.toLowerCase() === 'việt nam' || targetCity.toLowerCase() === 'vietnam') {
          targetCity = parts[parts.length - 3] || parts[0]
        }
        return targetCity
      }
    }
    return address
  }

  useEffect(() => {
    if (selectedTripId && myTrips) {
      const trip = myTrips.find((t: any) => t.itineraryId === selectedTripId)
      if (trip) {
        const hotelCity = extractCity(propertyAddress)
        if (hotelCity) {
          const tripTitle = trip.title?.toLowerCase() || ''
          const cityLower = hotelCity.toLowerCase()
          
          let isMatch = tripTitle.includes(cityLower)
          
          // Xử lý các tên gọi khác nhau của cùng 1 thành phố (synonyms)
          if (cityLower.includes('hồ chí minh') || cityLower.includes('sài gòn')) {
            isMatch = tripTitle.includes('hồ chí minh') || tripTitle.includes('sài gòn')
          }
          
          if (!isMatch) {
            setIsWarning(true)
          } else {
            setIsWarning(false)
          }
        } else {
          setIsWarning(false)
        }
      }
    } else {
      setIsWarning(false)
    }
  }, [selectedTripId, myTrips, propertyAddress])

  const handleManualAdd = async () => {
    if (!selectedTripId) return
    setIsAdding(true)
    try {
      const token = getToken()
      const res = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/bookings/${bookingId}/add-to-itinerary?itineraryId=${selectedTripId}`, {
        method: 'POST',
        headers: { 'Authorization': `Bearer ${token}` }
      })
      if (!res.ok) {
        const error = await res.json().catch(() => ({}))
        throw new Error(error.message || 'Thêm thất bại')
      }
      toast.success("Đã thêm khách sạn vào chuyến đi!")
      onSuccess()
      onClose()
    } catch (error: any) {
      toast.error(error.message)
    } finally {
      setIsAdding(false)
    }
  }

  const handleAiAdd = async () => {
    if (!selectedTripId) return
    setIsAddingAi(true)
    try {
      const token = getToken()
      // 1. Add raw destination and expense
      const resAdd = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/bookings/${bookingId}/add-to-itinerary?itineraryId=${selectedTripId}`, {
        method: 'POST',
        headers: { 'Authorization': `Bearer ${token}` }
      })
      if (!resAdd.ok) {
        const error = await resAdd.json().catch(() => ({}))
        throw new Error(error.message || 'Lỗi thêm khách sạn')
      }

      toast.success("Đã thêm, đang yêu cầu AI sắp xếp lại...", { icon: '🤖' })

      // 2. Optimize
      const resOpt = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/itineraries/${selectedTripId}/optimize`, {
        method: 'POST',
        headers: { 'Authorization': `Bearer ${token}` }
      })
      if (!resOpt.ok) throw new Error("AI không thể tối ưu lúc này")
      
      const optData = await resOpt.json()
      if (optData.isAlreadyOptimized) {
        toast.success("Thêm thành công, lịch trình đã ở trạng thái tối ưu sẵn.")
        onSuccess()
        onClose()
        return
      }

      // 3. Apply
      const resApply = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/itineraries/${selectedTripId}/apply-optimized`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        },
        body: JSON.stringify({ optimizedData: optData })
      })
      if (!resApply.ok) throw new Error("Lỗi khi áp dụng lịch trình mới")

      toast.success("Đã thêm và AI đã sắp xếp lại lịch trình!")
      onSuccess()
      onClose()
    } catch (error: any) {
      toast.error(error.message)
    } finally {
      setIsAddingAi(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-4 sm:p-6">
      <div className="absolute inset-0 bg-black/60" onClick={onClose}></div>
      <div className="relative bg-white dark:bg-surface w-full max-w-md rounded-modal shadow-2xl p-6 md:p-8 animate-in fade-in zoom-in-95 duration-200">
        
        <div className="flex items-center gap-3 mb-6 pb-4">
          <div className="w-12 h-12 bg-blue-50 dark:bg-blue-900/30 rounded-[8px] flex items-center justify-center">
            <Plus className="w-6 h-6 text-blue-600 dark:text-blue-400" />
          </div>
          <div>
            <h2 className="text-xl font-black text-gray-900 dark:text-white">Thêm vào chuyến đi</h2>
            <p className="text-sm text-gray-500 dark:text-gray-400">Khách sạn: <span className="font-semibold text-gray-700 dark:text-gray-300">{propertyName}</span></p>
          </div>
        </div>

        <div className="space-y-6">
          <div>
            <label className="block text-sm font-bold text-gray-900 dark:text-white mb-2">Chọn chuyến đi của bạn</label>
            {isLoading ? (
              <div className="h-12 bg-gray-100 dark:bg-bg rounded-[8px] animate-pulse"></div>
            ) : myTrips && myTrips.length > 0 ? (
              <select
                value={selectedTripId}
                onChange={(e) => setSelectedTripId(Number(e.target.value))}
                className="w-full px-4 py-3 bg-gray-50 dark:bg-bg rounded-[8px] focus:outline-none focus:ring-2 focus:ring-blue-500 font-medium"
              >
                <option value="" disabled>-- Chọn chuyến đi --</option>
                {myTrips.map((trip: any) => (
                  <option key={trip.itineraryId} value={trip.itineraryId}>{trip.title}</option>
                ))}
              </select>
            ) : (
              <div className="p-4 bg-orange-50 dark:bg-orange-900/20 text-orange-800 dark:text-orange-300 rounded-[8px] text-sm">
                Bạn chưa có chuyến đi nào. Vui lòng tạo chuyến đi trước.
              </div>
            )}
            
            {isWarning && (
              <div className="mt-3 flex gap-2 p-3 bg-yellow-50 dark:bg-yellow-900/20 text-yellow-800 dark:text-yellow-300 rounded-lg text-sm">
                <AlertTriangle className="w-5 h-5 shrink-0" />
                <p>Khách sạn này có vẻ không nằm trong cùng thành phố với tên chuyến đi của bạn. Bạn có chắc chắn muốn thêm?</p>
              </div>
            )}
          </div>
        </div>

        <div className="mt-8 flex flex-col gap-3">
          <button
            onClick={handleAiAdd}
            disabled={!selectedTripId || isAdding || isAddingAi}
            className="w-full py-3 px-4 rounded-[8px] font-bold bg-gradient-to-r from-indigo-600 to-purple-600 text-white hover:from-indigo-700 hover:to-purple-700 disabled:opacity-50 disabled:cursor-not-allowed flex items-center justify-center gap-2 shadow-md"
          >
            {isAddingAi ? <Loader2 className="w-5 h-5 animate-spin" /> : <Sparkles className="w-5 h-5" />}
            {isAddingAi ? 'AI đang xử lý...' : 'Thêm bằng AI (Sắp xếp tự động)'}
          </button>
          
          <div className="flex gap-3">
            <button
              onClick={onClose}
              disabled={isAdding || isAddingAi}
              className="flex-1 py-3 px-4 rounded-[8px] font-bold bg-gray-100 dark:bg-bg text-gray-700 dark:text-gray-300 hover:bg-gray-200 dark:hover:bg-border/70 transition-colors"
            >
              Hủy
            </button>
            <button
              onClick={handleManualAdd}
              disabled={!selectedTripId || isAdding || isAddingAi}
              className="flex-1 py-3 px-4 rounded-[8px] font-bold text-blue-600 hover:bg-blue-50 dark:hover:bg-blue-900/20 disabled:opacity-50 disabled:cursor-not-allowed flex items-center justify-center gap-2"
            >
              {isAdding ? <Loader2 className="w-5 h-5 animate-spin" /> : null}
              Thêm thủ công
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}
