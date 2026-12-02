'use client'
import React, { useState, useEffect, useRef } from 'react'
import { Building2, MapPin, Search, Calendar as CalendarIcon, Check, Plus, Heart, Users, ChevronDown, Star, Globe2, Plane, Filter, Sparkles } from 'lucide-react'
import { fetcher, getToken, getUserId } from '@/lib/api'
import useSWR from 'swr'
import toast from 'react-hot-toast'
import AppLayout from '@/components/layout/AppLayout'
import CreatePropertyModal from '@/components/properties/CreatePropertyModal'
import AiSearchHotelModal from '@/components/properties/AiSearchHotelModal'
import AddToTripModal from '@/components/properties/AddToTripModal'
import { getBookingProvinceMismatch, getProvinceName } from '@/lib/bookingProvince'

import { DateRange } from 'react-date-range'
import 'react-date-range/dist/styles.css'
import 'react-date-range/dist/theme/default.css'
import { format, addDays, differenceInCalendarDays, isSameDay, parseISO } from 'date-fns'
import { vi } from 'date-fns/locale'
import { useRouter } from 'next/navigation'

export default function PropertiesPage() {
  const [searchQuery, setSearchQuery] = useState('')
  const [debouncedQuery, setDebouncedQuery] = useState('')
  const [activeTab, setActiveTab] = useState<'search' | 'myBookings'>('search')
  const [bookingStatusTab, setBookingStatusTab] = useState<'Pending' | 'Confirmed' | 'Cancelled'>('Pending')

  // Date Range state
  const [dateRange, setDateRange] = useState([
    {
      startDate: new Date(),
      endDate: addDays(new Date(), 1),
      key: 'selection'
    }
  ])
  const [showDatePicker, setShowDatePicker] = useState(false)

  // Close date picker when clicking outside
  const datePickerRef = useRef<HTMLDivElement>(null)

  // Guest and Bed states
  const [guests, setGuests] = useState(2)
  const [rooms, setRooms] = useState(1)
  const [showGuestPicker, setShowGuestPicker] = useState(false)
  const guestPickerRef = useRef<HTMLDivElement>(null)

  // Filter Dropdown state
  const [showFilterDropdown, setShowFilterDropdown] = useState(false)
  const filterDropdownRef = useRef<HTMLDivElement>(null)

  // City Dropdown state
  const [showCityDropdown, setShowCityDropdown] = useState(false)
  const cityDropdownRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    function handleClickOutside(event: MouseEvent) {
      if (datePickerRef.current && !datePickerRef.current.contains(event.target as Node)) {
        setShowDatePicker(false)
      }
      if (guestPickerRef.current && !guestPickerRef.current.contains(event.target as Node)) {
        setShowGuestPicker(false)
      }
      if (filterDropdownRef.current && !filterDropdownRef.current.contains(event.target as Node)) {
        setShowFilterDropdown(false)
      }
      if (cityDropdownRef.current && !cityDropdownRef.current.contains(event.target as Node)) {
        setShowCityDropdown(false)
      }
    }
    document.addEventListener("mousedown", handleClickOutside)
    return () => document.removeEventListener("mousedown", handleClickOutside)
  }, [])

  // Modal state
  const [selectedProperty, setSelectedProperty] = useState<any>(null)
  const [isBooking, setIsBooking] = useState(false)
  const [createModalOpen, setCreateModalOpen] = useState(false)
  const [aiModalOpen, setAiModalOpen] = useState(false)
  const [isAiSearching, setIsAiSearching] = useState(false)
  const [bookingTripId, setBookingTripId] = useState<number>()
  const [bookingStep, setBookingStep] = useState(1)
  const [customerName, setCustomerName] = useState('')
  const [customerPhone, setCustomerPhone] = useState('')
  const [customerEmail, setCustomerEmail] = useState('')
  const [addToTripBooking, setAddToTripBooking] = useState<any>(null)
  const router = useRouter()

  // Use a simple debounce
  React.useEffect(() => {
    const handler = setTimeout(() => {
      setDebouncedQuery(searchQuery)
    }, 500)
    return () => clearTimeout(handler)
  }, [searchQuery])

  const queryParams = new URLSearchParams()
  if (debouncedQuery) queryParams.append('search', debouncedQuery)
  queryParams.append('guests', guests.toString())
  queryParams.append('rooms', rooms.toString())
  queryParams.append('checkIn', dateRange[0].startDate.toISOString())
  queryParams.append('checkOut', dateRange[0].endDate.toISOString())

  const apiUrl = `/properties?${queryParams.toString()}`

  const { data: properties, error, isLoading, mutate } = useSWR(apiUrl, fetcher)

  // Effect kiểm tra kết quả AI
  useEffect(() => {
    if (isAiSearching && !isLoading) {
      if (properties && properties.length > 0) {
        toast.success("Đã tìm thấy các khách sạn phù hợp với lịch trình của bạn!")
      } else if (properties && properties.length === 0) {
        toast.error("Không tìm thấy khách sạn phù hợp tại thành phố của chuyến đi")
      }
      setIsAiSearching(false)
    }
  }, [properties, isLoading, isAiSearching])

  const { data: myBookings, isLoading: isBookingsLoading, mutate: mutateBookings } = useSWR(activeTab === 'myBookings' ? '/Bookings/MyBookings' : null, fetcher)

  const currentUserId = getUserId()
  const { data: profile } = useSWR(currentUserId ? `/Users/${currentUserId}/profile` : null, fetcher)

  useEffect(() => {
    if (typeof window !== 'undefined') {
      const params = new URLSearchParams(window.location.search);
      const tab = params.get('tab');
      const status = params.get('status');
      if (tab === 'myBookings') {
        setActiveTab('myBookings');
        if (status === 'Pending' || status === 'Confirmed' || status === 'Cancelled') {
          setBookingStatusTab(status as any);
        }
        window.history.replaceState({}, '', '/properties');
      }
    }
  }, []);

  useEffect(() => {
    if (profile) {
      if (!customerName) setCustomerName(profile.fullName || profile.username || '')
      if (!customerEmail) setCustomerEmail(profile.email || '')
    }
  }, [profile])

  const { data: bookingTrips, isLoading: loadingBookingTrips, error: bookingTripsError } = useSWR<
    { itineraryId: number; title: string; checkIn: string; checkOut: string; provinceCode?: string | null }[]
  >(selectedProperty ? '/itineraries/booking-options' : null, fetcher)
  const bookingTrip = bookingTrips?.find(trip => trip.itineraryId === bookingTripId)
  const provinceMismatch = getBookingProvinceMismatch(bookingTrip?.provinceCode, selectedProperty?.address)
  const bookingCheckIn = bookingTrip ? parseISO(bookingTrip.checkIn) : dateRange[0].startDate
  const bookingCheckOut = bookingTrip ? parseISO(bookingTrip.checkOut) : dateRange[0].endDate
  const bookingNights = differenceInCalendarDays(bookingCheckOut, bookingCheckIn)
  const todayInVietnam = new Intl.DateTimeFormat('sv-SE', {
    timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit',
  }).format(new Date())
  const bookingDateWarning = format(bookingCheckOut, 'yyyy-MM-dd') < todayInVietnam
    ? 'Cả ngày nhận phòng và ngày trả phòng đã qua.'
    : format(bookingCheckIn, 'yyyy-MM-dd') < todayInVietnam
      ? 'Ngày nhận phòng đã qua.'
      : undefined

  const handleBook = async () => {
    if (bookingTripId && !bookingTrip) {
      toast.error('Chuyến đi đã chọn không còn khả dụng. Vui lòng chọn lại.')
      return
    }
    const checkIn = bookingCheckIn
    const checkOut = bookingCheckOut

    if (!checkIn || !checkOut || isSameDay(checkIn, checkOut)) {
      toast.error("Vui lòng chọn ngày trả phòng khác ngày nhận phòng")
      return
    }

    if (checkIn >= checkOut) {
      toast.error("Ngày trả phòng phải sau ngày nhận phòng")
      return
    }

    setIsBooking(true)
    try {
      const token = getToken()
      const res = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/bookings`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        },
        body: JSON.stringify({
          propertyId: selectedProperty.propertyId,
          itineraryId: bookingTrip?.itineraryId,
          checkInDate: format(checkIn, "yyyy-MM-dd'T'12:00:00"),
          checkOutDate: format(checkOut, "yyyy-MM-dd'T'12:00:00"),
          customerName,
          customerPhone,
          customerEmail
        })
      })

      if (!res.ok) { const error = await res.json().catch(() => null); throw new Error(error?.message || 'Không thể tạo đơn đặt phòng') }

      const data = await res.json()
      toast.success("Đặt phòng thành công. Chuyển hướng thanh toán...")
      setSelectedProperty(null)
      setBookingStep(1)
      router.push(`/payment/${data.bookingId}`)
    } catch (e: any) {
      toast.error(e.message || "Có lỗi xảy ra")
    } finally {
      setIsBooking(false)
    }
  }

  const handleCancelBooking = async (bookingId: number) => {
    if (!confirm("Bạn có chắc chắn muốn hủy đơn đặt phòng này? Tiền cọc có thể sẽ không được hoàn lại tùy theo chính sách của khách sạn.")) return;
    
    try {
      const token = getToken()
      const res = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/bookings/${bookingId}/cancel`, {
        method: 'POST',
        headers: {
          'Authorization': `Bearer ${token}`
        }
      })

      if (!res.ok) {
        const errorData = await res.json().catch(() => ({}))
        throw new Error(errorData.message || 'Hủy phòng thất bại')
      }

      toast.success("Hủy phòng thành công")
      mutateBookings()
    } catch (error: any) {
      toast.error(error.message || "Có lỗi xảy ra")
    }
  }

  // Formatting utility
  const formatPrice = (price: number) => {
    return new Intl.NumberFormat('vi-VN').format(price)
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="max-w-[768px] mx-auto px-4 py-6">
        <h1 className="mb-4 text-2xl font-black text-text-primary">Khách sạn</h1>
        {/* Tabs */}
        <div className="flex p-1 bg-white dark:bg-surface rounded-[8px] mb-6 gap-1">
          <button
            onClick={() => setActiveTab('search')}
            aria-pressed={activeTab === 'search'}
            className={`flex-1 text-center py-2.5 px-6 font-bold text-[0.9375rem] rounded-[8px] transition-all duration-300 interactive ${activeTab === 'search' ? 'text-gray-900 dark:text-white bg-primary-200 dark:bg-primary-500/20' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
          >
            Tìm khách sạn
          </button>
          <button
            onClick={() => setActiveTab('myBookings')}
            aria-pressed={activeTab === 'myBookings'}
            className={`flex-1 text-center py-2.5 px-6 font-bold text-[0.9375rem] rounded-[8px] transition-all duration-300 interactive ${activeTab === 'myBookings' ? 'text-gray-900 dark:text-white bg-primary-200 dark:bg-primary-500/20' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10'}`}
          >
            Đơn đặt phòng của tôi
          </button>
        </div>

        {/* Header Action */}
        {activeTab === 'search' && profile?.isHost && (
          <div className="flex justify-end mb-4 gap-3">
            <button
              onClick={() => setCreateModalOpen(true)}
              className="btn-primary px-4 py-2 rounded-[8px] font-bold flex items-center gap-2 shadow-sm"
            >
              <Plus className="w-5 h-5" />
              <span>Đăng cho thuê</span>
            </button>
          </div>
        )}

        {activeTab === 'search' && (
          <>
            {/* Agoda-style Search Widget */}
            <div className="bg-white dark:bg-surface rounded-[8px] shadow-sm p-4 mb-8">
              <div className="grid grid-cols-1 md:grid-cols-12 gap-3">
                {/* Destination */}
                <div className="md:col-span-5 relative rounded-[8px] overflow-hidden flex items-center bg-bg dark:bg-white/5 dark:hover:bg-white/10 transition-all interactive h-[52px]">
                  <div className="pl-4 text-gray-500"><Search className="w-5 h-5" /></div>
                  <input
                    type="text"
                    placeholder="Nhập tên khách sạn, địa điểm..."
                    value={searchQuery}
                    onChange={(e) => setSearchQuery(e.target.value)}
                    className="w-full h-full pl-3 pr-4 bg-transparent outline-none text-gray-900 dark:text-gray-100 placeholder:text-gray-500 font-medium text-[0.9375rem]"
                  />
                </div>

                {/* Dates (Integrated react-date-range) */}
                <div className="md:col-span-4 relative" ref={datePickerRef}>
                  <div
                    className="rounded-[8px] flex items-center bg-bg dark:bg-white/5 dark:hover:bg-white/10 transition-all interactive h-[52px] cursor-pointer"
                    onClick={() => setShowDatePicker(!showDatePicker)}
                  >
                    <div className="pl-4 text-gray-500"><CalendarIcon className="w-5 h-5" /></div>
                    <div className="flex-1 px-3 text-[0.875rem] text-gray-900 dark:text-gray-100 font-medium select-none">
                      {format(dateRange[0].startDate, 'dd/MM/yyyy')} - {format(dateRange[0].endDate, 'dd/MM/yyyy')}
                    </div>
                  </div>

                  {/* DatePicker Popup */}
                  {showDatePicker && (
                    <div className="absolute top-[60px] left-0 z-50 shadow-2xl rounded-[8px] overflow-hidden bg-white">
                      <DateRange
                        editableDateInputs={true}
                        onChange={(item: any) => setDateRange([item.selection])}
                        moveRangeOnFirstSelection={false}
                        ranges={dateRange}
                        months={2}
                        direction="horizontal"
                        locale={vi}
                        minDate={new Date()}
                        rangeColors={['#2563eb']}
                      />
                    </div>
                  )}
                </div>

                {/* Guests */}
                <div className="md:col-span-3 relative" ref={guestPickerRef}>
                  <div
                    className="rounded-[8px] flex items-center bg-bg dark:bg-white/5 dark:hover:bg-white/10 transition-all interactive h-[52px] cursor-pointer"
                    onClick={() => setShowGuestPicker(!showGuestPicker)}
                  >
                    <div className="pl-4 text-gray-500"><Users className="w-5 h-5" /></div>
                    <div className="flex-1 px-3">
                      <div className="text-[0.875rem] font-medium text-gray-900 dark:text-gray-100 leading-tight">{guests} người lớn</div>
                      <div className="text-[0.75rem] text-gray-500 leading-tight">{rooms} phòng</div>
                    </div>
                    <div className="pr-3 text-gray-500"><ChevronDown className="w-4 h-4" /></div>
                  </div>

                  {/* GuestPicker Popup */}
                  {showGuestPicker && (
                    <div className="absolute top-[60px] right-0 z-50 w-72 p-4 shadow-2xl rounded-[8px] bg-white dark:bg-surface">
                      <div className="flex items-center justify-between mb-4">
                        <div>
                          <div className="font-bold text-gray-900 dark:text-gray-100">Người lớn</div>
                          <div className="text-xs text-gray-500">Từ 13 tuổi trở lên</div>
                        </div>
                        <div className="flex items-center gap-3">
                          <button
                            onClick={() => setGuests(Math.max(1, guests - 1))}
                            className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-gray-50 dark:hover:bg-gray-800 text-gray-600 dark:text-gray-400 disabled:opacity-50"
                            disabled={guests <= 1}
                          >
                            -
                          </button>
                          <span className="w-4 text-center font-medium text-gray-900 dark:text-gray-100">{guests}</span>
                          <button
                            onClick={() => setGuests(guests + 1)}
                            className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-gray-50 dark:hover:bg-gray-800 text-gray-600 dark:text-gray-400"
                          >
                            +
                          </button>
                        </div>
                      </div>

                      <div className="flex items-center justify-between">
                        <div>
                          <div className="font-bold text-gray-900 dark:text-gray-100">Phòng</div>
                          <div className="text-xs text-gray-500">Số lượng phòng</div>
                        </div>
                        <div className="flex items-center gap-3">
                          <button
                            onClick={() => setRooms(Math.max(1, rooms - 1))}
                            className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-gray-50 dark:hover:bg-gray-800 text-gray-600 dark:text-gray-400 disabled:opacity-50"
                            disabled={rooms <= 1}
                          >
                            -
                          </button>
                          <span className="w-4 text-center font-medium text-gray-900 dark:text-gray-100">{rooms}</span>
                          <button
                            onClick={() => setRooms(rooms + 1)}
                            className="w-8 h-8 rounded-full flex items-center justify-center hover:bg-gray-50 dark:hover:bg-gray-800 text-gray-600 dark:text-gray-400"
                          >
                            +
                          </button>
                        </div>
                      </div>
                    </div>
                  )}
                </div>
              </div>

              <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between mt-4 gap-4">
                <div className="flex items-center gap-2">
                  <div className="relative" ref={filterDropdownRef}>
                    <button
                      onClick={() => setShowFilterDropdown(!showFilterDropdown)}
                      className="flex items-center gap-2 bg-white dark:bg-surface rounded-[8px] px-4 py-2 hover:bg-gray-50 dark:hover:bg-gray-800 transition-colors"
                    >
                      <Filter className="w-4 h-4" />
                      <span className="text-[0.875rem] font-medium text-gray-700 dark:text-gray-300">Bộ lọc</span>
                      <ChevronDown className="w-4 h-4 text-gray-500" />
                    </button>

                    {/* Filter Dropdown */}
                    {showFilterDropdown && (
                      <div className="absolute top-12 left-0 z-50 w-64 bg-white dark:bg-surface rounded-[8px] shadow-xl p-4">
                        <h3 className="font-bold text-gray-900 dark:text-gray-100 mb-3 pb-2">Bộ lọc phổ biến</h3>
                        <div className="space-y-3">
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" id="only-homes" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Chỉ nhà nguyên căn</span>
                          </label>
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Bãi biển riêng</span>
                          </label>
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Hồ bơi</span>
                          </label>
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Bao gồm bữa sáng</span>
                          </label>
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Giá dưới 1 triệu</span>
                          </label>
                          <label className="flex items-center gap-2 cursor-pointer">
                            <input type="checkbox" className="w-4 h-4 rounded text-primary-600 focus:ring-primary-500" />
                            <span className="text-sm text-gray-700 dark:text-gray-300">Đánh giá 4 sao trở lên</span>
                          </label>
                        </div>
                      </div>
                    )}
                  </div>
                  
                  <div className="relative" ref={cityDropdownRef}>
                    <button
                      onClick={() => setShowCityDropdown(!showCityDropdown)}
                      className="flex items-center gap-2 bg-white dark:bg-surface rounded-[8px] px-4 py-2 hover:bg-gray-50 dark:hover:bg-gray-800 transition-colors"
                    >
                      <MapPin className="w-4 h-4 text-primary-600" />
                      <span className="text-[0.875rem] font-medium text-gray-700 dark:text-gray-300">Thành phố</span>
                      <ChevronDown className="w-4 h-4 text-gray-500" />
                    </button>
                    
                    {/* City Dropdown */}
                    {showCityDropdown && (
                      <div className="absolute top-12 left-0 z-50 w-56 bg-white dark:bg-surface rounded-[8px] shadow-xl p-2 max-h-[300px] overflow-y-auto">
                        <div className="text-xs font-bold text-gray-500 uppercase px-3 py-2">Điểm đến phổ biến</div>
                        {['Đà Nẵng', 'Hà Nội', 'Hồ Chí Minh', 'Nha Trang', 'Đà Lạt', 'Phú Quốc', 'Vũng Tàu', 'Hội An'].map(city => (
                          <button
                            key={city}
                            onClick={() => {
                              setSearchQuery(city);
                              setShowCityDropdown(false);
                            }}
                            className="w-full text-left px-3 py-2 text-[0.875rem] font-medium text-gray-700 dark:text-gray-300 hover:bg-gray-100 dark:hover:bg-gray-800 rounded-lg transition-colors flex items-center gap-2"
                          >
                            <MapPin className="w-4 h-4 text-gray-400" />
                            {city}
                          </button>
                        ))}
                      </div>
                    )}
                  </div>
                </div>

                <div className="flex flex-col sm:flex-row items-center gap-4 w-full sm:w-auto">
                  <button
                    onClick={() => setAiModalOpen(true)}
                    className="bg-primary-600 hover:bg-primary-700 text-white font-bold py-2 px-6 rounded-[8px] text-[1rem] shadow-sm hover:shadow-md transition-all w-full sm:w-auto"
                  >
                    ✨ Tìm bằng AI
                  </button>
                  <button className="btn-primary font-bold py-2 px-10 rounded-[8px] text-[1rem] transition-colors w-full sm:w-auto shadow-md">
                    Tìm phòng
                  </button>
                </div>
              </div>
            </div>

            {/* Main Content: Property List */}
            <div className="w-full">
              {isLoading ? (
                <div className="flex justify-center py-20">
                  <div className="animate-spin rounded-full h-10 w-10"></div>
                </div>
              ) : error ? (
                <div className="text-center py-20 text-danger bg-white dark:bg-surface rounded-[8px]">Có lỗi khi tải dữ liệu.</div>
              ) : properties?.length === 0 ? (
                <div className="text-center py-20 text-muted bg-white dark:bg-surface rounded-[8px]">Không tìm thấy kết quả nào.</div>
              ) : (
                <div className="flex flex-col gap-6">
                  {properties?.map((property: any) => (
                    <div key={property.propertyId} className="bg-white dark:bg-surface rounded-[8px] overflow-hidden shadow-sm hover:shadow-md transition-shadow flex flex-col">

                      {/* Top: Image */}
                      <div className="w-full relative aspect-[16/9] sm:aspect-[21/9] bg-gray-100 dark:bg-bg">
                        {property.propertyImages?.length > 0 ? (
                          /* eslint-disable-next-line @next/next/no-img-element */
                          <img
                            src={property.propertyImages[0].imageUrl.startsWith('http') ? property.propertyImages[0].imageUrl : `${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}${property.propertyImages[0].imageUrl}`}
                            alt={property.name}
                            className="w-full h-full object-cover"
                          />
                        ) : (
                          <div className="w-full h-full flex items-center justify-center">
                            <Building2 className="w-12 h-12 text-gray-300" />
                          </div>
                        )}

                        {/* Heart Icon */}
                        <button className="absolute top-4 right-4 w-9 h-9 bg-white rounded-full flex items-center justify-center shadow-md hover:bg-gray-50 transition-colors">
                          <Heart className="w-5 h-5 text-gray-600" />
                        </button>
                      </div>

                      {/* Bottom Container */}
                      <div className="p-5 flex flex-col">

                        {/* Info */}
                        <div className="flex justify-between items-start gap-4">
                          <div className="flex-1">
                            <h3 className="font-bold text-xl text-gray-900 dark:text-gray-100 line-clamp-1 leading-tight">
                              {property.name}
                            </h3>

                            {/* Stars */}
                            <div className="flex items-center gap-0.5 mt-1.5 text-yellow-400 fill-yellow-400">
                              <Star className="w-3.5 h-3.5 fill-current" />
                              <Star className="w-3.5 h-3.5 fill-current" />
                              <Star className="w-3.5 h-3.5 fill-current" />
                              <Star className="w-3.5 h-3.5 fill-current" />
                            </div>

                            <div className="flex items-start gap-1.5 text-gray-600 dark:text-gray-400 text-sm mt-2">
                              <MapPin className="w-4 h-4 shrink-0 text-primary-600 mt-0.5" />
                              <span className="line-clamp-1">{property.address}</span>
                            </div>
                          </div>

                          <div className="text-right shrink-0">
                            <span className="text-[0.75rem] text-gray-500 mb-1 block">Giá mỗi đêm</span>
                            <div className="text-red-600 dark:text-red-500 font-black flex items-start justify-end">
                              <span className="text-2xl leading-none">
                                {formatPrice(property.pricePerNight)}
                              </span>
                              <span className="text-sm underline ml-1 leading-none">đ</span>
                            </div>
                          </div>
                        </div>

                        {property.propertyType && (
                          <div className="mt-3 flex flex-wrap gap-2">
                            <span className="inline-block px-2.5 py-1 bg-primary-50 dark:bg-primary-900/30 text-primary-700 dark:text-primary-400 text-xs font-medium rounded-md">
                              {property.propertyType}
                            </span>
                            {property.depositPercentage > 0 && (
                              <span className="inline-block px-2.5 py-1 bg-amber-50 dark:bg-amber-900/30 text-amber-700 dark:text-amber-400 text-xs font-medium rounded-md">
                                Cọc {property.depositPercentage}%
                              </span>
                            )}
                            {property.isFreeCancellation !== undefined && (
                              <span className={`inline-block px-2.5 py-1 text-xs font-medium rounded-md ${property.isFreeCancellation ? 'bg-green-50 dark:bg-green-900/30 text-green-700 dark:text-green-400 ' : 'bg-red-50 dark:bg-red-900/30 text-red-700 dark:text-red-400 '}`}>
                                {property.isFreeCancellation ? 'Miễn phí hủy' : 'Hủy có phí'}
                              </span>
                            )}
                          </div>
                        )}

                        <div className="mt-4 flex items-center gap-3 text-xs text-gray-500 pt-4">
                          <span className="font-medium">{property.maxGuests || 1} khách</span>
                          <span className="w-1 h-1 rounded-full bg-gray-300"></span>
                          <span className="font-medium">{property.bedrooms || 1} PN</span>
                          <span className="w-1 h-1 rounded-full bg-gray-300"></span>
                          <span className="font-medium">{property.bathrooms || 1} PT</span>
                          {property.availableRooms !== undefined && (
                            <>
                              <span className="w-1 h-1 rounded-full bg-gray-300"></span>
                              <span className="font-bold text-green-600 dark:text-green-400">Còn {property.availableRooms} phòng trống</span>
                            </>
                          )}

                          <button
                            onClick={() => { setBookingTripId(undefined); setSelectedProperty(property) }}
                            className="ml-auto btn-primary font-bold py-2 px-5 rounded-lg text-sm transition-colors shadow-sm"
                          >
                            Xem phòng
                          </button>
                        </div>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          </>
        )}

        {activeTab === 'myBookings' && (
          <div className="bg-white dark:bg-surface rounded-[8px] overflow-hidden">

            {/* Booking Status Tabs */}
            {/* Booking Status Tabs */}
            <div className="p-4 sm:p-6 pb-2">
              <div className="flex bg-bg dark:bg-white/5 rounded-[8px] p-1 gap-1">
                <button
                  onClick={() => setBookingStatusTab('Pending')}
                  className={`flex-1 py-2.5 px-4 text-center text-sm sm:text-[0.9375rem] font-bold rounded-[8px] transition-all duration-300 interactive ${bookingStatusTab === 'Pending' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white shadow-sm' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10' }`}
                >
                  Chờ thanh toán
                </button>
                <button
                  onClick={() => setBookingStatusTab('Confirmed')}
                  className={`flex-1 py-2.5 px-4 text-center text-sm sm:text-[0.9375rem] font-bold rounded-[8px] transition-all duration-300 interactive ${bookingStatusTab === 'Confirmed' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white shadow-sm' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10' }`}
                >
                  Hoàn tất
                </button>
                <button
                  onClick={() => setBookingStatusTab('Cancelled')}
                  className={`flex-1 py-2.5 px-4 text-center text-sm sm:text-[0.9375rem] font-bold rounded-[8px] transition-all duration-300 interactive ${bookingStatusTab === 'Cancelled' ? 'bg-primary-200 dark:bg-primary-500/20 text-gray-900 dark:text-white shadow-sm' : 'text-text-primary hover:bg-black/5 dark:hover:bg-white/10' }`}
                >
                  Đã hủy
                </button>
              </div>
            </div>

            {/* Toolbar */}
            <div className="flex flex-col sm:flex-row justify-between items-center py-4 px-6">
              <div className="flex items-center gap-2 rounded-md px-4 py-2.5 bg-bg dark:bg-white/5 dark:hover:bg-white/10 cursor-pointer transition-colors interactive">
                <Search className="w-4 h-4 text-gray-500" />
                <span className="text-sm text-gray-700 dark:text-gray-300 font-medium">Sắp xếp theo: Ngày nhận phòng</span>
                <ChevronDown className="w-4 h-4 text-gray-500" />
              </div>

              <div className="relative mt-3 sm:mt-0 w-full sm:w-auto flex items-center gap-2 rounded-md px-4 py-2.5 bg-bg dark:bg-white/5 dark:hover:bg-white/10 transition-colors interactive focus-within:ring-2 focus-within:ring-primary-500/20">
                <Search className="w-4 h-4 text-gray-400 shrink-0" />
                <input
                  type="text"
                  placeholder="Tìm kiếm theo mã đặt phòng..."
                  className="w-full sm:w-[250px] bg-transparent outline-none placeholder:text-gray-400 text-sm"
                />
              </div>
            </div>

            <div className="bg-[#f5f8fc] dark:bg-bg/20 min-h-[400px] p-6">
              {isBookingsLoading ? (
                <div className="py-20 flex justify-center">
                  <div className="animate-spin rounded-full h-8 w-8"></div>
                </div>
              ) : myBookings?.filter((b: any) => b.status === bookingStatusTab).length > 0 ? (
                <div className="space-y-4 max-w-4xl mx-auto">
                  {myBookings.filter((b: any) => b.status === bookingStatusTab).map((booking: any) => (
                    <div key={booking.bookingId} className="relative bg-white dark:bg-surface rounded-[8px] p-5 pt-9 flex flex-col md:flex-row justify-between gap-4 items-start md:items-stretch transition-shadow">
                      <span className={`absolute top-0 left-0 px-2.5 py-1 text-[0.6875rem] font-bold rounded-tl-xl rounded-br-xl whitespace-nowrap ${booking.status === 'Confirmed' ? 'bg-green-50 text-green-700 dark:bg-green-900/30 dark:text-green-400 ' : booking.status === 'Pending' ? 'bg-amber-50 text-amber-700 dark:bg-yellow-900/30 dark:text-yellow-400 ' : 'bg-red-50 text-red-700 dark:bg-red-900/30 dark:text-red-400 ' }`}>
                        {booking.status === 'Confirmed' ? 'Hoàn tất' :
                          booking.status === 'Pending' ? 'Chờ thanh toán' : 'Đã hủy'}
                      </span>
                      
                      <div>
                        <div className="flex items-start md:items-center gap-2 mb-1">
                          <span className="font-bold text-lg text-gray-900 dark:text-white line-clamp-2 md:line-clamp-none">{booking.propertyName}</span>
                        </div>
                        <span className="text-sm font-medium text-gray-500 mb-2 block">Mã đơn: #{booking.bookingId}</span>
                        {booking.propertyAddress && (
                          <div className="flex items-start gap-1.5 text-sm text-gray-500 mb-2">
                            <MapPin className="w-4 h-4 shrink-0 mt-0.5 text-gray-400" />
                            <span className="line-clamp-2">{booking.propertyAddress}</span>
                          </div>
                        )}
                        <div className="text-sm text-gray-500 flex items-center gap-4">
                          <span>Ngày nhận: {format(new Date(booking.checkInDate), 'dd/MM/yyyy')}</span>
                          <span>Ngày trả: {format(new Date(booking.checkOutDate), 'dd/MM/yyyy')}</span>
                        </div>
                        <div className="text-sm text-gray-500 mt-1">
                          Khách: {booking.customerName} - {booking.customerPhone}
                        </div>
                      </div>

                      <div className="text-right flex flex-col items-end">
                        <div className="text-sm text-gray-500 mb-1">Tổng tiền</div>
                        <div className="text-xl font-bold text-primary-600">{formatPrice(booking.totalPrice)} ₫</div>
                        {booking.status === 'Pending' && (
                          <div className="mt-auto pt-3 flex flex-col gap-2 w-full">
                            <button
                              onClick={() => router.push(`/payment/${booking.bookingId}`)}
                              className="btn-primary font-bold py-2.5 px-4 rounded-[8px] text-sm transition-all w-full whitespace-nowrap"
                            >
                              Thanh toán cọc ({formatPrice(booking.depositAmount)} ₫)
                            </button>
                            <button
                              onClick={() => handleCancelBooking(booking.bookingId)}
                              className="bg-red-100 dark:bg-red-900/40 text-red-600 dark:text-red-400 hover:bg-red-200 dark:hover:bg-red-900/60 font-bold py-2.5 px-8 rounded-[8px] text-sm transition-all self-end whitespace-nowrap"
                            >
                              Hủy phòng
                            </button>
                          </div>
                        )}
                        {booking.status === 'Confirmed' && (
                          <div className="mt-auto pt-3 flex flex-col gap-2 w-full">
                            <button
                              onClick={() => booking.itineraryId ? router.push("/trips/" + booking.itineraryId) : setAddToTripBooking(booking)}
                              className="bg-teal-500 hover:bg-teal-600 text-white font-bold py-2.5 px-4 rounded-[8px] text-sm transition-all w-full flex items-center justify-center gap-1.5 whitespace-nowrap"
                            >
                              <Plus className="w-4 h-4" /> {booking.itineraryId ? "Mở chuyến đi" : "Thêm vào chuyến đi"}
                            </button>
                            <button
                              onClick={() => handleCancelBooking(booking.bookingId)}
                              className="bg-red-100 dark:bg-red-900/40 text-red-600 dark:text-red-400 hover:bg-red-200 dark:hover:bg-red-900/60 font-bold py-2.5 px-8 rounded-[8px] text-sm transition-all self-end whitespace-nowrap"
                            >
                              Hủy phòng
                            </button>
                          </div>
                        )}
                      </div>
                    </div>
                  ))}
                </div>
              ) : (
                <div className="flex flex-col items-center justify-center pt-12 pb-20">
                  <div className="relative mb-8 w-40 h-40">
                    <div className="absolute inset-0 bg-primary-200 dark:bg-primary-900/30 rounded-full flex items-center justify-center overflow-hidden">
                      <Globe2 className="w-24 h-24 text-primary-500 opacity-90" />
                    </div>
                    <Plane className="absolute top-4 right-4 w-10 h-10 text-primary-800 dark:text-primary-400 rotate-[45deg]" />
                  </div>

                  <h3 className="text-[1.375rem] font-bold text-gray-900 dark:text-white mb-3 text-center max-w-md">
                    Chào {profile?.fullName || profile?.username || customerName}. Quý khách không có đặt chỗ {bookingStatusTab === 'Pending' ? 'chờ thanh toán' : bookingStatusTab === 'Confirmed' ? 'nào hoàn tất' : 'nào đã hủy'}
                  </h3>
                  <p className="text-gray-500 text-[0.9375rem] mb-12">Lên kế hoạch cho chuyến đi tiếp theo!</p>

                  <div className="flex justify-center w-full max-w-2xl">
                    <button onClick={() => setActiveTab('search')} className="bg-white dark:bg-surface rounded-[8px] p-6 w-full sm:w-[220px] flex flex-col items-center justify-center gap-4 transition-all interactive">
                      <div className="w-14 h-14 bg-primary-50 dark:bg-primary-900/20 rounded-[8px] flex items-center justify-center">
                        <Building2 className="w-7 h-7 text-primary-600" />
                      </div>
                      <span className="text-[0.9375rem] font-bold text-primary-600 text-center">Tìm chỗ<br />nghỉ?</span>
                    </button>
                  </div>
                </div>
              )}
            </div>
          </div>
        )}

      </div>

      {/* Booking Modal */}
      {selectedProperty && (
        <div className="fixed inset-0 z-[100] flex items-center justify-center p-4 sm:p-6">
          <div className="absolute inset-0 bg-black/40" onClick={() => { setSelectedProperty(null); setBookingStep(1); }}></div>
          <div className="relative bg-surface w-full max-w-md rounded-modal shadow-2xl p-6 md:p-8 animate-in fade-in zoom-in-95 duration-200 max-h-[90vh] overflow-y-auto">
            <h2 className="text-2xl font-black text-text-primary mb-2">Đặt phòng</h2>
            <p className="text-text-secondary mb-6 font-medium">{selectedProperty.name}</p>
            {provinceMismatch && (
              <p role="status" className="mb-4 rounded-lg border border-amber-500/50 bg-amber-500/10 px-3 py-2 text-sm text-amber-800 dark:text-amber-200">
                Chuyến đi ở <strong>{provinceMismatch.trip}</strong>, còn chỗ ở thuộc <strong>{provinceMismatch.property}</strong>.
                Bạn vẫn có thể đặt phòng nếu đây là lựa chọn của bạn.
              </p>
            )}
            {bookingTrip && !getProvinceName(bookingTrip.provinceCode) && (
              <p role="status" className="mb-4 rounded-lg border border-amber-500/50 bg-amber-500/10 px-3 py-2 text-sm text-amber-800 dark:text-amber-200">
                Chuyến đi chưa có tỉnh/thành phố. Hãy bổ sung trong Chuyến đi → Chỉnh sửa để đối chiếu với chỗ ở.
              </p>
            )}
            {bookingDateWarning && (
              <p role="status" className="mb-4 rounded-lg border border-amber-500/50 bg-amber-500/10 px-3 py-2 text-sm text-amber-800 dark:text-amber-200">
                <strong>{bookingDateWarning}</strong>{' '}
                {bookingTrip ? 'Hãy kiểm tra lại ngày của chuyến hoặc chọn chuyến khác.' : 'Hãy kiểm tra lại ngày đã chọn.'}
              </p>
            )}

            {bookingStep === 1 ? (
              <>
                <div className="space-y-4">
                  <div>
                    <label htmlFor="booking-trip" className="mb-2 block text-sm font-bold">Chuyến đi (tùy chọn)</label>
                    <select
                      id="booking-trip"
                      className="input w-full"
                      value={bookingTripId ?? ''}
                      onChange={event => setBookingTripId(event.target.value ? Number(event.target.value) : undefined)}
                    >
                      <option value="">Không gắn với chuyến đi</option>
                      {bookingTrips?.map(trip => (
                        <option key={trip.itineraryId} value={trip.itineraryId}>{trip.title}</option>
                      ))}
                    </select>
                    {loadingBookingTrips && <p className="mt-2 text-sm text-text-secondary">Đang tải chuyến đi…</p>}
                    {bookingTripsError && <p className="mt-2 text-sm text-text-secondary">Chưa tải được danh sách chuyến đi.</p>}
                    {bookingTrips?.length === 0 && <p className="mt-2 text-sm text-text-secondary">Chỉ hiển thị chuyến bạn sở hữu và có ít nhất hai ngày đã xác định.</p>}
                  </div>

                  <div>
                    <label className="block text-sm font-bold text-text-primary mb-2">Ngày nhận & trả phòng</label>
                    <div className="bg-bg rounded-[8px] p-3 flex items-center text-sm">
                      <CalendarIcon className="w-5 h-5 text-muted mr-3 shrink-0" />
                      <span className="font-bold flex-1 text-center">{format(bookingCheckIn, 'dd/MM/yyyy')}</span>
                      <span className="mx-2 text-muted">-</span>
                      <span className="font-bold flex-1 text-center">{format(bookingCheckOut, 'dd/MM/yyyy')}</span>
                    </div>
                    <p className="text-xs text-muted mt-2">
                      {bookingTrip ? 'Ngày được lấy từ ngày đầu và ngày cuối của chuyến.' : 'Để đổi ngày, hãy chọn lại ở thanh tìm kiếm bên ngoài.'}
                    </p>
                  </div>

                  {bookingNights > 0 && (
                    <div className="bg-primary-50 dark:bg-primary-900/20 rounded-[8px] p-4 mt-4">
                      <div className="flex justify-between items-center mb-1">
                        <span className="text-text-secondary text-sm">Giá mỗi đêm</span>
                        <span className="font-bold">{formatPrice(selectedProperty.pricePerNight)} đ</span>
                      </div>
                      <div className="flex justify-between items-center mb-2">
                        <span className="text-text-secondary text-sm">Số đêm</span>
                        <span className="font-bold">
                          {bookingNights}
                        </span>
                      </div>
                      <div className="h-px bg-primary-200 dark:bg-primary-800/50 w-full my-2"></div>
                      <div className="flex justify-between items-center mb-2">
                        <span className="font-bold text-primary-700 dark:text-primary-400">Tổng cộng</span>
                        <span className="text-xl font-black text-primary-700 dark:text-primary-400">
                          {formatPrice(selectedProperty.pricePerNight * bookingNights)} đ
                        </span>
                      </div>
                      {selectedProperty.depositPercentage > 0 && (
                        <div className="flex justify-between items-center pt-2">
                          <span className="font-bold text-amber-600 dark:text-amber-500">Cọc trước ({selectedProperty.depositPercentage}%)</span>
                          <span className="text-lg font-black text-amber-600 dark:text-amber-500">
                            {formatPrice((selectedProperty.pricePerNight * bookingNights) * selectedProperty.depositPercentage / 100)} đ
                          </span>
                        </div>
                      )}
                      {selectedProperty.isFreeCancellation !== undefined && (
                        <div className="mt-2 text-xs font-medium">
                          {selectedProperty.isFreeCancellation ? (
                            <span className="text-green-600 dark:text-green-400 flex items-center gap-1"><Check className="w-3 h-3" /> Miễn phí hủy phòng</span>
                          ) : (
                            <span className="text-red-600 dark:text-red-400 flex items-center gap-1"><span className="w-1 h-1 rounded-full bg-red-600" /> Không hoàn tiền cọc khi hủy</span>
                          )}
                        </div>
                      )}
                    </div>
                  )}
                </div>

                <div className="mt-8 flex gap-3">
                  <button
                    onClick={() => { setSelectedProperty(null); setBookingStep(1); }}
                    className="flex-1 py-3 px-4 rounded-[8px] font-bold bg-bg text-text-primary hover:bg-border/50 transition-colors"
                  >
                    Hủy
                  </button>
                  <button
                    onClick={() => setBookingStep(2)}
                    disabled={bookingNights <= 0 || Boolean(bookingTripId && !bookingTrip)}
                    className="flex-[2] py-3 px-4 rounded-[8px] btn-primary font-bold flex items-center justify-center gap-2 shadow-sm"
                  >
                    Tiếp tục
                  </button>
                </div>
              </>
            ) : (
              <>
                <div className="space-y-4">
                  <div>
                    <label className="block text-sm font-bold text-text-primary mb-1">Họ và tên</label>
                    <input
                      type="text"
                      value={customerName}
                      onChange={e => setCustomerName(e.target.value)}
                      placeholder="Nhập họ và tên"
                      className="w-full bg-bg rounded-[8px] px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-primary-500"
                    />
                  </div>
                  <div>
                    <label className="block text-sm font-bold text-text-primary mb-1">Số điện thoại</label>
                    <input
                      type="tel"
                      value={customerPhone}
                      onChange={e => setCustomerPhone(e.target.value)}
                      placeholder="Nhập số điện thoại"
                      className="w-full bg-bg rounded-[8px] px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-primary-500"
                    />
                  </div>
                  <div>
                    <label className="block text-sm font-bold text-text-primary mb-1">Email</label>
                    <input
                      type="email"
                      value={customerEmail}
                      onChange={e => setCustomerEmail(e.target.value)}
                      placeholder="Nhập email"
                      className="w-full bg-bg rounded-[8px] px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-primary-500"
                    />
                  </div>

                  {selectedProperty.depositPercentage > 0 && (
                    <div className="bg-amber-50 dark:bg-amber-900/20 rounded-[8px] p-4 mt-4">
                      <p className="text-amber-800 dark:text-amber-400 text-sm font-medium mb-1">Số tiền phải cọc ({selectedProperty.depositPercentage}%)</p>
                      <p className="text-amber-600 dark:text-amber-500 text-xl font-black">
                        {formatPrice((selectedProperty.pricePerNight * bookingNights) * selectedProperty.depositPercentage / 100)} đ
                      </p>
                    </div>
                  )}
                </div>

                <div className="mt-8 flex gap-3">
                  <button
                    onClick={() => setBookingStep(1)}
                    className="flex-1 py-3 px-4 rounded-[8px] font-bold bg-bg text-text-primary hover:bg-border/50 transition-colors"
                  >
                    Quay lại
                  </button>
                  <button
                    onClick={handleBook}
                    disabled={isBooking || !customerName || !customerPhone}
                    className="flex-[2] py-3 px-4 rounded-[8px] btn-primary font-bold flex items-center justify-center gap-2 shadow-sm"
                  >
                    {isBooking ? (
                      <div className="animate-spin rounded-full h-5 w-5"></div>
                    ) : (
                      <>
                        <Check className="w-5 h-5" />
                        Xác nhận thông tin
                      </>
                    )}
                  </button>
                </div>
              </>
            )}
          </div>
        </div>
      )}

      {/* Create Modal */}
      <CreatePropertyModal
        open={createModalOpen}
        onClose={() => setCreateModalOpen(false)}
        onSuccess={() => mutate()}
      />

      {/* AI Search Modal */}
      <AiSearchHotelModal
        open={aiModalOpen}
        onClose={() => setAiModalOpen(false)}
        onSearch={(city, guestsCount, options) => {
          setSearchQuery(city)
          setDebouncedQuery(city)
          setGuests(guestsCount)
          setRooms(Math.ceil(guestsCount / 2))
          if (options.nearCenter || options.betweenAttractions) {
            toast.success("Đã ưu tiên hiển thị theo yêu cầu AI")
          }
          setIsAiSearching(true)
        }}
      />
      {/* Add To Trip Modal */}
      {addToTripBooking && (
        <AddToTripModal
          bookingId={addToTripBooking.bookingId}
          propertyName={addToTripBooking.propertyName}
          propertyAddress={addToTripBooking.propertyAddress || addToTripBooking.propertyName}
          onClose={() => setAddToTripBooking(null)}
          onSuccess={() => {
            mutate()
            setAddToTripBooking(null)
          }}
        />
      )}
    </AppLayout>
  )
}
