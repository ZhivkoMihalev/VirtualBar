import { Star } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import type { RatingSummary } from '../../types'
import { cn } from '@/lib/utils'

/** "★ 4,8 (12 оценки)": a collector's shown deal ratings in short (#128), next to their name on a listing or bar. */
export default function RatingSummaryBadge({ summary, className }: { summary: RatingSummary; className?: string }) {
  const { t, i18n } = useTranslation()
  const average = summary.average.toLocaleString(i18n.language, { minimumFractionDigits: 1, maximumFractionDigits: 1 })
  const ratings = t('ratings.count', { count: summary.count })

  return (
    <span
      title={t('ratings.summaryAria', { average, ratings })}
      className={cn('inline-flex items-center gap-1 text-sm whitespace-nowrap text-primary', className)}
    >
      <Star aria-hidden className="size-3.5 fill-primary" />
      {average} ({ratings})
    </span>
  )
}
