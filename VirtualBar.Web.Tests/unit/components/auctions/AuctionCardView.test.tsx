import { act, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import AuctionCardView from '@/components/auctions/AuctionCardView'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { auctionCard } from '../../fixtures/auctions'
import { NBSP, renderWithProviders } from '../../testUtils'

/** The tests' "now": a day before the fixture's auctions end. */
const NOW = new Date('2026-12-13T12:00:00Z')

describe('AuctionCardView (#215)', () => {
  beforeEach(() => {
    // Only the clock and the countdown's interval: React Query keeps its own timers.
    vi.useFakeTimers({ toFake: ['Date', 'setInterval', 'clearInterval'] })
    vi.setSystemTime(NOW)
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  it('links to the auction and shows the lot, its starting price before the first bid and the time left', () => {
    const auction = auctionCard({ title: 'Two Islays', bottlesCount: 2, currentPrice: 100, bidsCount: 0 })
    renderWithProviders(<AuctionCardView auction={auction} />)

    expect(screen.getByRole('link', { name: /Two Islays/ })).toHaveAttribute('href', `/auction/${auction.id}`)
    expect(screen.getByText(i18n.t('auctions.bottles', { count: 2 }))).toBeInTheDocument()
    expect(screen.getByText(bg.auctions.startingPrice)).toBeInTheDocument()
    expect(screen.queryByText(bg.auctions.currentPrice)).not.toBeInTheDocument()
    // A no-break space keeps "EUR" and the amount on one line (#241).
    expect(screen.getByText('EUR 100').textContent).toBe(`EUR${NBSP}100`)
    expect(screen.getByText(i18n.t('auctions.bidsCount', { count: 0 }))).toBeInTheDocument()
    expect(
      screen.getByText(i18n.t('auctions.endsIn', { time: i18n.t('auctions.countdownDays', { days: 1, time: '00:00:00' }) })),
    ).toBeInTheDocument()
  })

  it('counts down every second', () => {
    renderWithProviders(<AuctionCardView auction={auctionCard()} />)

    act(() => vi.advanceTimersByTime(1000))

    expect(screen.getByText(i18n.t('auctions.endsIn', { time: '23:59:59' }))).toBeInTheDocument()
  })

  it('names the price the current one once someone has bid', () => {
    renderWithProviders(<AuctionCardView auction={auctionCard({ currentPrice: 1250, bidsCount: 3 })} />)

    expect(screen.getByText(bg.auctions.currentPrice)).toBeInTheDocument()
    expect(screen.getByText('EUR 1250')).toBeInTheDocument()
    expect(screen.getByText(i18n.t('auctions.bidsCount', { count: 3 }))).toBeInTheDocument()
  })

  it('says it ended once the time is up, before the job closes it', () => {
    renderWithProviders(<AuctionCardView auction={auctionCard({ endsAt: '2026-12-13T11:59:00Z' })} />)

    expect(screen.getByText(bg.auctions.ended)).toBeInTheDocument()
  })

  it.each([
    ['Sold', bg.auctions.statusSold],
    ['Unsold', bg.auctions.statusUnsold],
    ['Cancelled', bg.auctions.statusCancelled],
  ] as const)('shows the status of an auction %s instead of the countdown', (status, text) => {
    renderWithProviders(<AuctionCardView auction={auctionCard({ status })} />)

    expect(screen.getByText(text)).toBeInTheDocument()
    expect(screen.queryByText(/^Остават/)).not.toBeInTheDocument()
  })

  it('adds the footer it is given under the link', () => {
    renderWithProviders(<AuctionCardView auction={auctionCard()} footer={<span>next step</span>} />)

    expect(screen.getByText('next step')).toBeInTheDocument()
    expect(screen.getByRole('link')).not.toHaveTextContent('next step')
  })
})
