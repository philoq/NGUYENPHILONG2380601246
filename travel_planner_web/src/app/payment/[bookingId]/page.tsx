'use client'

import React, { useState } from 'react'
import { useParams, useRouter } from 'next/navigation'
import useSWR from 'swr'
import { fetcher, getToken } from '@/lib/api'
import AppLayout from '@/components/layout/AppLayout'
import { CheckCircle2, ChevronLeft, Building2, MapPin, Calendar, Clock, CreditCard, Loader2 } from 'lucide-react'
import { format } from 'date-fns'
import toast from 'react-hot-toast'

export default function PaymentPage() {
  const params = useParams()
  const router = useRouter()
  const bookingId = params.bookingId
  const [isConfirming, setIsConfirming] = useState(false)

  const { data: booking, error, isLoading } = useSWR(bookingId ? `/bookings/${bookingId}` : null, fetcher)

  const formatPrice = (price: number) => {
    return new Intl.NumberFormat('vi-VN').format(price)
  }

  if (isLoading) {
    return (
      <AppLayout maxWidth="max-w-[800px]">
        <div className="py-20 flex justify-center">
          <div className="animate-spin rounded-full h-10 w-10"></div>
        </div>
      </AppLayout>
    )
  }

  if (error || !booking) {
    return (
      <AppLayout maxWidth="max-w-[800px]">
        <div className="py-20 text-center text-red-500">
          Không tìm thấy thông tin đặt phòng hoặc có lỗi xảy ra.
        </div>
      </AppLayout>
    )
  }

  const handleConfirmPayment = async () => {
    setIsConfirming(true)
    try {
      const token = getToken()
      const res = await fetch(`${process.env.NEXT_PUBLIC_API_URL?.replace('/api', '') || 'http://localhost:5004'}/api/bookings/${bookingId}/confirm`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${token}`
        }
      })

      if (!res.ok) {
        const errorData = await res.json().catch(() => ({}))
        throw new Error(errorData.message || 'Xác nhận thanh toán thất bại')
      }

      toast.success(booking.itineraryId ? "Đã mô phỏng thanh toán và cập nhật chuyến đi." : "Đã mô phỏng thanh toán.")
      router.push('/properties?tab=myBookings&status=Confirmed')
    } catch (error: any) {
      toast.error(error.message || "Có lỗi xảy ra")
    } finally {
      setIsConfirming(false)
    }
  }

  return (
    <AppLayout maxWidth="max-w-[800px]">
      <div className="py-8 px-4 max-w-[800px] mx-auto min-h-[80vh]">
        <button 
          onClick={() => router.push('/properties')}
          className="flex items-center text-sm font-medium text-gray-500 hover:text-gray-900 dark:hover:text-gray-100 mb-6 transition-colors"
        >
          <ChevronLeft className="w-4 h-4 mr-1" />
          Quay lại danh sách phòng
        </button>

        <div className="bg-white dark:bg-surface rounded-2xl shadow-sm overflow-hidden">
          {/* Header */}
          <div className="bg-blue-600 p-6 text-white text-center">
            <CheckCircle2 className="w-16 h-16 mx-auto mb-4 text-white/90" />
            <h1 className="text-2xl font-black mb-2">Đơn đặt phòng đã được tạo!</h1>
            <p className="text-blue-100">Mã đơn: #{booking.bookingId}</p>
          </div>

          <div className="p-6 md:p-8 flex flex-col md:flex-row gap-8">
            {/* Booking Details */}
            <div className="flex-1">
              <h2 className="text-lg font-bold text-gray-900 dark:text-gray-100 mb-4 pb-2">Thông tin đặt phòng</h2>
              
              <div className="space-y-4">
                <div className="flex items-start gap-3">
                  <Building2 className="w-5 h-5 text-gray-400 shrink-0 mt-0.5" />
                  <div>
                    <p className="text-sm text-gray-500">Nơi lưu trú</p>
                    <p className="font-bold text-gray-900 dark:text-gray-100">{booking.propertyName}</p>
                  </div>
                </div>

                <div className="flex items-start gap-3">
                  <Calendar className="w-5 h-5 text-gray-400 shrink-0 mt-0.5" />
                  <div>
                    <p className="text-sm text-gray-500">Thời gian</p>
                    <p className="font-bold text-gray-900 dark:text-gray-100">
                      {format(new Date(booking.checkInDate), 'dd/MM/yyyy')} - {format(new Date(booking.checkOutDate), 'dd/MM/yyyy')}
                    </p>
                  </div>
                </div>
                
                <div className="flex items-start gap-3">
                  <Clock className="w-5 h-5 text-gray-400 shrink-0 mt-0.5" />
                  <div>
                    <p className="text-sm text-gray-500">Trạng thái</p>
                    <p className="font-bold text-amber-600 bg-amber-50 dark:bg-amber-900/20 px-2 py-0.5 rounded-md inline-block text-xs mt-1">
                      Chờ thanh toán cọc
                    </p>
                  </div>
                </div>
              </div>

              <h2 className="text-lg font-bold text-gray-900 dark:text-gray-100 mb-4 pb-2 mt-8">Thông tin khách hàng</h2>
              
              <div className="space-y-3">
                <div className="flex justify-between">
                  <span className="text-gray-500 text-sm">Họ và tên:</span>
                  <span className="font-medium text-gray-900 dark:text-gray-100">{booking.customerName}</span>
                </div>
                <div className="flex justify-between">
                  <span className="text-gray-500 text-sm">Số điện thoại:</span>
                  <span className="font-medium text-gray-900 dark:text-gray-100">{booking.customerPhone}</span>
                </div>
                <div className="flex justify-between">
                  <span className="text-gray-500 text-sm">Email:</span>
                  <span className="font-medium text-gray-900 dark:text-gray-100">{booking.customerEmail}</span>
                </div>
              </div>
            </div>

            <div className="w-full md:w-[320px] shrink-0 bg-gray-50 dark:bg-bg rounded-xl p-6 text-center">
              <h3 className="font-bold text-gray-900 dark:text-gray-100 mb-2 flex items-center justify-center gap-2">
                <CreditCard className="w-5 h-5 text-blue-600" />
                Tiền cọc
              </h3>
              <p className="text-2xl font-black text-blue-600 dark:text-blue-400">
                {formatPrice(booking.depositAmount)} đ
              </p>
              {booking.status === 'Pending' && booking.demoPaymentAvailable && (
                <button
                  onClick={handleConfirmPayment}
                  disabled={isConfirming}
                  className="w-full mt-6 py-3 px-4 rounded-xl font-bold bg-blue-600 text-white flex items-center justify-center gap-2 disabled:opacity-70"
                >
                  {isConfirming && <Loader2 className="w-5 h-5 animate-spin" />}
                  Mô phỏng thanh toán
                </button>
              )}
              {booking.status === 'Pending' && !booking.demoPaymentAvailable && (
                <p className="mt-4 text-sm text-gray-500">Chưa có phương thức thanh toán khả dụng.</p>
              )}
              {booking.itinerarySyncedAt && booking.itineraryId && (
                <button type="button" className="mt-4 font-bold text-blue-600" onClick={() => router.push('/trips/' + booking.itineraryId)}>
                  Mở chuyến đi đã cập nhật
                </button>
              )}
            </div>
          </div>
        </div>
      </div>
    </AppLayout>
  )
}
