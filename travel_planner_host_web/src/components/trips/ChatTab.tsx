'use client'
import { useState, useEffect, useRef } from 'react'
import { Send, Bot, User } from 'lucide-react'
import useSWR from 'swr'
import toast from 'react-hot-toast'
import * as signalR from '@microsoft/signalr'
import { fetcher, getUserId, getToken, BASE_URL, itineraryApi } from '@/lib/api'
import { cn } from '@/lib/utils'

interface ChatMessage {
  id: number
  userId: number | null
  username: string
  message: string
  createdAt: string
}

export default function ChatTab({ itineraryId }: { itineraryId: number }) {
  const [input, setInput] = useState('')
  const [isSending, setIsSending] = useState(false)
  const bottomRef = useRef<HTMLDivElement>(null)
  const myId = getUserId()

  const { data: messages = [], mutate } = useSWR<ChatMessage[]>(
    `/Itineraries/${itineraryId}/chat`,
    fetcher,
    { refreshInterval: 3000 }
  )

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [messages])

  useEffect(() => {
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(BASE_URL.replace(/\/api\/?$/, '/itineraryHub'), { accessTokenFactory: getToken })
      .withAutomaticReconnect()
      .build()

    let isConnected = false;
    connection.onreconnected(() =>
      connection.invoke('JoinItinerary', itineraryId.toString()).catch(console.error))

    connection.start()
      .then(async () => {
        isConnected = true;
        await connection.invoke('JoinItinerary', itineraryId.toString())
        connection.on('ReceiveChatMessage', (userId, userName, message, timestamp) => {
          // Khi có tin nhắn mới qua websocket, chỉ cần báo SWR tải lại
          mutate()
        })
      })
      .catch(err => console.error('SignalR Connection Error: ', err))

    return () => {
      if (isConnected) {
        connection.invoke('LeaveItinerary', itineraryId.toString())
          .finally(() => connection.stop())
          .catch(console.error)
      } else {
        connection.stop()
      }
    }
  }, [itineraryId, mutate])

  const handleSend = async (e: React.FormEvent) => {
    e.preventDefault()
    if (!input.trim() || isSending) return

    const messageText = input.trim()
    setInput('')
    setIsSending(true)

    // Optimistically update UI
    const optimisticMessage: ChatMessage = {
      id: Date.now(),
      userId: myId,
      username: 'Tôi',
      message: messageText,
      createdAt: new Date().toISOString()
    }
    mutate([...messages, optimisticMessage], false)

    try {
      await itineraryApi.sendChat(itineraryId, messageText)
      
      // Khởi tạo một kết nối phụ để báo cho HubHub (trên API đã lưu vào DB rồi nên chỉ cần mutate cho an toàn,
      // tuy nhiên để real-time cho *người khác*, ta có thể invoke thủ công nếu backend chưa tự invoke khi SendChat, 
      // ở đây Backend chưa gọi SignalR trong SendMessage Controller. Sẽ tốt hơn nếu SWR tự refresh, 
      // Nhưng để người khác thấy ngay, Frontend có thể gọi SignalR. Hoặc Backend nên gọi)
      // Hiện tại ta chỉ mutate cục bộ. 
      // Tạm thời, Backend gọi hay chưa không sao, mutate() lo phần mình.
      mutate()
    } catch (error) {
      toast.error('Không thể gửi tin nhắn')
    } finally {
      setIsSending(false)
    }
  }

  return (
    <div className="flex flex-col h-[600px] max-h-[70vh] bg-surface dark:bg-[#000000] rounded-xl -[#3A3B3C] shadow-sm overflow-hidden">
      {/* Header */}
      <div className="bg-primary-50 dark:bg-[#242526] px-4 py-3 -[#3A3B3C] flex items-center justify-between">
        <h3 className="font-bold text-primary-900 dark:text-[#E4E6EB] flex items-center gap-2">
          💬 Thảo luận nhóm
        </h3>
        <span className="text-xs text-primary-700 dark:text-[#B0B3B8] font-medium">
          Mẹo: Tag <span className="font-bold bg-primary-200 dark:bg-[#3A3B3C] dark:text-[#E4E6EB] px-1 rounded">@chatbot</span> để hỏi AI
        </span>
      </div>

      {/* Messages */}
      <div className="flex-1 overflow-y-auto p-4 space-y-4">
        {messages.length === 0 && (
          <div className="text-center text-text-secondary mt-10">
            <Bot className="w-10 h-10 mx-auto text-primary-300 mb-2 opacity-50" />
            <p>Chưa có tin nhắn nào.</p>
            <p className="text-sm">Hãy thử tag @chatbot để nhờ AI gợi ý lịch trình nhé!</p>
          </div>
        )}

        {messages.map((msg) => {
          const isBot = msg.userId === null
          const isMe = msg.userId === myId

          return (
            <div
              key={msg.id}
              className={cn(
                'flex gap-2 max-w-[85%]',
                isMe ? 'ml-auto flex-row-reverse' : ''
              )}
            >
              {/* Avatar */}
              <div className="shrink-0 mt-auto mb-1">
                {isBot ? (
                  <div className="w-8 h-8 rounded-full bg-indigo-100 dark:bg-[#3A3B3C] flex items-center justify-center shadow-sm">
                    <Bot className="w-5 h-5 text-indigo-600 dark:text-[#E4E6EB]" />
                  </div>
                ) : (
                  <div className={cn(
                    "w-8 h-8 rounded-full flex items-center justify-center text-xs font-bold text-white shadow-sm",
                    isMe ? "bg-primary-500 dark:bg-[#0084FF]" : "bg-slate-400 dark:bg-[#3A3B3C]"
                  )}>
                    {isMe ? <User className="w-4 h-4" /> : msg.username.charAt(0).toUpperCase()}
                  </div>
                )}
              </div>

              {/* Bubble */}
              <div className={cn(
                'flex flex-col gap-1',
                isMe ? 'items-end' : 'items-start'
              )}>
                <span className="text-[11px] text-text-secondary dark:text-[#B0B3B8] font-medium px-1">
                  {isBot ? 'AI Assistant' : msg.username}
                </span>
                <div
                  className={cn(
                    'px-4 py-2.5 rounded-2xl whitespace-pre-wrap text-sm shadow-sm',
                    isBot
                      ? 'bg-gradient-to-br from-indigo-50 to-blue-50 text-indigo-950   dark:bg-none dark:bg-[#3A3B3C] dark:text-[#E4E6EB]  rounded-bl-sm'
                      : isMe
                      ? 'bg-primary-600 dark:bg-[#0084FF] text-white rounded-br-sm'
                      : 'bg-slate-100 text-slate-800 dark:bg-[#3A3B3C] dark:text-[#E4E6EB] rounded-bl-sm'
                  )}
                >
                  {msg.message}
                </div>
              </div>
            </div>
          )
        })}
        <div ref={bottomRef} />
      </div>

      {/* Input */}
      <form onSubmit={handleSend} className="p-3 bg-white dark:bg-[#242526] -[#3A3B3C] flex gap-2">
        <input
          type="text"
          value={input}
          onChange={(e) => setInput(e.target.value)}
          placeholder="Nhập tin nhắn hoặc gọi @chatbot..."
          className="flex-1 bg-slate-50 dark:bg-[#3A3B3C] dark:text-[#E4E6EB] dark:placeholder-[#B0B3B8] rounded-full px-4 py-2.5 text-sm outline-none focus:ring-2 focus:ring-primary-500/20 dark:focus:ring-[#0084FF]/50 transition-all"
          disabled={isSending}
        />
        <button
          type="submit"
          disabled={!input.trim() || isSending}
          className="w-11 h-11 shrink-0 bg-primary-600 dark:bg-[#0084FF] text-white rounded-full flex items-center justify-center hover:bg-primary-700 dark:hover:bg-[#0084FF]/80 disabled:opacity-50 disabled:hover:bg-primary-600 dark:disabled:hover:bg-[#0084FF] transition-colors shadow-sm"
        >
          <Send className="w-5 h-5 -ml-0.5" />
        </button>
      </form>
    </div>
  )
}
