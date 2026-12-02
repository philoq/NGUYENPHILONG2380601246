'use client'
import { useState } from 'react'
import { BarChart3, TrendingUp, DollarSign, Calendar } from 'lucide-react'
import { bookingApi } from '@/lib/api'
import useSWR from 'swr'

export default function HostRevenuePage() {
  const { data, error, isLoading } = useSWR('/Bookings/Host/Revenue', bookingApi.getHostRevenue)

  if (isLoading) return <div className="p-8 text-center text-text-secondary"><span className="animate-spin inline-block w-6 h-6 rounded-full" /></div>
  if (error) return <div className="p-8 text-center text-danger">Lỗi tải dữ liệu: {error.message}</div>

  const formatMoney = (amount: number) => {
    return new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(amount)
  }

  const totalRevenue = data?.totalRevenue || 0
  const monthlyData = data?.monthlyRevenue || []

  return (
    <div className="p-4 sm:p-6 lg:p-8 space-y-6">
      <div>
        <h1 className="text-2xl font-black text-text-primary">Thống kê doanh thu</h1>
        <p className="text-text-secondary text-sm mt-1">Tổng quan về thu nhập từ các cơ sở cho thuê của bạn.</p>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-3 gap-6">
        {/* Tổng doanh thu */}
        <div className="bg-gradient-to-br from-primary-500 to-primary-600 rounded-2xl p-6 text-white shadow-lg">
          <div className="flex items-center gap-4 mb-4">
            <div className="w-12 h-12 bg-white/20 rounded-xl flex items-center justify-center">
              <DollarSign className="w-6 h-6 text-white" />
            </div>
            <div>
              <p className="text-white/80 text-sm font-medium">Tổng doanh thu</p>
              <p className="text-2xl font-black">{formatMoney(totalRevenue)}</p>
            </div>
          </div>
          <div className="mt-4 pt-4 flex items-center gap-2 text-sm text-white/90">
            <TrendingUp className="w-4 h-4" />
            Doanh thu đã nhận
          </div>
        </div>
      </div>

      <div className="bg-surface rounded-2xl p-6 shadow-sm">
        <div className="flex items-center gap-3 mb-6">
          <BarChart3 className="w-6 h-6 text-primary-500" />
          <h2 className="text-xl font-bold text-text-primary">Doanh thu theo tháng</h2>
        </div>

        {monthlyData.length === 0 ? (
          <div className="text-center py-10 text-text-secondary">
            Chưa có dữ liệu doanh thu hàng tháng.
          </div>
        ) : (
          <div className="space-y-4">
            {monthlyData.map((item: any, index: number) => (
              <div key={index} className="flex items-center justify-between p-4 rounded-xl hover:bg-bg transition-colors">
                <div className="flex items-center gap-3">
                  <div className="w-10 h-10 bg-primary-50 rounded-full flex items-center justify-center">
                    <Calendar className="w-5 h-5 text-primary-600" />
                  </div>
                  <div>
                    <p className="font-bold text-text-primary">Tháng {item.month}/{item.year}</p>
                    <p className="text-xs text-text-secondary">Doanh thu ghi nhận</p>
                  </div>
                </div>
                <div className="font-black text-primary-600 text-lg">
                  {formatMoney(item.revenue)}
                </div>
              </div>
            ))}
          </div>
        )}
      </div>
    </div>
  )
}
