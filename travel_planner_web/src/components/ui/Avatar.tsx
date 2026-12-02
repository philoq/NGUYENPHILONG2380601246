// Avatar.tsx
import { cn, avatarColor, avatarInitial } from '@/lib/utils'

interface AvatarProps {
  name: string
  src?: string
  size?: 'sm' | 'md' | 'lg' | 'xl'
  className?: string
}

const sizes = { sm: 'w-8 h-8 text-sm', md: 'w-10 h-10 text-base', lg: 'w-14 h-14 text-xl', xl: 'w-20 h-20 text-3xl' }

export function Avatar({ name, src, size = 'md', className }: AvatarProps) {
  if (src) {
    const finalSrc = src.startsWith('/uploads') ? `${(process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5004/api").replace(/\/api\/?$/, "")}${src}` : src;
    return (
      /* eslint-disable-next-line @next/next/no-img-element */
      <img
        src={finalSrc}
        alt={name}
        className={cn('rounded-full object-cover shrink-0', sizes[size], className)}
        onError={(e) => { e.currentTarget.style.display = 'none'; }}
      />
    )
  }

  const color = avatarColor(name)
  return (
    <div className={cn(
      'rounded-full flex items-center justify-center text-white font-bold shrink-0',
      'border-[1.5px] border-primary-500/80 shadow-[0_0_8px_rgba(20,184,166,0.2)]',
      sizes[size], color, className
    )}>
      {avatarInitial(name)}
    </div>
  )
}