import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { PackageCheck } from 'lucide-react'
import { confirmReceipt, getSentOffers } from '../api/offersApi'
import { confirmAuctionReceipt, getBiddingAuctions } from '../api/auctionsApi'
import { useAuth } from '../contexts/useAuth'
import { formatDate } from '@/lib/localeFormat'
import { withBrand } from '@/lib/productName'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'

/** The session whose reminder the buyer put off with "Not yet". A new login is a new token, so it asks again. */
export const RECEIPT_REMINDER_KEY = 'vbar_receipt_reminder_dismissed'

function readDismissed(): string | null {
  try {
    return sessionStorage.getItem(RECEIPT_REMINDER_KEY)
  } catch {
    return null
  }
}

function writeDismissed(token: string) {
  try {
    sessionStorage.setItem(RECEIPT_REMINDER_KEY, token)
  } catch {
    // Without storage the reminder only stays closed until the page reloads.
  }
}

/** The purchases a session's reminder asks about: those that waited for the buyer when the session started. */
interface Asked {
  offerIds: string[]
  dealIds: string[]
}

/**
 * Asks a buyer whose accepted offers (#130) or auction lots (#215) wait for them whether the bottles arrived, once a
 * session: when they log in and when the app opens with a saved session. "Получих бутилката" / "Получих бутилките"
 * completes that deal; "Още не" puts the reminder off until the next login. It renders nothing for a visitor, or when
 * nothing waited as the session started.
 */
export default function ReceiptReminder() {
  const { isAuthenticated, token } = useAuth()
  if (!isAuthenticated || token == null) return null

  // A login brings a new token, and with it a new session: the reminder starts over and looks at what waits then.
  return <SessionReminder key={token} token={token} />
}

function SessionReminder({ token }: { token: string }) {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()
  const [dismissed, setDismissed] = useState(readDismissed)
  const [asked, setAsked] = useState<Asked | null>(null)

  // Both lists are read when the session starts, even if a page read them a moment ago, and that read decides what the
  // reminder asks about. The Bidding list holds the auctions the buyer won or bought, each card with the buyer's deal.
  const sentQuery = useQuery({
    queryKey: ['offers', 'sent'],
    queryFn: getSentOffers,
    refetchOnMount: 'always',
  })
  const biddingQuery = useQuery({
    queryKey: ['auctions', 'bidding'],
    queryFn: getBiddingAuctions,
    refetchOnMount: 'always',
  })

  const confirmMutation = useMutation({
    mutationFn: (id: string) => confirmReceipt(id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['offers'] })
      queryClient.invalidateQueries({ queryKey: ['bottles'] })
      queryClient.invalidateQueries({ queryKey: ['collectionValue'] })
    },
  })

  const lotMutation = useMutation({
    mutationFn: (dealId: string) => confirmAuctionReceipt(dealId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['auctions'] })
      queryClient.invalidateQueries({ queryKey: ['bottles'] })
      queryClient.invalidateQueries({ queryKey: ['collectionValue'] })
      queryClient.invalidateQueries({ queryKey: ['badges'] })
    },
  })

  const awaiting = (sentQuery.data ?? []).filter(offer => offer.status === 'AwaitingReceipt')
  const awaitingLots = (biddingQuery.data ?? []).flatMap(auction =>
    auction.deal?.status === 'AwaitingReceipt' ? [{ auction, deal: auction.deal }] : [],
  )

  // The purchases waiting when the session's first reads came back are the ones it asks about (#235). One that starts
  // waiting later, as the buyer accepts a lot offered to them or a seller accepts their offer, opened the dialog over
  // the page a second after the buyer's own click; it waits for the next session, and shows meanwhile on the offers
  // page, the auction page and in the bell. A read that failed counts as nothing waiting.
  if (asked === null && sentQuery.isFetchedAfterMount && biddingQuery.isFetchedAfterMount) {
    setAsked({ offerIds: awaiting.map(offer => offer.id), dealIds: awaitingLots.map(({ deal }) => deal.id) })
  }
  const offers = awaiting.filter(offer => asked?.offerIds.includes(offer.id))
  const lots = awaitingLots.filter(({ deal }) => asked?.dealIds.includes(deal.id))
  const open = dismissed !== token && offers.length + lots.length > 0

  const putOff = () => {
    writeDismissed(token)
    setDismissed(token)
  }

  return (
    <Dialog open={open} onOpenChange={next => !next && putOff()}>
      <DialogContent className="w-[calc(100%-2rem)] max-w-[480px] sm:max-w-[480px]">
        <DialogHeader>
          <DialogTitle className="font-heading text-xl text-primary">{t('offers.reminderTitle')}</DialogTitle>
          <DialogDescription>{t('offers.reminderText')}</DialogDescription>
        </DialogHeader>

        <ul className="flex flex-col gap-3">
          {offers.map(offer => (
            <li
              key={offer.id}
              className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-primary/15 bg-primary/[0.04] p-3"
            >
              <div className="min-w-0">
                <div className="font-heading font-semibold text-foreground">
                  {withBrand(offer.bottleName, offer.productBrand)}
                </div>
                <div className="text-xs text-muted-foreground">
                  {t('offers.reminderFrom', {
                    name: offer.sellerDisplayName,
                    date: formatDate(offer.respondedAt ?? offer.createdAt, i18n.language),
                  })}
                </div>
              </div>
              <Button size="sm" onClick={() => confirmMutation.mutate(offer.id)} disabled={confirmMutation.isPending}>
                <PackageCheck className="size-3.5" />
                {t('offers.confirmReceipt')}
              </Button>
            </li>
          ))}
          {lots.map(({ auction, deal }) => (
            <li
              key={deal.id}
              className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-primary/15 bg-primary/[0.04] p-3"
            >
              <div className="min-w-0">
                <Link
                  to={`/auction/${auction.id}`}
                  onClick={putOff}
                  className="font-heading font-semibold text-foreground hover:text-primary"
                >
                  {auction.title}
                </Link>
                <div className="text-xs text-muted-foreground">
                  {/* A lot offered to a next bidder was bought on the day they accepted it, not won (#235). */}
                  {deal.offeredAt
                    ? t('offers.reminderAuctionBought', {
                        date: formatDate(deal.acceptedAt ?? deal.offeredAt, i18n.language),
                      })
                    : t('offers.reminderAuctionFrom', {
                        date: formatDate(deal.acceptedAt ?? auction.endsAt, i18n.language),
                      })}
                </div>
              </div>
              <Button size="sm" onClick={() => lotMutation.mutate(deal.id)} disabled={lotMutation.isPending}>
                <PackageCheck className="size-3.5" />
                {t('offers.confirmAuctionReceipt')}
              </Button>
            </li>
          ))}
        </ul>

        {(confirmMutation.isError || lotMutation.isError) && (
          <p className="text-sm text-destructive">{t('offers.errorRespond')}</p>
        )}

        {/* The offers page lists offers only: each lot links to its own auction above (#235). */}
        <DialogFooter className={cn('gap-2', offers.length > 0 && 'sm:justify-between')}>
          {offers.length > 0 && (
            <Button asChild variant="link" className="px-0">
              <Link to="/offers" onClick={putOff}>
                {t('offers.reminderAll')}
              </Link>
            </Button>
          )}
          <Button variant="outline" onClick={putOff}>
            {t('offers.reminderLater')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
