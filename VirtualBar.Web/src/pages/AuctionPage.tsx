import { useState } from 'react'
import type { FormEvent } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isAxiosError } from 'axios'
import { Ban, Gavel, Pencil, ShieldAlert, Star, Wine } from 'lucide-react'
import NavBar from '../components/NavBar'
import Avatar from '../components/Avatar'
import AuctionCountdown from '../components/auctions/AuctionCountdown'
import AuctionDealBox from '../components/auctions/AuctionDealBox'
import ConfirmAction from '../components/auctions/ConfirmAction'
import EditAuctionDialog from '../components/auctions/EditAuctionDialog'
import LotPhotos from '../components/auctions/LotPhotos'
import RatingSummaryBadge from '../components/ratings/RatingSummaryBadge'
import { useAuth } from '../contexts/useAuth'
import {
  adminCancelAuction,
  cancelAuction,
  getAuction,
  placeBid,
  unwatchAuction,
  watchAuction,
} from '../api/auctionsApi'
import type { AuctionDetail, BidRefusal } from '../types'
import {
  AUCTION_STATUS_KEYS,
  AUCTION_STATUS_VARIANTS,
  auctionErrorReason,
  auctionErrorText,
  auctionPollInterval,
  auctionQueryKey,
  bidProblem,
  clockOffset,
  formatMoment,
  parseAmount,
  remainingMs,
} from '@/lib/auctions'
import { formatMoney, formatNumber } from '@/lib/localeFormat'
import { withBrand } from '@/lib/productName'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'

const isNotFound = (error: unknown) => isAxiosError(error) && error.response?.status === 404

/**
 * Takes an auction an action returned as the page, and refreshes what the action may have changed elsewhere: the
 * auction lists, the bars (a lot's bottles are reserved, freed or moved), the marketplace, the collection values, the
 * badges and the product pages, which list running auctions.
 */
function useAuctionChanged(id: string) {
  const queryClient = useQueryClient()
  return (auction: AuctionDetail) => {
    queryClient.setQueryData(auctionQueryKey(id), auction)
    queryClient.invalidateQueries({ queryKey: ['auctions'], predicate: query => query.queryKey[1] !== 'detail' })
    for (const key of ['bottles', 'marketplace', 'collectionValue', 'badges', 'products']) {
      queryClient.invalidateQueries({ queryKey: [key] })
    }
  }
}

/**
 * One auction (#215), public: the lot, the price, the countdown and the bids for everyone; bidding and watching for a
 * logged-in collector who is not the seller; the seller's and the admin's tools; after the end, the outcome and the
 * deal of its buyer and seller. It reads the auction every 15 s while it runs and every 2 s in its last two minutes.
 */
export default function AuctionPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()

  const auctionQuery = useQuery({
    queryKey: auctionQueryKey(id),
    queryFn: () => getAuction(id),
    // A missing auction will not appear on a retry.
    retry: (failureCount, error) => !isNotFound(error) && failureCount < 3,
    refetchInterval: query => {
      const auction = query.state.data
      if (!auction) return false
      const offset = clockOffset(auction.serverNow, query.state.dataUpdatedAt)
      return auctionPollInterval(auction.status === 'Active', remainingMs(auction.endsAt, offset, Date.now()))
    },
  })
  const auction = auctionQuery.data

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-[1100px] px-4 py-10 sm:px-6">
        <Link to="/auctions" className="mb-6 inline-block text-sm text-muted-foreground hover:text-primary">
          {t('auctions.backToAuctions')}
        </Link>

        {auctionQuery.isPending && (
          <div className="grid gap-8 md:grid-cols-[1fr_340px]">
            <div className="space-y-4">
              <Skeleton className="h-10 w-3/4" />
              <Skeleton className="h-40 w-full" />
            </div>
            <Skeleton className="h-64 rounded-xl" />
          </div>
        )}

        {auctionQuery.isError && (
          <div className="mx-auto max-w-md py-16 text-center">
            {isNotFound(auctionQuery.error) ? (
              <>
                <h1 className="font-heading text-2xl font-semibold text-primary">{t('auctions.notFound')}</h1>
                <p className="mt-2 text-muted-foreground">{t('auctions.notFoundHint')}</p>
              </>
            ) : (
              <p className="text-destructive">{t('auctions.errorLoadOne')}</p>
            )}
            <Button asChild variant="outline" className="mt-6">
              <Link to="/auctions">{t('auctions.backToAuctions')}</Link>
            </Button>
          </div>
        )}

        {auction && <AuctionView auction={auction} receivedAt={auctionQuery.dataUpdatedAt} />}
      </main>
    </div>
  )
}

function AuctionView({ auction, receivedAt }: { auction: AuctionDetail; receivedAt: number }) {
  const { t, i18n } = useTranslation()
  const { user, isAuthenticated } = useAuth()
  const onChanged = useAuctionChanged(auction.id)
  const [editing, setEditing] = useState(false)
  const isSeller = user?.id === auction.seller.id
  const active = auction.status === 'Active'
  // The countdown runs on the server's clock: the viewer's may be minutes off.
  const offsetMs = clockOffset(auction.serverNow, receivedAt)

  const cancelMutation = useMutation({
    mutationFn: (asAdmin: boolean) => (asAdmin ? adminCancelAuction(auction.id) : cancelAuction(auction.id)),
    onSuccess: onChanged,
  })

  return (
    <>
      <header className="mb-6 flex flex-col gap-3">
        <div className="flex flex-wrap items-center gap-3">
          <h1 className="font-heading text-3xl font-semibold text-primary">{auction.title}</h1>
          <Badge variant={AUCTION_STATUS_VARIANTS[auction.status]}>{t(AUCTION_STATUS_KEYS[auction.status])}</Badge>
        </div>
        <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
          {t('auctions.soldBy')}
          <Link to={`/bar/${auction.seller.id}`} className="inline-flex items-center gap-2 text-foreground hover:text-primary">
            <Avatar displayName={auction.seller.displayName} avatarUrl={auction.seller.avatarUrl ?? undefined} size={28} />
            {auction.seller.displayName}
          </Link>
          {auction.seller.rating && <RatingSummaryBadge summary={auction.seller.rating} />}
        </div>
      </header>

      {(auction.canEdit || (user?.isAdmin && active)) && (
        <div className="mb-6 flex flex-wrap gap-2">
          {auction.canEdit && (
            <>
              <Button size="sm" variant="outline" onClick={() => setEditing(true)}>
                <Pencil className="size-3.5" />
                {t('auctions.edit')}
              </Button>
              <ConfirmAction
                label={t('auctions.cancelAuction')}
                icon={<Ban className="size-3.5" />}
                title={t('auctions.cancelAuctionConfirm')}
                text={t('auctions.cancelAuctionText')}
                confirmLabel={t('auctions.confirmCancel')}
                cancelLabel={t('auctions.keep')}
                onConfirm={() => cancelMutation.mutate(false)}
                disabled={cancelMutation.isPending}
              />
            </>
          )}
          {user?.isAdmin && active && (
            <ConfirmAction
              label={t('auctions.adminCancel')}
              icon={<ShieldAlert className="size-3.5" />}
              title={t('auctions.adminCancelConfirm')}
              text={t('auctions.adminCancelText')}
              confirmLabel={t('auctions.confirmCancel')}
              cancelLabel={t('auctions.keep')}
              onConfirm={() => cancelMutation.mutate(true)}
              disabled={cancelMutation.isPending}
            />
          )}
          {cancelMutation.isError && (
            <p role="alert" className="w-full text-sm text-destructive">
              {auctionErrorText(cancelMutation.error, t)}
            </p>
          )}
        </div>
      )}

      {!active && <OutcomeBanner auction={auction} />}
      {isAuthenticated && <AuctionDealBox auction={auction} isSeller={isSeller} onChanged={onChanged} />}

      {/* The price and the bid form come first, so a phone shows them above the lot; on a wide screen they take the
          right column. */}
      <div className="grid gap-8 md:grid-cols-[1fr_340px]">
        <div className="md:col-start-2 md:row-start-1">
          <PriceBox auction={auction} isSeller={isSeller} offsetMs={offsetMs} onChanged={onChanged} />
        </div>

        <div className="flex min-w-0 flex-col gap-8 md:col-start-1 md:row-start-1">
          <LotPhotos items={auction.items} />
          <section>
            <h2 className="mb-3 text-xs font-medium uppercase tracking-widest text-muted-foreground">{t('auctions.lot')}</h2>
            <ul className="flex flex-col gap-3">
              {auction.items.map(item => (
                <li
                  key={item.bottleId}
                  className="flex items-center gap-4 rounded-md border border-primary/15 bg-primary/[0.04] p-3"
                >
                  <div className="flex size-16 shrink-0 items-center justify-center overflow-hidden rounded bg-black/30">
                    {item.coverImageUrl ? (
                      <img src={item.coverImageUrl} alt="" className="size-full object-contain" />
                    ) : (
                      <Wine aria-hidden className="size-7 text-primary/60" />
                    )}
                  </div>
                  <div className="min-w-0 flex-1">
                    {item.productId ? (
                      <Link
                        to={`/product/${item.productId}`}
                        className="font-heading font-semibold text-foreground hover:text-primary"
                      >
                        {withBrand(item.name, item.productBrand, item.distilleryName)}
                      </Link>
                    ) : (
                      <span className="font-heading font-semibold text-foreground">{item.name}</span>
                    )}
                    {item.distilleryName && (
                      <div className="text-sm text-muted-foreground">
                        {item.distilleryId ? (
                          <Link to={`/distillery/${item.distilleryId}`} className="hover:text-primary">
                            {item.distilleryName}
                          </Link>
                        ) : (
                          item.distilleryName
                        )}
                      </div>
                    )}
                  </div>
                  <span className="shrink-0 font-heading text-lg text-primary">
                    {t('auctions.quantity', { quantity: formatNumber(item.quantity, i18n.language) })}
                  </span>
                </li>
              ))}
            </ul>
            {auction.description && (
              <p className="mt-4 whitespace-pre-line text-sm leading-relaxed text-foreground/90">{auction.description}</p>
            )}
          </section>

          <BidHistory auction={auction} isSeller={isSeller} />
        </div>
      </div>

      {auction.canEdit && (
        <EditAuctionDialog auction={auction} open={editing} onOpenChange={setEditing} onSaved={onChanged} />
      )}
    </>
  )
}

/** How an auction ended, for everyone. */
function OutcomeBanner({ auction }: { auction: AuctionDetail }) {
  const { t, i18n } = useTranslation()
  const text =
    auction.status === 'Sold'
      ? t('auctions.bannerSold', { price: formatMoney(auction.currentPrice, auction.currency, i18n.language) })
      : auction.status === 'Unsold'
        ? auction.bidsCount === 0
          ? t('auctions.bannerUnsoldNoBids')
          : t('auctions.bannerUnsoldReserve')
        : auction.cancelledByAdmin
          ? t('auctions.bannerCancelledByAdmin')
          : t('auctions.bannerCancelled')

  return (
    <div
      className={cn(
        'mb-6 rounded-md border px-4 py-3 text-sm',
        auction.status === 'Sold' ? 'border-success/40 bg-success/10 text-success' : 'border-border bg-muted/40 text-foreground',
      )}
    >
      {text}
    </div>
  )
}

function PriceBox({
  auction,
  isSeller,
  offsetMs,
  onChanged,
}: {
  auction: AuctionDetail
  isSeller: boolean
  offsetMs: number
  onChanged: (auction: AuctionDetail) => void
}) {
  const { t, i18n } = useTranslation()
  const { isAuthenticated } = useAuth()
  const money = (amount: number) => formatMoney(amount, auction.currency, i18n.language)
  const active = auction.status === 'Active'
  const bidOnByMe = auction.bids.some(bid => bid.isMine)
  const increment = money(auction.minIncrement)

  return (
    <Card className="h-fit">
      <CardContent className="flex flex-col gap-4">
        <div>
          <div className="text-xs uppercase tracking-wide text-muted-foreground">
            {auction.bidsCount > 0 ? t('auctions.currentPrice') : t('auctions.startingPrice')}
          </div>
          <div className="font-heading text-3xl font-semibold text-primary">{money(auction.currentPrice)}</div>
          <div className="mt-1 text-sm text-muted-foreground">{t('auctions.bidsCount', { count: auction.bidsCount })}</div>
        </div>

        {auction.reserveMet !== null && (
          <div className={cn('text-sm', auction.reserveMet ? 'text-success' : 'text-muted-foreground')}>
            {auction.reserveMet ? t('auctions.reserveMet') : t('auctions.reserveNotMet')}
          </div>
        )}
        {isSeller && auction.reservePrice !== null && (
          <div className="text-sm text-muted-foreground">{t('auctions.yourReserve', { amount: money(auction.reservePrice) })}</div>
        )}

        {active && (
          <div className="flex flex-col gap-1 text-sm">
            <AuctionCountdown endsAt={auction.endsAt} offsetMs={offsetMs} className="font-heading text-lg text-foreground" />
            <span className="text-muted-foreground">
              {t('auctions.endsAt', { date: formatMoment(auction.endsAt, t, i18n.language) })}
            </span>
            <span className="text-muted-foreground">
              {auction.incrementIsAutomatic
                ? t('auctions.incrementAutomatic', { amount: increment })
                : t('auctions.increment', { amount: increment })}
            </span>
          </div>
        )}
        {!active && (
          <div className="text-sm text-muted-foreground">
            {t('auctions.endedAt', {
              date: formatMoment(auction.endedAt ?? auction.cancelledAt ?? auction.endsAt, t, i18n.language),
            })}
          </div>
        )}

        {active && auction.isLeading && <Badge variant="success">{t('auctions.youLead')}</Badge>}
        {active && !auction.isLeading && bidOnByMe && <Badge variant="warning">{t('auctions.youAreOutbid')}</Badge>}

        {active && !isAuthenticated && (
          <Button asChild>
            <Link to="/login" state={{ from: `/auction/${auction.id}` }}>
              {t('auctions.loginToBid')}
            </Link>
          </Button>
        )}
        {active && isAuthenticated && !isSeller && (
          <>
            <BidForm auction={auction} onChanged={onChanged} />
            <WatchButton auction={auction} />
          </>
        )}
      </CardContent>
    </Card>
  )
}

function BidForm({ auction, onChanged }: { auction: AuctionDetail; onChanged: (auction: AuctionDetail) => void }) {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()
  const [amount, setAmount] = useState('')
  const [message, setMessage] = useState<{ text: string; error: boolean } | null>(null)
  const money = (value: number) => formatMoney(value, auction.currency, i18n.language)
  const minimum = auction.nextMinimumBid

  const mutation = useMutation({
    mutationFn: (value: number) => placeBid(auction.id, value),
    onMutate: () => setMessage(null),
    onSuccess: updated => {
      onChanged(updated)
      setAmount('')
      setMessage({ text: t('auctions.bidPlaced'), error: false })
    },
    onError: error => {
      // A refused bid carries the auction as it now stands; without it, read it again.
      const fresh = isAxiosError<BidRefusal>(error) ? error.response?.data?.auction : undefined
      if (fresh) onChanged(fresh)
      else queryClient.invalidateQueries({ queryKey: auctionQueryKey(auction.id) })
      const text =
        fresh && auctionErrorReason(error) === 'BidTooLow'
          ? t('auctions.outbidBy', {
              price: formatMoney(fresh.currentPrice, fresh.currency, i18n.language),
              minimum: formatMoney(fresh.nextMinimumBid, fresh.currency, i18n.language),
            })
          : auctionErrorText(error, t)
      setMessage({ text, error: true })
    },
  })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const problem = bidProblem(amount, minimum)
    if (problem) {
      setMessage({
        text:
          problem.key === 'auctions.amountTooLow'
            ? t(problem.key, { amount: money(minimum) })
            : t(problem.key, { max: formatNumber(problem.params?.max ?? 0, i18n.language) }),
        error: true,
      })
      return
    }
    mutation.mutate(parseAmount(amount) as number)
  }

  return (
    <div className="flex flex-col gap-3 border-t border-border pt-4">
      <Button onClick={() => mutation.mutate(minimum)} disabled={mutation.isPending}>
        <Gavel className="size-4" />
        {auction.bidsCount === 0
          ? t('auctions.bidFirst', { amount: money(minimum) })
          : t('auctions.bidStep', { amount: formatNumber(auction.minIncrement, i18n.language) })}
      </Button>
      {auction.bidsCount > 0 && (
        <p className="-mt-1 text-xs text-muted-foreground">{t('auctions.bidStepHint', { amount: money(minimum) })}</p>
      )}

      <form onSubmit={submit} noValidate className="flex flex-col gap-1.5">
        <Label htmlFor="auction-bid-amount">{t('auctions.amountLabel')}</Label>
        <div className="flex gap-2">
          <Input
            id="auction-bid-amount"
            type="number"
            min={0}
            step="0.01"
            inputMode="decimal"
            value={amount}
            onChange={event => setAmount(event.target.value)}
            placeholder={t('auctions.amountPlaceholder', { amount: money(minimum) })}
          />
          <Button type="submit" variant="outline" disabled={mutation.isPending}>
            {mutation.isPending ? t('auctions.bidding') : t('auctions.bid')}
          </Button>
        </div>
      </form>

      {message && (
        <p
          role={message.error ? 'alert' : 'status'}
          className={cn('text-sm', message.error ? 'text-destructive' : 'text-success')}
        >
          {message.text}
        </p>
      )}
      <p className="text-xs text-muted-foreground">{t('auctions.bindingNote')}</p>
    </div>
  )
}

function WatchButton({ auction }: { auction: AuctionDetail }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: () => (auction.isWatching ? unwatchAuction(auction.id) : watchAuction(auction.id)),
    // The page says whether one watches, and the Bidding list holds the watched auctions.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['auctions'] }),
  })

  return (
    <>
      <Button
        variant="outline"
        size="sm"
        aria-pressed={auction.isWatching}
        onClick={() => mutation.mutate()}
        disabled={mutation.isPending}
      >
        <Star className={cn('size-3.5', auction.isWatching && 'fill-primary text-primary')} />
        {auction.isWatching ? t('auctions.watching') : t('auctions.watch')}
      </Button>
      {mutation.isError && (
        <p role="alert" className="text-sm text-destructive">
          {auctionErrorText(mutation.error, t)}
        </p>
      )}
    </>
  )
}

/** Every bid, the highest first: "Наддаващ N" to everyone, the bidder's name to the seller, "ти" on one's own. */
function BidHistory({ auction, isSeller }: { auction: AuctionDetail; isSeller: boolean }) {
  const { t, i18n } = useTranslation()

  return (
    <section>
      <h2 className="mb-3 text-xs font-medium uppercase tracking-widest text-muted-foreground">{t('auctions.history')}</h2>
      {auction.bids.length === 0 ? (
        <p className="text-sm italic text-muted-foreground">{t('auctions.noBids')}</p>
      ) : (
        <ol className="flex flex-col divide-y divide-border rounded-md border border-border">
          {auction.bids.map((bid, index) => (
            <li key={`${bid.placedAt}-${bid.amount}`} className="flex flex-wrap items-center justify-between gap-2 px-3 py-2 text-sm">
              <span className="flex flex-wrap items-center gap-2">
                <span className="text-foreground">
                  {isSeller && bid.bidderDisplayName
                    ? bid.bidderDisplayName
                    : t('auctions.bidder', { number: bid.bidderNumber })}
                </span>
                {bid.isMine && <span className="text-xs text-primary">({t('auctions.you')})</span>}
                {index === 0 && auction.status === 'Active' && <Badge variant="success">{t('auctions.leading')}</Badge>}
              </span>
              <span className="flex items-center gap-3">
                <span className="font-heading font-semibold text-foreground">
                  {formatMoney(bid.amount, auction.currency, i18n.language)}
                </span>
                <span className="text-xs text-muted-foreground">{formatMoment(bid.placedAt, t, i18n.language)}</span>
              </span>
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}
