import React, { useState, useEffect } from 'react'
import useSWR from 'swr'
import { fetcher, dayApi, destinationApi } from '@/lib/api'
import type { Itinerary, Destination } from '@/types'
import { Sparkles, Map, Users, ChevronDown, Check, Loader2 } from 'lucide-react'
import toast from 'react-hot-toast'

interface AiSearchHotelModalProps {
  open: boolean
  onClose: () => void
  onSearch: (city: string, guests: number, options: { nearCenter: boolean; betweenAttractions: boolean }) => void
}

export default function AiSearchHotelModal({ open, onClose, onSearch }: AiSearchHotelModalProps) {
  const { data: myTrips, isLoading: isLoadingTrips } = useSWR<Itinerary[]>('/Itineraries', fetcher)
  
  const [selectedTripId, setSelectedTripId] = useState<number | null>(null)
  const [nearCenter, setNearCenter] = useState(false)
  const [betweenAttractions, setBetweenAttractions] = useState(false)
  const [isSearching, setIsSearching] = useState(false)

  // Reset state when modal opens
  useEffect(() => {
    if (open) {
      setSelectedTripId(null)
      setNearCenter(false)
      setBetweenAttractions(false)
      setIsSearching(false)
    }
  }, [open])

  if (!open) return null

  const handleSearch = async () => {
    if (!selectedTripId) {
      toast.error('Vui lòng chọn một chuyến đi!')
      return
    }

    setIsSearching(true)
    try {
      const selectedTrip = myTrips?.find(t => t.itineraryId === selectedTripId)
      const memberCount = selectedTrip?.memberCount || 2

      // Tìm thành phố từ danh sách địa điểm (Dùng thuật toán heuristic đơn giản)
      const allAddresses: string[] = []
      
      const days = await dayApi.getByItinerary(selectedTripId)
      for (const day of days) {
        const dests = await destinationApi.getByDay(day.dayId)
        for (const dest of dests) {
          if (dest.location?.address && dest.location.address !== 'Chưa có địa chỉ') {
            allAddresses.push(dest.location.address)
          }
        }
      }

      if (allAddresses.length === 0) {
        toast.error('Chuyến đi chưa có địa điểm nào để xác định thành phố!')
        setIsSearching(false)
        return
      }

      // Trích xuất tên thành phố (Giả định nằm sau dấu phẩy cuối cùng hoặc trước chữ Việt Nam)
      // Cách 1: Tìm các từ khoá phổ biến như Đà Nẵng, Hà Nội, Hồ Chí Minh, Nha Trang, Đà Lạt...
      const popularCities = ['Đà Nẵng', 'Hà Nội', 'Hồ Chí Minh', 'Sài Gòn', 'Nha Trang', 'Đà Lạt', 'Phú Quốc', 'Vũng Tàu', 'Hội An', 'Huế', 'Hạ Long', 'Sapa', 'Quy Nhơn', 'Cần Thơ', 'Đồng Hới', 'Hải Phòng', 'Phan Thiết']
      
      let targetCity = ''
      
      for (const address of allAddresses) {
        const found = popularCities.find(c => address.includes(c))
        if (found) {
          targetCity = found
          break
        }
      }

      // Nếu không tìm thấy thành phố phổ biến, lấy cụm từ sát cuối cùng trước "Việt Nam" hoặc lấy cụm cuối
      if (!targetCity) {
        const firstAddress = allAddresses[0]
        const parts = firstAddress.split(',').map(p => p.trim())
        if (parts.length > 1) {
          // Lấy phần tử kề cuối (vì cuối thường là Việt Nam)
          targetCity = parts[parts.length - 2]
          if (targetCity.toLowerCase() === 'việt nam' || targetCity.toLowerCase() === 'vietnam') {
            targetCity = parts[parts.length - 3] || parts[0]
          }
        } else {
          targetCity = firstAddress
        }
      }

      // Mô phỏng độ trễ của AI
      setTimeout(() => {
        setIsSearching(false)
        onSearch(targetCity, memberCount, { nearCenter, betweenAttractions })
        onClose()
      }, 1500)

    } catch (error) {
      console.error(error)
      toast.error('Có lỗi khi phân tích dữ liệu chuyến đi.')
      setIsSearching(false)
    }
  }

  return (
    <div className="fixed inset-0 z-[100] flex items-center justify-center p-4 sm:p-6">
      <div className="absolute inset-0 bg-black/60" onClick={onClose}></div>
      <div className="relative bg-white dark:bg-surface w-full max-w-md rounded-modal shadow-2xl p-6 md:p-8 animate-in fade-in zoom-in-95 duration-200">
        
        {/* Header */}
        <div className="flex items-center gap-3 mb-6 pb-4">
          <div className="w-12 h-12 bg-indigo-50 dark:bg-indigo-900/30 rounded-[8px] flex items-center justify-center">
            <Sparkles className="w-6 h-6 text-indigo-600 dark:text-indigo-400" />
          </div>
          <div>
            <h2 className="text-xl font-black text-gray-900 dark:text-white">Tìm kiếm bằng AI</h2>
            <p className="text-sm text-gray-500 dark:text-gray-400">Tự động gợi ý phòng theo lịch trình</p>
          </div>
        </div>

        <div className="space-y-6">
          {/* Trip Selection */}
          <div>
            <label className="block text-sm font-bold text-gray-900 dark:text-white mb-2">Chọn chuyến đi của bạn</label>
            {isLoadingTrips ? (
              <div className="flex items-center gap-2 text-gray-500 p-3 bg-gray-50 dark:bg-bg rounded-[8px]">
                <Loader2 className="w-4 h-4 animate-spin" /> Đang tải chuyến đi...
              </div>
            ) : myTrips && myTrips.length > 0 ? (
              <div className="relative">
                <select
                  value={selectedTripId || ''}
                  onChange={(e) => setSelectedTripId(Number(e.target.value))}
                  className="w-full appearance-none bg-white dark:bg-bg rounded-[8px] px-4 py-3.5 pr-10 text-[0.9375rem] font-medium text-gray-900 dark:text-white outline-none focus:ring-2 focus:ring-indigo-500"
                >
                  <option value="" disabled>-- Chọn chuyến đi --</option>
                  {myTrips.map(trip => (
                    <option key={trip.itineraryId} value={trip.itineraryId}>
                      {trip.title} ({trip.memberCount || 1} người)
                    </option>
                  ))}
                </select>
                <div className="absolute right-4 top-1/2 -translate-y-1/2 pointer-events-none">
                  <ChevronDown className="w-5 h-5 text-gray-400" />
                </div>
              </div>
            ) : (
              <div className="p-4 bg-orange-50 dark:bg-orange-900/20 text-orange-800 dark:text-orange-300 rounded-[8px] text-sm">
                Bạn chưa có chuyến đi nào. Vui lòng tạo chuyến đi trước.
              </div>
            )}
          </div>

          {/* AI Options */}
          <div>
            <label className="block text-sm font-bold text-gray-900 dark:text-white mb-3">Tuỳ chọn gợi ý AI</label>
            <div className="space-y-3">
              <label className="flex items-start gap-3 cursor-pointer group">
                <div className="relative flex items-center justify-center w-5 h-5 mt-0.5">
                  <input
                    type="checkbox"
                    checked={nearCenter}
                    onChange={(e) => setNearCenter(e.target.checked)}
                    className="peer appearance-none w-5 h-5 rounded-md checked:bg-indigo-600 transition-colors"
                  />
                  <Check className="absolute w-3.5 h-3.5 text-white opacity-0 peer-checked:opacity-100 pointer-events-none" />
                </div>
                <div>
                  <div className="text-[0.9375rem] font-medium text-gray-800 dark:text-gray-200 group-hover:text-indigo-600 dark:group-hover:text-indigo-400 transition-colors">Ưu tiên gần trung tâm</div>
                  <div className="text-xs text-gray-500">Giúp tiện di chuyển ăn uống, mua sắm buổi tối</div>
                </div>
              </label>

              <label className="flex items-start gap-3 cursor-pointer group">
                <div className="relative flex items-center justify-center w-5 h-5 mt-0.5">
                  <input
                    type="checkbox"
                    checked={betweenAttractions}
                    onChange={(e) => setBetweenAttractions(e.target.checked)}
                    className="peer appearance-none w-5 h-5 rounded-md checked:bg-indigo-600 transition-colors"
                  />
                  <Check className="absolute w-3.5 h-3.5 text-white opacity-0 peer-checked:opacity-100 pointer-events-none" />
                </div>
                <div>
                  <div className="text-[0.9375rem] font-medium text-gray-800 dark:text-gray-200 group-hover:text-indigo-600 dark:group-hover:text-indigo-400 transition-colors">Ở giữa các địa điểm du lịch</div>
                  <div className="text-xs text-gray-500">Tối ưu quãng đường di chuyển trong lịch trình</div>
                </div>
              </label>
            </div>
          </div>
        </div>

        <div className="mt-8 flex gap-3">
          <button
            onClick={onClose}
            className="flex-1 py-3 px-4 rounded-[8px] font-bold bg-gray-100 dark:bg-bg text-gray-700 dark:text-gray-300 hover:bg-gray-200 dark:hover:bg-border/70 transition-colors"
          >
            Hủy
          </button>
          <button
            onClick={handleSearch}
            disabled={!selectedTripId || isSearching}
            className="flex-[2] py-3 px-4 rounded-[8px] font-bold bg-gradient-to-r from-indigo-600 to-blue-600 text-white hover:from-indigo-700 hover:to-blue-700 disabled:opacity-50 disabled:cursor-not-allowed flex items-center justify-center gap-2 shadow-md shadow-indigo-600/20"
          >
            {isSearching ? (
              <>
                <Loader2 className="w-5 h-5 animate-spin" />
                Đang phân tích...
              </>
            ) : (
              <>
                <Sparkles className="w-5 h-5" />
                Tự động tìm kiếm
              </>
            )}
          </button>
        </div>
      </div>
    </div>
  )
}
