'use client'
import { useState } from 'react'
import { History, Search, Calendar, User, Building2, CheckCircle2, Clock, XCircle } from 'lucide-react'
import { bookingApi } from '@/lib/api'
import useSWR from 'swr'


export default function HostTransactionsPage() {
  const { data: transactions, error, isLoading } = useSWR('/Bookings/Host/Transactions', bookingApi.getHostTransactions)
  const [searchTerm, setSearchTerm] = useState('')

  if (isLoading) return <div className="p-8 text-center text-text-secondary"><span className="animate-spin inline-block w-6 h-6 rounded-full" /></div>
  if (error) return <div className="p-8 text-center text-danger">Lỗi tải dữ liệu: {error.message}</div>

  const formatMoney = (amount: number) => {
    return new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(amount)
  }

  const formatDate = (dateString: string) => {
    if (!dateString) return 'N/A'
    const date = new Date(dateString)
    return date.toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric' })
  }

  const formatDateTime = (dateString: string) => {
    if (!dateString) return 'N/A'
    const date = new Date(dateString)
    return date.toLocaleString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
  }

  const getStatusBadge = (status: string) => {
    switch (status?.toLowerCase()) {
      case 'confirmed':
        return <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-success/10 text-success text-xs font-bold"><CheckCircle2 className="w-3 h-3" /> Đã xác nhận</span>
      case 'pending':
        return <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-warning/10 text-warning text-xs font-bold"><Clock className="w-3 h-3" /> Đang chờ</span>
      case 'cancelled':
      case 'failed':
        return <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-danger/10 text-danger text-xs font-bold"><XCircle className="w-3 h-3" /> Đã huỷ</span>
      default:
        return <span className="inline-flex items-center gap-1 px-2.5 py-1 rounded-full bg-border text-text-secondary text-xs font-bold">{status}</span>
    }
  }

  const filteredTransactions = transactions?.filter((tx: any) => 
    tx.propertyName?.toLowerCase().includes(searchTerm.toLowerCase()) || 
    tx.customerName?.toLowerCase().includes(searchTerm.toLowerCase()) ||
    tx.bookingId.toString().includes(searchTerm)
  ) || []

  return (
    <div className="p-4 sm:p-6 lg:p-8 space-y-6">
      <div className="flex flex-col sm:flex-row items-start sm:items-center justify-between gap-4">
        <div>
          <h1 className="text-2xl font-black text-text-primary">Lịch sử giao dịch</h1>
          <p className="text-text-secondary text-sm mt-1">Quản lý các lượt đặt phòng và trạng thái thanh toán.</p>
        </div>
        
        <div className="relative w-full sm:w-64">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 w-4 h-4 text-text-tertiary" />
          <input 
            type="text" 
            placeholder="Tìm mã, khách, nhà..." 
            value={searchTerm}
            onChange={(e) => setSearchTerm(e.target.value)}
            className="input pl-9 w-full text-sm"
          />
        </div>
      </div>

      <div className="bg-surface rounded-2xl overflow-hidden shadow-sm">
        <div className="overflow-x-auto">
          <table className="w-full text-left text-sm whitespace-nowrap">
            <thead className="bg-bg text-text-secondary font-bold">
              <tr>
                <th className="px-6 py-4">Mã Đặt</th>
                <th className="px-6 py-4">Khách Hàng</th>
                <th className="px-6 py-4">Nhà/Phòng</th>
                <th className="px-6 py-4">Thời Gian Ở</th>
                <th className="px-6 py-4">Tổng Tiền</th>
                <th className="px-6 py-4">Trạng Thái</th>
                <th className="px-6 py-4">Ngày Tạo</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-border">
              {filteredTransactions.length === 0 ? (
                <tr>
                  <td colSpan={7} className="px-6 py-12 text-center text-text-secondary">
                    <History className="w-10 h-10 mx-auto mb-3 text-text-tertiary" />
                    <p>Không tìm thấy giao dịch nào phù hợp.</p>
                  </td>
                </tr>
              ) : (
                filteredTransactions.map((tx: any) => (
                  <tr key={tx.bookingId} className="hover:bg-bg/50 transition-colors">
                    <td className="px-6 py-4 font-bold text-text-primary">
                      #{tx.bookingId}
                    </td>
                    <td className="px-6 py-4">
                      <div className="flex items-center gap-2">
                        <div className="w-6 h-6 bg-primary-200 rounded-full flex items-center justify-center">
                          <User className="w-3 h-3 text-primary-600" />
                        </div>
                        <span className="font-medium">{tx.customerName}</span>
                      </div>
                    </td>
                    <td className="px-6 py-4">
                      <div className="flex items-center gap-2 max-w-[200px]">
                        <Building2 className="w-4 h-4 text-text-tertiary shrink-0" />
                        <span className="truncate">{tx.propertyName}</span>
                      </div>
                    </td>
                    <td className="px-6 py-4">
                      <div className="text-xs">
                        <div>{formatDate(tx.checkInDate)}</div>
                        <div className="text-text-tertiary">đến {formatDate(tx.checkOutDate)}</div>
                      </div>
                    </td>
                    <td className="px-6 py-4 font-black text-primary-600">
                      {formatMoney(tx.totalPrice)}
                    </td>
                    <td className="px-6 py-4">
                      {getStatusBadge(tx.status)}
                    </td>
                    <td className="px-6 py-4 text-text-secondary text-xs">
                      {formatDateTime(tx.createdAt)}
                    </td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  )
}
