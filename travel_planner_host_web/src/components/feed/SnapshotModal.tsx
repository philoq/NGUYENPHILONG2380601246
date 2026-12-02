'use client'
import { useState, useEffect } from 'react'
import { X, MapPin, Clock, Receipt, Calendar } from 'lucide-react'
import toast from 'react-hot-toast'
import { itineraryApi } from '@/lib/api'
import { formatDate } from '@/lib/utils'

interface Props {
  open: boolean
  itineraryId: number
  onClose: () => void
}

export default function SnapshotModal({ open, itineraryId, onClose }: Props) {
  const [data, setData] = useState<any>(null)
  const [loading, setLoading] = useState(false)
  const [activeTab, setActiveTab] = useState<'schedule' | 'expenses'>('schedule')

  useEffect(() => {
    if (open) document.body.style.overflow = 'hidden'
    else document.body.style.overflow = 'unset'
    return () => { document.body.style.overflow = 'unset' }
  }, [open])

  useEffect(() => {
    if (!open) return
    setLoading(true)
    itineraryApi.getFullDetail(itineraryId)
      .then(res => setData(res))
      .catch(() => toast.error('Không tải được chi tiết chuyến đi'))
      .finally(() => setLoading(false))
  }, [open, itineraryId])

  if (!open) return null

  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center p-4 bg-black/40" onClick={e => { if (e.target === e.currentTarget) onClose() }}>
      <div className="w-full max-w-2xl bg-surface rounded-modal shadow-elevated flex flex-col max-h-[85vh]">
        {/* Header */}
        <div className="flex items-center justify-between px-5 py-4 shrink-0 bg-surface rounded-t-modal">
          <h2 className="text-lg font-black text-text-primary">Chi tiết đính kèm</h2>
          <button onClick={onClose} className="btn-ghost p-1 rounded-lg">
            <X className="w-5 h-5" />
          </button>
        </div>

        {loading ? (
          <div className="flex-1 flex justify-center py-12">
            <span className="w-8 h-8 rounded-full animate-spin" />
          </div>
        ) : !data ? (
          <div className="flex-1 p-8 text-center text-text-secondary font-medium">Không có dữ liệu.</div>
        ) : (
          <>
            {/* Tabs */}
            <div className="flex items-center gap-4 px-5 pt-3 shrink-0 bg-surface">
              <button
                onClick={() => setActiveTab('schedule')}
                className={`pb-3 font-bold text-sm px-2 transition-colors ${activeTab === 'schedule' ? ' text-primary-500' : ' text-text-secondary hover:text-text-primary'}`}
              >
                Lịch trình
              </button>
              <button
                onClick={() => setActiveTab('expenses')}
                className={`pb-3 font-bold text-sm px-2 transition-colors ${activeTab === 'expenses' ? ' text-primary-500' : ' text-text-secondary hover:text-text-primary'}`}
              >
                Chi tiêu
              </button>
            </div>

            {/* Content */}
            <div className="flex-1 overflow-y-auto p-5 bg-bg">
              {activeTab === 'schedule' && (
                <div className="space-y-6">
                  {(!data.itineraryDays || data.itineraryDays.length === 0) ? (
                    <p className="text-text-secondary text-center text-sm font-medium py-10">Lịch trình trống.</p>
                  ) : (
                    data.itineraryDays.map((day: any) => (
                      <div key={day.dayId} className="bg-surface rounded-2xl p-5 shadow-sm">
                        <div className="flex items-center gap-3 mb-4">
                          <div className="w-10 h-10 rounded-xl bg-primary-500/10 flex items-center justify-center">
                            <Calendar className="w-5 h-5 text-primary-600" />
                          </div>
                          <div>
                            <h3 className="text-base font-black">Ngày {day.dayNumber}</h3>
                            {day.date && <p className="text-sm text-text-secondary font-medium">{formatDate(day.date)}</p>}
                          </div>
                        </div>

                        <div className="space-y-4 pl-4 ml-5">
                          {(!day.itineraryDestinations || day.itineraryDestinations.length === 0) ? (
                            <p className="text-sm text-text-secondary italic">Chưa có địa điểm.</p>
                          ) : (
                            day.itineraryDestinations.map((dest: any) => (
                              <div key={dest.destinationId} className="relative pl-6">
                                <div className="absolute left-[-29px] top-1 w-4 h-4 rounded-full bg-surface" />
                                <div className="bg-bg rounded-xl p-3">
                                  <div className="flex items-start justify-between gap-2 mb-1">
                                    <h4 className="font-bold text-text-primary text-sm">{dest.location?.name || 'Không xác định'}</h4>
                                    <div className="flex items-center gap-1 text-xs font-bold text-primary-600 bg-primary-500/10 px-2 py-0.5 rounded-md shrink-0">
                                      <Clock className="w-3 h-3" />
                                      {dest.expectedArrivalTime ? dest.expectedArrivalTime.substring(0, 5) : '--:--'}
                                    </div>
                                  </div>
                                  {dest.location?.address && (
                                    <div className="flex items-start gap-1.5 text-text-secondary mt-2">
                                      <MapPin className="w-3.5 h-3.5 shrink-0 mt-0.5" />
                                      <p className="text-[13px] leading-relaxed line-clamp-2">{dest.location.address}</p>
                                    </div>
                                  )}
                                </div>
                              </div>
                            ))
                          )}
                        </div>
                      </div>
                    ))
                  )}
                </div>
              )}

              {activeTab === 'expenses' && (
                <div className="bg-surface rounded-2xl overflow-hidden shadow-sm">
                  {(!data.expenses || data.expenses.length === 0) ? (
                    <div className="p-10 flex flex-col items-center text-center">
                      <Receipt className="w-12 h-12 text-border mb-3" />
                      <p className="text-text-secondary font-medium">Chưa có khoản chi tiêu nào.</p>
                    </div>
                  ) : (
                    <table className="w-full text-left text-sm">
                      <thead className="bg-bg text-text-secondary">
                        <tr>
                          <th className="px-5 py-3 font-bold">Mô tả</th>
                          <th className="px-5 py-3 font-bold text-right">Số tiền</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-border">
                        {data.expenses.map((e: any) => (
                          <tr key={e.expenseId} className="hover:bg-bg/50 transition-colors">
                            <td className="px-5 py-3">
                              <p className="font-bold text-text-primary">{e.description}</p>
                              {e.paidByUser?.username && (
                                <p className="text-xs text-text-secondary mt-0.5">Bởi {e.paidByUser.username}</p>
                              )}
                            </td>
                            <td className="px-5 py-3 text-right">
                              <p className="font-black text-danger">
                                {new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(e.amount)}
                              </p>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                      <tfoot className="bg-primary-500/5 font-black text-primary-600">
                        <tr>
                          <td className="px-5 py-4">Tổng cộng</td>
                          <td className="px-5 py-4 text-right text-base">
                            {new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(
                              data.expenses.reduce((sum: number, e: any) => sum + e.amount, 0)
                            )}
                          </td>
                        </tr>
                      </tfoot>
                    </table>
                  )}
                </div>
              )}
            </div>
          </>
        )}
      </div>
    </div>
  )
}
