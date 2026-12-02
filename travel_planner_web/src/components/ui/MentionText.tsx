import Link from 'next/link'
import React from 'react'
import { userApi } from '@/lib/api'
import { useRouter } from 'next/navigation'

interface MentionTextProps {
  content: string
}

export default function MentionText({ content }: MentionTextProps) {
  const router = useRouter()
  // Split by either @mention or #hashtag
  const parts = content.split(/([@#][a-zA-Z0-9._]+)/g)
  
  const [resolvedIds, setResolvedIds] = React.useState<Record<string, number | null>>({})

  React.useEffect(() => {
    const fetchMentions = async () => {
      const mentions = parts.filter(p => p.startsWith('@'))
      const uniqueMentions = Array.from(new Set(mentions))
      
      const newResolved: Record<string, number | null> = {}
      for (const mention of uniqueMentions) {
        const username = mention.substring(1)
        try {
          const user = await userApi.getUserByUsername(username)
          newResolved[mention] = user ? user.userId : null
        } catch {
          newResolved[mention] = null
        }
      }
      setResolvedIds(newResolved)
    }

    if (parts.some(p => p.startsWith('@'))) {
      fetchMentions()
    }
  }, [content])

  return (
    <>
      {parts.map((part, i) => {
        if (part.startsWith('@')) {
          const userId = resolvedIds[part]
          if (userId) {
            return (
              <Link key={i} href={`/profile/${userId}`} onClick={(e) => e.stopPropagation()} className="text-primary-600 font-bold hover:underline cursor-pointer">
                {part}
              </Link>
            )
          }
          return <span key={i} className="text-primary-600 font-bold">{part}</span>
        }
        if (part.startsWith('#')) {
          return (
            <span
              key={i}
              onClick={(e) => { e.stopPropagation(); router.push(`/feed?search=${encodeURIComponent(part)}`) }}
              className="text-primary-500 hover:text-primary-600 hover:underline cursor-pointer font-semibold"
            >
              {part}
            </span>
          )
        }
        return <span key={i}>{part}</span>
      })}
    </>
  )
}
