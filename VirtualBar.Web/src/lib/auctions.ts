import type { TFunction } from 'i18next'
import { isAxiosError } from 'axios'
import type {
  AuctionDeal,
  AuctionDetail,
  AuctionErrorReason,
  AuctionStatus,
  ApiErrorBody,
  EditAuctionPayload,
  SpiritCategory,
  StartAuctionPayload,
} from '../types'
import { formatDate, formatNumber, formatTime } from './localeFormat'

/** The durations the API allows (`Auctions:AllowedDurationsDays`) and the one it picks by default (#215). */
export const AUCTION_DURATIONS = [1, 3, 5, 7, 10, 14] as const
export const DEFAULT_AUCTION_DURATION = 7

/** The API's bounds (`AuctionLimits`, `Auctions` settings), checked before sending so the message is translated. */
export const MAX_BOTTLES_PER_LOT = 50
export const MAX_AUCTION_TITLE = 150
export const MAX_AUCTION_DESCRIPTION = 2000
export const MAX_AUCTION_AMOUNT = 1_000_000

/** An auction's status in words, and the badge it shows with. */
export const AUCTION_STATUS_KEYS: Record<AuctionStatus, string> = {
  Active: 'auctions.statusActive',
  Sold: 'auctions.statusSold',
  Unsold: 'auctions.statusUnsold',
  Cancelled: 'auctions.statusCancelled',
}

export const AUCTION_STATUS_VARIANTS: Record<AuctionStatus, 'success' | 'secondary' | 'destructive' | 'warning'> = {
  Active: 'warning',
  Sold: 'success',
  Unsold: 'secondary',
  Cancelled: 'destructive',
}

/** The tabs of `/auctions`, as the `tab` URL parameter names them; `current` is the default and stays out of the URL. */
export const AUCTION_TABS = ['current', 'selling', 'bidding'] as const
export type AuctionTab = (typeof AUCTION_TABS)[number]

export function parseAuctionTab(value: string | null): AuctionTab {
  return AUCTION_TABS.find(tab => tab === value) ?? 'current'
}

export function parseAuctionCategory(value: string | null, categories: readonly SpiritCategory[]): SpiritCategory | undefined {
  return categories.find(c => c === value)
}

/** A price as the app writes one: the currency, then the amount in the interface's language ("EUR 1 250"). */
export function formatMoney(amount: number, currency: string, language: string | undefined): string {
  return `${currency} ${formatNumber(amount, language)}`
}

/**
 * Reads an amount from a price field: "1250.5", or "1250,5" with a decimal comma. Null for anything that is not a
 * positive amount of whole cents, so the form can say so before sending, as the API would.
 */
export function parseAmount(text: string): number | null {
  const normalized = text.trim().replace(',', '.')
  if (!/^\d+(\.\d{1,2})?$/.test(normalized)) return null
  const value = Number(normalized)
  return value > 0 ? value : null
}

/** How far the server's clock is ahead of this one, from a page read at `receivedAt` (ms since epoch). */
export function clockOffset(serverNow: string, receivedAt: number): number {
  return new Date(serverNow).getTime() - receivedAt
}

/** The milliseconds left until `endsAt`, by the server's clock; never below 0. */
export function remainingMs(endsAt: string, offsetMs: number, now: number): number {
  return Math.max(0, new Date(endsAt).getTime() - (now + offsetMs))
}

const pad = (value: number) => value.toString().padStart(2, '0')

/** "03:14:05" under a day, "2 д 03:14:05" above; the caller shows its own text once nothing is left. */
export function formatRemaining(ms: number, t: TFunction): string {
  const totalSeconds = Math.floor(ms / 1000)
  const days = Math.floor(totalSeconds / 86_400)
  const hours = Math.floor((totalSeconds % 86_400) / 3600)
  const minutes = Math.floor((totalSeconds % 3600) / 60)
  const seconds = totalSeconds % 60
  const time = `${pad(hours)}:${pad(minutes)}:${pad(seconds)}`
  return days > 0 ? t('auctions.countdownDays', { days, time }) : time
}

/** The last two minutes, when a bid moves the end and the page reads the auction every 2 s. */
export const FINAL_MINUTES_MS = 2 * 60 * 1000

/**
 * How often an auction's page reads it again: every 15 s while it runs, every 2 s in its last two minutes, and never
 * once it has ended (#215, slice 08).
 */
export function auctionPollInterval(active: boolean, remaining: number): number | false {
  if (!active) return false
  return remaining <= FINAL_MINUTES_MS ? 2000 : 15_000
}

const REASON_KEYS: Record<AuctionErrorReason, string> = {
  NoBottleLeft: 'auctions.errorNoBottleLeft',
  BidTooLow: 'auctions.errorBidTooLow',
  AuctionEnded: 'auctions.errorEnded',
  TooManyRunning: 'auctions.errorTooManyRunning',
  HasBids: 'auctions.errorHasBids',
  PhotoRequired: 'auctions.errorPhotoRequired',
}

/** The `reason` of a refused auction request, when the API sent one of `AuctionErrorReasons`. */
export function auctionErrorReason(error: unknown): AuctionErrorReason | undefined {
  if (!isAxiosError<ApiErrorBody>(error)) return undefined
  const reason: unknown = error.response?.data?.reason
  // Own keys only: an inherited name such as "toString" is not a reason.
  return typeof reason === 'string' && Object.hasOwn(REASON_KEYS, reason) ? (reason as AuctionErrorReason) : undefined
}

/** A refusal in the page's language: the reason's own text, else the generic one. */
export function auctionErrorText(error: unknown, t: TFunction): string {
  const reason = auctionErrorReason(error)
  return t(reason ? REASON_KEYS[reason] : 'auctions.errorGeneric')
}

/** A moment in the interface's language: "15.12.2026 г. в 18:05" / "15 Dec 2026 at 18:05". */
export function formatMoment(value: string, t: TFunction, language: string | undefined): string {
  return t('auctions.moment', { date: formatDate(value, language), time: formatTime(value, language) })
}

/** A deal's next step: the i18n key of its text, and the deadline that text names. */
export interface DealStep {
  key: string
  due?: string
}

/**
 * What a deal waits for, as a card in the Selling or Bidding list says it (#215, slice 07): the i18n key and the
 * deadline it names, if any. Null when nothing waits for anyone.
 * - The seller: the buyer's confirmation, their own decision after a buyer backed out, or a next bidder's answer.
 * - The buyer: confirming receipt, answering an offered lot, or adding a received lot to their bar.
 */
export function dealStep(deal: AuctionDeal, asSeller: boolean): DealStep | null {
  if (asSeller) {
    if (deal.sellerDecisionDueAt) return { key: 'auctions.stepDecideBy', due: deal.sellerDecisionDueAt }
    if (deal.status === 'AwaitingReceipt') return { key: 'auctions.stepAwaitingBuyer' }
    if (deal.status === 'Offered' && deal.answerDueAt) return { key: 'auctions.stepOfferedNext', due: deal.answerDueAt }
    if (deal.status === 'Completed') return { key: 'auctions.stepSold' }
    return null
  }
  if (deal.status === 'AwaitingReceipt') return { key: 'auctions.stepConfirmReceipt' }
  if (deal.status === 'Offered' && deal.answerDueAt) return { key: 'auctions.stepAnswerBy', due: deal.answerDueAt }
  if (deal.status === 'Completed') {
    return { key: deal.barChoice === 'Added' ? 'auctions.stepInBar' : 'auctions.stepAddToBar' }
  }
  return null
}

/** What the start form holds: the amounts as typed, so a check can say what is wrong with them. */
export interface StartAuctionValues {
  items: { bottleId: string; quantity: number }[]
  title: string
  description: string
  currency: string
  startingPrice: string
  minIncrement: string
  reservePrice: string
  durationDays: number
  acceptLegalNotice: boolean
}

/** The first thing wrong with a form: the i18n key of its message and the numbers it names. */
export interface FormProblem {
  key: string
  params?: Record<string, number>
}

/** An amount field's problem: empty is fine only when it is optional. */
function amountProblem(text: string, optional: boolean): FormProblem | null {
  if (optional && !text.trim()) return null
  const amount = parseAmount(text)
  if (amount === null) return { key: 'auctions.priceInvalid' }
  if (amount > MAX_AUCTION_AMOUNT) return { key: 'auctions.priceTooHigh', params: { max: MAX_AUCTION_AMOUNT } }
  return null
}

export function lotSize(items: { quantity: number }[]): number {
  return items.reduce((sum, item) => sum + item.quantity, 0)
}

/**
 * Checks the start form with the API's bounds before sending (#215), so the message is in the page's language: the
 * lot's size, a title for a lot of more than one entry, the lengths, the amounts (the reserve not below the start),
 * and the legal notice. Null when the form can be sent.
 */
export function startAuctionProblem(values: StartAuctionValues): FormProblem | null {
  if (lotSize(values.items) > MAX_BOTTLES_PER_LOT) {
    return { key: 'auctions.lotTooBig', params: { max: MAX_BOTTLES_PER_LOT } }
  }
  return (
    textProblem(values.title, values.description, values.items.length > 1) ??
    pricesProblem(values.startingPrice, values.minIncrement, values.reservePrice) ??
    (values.acceptLegalNotice ? null : { key: 'auctions.legalRequired' })
  )
}

/** The title (required for a lot of more than one entry) and the description, within the API's lengths. */
export function textProblem(title: string, description: string, titleRequired: boolean): FormProblem | null {
  const trimmed = title.trim()
  if (titleRequired && !trimmed) return { key: 'auctions.titleRequired' }
  if (trimmed.length > MAX_AUCTION_TITLE) return { key: 'auctions.titleTooLong', params: { max: MAX_AUCTION_TITLE } }
  if (description.trim().length > MAX_AUCTION_DESCRIPTION) {
    return { key: 'auctions.descriptionTooLong', params: { max: MAX_AUCTION_DESCRIPTION } }
  }
  return null
}

/** The starting price (required), the increment and the reserve (optional), the reserve not below the start. */
export function pricesProblem(startingPrice: string, minIncrement: string, reservePrice: string): FormProblem | null {
  const problem =
    amountProblem(startingPrice, false) ?? amountProblem(minIncrement, true) ?? amountProblem(reservePrice, true)
  if (problem) return problem
  const reserve = parseAmount(reservePrice)
  if (reserve !== null && reserve < (parseAmount(startingPrice) as number)) return { key: 'auctions.reserveBelowStart' }
  return null
}

/** An optional amount as the API takes it: null when the field is empty. */
export function optionalAmount(text: string): number | null {
  return text.trim() ? parseAmount(text) : null
}

/** The request of a form that passed `startAuctionProblem`: trimmed texts, a blank one null. */
export function startAuctionPayload(values: StartAuctionValues): StartAuctionPayload {
  return {
    title: values.title.trim() || null,
    description: values.description.trim() || null,
    currency: values.currency,
    startingPrice: parseAmount(values.startingPrice) as number,
    minIncrement: optionalAmount(values.minIncrement),
    reservePrice: optionalAmount(values.reservePrice),
    durationDays: values.durationDays,
    items: values.items.map(item => ({ bottleId: item.bottleId, quantity: item.quantity })),
    acceptLegalNotice: values.acceptLegalNotice,
  }
}

/**
 * The query of one auction's page. It sits under `['auctions']`, so a change anywhere that invalidates the auctions
 * refreshes the page too.
 */
export const auctionQueryKey = (id: string) => ['auctions', 'detail', id] as const

/** What the seller's edit form holds (#215): the texts and the amounts as typed. */
export interface EditAuctionValues {
  title: string
  description: string
  startingPrice: string
  minIncrement: string
  reservePrice: string
}

/** The form of an auction as it stands: an automatic increment leaves its field empty, as the start form did. */
export function editValuesOf(auction: AuctionDetail): EditAuctionValues {
  return {
    title: auction.title,
    description: auction.description ?? '',
    startingPrice: String(auction.startingPrice),
    minIncrement: auction.incrementIsAutomatic ? '' : String(auction.minIncrement),
    reservePrice: auction.reservePrice === null ? '' : String(auction.reservePrice),
  }
}

/** The edit form's first problem, with the start form's bounds; a lot of more than one entry keeps a title. */
export function editAuctionProblem(values: EditAuctionValues, titleRequired: boolean): FormProblem | null {
  return (
    textProblem(values.title, values.description, titleRequired) ??
    pricesProblem(values.startingPrice, values.minIncrement, values.reservePrice)
  )
}

/** The request of an edit form that passed `editAuctionProblem`: trimmed texts, a blank one null. */
export function editAuctionPayload(values: EditAuctionValues): EditAuctionPayload {
  return {
    title: values.title.trim() || null,
    description: values.description.trim() || null,
    startingPrice: parseAmount(values.startingPrice) as number,
    minIncrement: optionalAmount(values.minIncrement),
    reservePrice: optionalAmount(values.reservePrice),
  }
}

/**
 * A typed bid's problem, before it is sent: not an amount, over the limit, or below the lowest bid accepted now
 * (`auctions.amountTooLow`, which the page fills with that minimum). Null when it can be sent.
 */
export function bidProblem(text: string, minimum: number): FormProblem | null {
  return amountProblem(text, false) ?? ((parseAmount(text) as number) < minimum ? { key: 'auctions.amountTooLow' } : null)
}
