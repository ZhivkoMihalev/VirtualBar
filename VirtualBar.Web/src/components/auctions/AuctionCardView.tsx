import type { ReactNode } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Gavel } from 'lucide-react'
import type { AuctionCard } from '../../types'
import { AUCTION_STATUS_KEYS, AUCTION_STATUS_VARIANTS } from '@/lib/auctions'
import { formatMoney } from '@/lib/localeFormat'
import AuctionCountdown from './AuctionCountdown'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'

/**
 * An auction on a card, linked to its page (#215): the lot's cover, title and size, the price (the starting price
 * before the first bid, so labelled), the bids and, under them, the time left. An ended auction shows its status
 * instead of the countdown. `footer` holds what the Selling and Bidding lists add: the deal's next step.
 */
export default function AuctionCardView({ auction, footer }: { auction: AuctionCard; footer?: ReactNode }) {
  const { t, i18n } = useTranslation()
  const active = auction.status === 'Active'

  return (
    <Card className="h-full gap-0 overflow-hidden p-0 transition-all hover:-translate-y-0.5 hover:ring-primary/30">
      <Link
        to={`/auction/${auction.id}`}
        className="flex flex-1 flex-col rounded-t-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
      >
        <div className="flex h-40 items-center justify-center overflow-hidden bg-[radial-gradient(ellipse_at_50%_40%,rgba(201,168,76,0.12),var(--background))]">
          {auction.coverImageUrl ? (
            <img src={auction.coverImageUrl} alt={auction.title} loading="lazy" className="size-full object-contain p-3" />
          ) : (
            <Gavel aria-hidden="true" className="size-12 text-primary/50" />
          )}
        </div>

        <div className="flex flex-1 flex-col gap-2 p-4">
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="outline" className="text-muted-foreground">
              {t('auctions.bottles', { count: auction.bottlesCount })}
            </Badge>
            {!active && (
              <Badge variant={AUCTION_STATUS_VARIANTS[auction.status]}>{t(AUCTION_STATUS_KEYS[auction.status])}</Badge>
            )}
          </div>

          <div className="font-heading text-base font-semibold text-foreground">{auction.title}</div>

          <div className="mt-auto border-t border-border pt-3">
            <div className="text-xs uppercase tracking-wide text-muted-foreground">
              {auction.bidsCount > 0 ? t('auctions.currentPrice') : t('auctions.startingPrice')}
            </div>
            <div className="font-heading text-xl font-semibold text-primary">
              {formatMoney(auction.currentPrice, auction.currency, i18n.language)}
            </div>
            {/* The bids and the time left, one under the other: side by side, they wrapped or not with the width of the
                time left, so the price above jumped (#239). */}
            <div className="mt-1 flex flex-col gap-0.5 text-xs text-muted-foreground">
              <span>{t('auctions.bidsCount', { count: auction.bidsCount })}</span>
              {active && <AuctionCountdown endsAt={auction.endsAt} className="font-medium text-foreground" />}
            </div>
          </div>
        </div>
      </Link>
      {footer && <div className="border-t border-border px-4 py-3 text-sm">{footer}</div>}
    </Card>
  )
}
