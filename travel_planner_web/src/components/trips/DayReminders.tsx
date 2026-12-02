import { Lightbulb } from 'lucide-react'
import { extractDayReminders } from '@/lib/dayReminders'
import type { Destination } from '@/types'

export default function DayReminders({ destinations }: { destinations: Destination[] }) {
  const reminders = extractDayReminders(destinations)
  if (!reminders.length) return null
  return (
    <section className="mx-4 mb-4 mt-3 rounded-[8px] border border-border bg-bg p-4 text-text-primary" aria-label="Lưu ý trong ngày">
      <h4 className="flex items-center gap-2 text-sm font-bold">
        <Lightbulb className="h-4 w-4 shrink-0 text-primary-600" aria-hidden="true" />
        Lưu ý trong ngày
      </h4>
      <ul className="mt-3 space-y-2 list-disc pl-5 text-sm leading-relaxed">
        {reminders.map(reminder => (
          <li key={reminder.text}>
            {reminder.text}
            {reminder.locations.length > 0 && (
              <span className="block text-xs text-text-secondary">{reminder.locations.join(' · ')}</span>
            )}
          </li>
        ))}
      </ul>
      <p className="mt-3 text-xs text-text-secondary">Trích từ ghi chú lịch trình. Lưu ý về mưa nắng không phải dự báo thời tiết trực tiếp.</p>
    </section>
  )
}
