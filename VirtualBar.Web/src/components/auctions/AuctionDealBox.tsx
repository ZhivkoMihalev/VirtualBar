import type { ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Ban, Check, Gift, MessageCircle, PackageCheck, Undo2, X } from 'lucide-react'
import {
  acceptAuctionLot,
  addAuctionLotToBar,
  cancelAuctionDeal,
  confirmAuctionReceipt,
  declineAuctionLot,
  offerToNextBidder,
  rateAuctionDeal,
  releaseAuctionLot,
  skipAddAuctionLotToBar,
  updateAuctionDealRating,
} from '../../api/auctionsApi'
import type { AuctionDeal, AuctionDetail, AuctionSellerDecision } from '../../types'
import { useChat } from '../../contexts/useChat'
import AddToBarChoice from '../AddToBarChoice'
import DealRatingSection from '../ratings/DealRatingSection'
import ConfirmAction from './ConfirmAction'
import { auctionErrorText, auctionQueryKey, formatMoment } from '@/lib/auctions'
import { formatMoney } from '@/lib/localeFormat'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'

/**
 * The deal of an ended auction (#215), for its buyer and its seller, each with the steps that are theirs: the buyer
 * confirms receipt, answers a lot offered to them, adds the lot to their bar; the seller decides after a buyer backed
 * out; either side cancels a deal awaiting receipt and rates one that ended. Every step returns the auction's page,
 * which `onChanged` takes; a refused step reloads it, since the deal moved on.
 *
 * A next bidder did not win the lot: they bought it at their own highest bid, after the winner backed out. A deal the
 * seller offered (`offeredAt`) says so to both sides (#247).
 */
export default function AuctionDealBox({
  auction,
  isSeller,
  onChanged,
}: {
  auction: AuctionDetail
  isSeller: boolean
  onChanged: (auction: AuctionDetail) => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: (step: () => Promise<AuctionDetail>) => step(),
    onSuccess: onChanged,
    onError: () => queryClient.invalidateQueries({ queryKey: auctionQueryKey(auction.id) }),
  })
  const run = (step: () => Promise<AuctionDetail>) => mutation.mutate(step)

  const deal = auction.deal
  const decision = isSeller ? auction.pendingSellerDecision : null
  if (!deal && !decision) return null

  return (
    <Card className="mb-8 border-primary/40">
      <CardContent className="flex flex-col gap-4">
        <h2 className="text-xs font-medium uppercase tracking-widest text-muted-foreground">{t('auctions.dealTitle')}</h2>
        {deal &&
          (isSeller ? (
            <SellerDeal deal={deal} run={run} pending={mutation.isPending} />
          ) : (
            <BuyerDeal auction={auction} deal={deal} run={run} pending={mutation.isPending} />
          ))}
        {decision && <SellerDecision auction={auction} decision={decision} run={run} pending={mutation.isPending} />}
        {mutation.isError && (
          <p role="alert" className="text-sm text-destructive">
            {auctionErrorText(mutation.error, t)}
          </p>
        )}
      </CardContent>
    </Card>
  )
}

type Run = (step: () => Promise<AuctionDetail>) => void

function Step({ text, children }: { text: string; children?: ReactNode }) {
  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm leading-relaxed text-foreground">{text}</p>
      {children && <div className="flex flex-wrap items-start gap-2">{children}</div>}
    </div>
  )
}

/** The rating of a deal that ended, through the auction rating endpoints. */
function AuctionDealRating({ deal, counterpartyName }: { deal: AuctionDeal; counterpartyName: string }) {
  return (
    <DealRatingSection
      deal={{
        ratingClosesAt: deal.ratingClosesAt,
        myRating: deal.myRating,
        rate: payload => rateAuctionDeal(deal.id, payload),
        update: payload => updateAuctionDealRating(deal.id, payload),
      }}
      counterpartyName={counterpartyName}
    />
  )
}

function BuyerDeal({ auction, deal, run, pending }: { auction: AuctionDetail; deal: AuctionDeal; run: Run; pending: boolean }) {
  const { t, i18n } = useTranslation()
  const { openChat } = useChat()
  const price = formatMoney(deal.price, deal.currency, i18n.language)
  const seller = auction.seller.displayName

  switch (deal.status) {
    case 'AwaitingReceipt':
      return (
        <Step text={t(deal.offeredAt ? 'auctions.buyerAwaitingBought' : 'auctions.buyerAwaiting', { price })}>
          <Button size="sm" onClick={() => run(() => confirmAuctionReceipt(deal.id))} disabled={pending}>
            <PackageCheck className="size-3.5" />
            {t('offers.confirmAuctionReceipt')}
          </Button>
          <Button size="sm" variant="outline" onClick={() => openChat(auction.seller.id)}>
            <MessageCircle className="size-3.5" />
            {t('auctions.messageSeller')}
          </Button>
          <ConfirmAction
            label={t('auctions.cancelDeal')}
            icon={<Ban className="size-3.5" />}
            title={t('auctions.cancelDealConfirm')}
            text={t('auctions.buyerCancelText')}
            confirmLabel={t('auctions.cancelDeal')}
            cancelLabel={t('auctions.keepDeal')}
            onConfirm={() => run(() => cancelAuctionDeal(deal.id))}
            disabled={pending}
          />
        </Step>
      )
    case 'Offered':
      return (
        <Step
          text={t('auctions.buyerOffered', {
            price,
            date: deal.answerDueAt ? formatMoment(deal.answerDueAt, t, i18n.language) : '',
          })}
        >
          <Button size="sm" onClick={() => run(() => acceptAuctionLot(deal.id))} disabled={pending}>
            <Check className="size-3.5" />
            {t('auctions.acceptLot', { price })}
          </Button>
          <Button size="sm" variant="outline" onClick={() => run(() => declineAuctionLot(deal.id))} disabled={pending}>
            <X className="size-3.5" />
            {t('auctions.declineLot')}
          </Button>
        </Step>
      )
    case 'Completed':
      return (
        <Step text={t('auctions.buyerCompleted')}>
          {deal.barChoice === 'Added' ? (
            <p className="text-sm text-muted-foreground">{t('auctions.lotInBar')}</p>
          ) : (
            <AddToBarChoice
              barChoice={deal.barChoice}
              add={() => addAuctionLotToBar(deal.id)}
              skip={() => skipAddAuctionLotToBar(deal.id)}
              question={t('auctions.addLotQuestion')}
              skippedHint={t('auctions.lotSkippedHint')}
            />
          )}
          <AuctionDealRating deal={deal} counterpartyName={seller} />
        </Step>
      )
    case 'Cancelled':
      return (
        <Step text={deal.cancelledByBuyer ? t('auctions.buyerCancelled') : t('auctions.buyerCancelledBySeller')}>
          <AuctionDealRating deal={deal} counterpartyName={seller} />
        </Step>
      )
    case 'Declined':
      return <Step text={t('auctions.buyerDeclined')} />
    case 'Expired':
      return <Step text={t('auctions.buyerExpired')} />
  }
}

function SellerDeal({ deal, run, pending }: { deal: AuctionDeal; run: Run; pending: boolean }) {
  const { t, i18n } = useTranslation()
  const price = formatMoney(deal.price, deal.currency, i18n.language)
  const name = deal.buyerDisplayName

  switch (deal.status) {
    case 'AwaitingReceipt':
      return (
        <Step text={t(deal.offeredAt ? 'auctions.sellerAwaitingBought' : 'auctions.sellerAwaiting', { name, price })}>
          <ConfirmAction
            label={t('auctions.cancelDeal')}
            icon={<Ban className="size-3.5" />}
            title={t('auctions.cancelDealConfirm')}
            text={t('auctions.sellerCancelText')}
            confirmLabel={t('auctions.cancelDeal')}
            cancelLabel={t('auctions.keepDeal')}
            onConfirm={() => run(() => cancelAuctionDeal(deal.id))}
            disabled={pending}
          />
        </Step>
      )
    case 'Offered':
      return (
        <Step
          text={t('auctions.sellerOffered', {
            name,
            price,
            date: deal.answerDueAt ? formatMoment(deal.answerDueAt, t, i18n.language) : '',
          })}
        />
      )
    case 'Completed':
      return (
        <Step text={t('auctions.sellerCompleted', { name })}>
          <AuctionDealRating deal={deal} counterpartyName={name} />
        </Step>
      )
    case 'Cancelled':
      return (
        <Step text={deal.cancelledByBuyer ? t('auctions.sellerBuyerBackedOut', { name }) : t('auctions.sellerCancelled', { name })}>
          <AuctionDealRating deal={deal} counterpartyName={name} />
        </Step>
      )
    case 'Declined':
      return <Step text={t('auctions.sellerDeclined', { name })} />
    case 'Expired':
      return <Step text={t('auctions.sellerExpired', { name })} />
  }
}

/** After a buyer backed out, or a next bidder said no: offer the lot to the next bidder, or take the bottles back. */
function SellerDecision({
  auction,
  decision,
  run,
  pending,
}: {
  auction: AuctionDetail
  decision: AuctionSellerDecision
  run: Run
  pending: boolean
}) {
  const { t, i18n } = useTranslation()
  const next =
    decision.nextBidderDisplayName ??
    (decision.nextBidderNumber === null ? null : t('auctions.bidder', { number: decision.nextBidderNumber }))

  return (
    <Step text={t('auctions.decideBy', { date: formatMoment(decision.dueAt, t, i18n.language) })}>
      {decision.nextBidderId && next && decision.nextPrice !== null ? (
        <Button size="sm" onClick={() => run(() => offerToNextBidder(auction.id))} disabled={pending}>
          <Gift className="size-3.5" />
          {t('auctions.offerNext', { name: next, price: formatMoney(decision.nextPrice, auction.currency, i18n.language) })}
        </Button>
      ) : (
        <p className="w-full text-sm text-muted-foreground">{t('auctions.noNextBidder')}</p>
      )}
      <ConfirmAction
        label={t('auctions.release')}
        icon={<Undo2 className="size-3.5" />}
        title={t('auctions.releaseConfirm')}
        text={t('auctions.releaseText')}
        confirmLabel={t('auctions.release')}
        cancelLabel={t('auctions.keepDeal')}
        onConfirm={() => run(() => releaseAuctionLot(auction.id))}
        disabled={pending}
      />
    </Step>
  )
}
