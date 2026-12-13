import { client } from './client'
import type {
  AuctionCard,
  AuctionDetail,
  DealRating,
  EditAuctionPayload,
  PagedResult,
  RateDealPayload,
  SpiritCategory,
  StartAuctionPayload,
} from '../types'

/** How many cards the Current tab asks for at a time; the API clamps 1–48. */
export const AUCTIONS_PAGE_SIZE = 24

/** The running auctions, the soonest to end first (#215); public. */
export const getAuctions = (params: { category?: SpiritCategory; page: number; pageSize?: number }) =>
  client
    .get<PagedResult<AuctionCard>>('/auctions', {
      params: { category: params.category, page: params.page, pageSize: params.pageSize ?? AUCTIONS_PAGE_SIZE },
    })
    .then(r => r.data)

/** One auction's page, as the caller may see it; public. */
export const getAuction = (id: string) => client.get<AuctionDetail>(`/auctions/${id}`).then(r => r.data)

/** The caller's own auctions, newest first, each card with its deal. */
export const getSellingAuctions = () => client.get<AuctionCard[]>('/auctions/selling').then(r => r.data)

/** The auctions the caller bid on or watches: the running ones first, then the ended ones. */
export const getBiddingAuctions = () => client.get<AuctionCard[]>('/auctions/bidding').then(r => r.data)

export const startAuction = (data: StartAuctionPayload) =>
  client.post<AuctionDetail>('/auctions', data).then(r => r.data)

/** The seller changes the title, the description and the prices, only while no one has bid. */
export const editAuction = (id: string, data: EditAuctionPayload) =>
  client.put<AuctionDetail>(`/auctions/${id}`, data).then(r => r.data)

/** The seller cancels a running auction without a bid; the bottles go back to the bar. */
export const cancelAuction = (id: string) => client.post<AuctionDetail>(`/auctions/${id}/cancel`).then(r => r.data)

/** An admin cancels a running auction, bids or not; the bidders, the watchers and the seller are told. */
export const adminCancelAuction = (id: string) =>
  client.post<AuctionDetail>(`/auctions/${id}/admin-cancel`).then(r => r.data)

/** Bids exactly `amount`; a refused bid's `409` carries the auction as it now stands (`BidRefusal`). */
export const placeBid = (id: string, amount: number) =>
  client.post<AuctionDetail>(`/auctions/${id}/bids`, { amount }).then(r => r.data)

export const watchAuction = (id: string) => client.put(`/auctions/${id}/watch`).then(() => undefined)

export const unwatchAuction = (id: string) => client.delete(`/auctions/${id}/watch`).then(() => undefined)

/** The seller offers the lot to the next bidder, after the buyer backed out or a next bidder said no. */
export const offerToNextBidder = (id: string) =>
  client.post<AuctionDetail>(`/auctions/${id}/offer-next`).then(r => r.data)

/** The seller gives up on the sale: the bottles go back to the bar. */
export const releaseAuctionLot = (id: string) => client.post<AuctionDetail>(`/auctions/${id}/release`).then(r => r.data)

/** The buyer received the lot: the deal completes and they are asked whether to add it to their bar. */
export const confirmAuctionReceipt = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/confirm-receipt`).then(r => r.data)

/** The buyer of a completed deal adds every bottle of the lot to their bar, also after first saying no. */
export const addAuctionLotToBar = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/add-to-bar`).then(r => r.data)

/** The buyer answers "No, thanks" to adding the lot; they can add it later. */
export const skipAddAuctionLotToBar = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/skip-add-to-bar`).then(r => r.data)

/** Either side ends a deal awaiting receipt. */
export const cancelAuctionDeal = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/cancel`).then(r => r.data)

/** The next bidder buys the lot offered to them, before the deadline. */
export const acceptAuctionLot = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/accept`).then(r => r.data)

/** The next bidder turns down the lot offered to them. */
export const declineAuctionLot = (dealId: string) =>
  client.post<AuctionDetail>(`/auctions/deals/${dealId}/decline`).then(r => r.data)

/** Rates the other side of an auction deal that ended, within its rating window. */
export const rateAuctionDeal = (dealId: string, data: RateDealPayload) =>
  client.post<DealRating>(`/auctions/deals/${dealId}/rating`, data).then(r => r.data)

/** Changes one's own rating of an auction deal while it is still hidden. */
export const updateAuctionDealRating = (dealId: string, data: RateDealPayload) =>
  client.put<DealRating>(`/auctions/deals/${dealId}/rating`, data).then(r => r.data)
