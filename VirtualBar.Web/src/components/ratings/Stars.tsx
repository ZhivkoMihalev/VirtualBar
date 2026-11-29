import { Star } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { cn } from '@/lib/utils'

const STARS = [1, 2, 3, 4, 5] as const

/** A deal rating's 1 to 5 stars (#128), read out as "4 of 5 stars". */
export function Stars({ stars, className }: { stars: number; className?: string }) {
  const { t } = useTranslation()

  return (
    <span
      role="img"
      aria-label={t('ratings.starsOutOf', { stars })}
      className={cn('inline-flex items-center gap-0.5', className)}
    >
      {STARS.map(n => (
        <Star
          key={n}
          aria-hidden
          className={cn('size-3.5', n <= stars ? 'fill-primary text-primary' : 'text-muted-foreground/50')}
        />
      ))}
    </span>
  )
}

/** Picks 1 to 5 stars (#128): a radio group in which each star is a radio named by its count. */
export function StarInput({ value, onChange }: { value: number; onChange: (stars: number) => void }) {
  const { t } = useTranslation()

  return (
    <div role="radiogroup" aria-label={t('ratings.starsLabel')} className="flex items-center gap-1">
      {STARS.map(n => (
        <button
          key={n}
          type="button"
          role="radio"
          aria-checked={value === n}
          aria-label={t('ratings.star', { count: n })}
          onClick={() => onChange(n)}
          className="rounded-sm p-0.5 transition-transform hover:scale-110 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
        >
          <Star
            aria-hidden
            className={cn('size-7', n <= value ? 'fill-primary text-primary' : 'text-muted-foreground')}
          />
        </button>
      ))}
    </div>
  )
}
