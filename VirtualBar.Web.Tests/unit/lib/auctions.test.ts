import { describe, expect, it } from 'vitest'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import {
  AUCTION_STATUS_KEYS,
  auctionErrorReason,
  auctionErrorText,
  auctionPollInterval,
  clockOffset,
  dealStep,
  formatMoment,
  formatMoney,
  formatRemaining,
  lotSize,
  optionalAmount,
  parseAmount,
  parseAuctionCategory,
  parseAuctionTab,
  remainingMs,
  startAuctionPayload,
  startAuctionProblem,
} from '@/lib/auctions'
import type { StartAuctionValues } from '@/lib/auctions'
import type { AuctionErrorReason, SpiritCategory } from '@/types'
import { auctionDeal } from '../fixtures/auctions'
import { apiError, networkError } from '../testUtils'

const t = i18n.t.bind(i18n)

/** A form that can be sent: one bottle, a starting price, the notice ticked. */
const values = (overrides: Partial<StartAuctionValues> = {}): StartAuctionValues => ({
  items: [{ bottleId: 'b1', quantity: 1 }],
  title: '',
  description: '',
  currency: 'EUR',
  startingPrice: '100',
  minIncrement: '',
  reservePrice: '',
  durationDays: 7,
  acceptLegalNotice: true,
  ...overrides,
})

describe('auctions (#215)', () => {
  describe('parseAmount', () => {
    it.each([
      ['100', 100],
      ['99.5', 99.5],
      ['99,50', 99.5],
      [' 12.34 ', 12.34],
    ])('reads %s as %s', (text, amount) => {
      expect(parseAmount(text)).toBe(amount)
    })

    it.each(['', 'abc', '0', '0.00', '-5', '1.234', '1e3', '12.'])('refuses %j', text => {
      expect(parseAmount(text)).toBeNull()
    })
  })

  it('optionalAmount is null for an empty field and the amount otherwise', () => {
    expect(optionalAmount('  ')).toBeNull()
    expect(optionalAmount('7,5')).toBe(7.5)
  })

  it('formatMoney writes the currency before the amount in the interface language', () => {
    expect(formatMoney(1250.5, 'EUR', 'bg')).toBe('EUR 1250,5')
    expect(formatMoney(12345, 'GBP', 'en')).toBe('GBP 12,345')
  })

  it('formatMoment writes a date and a time in the interface language', () => {
    expect(formatMoment('2026-12-15T12:05:00Z', t, 'bg')).toMatch(/^15\.12\.2026 г\. в \d{2}:05$/)
  })

  describe('the countdown', () => {
    it('counts from the server clock: a server ahead by a minute leaves a minute less', () => {
      const now = Date.parse('2026-12-13T12:00:00Z')
      const offset = clockOffset('2026-12-13T12:01:00Z', now)
      expect(offset).toBe(60_000)
      expect(remainingMs('2026-12-13T12:10:00Z', offset, now)).toBe(9 * 60_000)
    })

    it('never goes below zero once the end has passed', () => {
      expect(remainingMs('2026-12-13T12:00:00Z', 0, Date.parse('2026-12-13T13:00:00Z'))).toBe(0)
    })

    it('writes hours, minutes and seconds under a day, and the days above', () => {
      expect(formatRemaining(((3 * 60 + 14) * 60 + 5) * 1000, t)).toBe('03:14:05')
      expect(formatRemaining((2 * 86_400 + 59) * 1000, t)).toBe(i18n.t('auctions.countdownDays', { days: 2, time: '00:00:59' }))
    })

    it('reads the auction every 15 s, every 2 s in its last two minutes, and not once it ended', () => {
      expect(auctionPollInterval(true, 10 * 60_000)).toBe(15_000)
      expect(auctionPollInterval(true, 2 * 60_000)).toBe(2000)
      expect(auctionPollInterval(false, 10 * 60_000)).toBe(false)
    })
  })

  describe('the URL', () => {
    it('reads a known tab and falls back to the current auctions', () => {
      expect(parseAuctionTab('selling')).toBe('selling')
      expect(parseAuctionTab('bidding')).toBe('bidding')
      expect(parseAuctionTab('other')).toBe('current')
      expect(parseAuctionTab(null)).toBe('current')
    })

    it('reads only a known category', () => {
      const categories: SpiritCategory[] = ['Whisky', 'Rum']
      expect(parseAuctionCategory('Rum', categories)).toBe('Rum')
      expect(parseAuctionCategory('Beer', categories)).toBeUndefined()
    })
  })

  it('has a text for every status', () => {
    for (const key of Object.values(AUCTION_STATUS_KEYS)) expect(i18n.exists(key)).toBe(true)
  })

  describe('dealStep', () => {
    it('tells the seller to decide while a decision waits, with its deadline', () => {
      const deal = auctionDeal({ status: 'Cancelled', cancelledByBuyer: true, sellerDecisionDueAt: '2026-12-15T12:00:00Z' })
      expect(dealStep(deal, true)).toEqual({ key: 'auctions.stepDecideBy', due: '2026-12-15T12:00:00Z' })
    })

    it.each([
      ['AwaitingReceipt', 'auctions.stepAwaitingBuyer'],
      ['Completed', 'auctions.stepSold'],
    ] as const)('tells the seller of a deal %s: %s', (status, key) => {
      expect(dealStep(auctionDeal({ status }), true)).toEqual({ key })
    })

    it('tells the seller when the next bidder must answer', () => {
      const deal = auctionDeal({ status: 'Offered', answerDueAt: '2026-12-15T12:00:00Z' })
      expect(dealStep(deal, true)).toEqual({ key: 'auctions.stepOfferedNext', due: '2026-12-15T12:00:00Z' })
    })

    it('says nothing to the seller of a cancelled deal they already decided on', () => {
      expect(dealStep(auctionDeal({ status: 'Cancelled' }), true)).toBeNull()
    })

    it('tells the buyer to confirm receipt, to answer an offered lot, then to add the lot to their bar', () => {
      expect(dealStep(auctionDeal({ status: 'AwaitingReceipt' }), false)).toEqual({ key: 'auctions.stepConfirmReceipt' })
      expect(dealStep(auctionDeal({ status: 'Offered', answerDueAt: '2026-12-15T12:00:00Z' }), false)).toEqual({
        key: 'auctions.stepAnswerBy',
        due: '2026-12-15T12:00:00Z',
      })
      expect(dealStep(auctionDeal({ status: 'Completed', barChoice: 'Pending' }), false)).toEqual({
        key: 'auctions.stepAddToBar',
      })
      expect(dealStep(auctionDeal({ status: 'Completed', barChoice: 'Skipped' }), false)).toEqual({
        key: 'auctions.stepAddToBar',
      })
      expect(dealStep(auctionDeal({ status: 'Completed', barChoice: 'Added' }), false)).toEqual({ key: 'auctions.stepInBar' })
    })

    it('says nothing to a buyer whose deal ended without a sale', () => {
      expect(dealStep(auctionDeal({ status: 'Declined' }), false)).toBeNull()
      expect(dealStep(auctionDeal({ status: 'Offered', answerDueAt: null }), false)).toBeNull()
      expect(dealStep(auctionDeal({ status: 'Offered', answerDueAt: null }), true)).toBeNull()
    })
  })

  describe('startAuctionProblem', () => {
    it('accepts a lot of one bottle without a title', () => {
      expect(startAuctionProblem(values())).toBeNull()
    })

    it('refuses a lot of more than 50 bottles', () => {
      const items = [
        { bottleId: 'b1', quantity: 30 },
        { bottleId: 'b2', quantity: 21 },
      ]
      expect(lotSize(items)).toBe(51)
      expect(startAuctionProblem(values({ items, title: 'Lot' }))).toEqual({ key: 'auctions.lotTooBig', params: { max: 50 } })
    })

    it('requires a title for a lot of two entries', () => {
      const items = [
        { bottleId: 'b1', quantity: 1 },
        { bottleId: 'b2', quantity: 1 },
      ]
      expect(startAuctionProblem(values({ items, title: '   ' }))).toEqual({ key: 'auctions.titleRequired' })
      expect(startAuctionProblem(values({ items, title: 'Two Islays' }))).toBeNull()
    })

    it('keeps the title and the description within the API lengths', () => {
      expect(startAuctionProblem(values({ title: 'x'.repeat(151) }))).toEqual({
        key: 'auctions.titleTooLong',
        params: { max: 150 },
      })
      expect(startAuctionProblem(values({ description: 'x'.repeat(2001) }))).toEqual({
        key: 'auctions.descriptionTooLong',
        params: { max: 2000 },
      })
    })

    it.each([
      [{ startingPrice: '' }, { key: 'auctions.priceInvalid' }],
      [{ startingPrice: '0' }, { key: 'auctions.priceInvalid' }],
      [{ startingPrice: '1000000.01' }, { key: 'auctions.priceTooHigh', params: { max: 1_000_000 } }],
      [{ minIncrement: '0,001' }, { key: 'auctions.priceInvalid' }],
      [{ reservePrice: 'abc' }, { key: 'auctions.priceInvalid' }],
      [{ reservePrice: '99.99' }, { key: 'auctions.reserveBelowStart' }],
    ])('refuses the amounts %j', (overrides, problem) => {
      expect(startAuctionProblem(values(overrides))).toEqual(problem)
    })

    it('accepts a reserve equal to the starting price, and an increment of its own', () => {
      expect(startAuctionProblem(values({ reservePrice: '100', minIncrement: '2,50' }))).toBeNull()
    })

    it('requires the legal notice last, once everything else is right', () => {
      expect(startAuctionProblem(values({ acceptLegalNotice: false }))).toEqual({ key: 'auctions.legalRequired' })
      expect(startAuctionProblem(values({ acceptLegalNotice: false, startingPrice: '' }))).toEqual({
        key: 'auctions.priceInvalid',
      })
    })

    it('has a text for every problem it names', () => {
      for (const key of ['lotTooBig', 'titleRequired', 'titleTooLong', 'descriptionTooLong', 'priceInvalid', 'priceTooHigh', 'reserveBelowStart', 'legalRequired'])
        expect(bg.auctions).toHaveProperty(key)
    })
  })

  it('startAuctionPayload trims the texts, leaves blanks null and reads the amounts', () => {
    expect(
      startAuctionPayload(
        values({ title: '  Two Islays ', description: ' ', minIncrement: '2,5', reservePrice: '', durationDays: 3 }),
      ),
    ).toEqual({
      title: 'Two Islays',
      description: null,
      currency: 'EUR',
      startingPrice: 100,
      minIncrement: 2.5,
      reservePrice: null,
      durationDays: 3,
      items: [{ bottleId: 'b1', quantity: 1 }],
      acceptLegalNotice: true,
    })
  })

  describe('a refusal', () => {
    const REASONS: AuctionErrorReason[] = ['NoBottleLeft', 'BidTooLow', 'AuctionEnded', 'TooManyRunning', 'HasBids']

    it.each(REASONS)('says why for %s, in the page language', reason => {
      const error = apiError(409, { error: 'English text', reason })
      expect(auctionErrorReason(error)).toBe(reason)
      expect(auctionErrorText(error, t)).not.toBe(bg.auctions.errorGeneric)
      expect(auctionErrorText(error, t)).not.toContain('auctions.')
    })

    it('is generic for an unknown or inherited reason, a missing one and a network failure', () => {
      for (const error of [apiError(409, { reason: 'SomethingNew' }), apiError(409, { reason: 'toString' }), apiError(500), networkError(), new Error('x')]) {
        expect(auctionErrorReason(error)).toBeUndefined()
        expect(auctionErrorText(error, t)).toBe(bg.auctions.errorGeneric)
      }
    })
  })
})
