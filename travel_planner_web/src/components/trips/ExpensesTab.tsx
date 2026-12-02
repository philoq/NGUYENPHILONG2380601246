'use client'
import { useState, useEffect, useCallback } from 'react'
import { Plus, Trash2, Receipt, Users, Banknote, Loader2, DollarSign } from 'lucide-react'
import toast from 'react-hot-toast'
import { expenseApi, getUserId } from '@/lib/api'
import { Avatar } from '@/components/ui/Avatar'
import { cn } from '@/lib/utils'
import type { Expense, Member } from '@/types'
import { motion, AnimatePresence } from 'framer-motion'

interface Props {
  itineraryId: number
  members: Member[]
  myRole: 'Owner' | 'Deputy' | 'Member' | 'None'
  ownerId: number
}

export default function ExpensesTab({ itineraryId, members, myRole, ownerId }: Props) {
  const [expenses, setExpenses] = useState<Expense[]>([])
  const [debtSummary, setDebtSummary] = useState<any[]>([])
  const [loading, setLoading] = useState(true)
  
  // Add Expense Form
  const [showAddForm, setShowAddForm] = useState(false)
  const [desc, setDesc] = useState('')
  const [amount, setAmount] = useState('')
  const [expenseDate, setExpenseDate] = useState(new Date().toISOString().split('T')[0])
  const [isSubmitting, setIsSubmitting] = useState(false)

  // Accepted members list (to display who is in the split)
  const acceptedMembers = members.filter(m => m.status === 'Accepted' || m.userId === ownerId)

  const loadExpenses = useCallback(async () => {
    try {
      setLoading(true)
      const allExpenses = await expenseApi.getAll()
      // Filter expenses for this itinerary
      const itineraryExpenses = allExpenses.filter((e: Expense) => e.itineraryId === itineraryId)
      setExpenses(itineraryExpenses)

      // Get smart splits summary
      try {
        const splits = await expenseApi.getSplitsSummary(itineraryId)
        setDebtSummary(splits)
      } catch (e) {
        console.error('Không thể tải splits summary', e)
      }
    } catch (error: any) {
      toast.error('Lỗi tải danh sách chi phí')
    } finally {
      setLoading(false)
    }
  }, [itineraryId])

  useEffect(() => {
    loadExpenses()
  }, [loadExpenses])

  const handleAddExpense = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!desc.trim()) { toast.error('Vui lòng nhập mô tả'); return }
    const amt = parseFloat(amount)
    if (isNaN(amt) || amt <= 0) { toast.error('Số tiền không hợp lệ'); return }
    
    setIsSubmitting(true)
    try {
      await expenseApi.create(itineraryId, desc, amt, expenseDate)
      toast.success('Đã thêm khoản chi!')
      setShowAddForm(false)
      setDesc('')
      setAmount('')
      loadExpenses()
    } catch (error: any) {
      toast.error(error.message || 'Lỗi thêm chi phí')
    } finally {
      setIsSubmitting(false)
    }
  }

  const handleDelete = async (expenseId: number) => {
    if (!confirm('Bạn có chắc chắn muốn xoá khoản chi này?')) return
    try {
      await expenseApi.delete(expenseId)
      toast.success('Đã xoá khoản chi')
      loadExpenses()
    } catch (error: any) {
      toast.error('Lỗi xoá chi phí')
    }
  }

  const formatCurrency = (value: number) => {
    return new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' }).format(value)
  }

  // Calculate totals
  const totalExpense = expenses.reduce((sum, e) => sum + e.amount, 0)
  const perPersonAvg = acceptedMembers.length > 0 ? totalExpense / acceptedMembers.length : 0

  // Calculate balances
  const memberBalances = acceptedMembers.map(m => {
    const paidAmount = expenses.filter(e => e.paidByUserId === m.userId).reduce((sum, e) => sum + e.amount, 0)
    const balance = paidAmount - perPersonAvg
    return { ...m, paidAmount, balance }
  }).sort((a, b) => b.balance - a.balance)

  if (loading) {
    return (
      <div className="flex justify-center items-center py-12">
        <Loader2 className="w-8 h-8 animate-spin text-primary-500" />
      </div>
    )
  }

  return (
    <div className="space-y-6">
      {/* Summary Cards */}
      <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
        <motion.div 
          initial={{ opacity: 0, y: 10 }} animate={{ opacity: 1, y: 0 }}
          className="card p-5 bg-gradient-to-br from-primary-500 to-primary-600 text-white"
        >
          <div className="flex items-center gap-3 opacity-80 mb-2">
            <Banknote className="w-5 h-5" />
            <h3 className="font-medium">Tổng chi phí chuyến đi</h3>
          </div>
          <p className="text-3xl font-bold">{formatCurrency(totalExpense)}</p>
        </motion.div>
        
        <motion.div 
          initial={{ opacity: 0, y: 10 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: 0.1 }}
          className="card p-5 bg-gradient-to-br from-indigo-500 to-indigo-600 text-white"
        >
          <div className="flex items-center gap-3 opacity-80 mb-2">
            <Users className="w-5 h-5" />
            <h3 className="font-medium">Trung bình mỗi người</h3>
          </div>
          <p className="text-3xl font-bold">{formatCurrency(perPersonAvg)}</p>
          <p className="text-sm opacity-80 mt-1">Dựa trên {acceptedMembers.length} thành viên</p>
        </motion.div>
      </div>

      {/* Settle Up Section */}
      {acceptedMembers.length > 0 && expenses.length > 0 && (
        <motion.div initial={{ opacity: 0, y: 10 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: 0.2 }} className="card p-5">
          <h3 className="text-sm font-bold text-text-secondary uppercase tracking-wider mb-4 flex items-center gap-2">
            <Banknote className="w-4 h-4" /> Tổng quan số dư
          </h3>
          <div className="space-y-3 mb-6">
            {memberBalances.map(mb => (
              <div key={mb.userId} className="flex items-center justify-between p-3 bg-bg rounded-[8px]">
                <div className="flex items-center gap-3">
                  <Avatar name={mb.username || `User ${mb.userId}`} size="sm" />
                  <div>
                    <p className="text-sm font-bold">{mb.username || `User ${mb.userId}`}</p>
                    <p className="text-xs text-text-secondary">Đã trả: {formatCurrency(mb.paidAmount)}</p>
                  </div>
                </div>
                <div className="text-right">
                  {Math.abs(mb.balance) < 1000 ? (
                    <span className="text-sm font-bold text-text-secondary">Đã xong</span>
                  ) : mb.balance > 0 ? (
                    <span className="text-sm font-bold text-success-dark">Nhận lại: {formatCurrency(mb.balance)}</span>
                  ) : (
                    <span className="text-sm font-bold text-danger">Cần đóng: {formatCurrency(Math.abs(mb.balance))}</span>
                  )}
                </div>
              </div>
            ))}
          </div>

          {/* Smart Splitting Section */}
          {debtSummary && debtSummary.length > 0 && (
            <div className="mt-4 pt-4">
              <h3 className="text-sm font-bold text-primary-600 uppercase tracking-wider mb-4 flex items-center gap-2">
                ✨ Phương án thanh toán tối ưu
              </h3>
              <div className="space-y-3">
                {debtSummary.map((debt, idx) => (
                  <div key={idx} className="flex items-center justify-between p-3 bg-primary-50 dark:bg-primary-900/20 rounded-[8px]">
                    <div className="flex items-center gap-2 w-1/3">
                      <Avatar name={debt.debtorName} size="sm" />
                      <span className="text-sm font-bold truncate" title={debt.debtorName}>{debt.debtorName}</span>
                    </div>
                    <div className="flex flex-col items-center flex-1 px-2">
                      <span className="text-[0.625rem] text-text-secondary mb-1">Chuyển cho</span>
                      <div className="h-px w-full bg-primary-200 dark:bg-primary-800 relative">
                        <div className="absolute right-0 top-1/2 -translate-y-1/2 w-1.5 h-1.5 rotate-45" />
                      </div>
                      <span className="text-xs font-bold text-primary-600 mt-1">{formatCurrency(debt.amount)}</span>
                    </div>
                    <div className="flex items-center justify-end gap-2 w-1/3 text-right">
                      <span className="text-sm font-bold truncate" title={debt.creditorName}>{debt.creditorName}</span>
                      <Avatar name={debt.creditorName} size="sm" />
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}
        </motion.div>
      )}

      {/* Header and Add Button */}
      <div className="flex items-center justify-between">
        <h2 className="text-lg font-bold flex items-center gap-2">
          <Receipt className="w-5 h-5 text-primary-500" /> Lịch sử chi tiêu
        </h2>
        {(myRole === 'Owner' || myRole === 'Deputy' || myRole === 'Member') && (
          <button 
            onClick={() => setShowAddForm(!showAddForm)}
            className="btn-primary h-9 px-4 flex items-center gap-2"
          >
            <Plus className="w-4 h-4" /> Thêm khoản chi
          </button>
        )}
      </div>

      {/* Add Expense Form */}
      <AnimatePresence>
        {showAddForm && (
          <motion.div
            initial={{ opacity: 0, height: 0 }}
            animate={{ opacity: 1, height: 'auto' }}
            exit={{ opacity: 0, height: 0 }}
            className="overflow-hidden"
          >
            <form onSubmit={handleAddExpense} className="card p-5 space-y-4 bg-primary-50">
              <h3 className="font-bold text-primary-800">Tạo khoản chi mới</h3>
              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                <div className="space-y-1">
                  <label className="text-xs font-bold text-text-secondary uppercase">Mô tả khoản chi</label>
                  <input
                    type="text"
                    required
                    value={desc}
                    onChange={(e) => setDesc(e.target.value)}
                    placeholder="VD: Tiền ăn trưa, Thuê xe..."
                    className="input w-full"
                  />
                </div>
                <div className="space-y-1">
                  <label className="text-xs font-bold text-text-secondary uppercase">Số tiền (VNĐ)</label>
                  <div className="relative">
                    <DollarSign className="absolute left-3 top-1/2 -translate-y-1/2 w-4 h-4 text-text-muted" />
                    <input
                      type="number"
                      required
                      min="1000"
                      value={amount}
                      onChange={(e) => setAmount(e.target.value)}
                      placeholder="500000"
                      className="input w-full pl-9"
                    />
                  </div>
                </div>
                <div className="space-y-1 md:col-span-2">
                  <label className="text-xs font-bold text-text-secondary uppercase">Ngày chi</label>
                  <input
                    type="date"
                    required
                    value={expenseDate}
                    onChange={(e) => setExpenseDate(e.target.value)}
                    className="input w-full"
                  />
                </div>
              </div>
              <div className="flex justify-end gap-3 pt-2">
                <button type="button" onClick={() => setShowAddForm(false)} className="btn-outline h-10 px-5">
                  Hủy
                </button>
                <button type="submit" disabled={isSubmitting} className="btn-primary h-10 px-5">
                  {isSubmitting ? <Loader2 className="w-4 h-4 animate-spin" /> : 'Lưu khoản chi'}
                </button>
              </div>
            </form>
          </motion.div>
        )}
      </AnimatePresence>

      {/* Expenses List */}
      <div className="card overflow-hidden">
        {expenses.length === 0 ? (
          <div className="py-12 text-center flex flex-col items-center">
            <div className="w-16 h-16 bg-bg rounded-full flex items-center justify-center mb-3">
              <Receipt className="w-8 h-8 text-text-muted" />
            </div>
            <p className="text-text-secondary">Chưa có khoản chi nào.</p>
            <p className="text-xs text-text-muted mt-1">Bắt đầu ghi lại chi phí chuyến đi của bạn.</p>
          </div>
        ) : (
          <div className="divide-y divide-border">
            {expenses.map((expense) => {
              const paidBy = members.find(m => m.userId === expense.paidByUserId)?.username || 'Thành viên'
              return (
                <div key={expense.expenseId} className="p-4 hover:bg-bg/50 transition-colors group">
                  <div className="flex items-start justify-between">
                    <div className="flex gap-4">
                      <div className="w-10 h-10 rounded-full bg-primary-200 flex items-center justify-center shrink-0">
                        <Receipt className="w-5 h-5 text-primary-600" />
                      </div>
                      <div>
                        <div className="flex flex-wrap items-center gap-2">
                          <h4 className="font-bold text-text-primary">{expense.description}</h4>
                          {expense.isStayBookingCancelled && (
                            <span className="rounded bg-danger/10 px-1.5 py-0.5 text-xs font-semibold text-danger">Đã hủy</span>
                          )}
                        </div>
                        <div className="flex items-center gap-2 text-xs text-text-secondary mt-1">
                          <span>{new Date(expense.date).toLocaleDateString('vi-VN')}</span>
                          <span>•</span>
                          <span>Người trả: <strong className="text-text-primary">{paidBy}</strong></span>
                        </div>
                      </div>
                    </div>
                    <div className="text-right flex items-center gap-4">
                      <div className="font-bold text-lg text-primary-600">
                        {formatCurrency(expense.amount)}
                      </div>
                      {(myRole === 'Owner' || myRole === 'Deputy' || expense.paidByUserId === getUserId()) && (
                        <button 
                          onClick={() => handleDelete(expense.expenseId)}
                          className="p-2 text-text-muted hover:text-danger hover:bg-danger/10 rounded-lg transition-colors opacity-0 group-hover:opacity-100"
                        >
                          <Trash2 className="w-4 h-4" />
                        </button>
                      )}
                    </div>
                  </div>
                  
                  {/* Split Details */}
                  {expense.expenseSplits && expense.expenseSplits.length > 0 && (
                    <div className="mt-4 pl-14">
                      <p className="text-xs font-semibold text-text-secondary mb-2 uppercase tracking-wider">Chia tiền ({expense.expenseSplits.length} người)</p>
                      <div className="flex flex-wrap gap-2">
                        {expense.expenseSplits.map((split) => {
                          const user = members.find(m => m.userId === split.owedByUserId)
                          const name = user?.username || `User ${split.owedByUserId}`
                          return (
                            <div key={split.splitId} className="flex items-center gap-2 bg-bg px-2.5 py-1.5 rounded-lg">
                              <Avatar name={name} size="sm" />
                              <span className="text-xs font-medium">{name}</span>
                              <span className="text-xs text-text-secondary font-mono">{formatCurrency(split.amount)}</span>
                            </div>
                          )
                        })}
                      </div>
                    </div>
                  )}
                </div>
              )
            })}
          </div>
        )}
      </div>
    </div>
  )
}
