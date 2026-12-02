'use client'

import { useEffect, useState, type ReactNode } from 'react'
import { ChevronDown } from 'lucide-react'

export default function KnowledgeDisclosure({ title, children, initiallyOpen = false, anchor }: { title: string; children: ReactNode; initiallyOpen?: boolean; anchor?: string }) {
  const [visited, setVisited] = useState(initiallyOpen)
  const [open, setOpen] = useState(initiallyOpen)
  useEffect(() => {
    if (!anchor) return
    const reveal = () => {
      if (window.location.hash !== '#' + anchor) return
      setVisited(true)
      setOpen(true)
      document.getElementById(anchor)?.scrollIntoView()
    }
    reveal()
    window.addEventListener('hashchange', reveal)
    return () => window.removeEventListener('hashchange', reveal)
  }, [anchor])

  return (
    <details id={anchor} open={open} className="group rounded-xl border border-border bg-surface" onToggle={event => {
      setOpen(event.currentTarget.open)
      if (event.currentTarget.open) setVisited(true)
    }}>
      <summary className="flex cursor-pointer list-none items-center justify-between gap-3 rounded-xl px-4 py-3 font-semibold hover:bg-background focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary-600 [&::-webkit-details-marker]:hidden">
        {title}
        <ChevronDown aria-hidden="true" className="h-4 w-4 shrink-0 text-text-secondary group-open:rotate-180" />
      </summary>
      {visited && <div className="space-y-3 border-t border-border p-3 sm:p-4">{children}</div>}
    </details>
  )
}
