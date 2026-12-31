import type { AuctionBid, AuctionCard, AuctionDeal, AuctionDetail, AuctionItem } from '@/types'

let sequence = 0
const nextId = () => `00000000-0000-4000-a000-${String(++sequence).padStart(12, '0')}`

/** A running auction of one bottle without a bid, ending a day after the fixed "now" of the tests. */
export function auctionCard(overrides: Partial<AuctionCard> = {}): AuctionCard {
  return {
    id: nextId(),
    title: 'Lagavulin 16',
    coverImageUrl: null,
    bottlesCount: 1,
    currency: 'EUR',
    currentPrice: 100,
    bidsCount: 0,
    endsAt: '2026-12-14T12:00:00Z',
    status: 'Active',
    deal: null,
    ...overrides,
  }
}

/** A deal awaiting receipt, bought by the signed-in collector of `testUtils` unless the test says otherwise. */
export function auctionDeal(overrides: Partial<AuctionDeal> = {}): AuctionDeal {
  return {
    id: nextId(),
    auctionId: nextId(),
    buyerId: '99999999-9999-9999-9999-999999999999',
    buyerDisplayName: 'Collector',
    price: 120,
    currency: 'EUR',
    status: 'AwaitingReceipt',
    barChoice: 'Added',
    offeredAt: null,
    answerDueAt: null,
    acceptedAt: '2026-12-13T12:00:00Z',
    completedAt: null,
    cancelledAt: null,
    cancelledByBuyer: false,
    sellerDecisionDueAt: null,
    ratingClosesAt: null,
    myRating: null,
    ...overrides,
  }
}

export function auctionItem(overrides: Partial<AuctionItem> = {}): AuctionItem {
  return {
    bottleId: nextId(),
    name: 'Lagavulin 16',
    distilleryId: null,
    distilleryName: 'Lagavulin',
    productId: null,
    productBrand: null,
    category: 'Whisky',
    age: 16,
    vintageYear: null,
    volumeMl: 700,
    condition: 'Sealed',
    coverImageUrl: null,
    imageUrls: [],
    quantity: 1,
    ...overrides,
  }
}

export function auctionBid(overrides: Partial<AuctionBid> = {}): AuctionBid {
  return {
    amount: 100,
    placedAt: '2026-12-13T11:00:00Z',
    bidderNumber: 1,
    bidderDisplayName: null,
    isMine: false,
    ...overrides,
  }
}

/** A running auction's page as a visitor sees it: no bid, no reserve, sold by another collector. */
export function auctionDetail(overrides: Partial<AuctionDetail> = {}): AuctionDetail {
  return {
    id: nextId(),
    title: 'Lagavulin 16',
    description: null,
    coverImageUrl: null,
    bottlesCount: 1,
    seller: { id: nextId(), displayName: 'Seller', avatarUrl: null, rating: null },
    items: [auctionItem()],
    currency: 'EUR',
    startingPrice: 100,
    currentPrice: 100,
    minIncrement: 5,
    incrementIsAutomatic: true,
    nextMinimumBid: 100,
    reserveMet: null,
    reservePrice: null,
    bidsCount: 0,
    bids: [],
    startsAt: '2026-12-13T10:00:00Z',
    endsAt: '2026-12-14T12:00:00Z',
    status: 'Active',
    endedAt: null,
    cancelledAt: null,
    cancelledByAdmin: false,
    isLeading: false,
    isWatching: false,
    canEdit: false,
    serverNow: '2026-12-13T12:00:00Z',
    deal: null,
    deals: [],
    pendingSellerDecision: null,
    ...overrides,
  }
}
