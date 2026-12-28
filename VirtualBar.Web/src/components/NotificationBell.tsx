import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { Bell } from 'lucide-react'
import { useChat } from '../contexts/useChat'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import {
  getNotifications,
  markNotificationRead,
  markAllNotificationsRead,
} from '../api/notificationsApi'
import { addToBar, getSentOffers, skipAddToBar } from '../api/offersApi'
import { addAuctionLotToBar, getBiddingAuctions, skipAddAuctionLotToBar } from '../api/auctionsApi'
import type { AuctionNotificationType, NotificationItem, NotificationType, OfferBarChoice } from '../types'
import AddToBarChoice from './AddToBarChoice'
import { keepFocusElsewhere } from '@/lib/focus'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Badge } from '@/components/ui/badge'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'
import { ScrollArea } from '@/components/ui/scroll-area'

function relativeTime(iso: string, t: TFunction): string {
  const diffMs = Date.now() - new Date(iso).getTime()
  const minutes = Math.floor(diffMs / 60000)
  if (minutes < 1) return t('notifications.justNow')
  if (minutes < 60) return t('notifications.minutesAgo', { count: minutes })
  const hours = Math.floor(minutes / 60)
  if (hours < 24) return t('notifications.hoursAgo', { count: hours })
  const days = Math.floor(hours / 24)
  return t('notifications.daysAgo', { count: days })
}

/** The text of each auction notification; `resourceName` is the auction's title, `resourceId` the auction (#215). */
const AUCTION_TEXT_KEYS: Record<AuctionNotificationType, string> = {
  AuctionStarted: 'notifications.auctionStarted',
  AuctionWishListMatch: 'notifications.auctionWishListMatch',
  AuctionFirstBid: 'notifications.auctionFirstBid',
  AuctionOutbid: 'notifications.auctionOutbid',
  AuctionEndingSoon: 'notifications.auctionEndingSoon',
  AuctionWon: 'notifications.auctionWon',
  AuctionLost: 'notifications.auctionLost',
  AuctionEnded: 'notifications.auctionEnded',
  AuctionCancelled: 'notifications.auctionCancelled',
  AuctionBuyerBackedOut: 'notifications.auctionBuyerBackedOut',
  AuctionLotOffered: 'notifications.auctionLotOffered',
  AuctionLotOfferAnswered: 'notifications.auctionLotOfferAnswered',
  AuctionSaleCompleted: 'notifications.auctionSaleCompleted',
  AuctionDealCancelled: 'notifications.auctionDealCancelled',
  AuctionDealRated: 'notifications.auctionDealRated',
  AuctionAddToBarOffered: 'notifications.auctionAddToBarOffered',
}

/**
 * Notifications that name no one: a badge and the bottle questions are the collector's own news, the job's auction
 * notices name the seller only because a notification needs an actor, an admin's cancel is the platform's, and a
 * higher bidder stays "Наддаващ N" to the other bidders (#215).
 */
const WITHOUT_ACTOR = new Set<NotificationType>([
  'BadgeEarned',
  'AddToBarOffered',
  'AuctionOutbid',
  'AuctionEndingSoon',
  'AuctionWon',
  'AuctionLost',
  'AuctionEnded',
  'AuctionCancelled',
  'AuctionAddToBarOffered',
])

function describe(item: NotificationItem, t: TFunction): string {
  switch (item.type) {
    case 'BottleLiked':
      return item.resourceName
        ? t('notifications.bottleLiked', { bottle: item.resourceName })
        : t('notifications.bottleLikedNoName')
    case 'BottleCommented':
      return item.resourceName
        ? t('notifications.bottleCommented', { bottle: item.resourceName })
        : t('notifications.bottleCommentedNoName')
    case 'BottleReviewed':
      return item.resourceName
        ? t('notifications.bottleReviewed', { bottle: item.resourceName })
        : t('notifications.bottleReviewedNoName')
    case 'NewFollower':
      return t('notifications.newFollower')
    case 'NewMessage':
      return t('notifications.newMessage')
    case 'NewBottleFromFollowing':
      return item.resourceName
        ? t('notifications.newBottleFromFollowing', { bottle: item.resourceName })
        : t('notifications.newBottleFromFollowingNoName')
    case 'BottleListedForSale':
      return item.resourceName
        ? t('notifications.bottleListedForSale', { bottle: item.resourceName })
        : t('notifications.bottleListedForSaleNoName')
    case 'WishListMatch':
      return item.resourceName
        ? t('notifications.wishListMatch', { bottle: item.resourceName })
        : t('notifications.wishListMatchNoName')
    case 'OfferReceived':
      return item.resourceName
        ? t('notifications.offerReceived', { bottle: item.resourceName })
        : t('notifications.offerReceivedNoName')
    case 'OfferAccepted':
      return item.resourceName
        ? t('notifications.offerAccepted', { bottle: item.resourceName })
        : t('notifications.offerAcceptedNoName')
    case 'OfferDeclined':
      return item.resourceName
        ? t('notifications.offerDeclined', { bottle: item.resourceName })
        : t('notifications.offerDeclinedNoName')
    case 'BadgeEarned': {
      const name = item.resourceName
        ? t(`badges.${item.resourceName}.name`, { defaultValue: item.resourceName })
        : ''
      return name
        ? `${t('notifications.badgeEarned')} ${name}`
        : t('notifications.badgeEarned')
    }
    case 'ProductRequestApproved':
      return item.resourceName
        ? t('notifications.productRequestApproved', { name: item.resourceName })
        : t('notifications.productRequestApprovedNoName')
    case 'ProductRequestRejected':
      return item.resourceName
        ? t('notifications.productRequestRejected', { name: item.resourceName })
        : t('notifications.productRequestRejectedNoName')
    case 'SaleCompleted':
      return item.resourceName
        ? t('notifications.saleCompleted', { bottle: item.resourceName })
        : t('notifications.saleCompletedNoName')
    case 'DealCancelled':
      return item.resourceName
        ? t('notifications.dealCancelled', { bottle: item.resourceName })
        : t('notifications.dealCancelledNoName')
    case 'DealRated':
      return item.resourceName
        ? t('notifications.dealRated', { bottle: item.resourceName })
        : t('notifications.dealRatedNoName')
    case 'AddToBarOffered':
      return item.resourceName
        ? t('notifications.addToBarOffered', { bottle: item.resourceName })
        : t('notifications.addToBarOfferedNoName')
    default:
      // Every auction type names the auction's title (#215).
      return t(AUCTION_TEXT_KEYS[item.type], { title: item.resourceName ?? '' })
  }
}

function targetPath(item: NotificationItem): string | null {
  switch (item.type) {
    case 'BottleLiked':
    case 'BottleCommented':
    case 'BottleReviewed':
    case 'NewFollower':
    case 'NewBottleFromFollowing':
    case 'BottleListedForSale':
      return `/bar/${item.actorId}`
    case 'NewMessage':
      return null
    case 'WishListMatch':
      return '/marketplace'
    case 'OfferReceived':
    case 'OfferAccepted':
    case 'OfferDeclined':
    case 'SaleCompleted':
    case 'DealCancelled':
    case 'DealRated':
    case 'AddToBarOffered':
      return '/offers'
    case 'BadgeEarned':
    case 'ProductRequestApproved':
    case 'ProductRequestRejected':
      return '/profile'
    default:
      // Every auction type points at the auction (#215).
      return item.resourceId ? `/auction/${item.resourceId}` : '/auctions'
  }
}

/** What the bell needs to ask a buyer about the bottles of a completed deal. */
interface BarChoiceQuestion {
  barChoice: OfferBarChoice
  add: () => Promise<unknown>
  skip: () => Promise<unknown>
  question: string
  skippedHint: string
}

/** `onOpenItem` runs when a notification is opened: the mobile menu, which the bell is in on a phone, closes (#272). */
export default function NotificationBell({ onOpenItem }: { onOpenItem?: () => void }) {
  const { t } = useTranslation()
  const navigate = useNavigate()
  const { openChat } = useChat()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)

  const { data: summary } = useQuery({
    queryKey: ['notifications'],
    queryFn: getNotifications,
    refetchInterval: 30_000,
  })

  const readMutation = useMutation({
    mutationFn: markNotificationRead,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['notifications'] }),
  })

  const readAllMutation = useMutation({
    mutationFn: markAllNotificationsRead,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['notifications'] }),
  })

  const unreadCount = summary?.unreadCount ?? 0
  const notifications = (summary?.notifications ?? []).slice(0, 30)

  // A question about a bought bottle (#218) or a won lot (#215) offers its answers while the buyer has not added it.
  // The sent offers, and the Bidding list whose cards carry the buyer's deal, say where each choice stands, so each is
  // read only when such a question is in the list.
  const asksAboutABottle = notifications.some(n => n.type === 'AddToBarOffered')
  const asksAboutALot = notifications.some(n => n.type === 'AuctionAddToBarOffered')
  const { data: sentOffers } = useQuery({
    queryKey: ['offers', 'sent'],
    queryFn: getSentOffers,
    enabled: asksAboutABottle,
  })
  const { data: biddingAuctions } = useQuery({
    queryKey: ['auctions', 'bidding'],
    queryFn: getBiddingAuctions,
    enabled: asksAboutALot,
  })

  function barChoiceOf(item: NotificationItem): BarChoiceQuestion | null {
    if (item.type === 'AddToBarOffered') {
      const offer = sentOffers?.find(o => o.id === item.resourceId)
      if (!offer || offer.status !== 'Accepted' || offer.barChoice === 'Added') return null
      return {
        barChoice: offer.barChoice,
        add: () => addToBar(offer.id),
        skip: () => skipAddToBar(offer.id),
        question: t('offers.addToBarQuestion'),
        skippedHint: t('offers.skippedHint'),
      }
    }
    if (item.type === 'AuctionAddToBarOffered') {
      const deal = biddingAuctions?.find(a => a.id === item.resourceId)?.deal
      if (!deal || deal.status !== 'Completed' || deal.barChoice === 'Added') return null
      return {
        barChoice: deal.barChoice,
        add: () => addAuctionLotToBar(deal.id),
        skip: () => skipAddAuctionLotToBar(deal.id),
        question: t('auctions.addLotQuestion'),
        skippedHint: t('auctions.lotSkippedHint'),
      }
    }
    return null
  }

  function handleItemClick(item: NotificationItem) {
    if (!item.isRead) readMutation.mutate(item.id)
    setOpen(false)
    onOpenItem?.()
    if (item.type === 'NewMessage') {
      openChat(item.actorId)
      return
    }
    const path = targetPath(item)
    if (path) navigate(path)
  }

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <Button
          variant="ghost"
          size="icon"
          className="relative"
          aria-label={t('notifications.title')}
        >
          <Bell className="size-5 text-primary" />
          {unreadCount > 0 && (
            <Badge className="absolute -top-1 -right-1 h-4 min-w-4 justify-center rounded-full px-1 text-[10px]">
              {unreadCount > 99 ? '99+' : unreadCount}
            </Badge>
          )}
        </Button>
      </PopoverTrigger>
      {/* As high as the room beside the bell, which on a phone is less than the whole list: the header stays and the
          list scrolls in what is left (#270). */}
      <PopoverContent
        align="end"
        collisionPadding={8}
        onCloseAutoFocus={keepFocusElsewhere}
        className="max-h-(--radix-popover-content-available-height) w-[340px] max-w-(--radix-popover-content-available-width) gap-0 p-0"
      >
        <div className="flex shrink-0 items-center justify-between border-b border-border px-4 py-3">
          <span className="text-sm font-medium text-primary">{t('notifications.title')}</span>
          {unreadCount > 0 && (
            <Button
              variant="link"
              size="sm"
              onClick={() => readAllMutation.mutate()}
              disabled={readAllMutation.isPending}
            >
              {t('notifications.markAllRead')}
            </Button>
          )}
        </div>

        {notifications.length === 0 ? (
          <div className="px-4 py-7 text-center text-sm text-muted-foreground">
            {t('notifications.empty')}
          </div>
        ) : (
          <ScrollArea className="flex min-h-0 flex-col [&>[data-slot=scroll-area-viewport]]:max-h-[420px]">
            <div className="w-full break-words">
            {notifications.map((item) => {
              const barChoice = barChoiceOf(item)
              return (
                <div
                  key={item.id}
                  className={cn('border-b border-border', item.isRead ? 'bg-transparent' : 'bg-accent')}
                >
                  <button
                    onClick={() => handleItemClick(item)}
                    className="block w-full px-4 py-3 text-left"
                  >
                    <div className="text-sm leading-snug text-foreground">
                      {!WITHOUT_ACTOR.has(item.type) && (
                        <>
                          <span className="font-medium text-primary">{item.actorDisplayName}</span>{' '}
                        </>
                      )}
                      <span>{describe(item, t)}</span>
                    </div>
                    <div className="mt-1 text-xs text-muted-foreground">
                      {relativeTime(item.createdAt, t)}
                    </div>
                  </button>
                  {barChoice && (
                    <div className="px-4 pb-3">
                      <AddToBarChoice
                        {...barChoice}
                        onAnswered={() => {
                          if (!item.isRead) readMutation.mutate(item.id)
                        }}
                      />
                    </div>
                  )}
                </div>
              )
            })}
            </div>
          </ScrollArea>
        )}
      </PopoverContent>
    </Popover>
  )
}
