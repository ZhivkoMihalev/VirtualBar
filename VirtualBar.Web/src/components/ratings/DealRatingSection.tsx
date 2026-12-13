import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Pencil, Star } from 'lucide-react'
import type { RateableDeal } from '../../types'
import { formatDate } from '@/lib/localeFormat'
import { Button } from '@/components/ui/button'
import RateDealDialog from './RateDealDialog'
import { Stars } from './Stars'

/** Whether a deal can still be rated: its rating window has not closed yet (#128). */
function ratingOpen(deal: RateableDeal): boolean {
  return deal.ratingClosesAt != null && new Date(deal.ratingClosesAt).getTime() > Date.now()
}

/**
 * The rating of a deal that ended, completed or cancelled (#128): "Оцени" while its window lasts, then the stars given,
 * hidden until the other side rates too, and a way to change them until then. The Offers page shows it for an offer,
 * the auction's page for an auction deal (#215).
 */
export default function DealRatingSection({ deal, counterpartyName }: { deal: RateableDeal; counterpartyName: string }) {
  const { t, i18n } = useTranslation()
  const [open, setOpen] = useState(false)
  const rating = deal.myRating

  if (!deal.ratingClosesAt) return null
  if (!rating && !ratingOpen(deal)) return null

  const closesOn = formatDate(deal.ratingClosesAt, i18n.language)

  return (
    <div className="flex max-w-[260px] flex-col items-end gap-2">
      {rating ? (
        <>
          <div className="flex items-center gap-2 text-xs text-muted-foreground">
            {t('ratings.yourRating')}
            <Stars stars={rating.stars} />
          </div>
          <p className="text-right text-xs text-muted-foreground">
            {rating.isShown ? t('ratings.shown') : t('ratings.hiddenUntil', { name: counterpartyName, date: closesOn })}
          </p>
          {!rating.isShown && (
            <Button size="sm" variant="outline" onClick={() => setOpen(true)}>
              <Pencil className="size-3.5" />
              {t('ratings.edit')}
            </Button>
          )}
        </>
      ) : (
        <>
          <p className="text-right text-xs text-muted-foreground">
            {t('ratings.rateHint', { name: counterpartyName, date: closesOn })}
          </p>
          <Button size="sm" onClick={() => setOpen(true)}>
            <Star className="size-3.5" />
            {t('ratings.rate')}
          </Button>
        </>
      )}
      <RateDealDialog
        deal={deal}
        counterpartyName={counterpartyName}
        closesOn={closesOn}
        open={open}
        onOpenChange={setOpen}
      />
    </div>
  )
}
