import { client } from './client'
import type { DealRating, Offer, RateDealPayload } from '../types'

export interface CreateOfferRequest {
  bottleId: string
  offeredPrice: number
  currency: string
  message?: string
}

export const createOffer = (data: CreateOfferRequest) =>
  client.post<Offer>('/offers', data).then(r => r.data)

export const getReceivedOffers = () =>
  client.get<Offer[]>('/offers/received').then(r => r.data)

export const getSentOffers = () =>
  client.get<Offer[]>('/offers/sent').then(r => r.data)

export const acceptOffer = (id: string) =>
  client.patch<Offer>(`/offers/${id}/accept`).then(r => r.data)

export const declineOffer = (id: string) =>
  client.patch<Offer>(`/offers/${id}/decline`).then(r => r.data)

export const withdrawOffer = (id: string) =>
  client.patch<Offer>(`/offers/${id}/withdraw`).then(r => r.data)

/** The buyer confirms receiving the bottle of an accepted deal: the deal completes (#130), and the buyer is asked about the bottle (#218). */
export const confirmReceipt = (id: string) =>
  client.patch<Offer>(`/offers/${id}/confirm-receipt`).then(r => r.data)

/** The buyer of a completed deal adds its bottle to their bar, also after first saying no (#218). */
export const addToBar = (id: string) =>
  client.patch<Offer>(`/offers/${id}/add-to-bar`).then(r => r.data)

/** The buyer of a completed deal answers "No, thanks" to adding its bottle; they can add it later (#218). */
export const skipAddToBar = (id: string) =>
  client.patch<Offer>(`/offers/${id}/skip-add-to-bar`).then(r => r.data)

/** Either side ends an accepted deal before the buyer confirmed receiving the bottle (#130). */
export const cancelDeal = (id: string) =>
  client.patch<Offer>(`/offers/${id}/cancel`).then(r => r.data)

/** Rates the other side of a deal that ended, within its rating window (#128). */
export const rateDeal = (id: string, data: RateDealPayload) =>
  client.post<DealRating>(`/offers/${id}/rating`, data).then(r => r.data)

/** Changes one's own rating of a deal while it is still hidden (#128). */
export const updateDealRating = (id: string, data: RateDealPayload) =>
  client.put<DealRating>(`/offers/${id}/rating`, data).then(r => r.data)
