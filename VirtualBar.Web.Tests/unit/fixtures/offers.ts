import type { DealRating, Offer } from '@/types'

let sequence = 0
const nextId = () => `00000000-0000-4000-a000-${String(++sequence).padStart(12, '0')}`

/** A pending offer of 100 EUR from Buyer to Seller, unless the test says otherwise. */
export function offer(overrides: Partial<Offer> = {}): Offer {
  return {
    id: nextId(),
    bottleId: nextId(),
    bottleName: 'Lagavulin 16',
    productBrand: null,
    buyerId: nextId(),
    buyerDisplayName: 'Buyer',
    sellerId: nextId(),
    sellerDisplayName: 'Seller',
    offeredPrice: 100,
    currency: 'EUR',
    message: null,
    status: 'Pending',
    respondedAt: null,
    completedAt: null,
    cancelledAt: null,
    createdAt: '2026-11-01T10:00:00Z',
    barChoice: 'Added',
    ratingClosesAt: null,
    myRating: null,
    ...overrides,
  }
}

/** The buyer's hidden 4-star rating of the seller (#128), unless the test says otherwise. */
export function dealRating(overrides: Partial<DealRating> = {}): DealRating {
  return {
    id: nextId(),
    kind: 'Offer',
    offerId: nextId(),
    auctionDealId: null,
    auctionId: null,
    dealTitle: 'Lagavulin 16',
    raterId: nextId(),
    raterDisplayName: 'Buyer',
    raterAvatarUrl: null,
    ratedUserId: nextId(),
    ratedAs: 'Seller',
    stars: 4,
    comment: null,
    dealCompleted: true,
    isShown: false,
    createdAt: '2026-11-20T10:00:00Z',
    ...overrides,
  }
}
