import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { getAuctions, getBiddingAuctions, getSellingAuctions } from '@/api/auctionsApi'
import { getNotifications } from '@/api/notificationsApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { formatMoment } from '@/lib/auctions'
import AuctionsPage from '@/pages/AuctionsPage'
import { auctionCard, auctionDeal } from '../fixtures/auctions'
import { paged } from '../fixtures/products'
import { networkError, renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/notificationsApi')

function signInCollector() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
}

const renderPage = (route = '/auctions') => renderWithProviders(<AuctionsPage />, { route })

const pill = (label: string) =>
  within(screen.getByRole('group', { name: bg.auctions.categoryFilter })).getByRole('button', { name: label })

describe('AuctionsPage (#215)', () => {
  it('shows a visitor the running auctions without the tabs, whatever the URL asks', async () => {
    vi.mocked(getAuctions).mockResolvedValue(paged([auctionCard({ title: 'Lagavulin 16' })]))
    renderPage('/auctions?tab=selling')

    expect(await screen.findByRole('link', { name: /Lagavulin 16/ })).toBeInTheDocument()
    expect(screen.queryByRole('tablist')).not.toBeInTheDocument()
    expect(getAuctions).toHaveBeenCalledExactlyOnceWith({ category: undefined, page: 1 })
    expect(getSellingAuctions).not.toHaveBeenCalled()
    expect(getBiddingAuctions).not.toHaveBeenCalled()
  })

  it('gives a collector the three tabs and keeps the chosen one in the URL', async () => {
    signInCollector()
    vi.mocked(getAuctions).mockResolvedValue(paged([]))
    vi.mocked(getSellingAuctions).mockResolvedValue([auctionCard({ title: 'My Ardbeg' })])
    const { location } = renderPage()

    expect(await screen.findByText(bg.auctions.emptyCurrent)).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: bg.auctions.tabCurrent })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByRole('tab', { name: bg.auctions.tabBidding })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('tab', { name: bg.auctions.tabSelling }))

    expect(await screen.findByRole('link', { name: /My Ardbeg/ })).toBeInTheDocument()
    expect(location()).toBe('/auctions?tab=selling')

    await userEvent.click(screen.getByRole('tab', { name: bg.auctions.tabCurrent }))
    await waitFor(() => expect(location()).toBe('/auctions'))
  })

  it('opens the tab the URL names, so a notification can lead there', async () => {
    signInCollector()
    vi.mocked(getBiddingAuctions).mockResolvedValue([
      auctionCard({ title: 'Won lot', status: 'Sold', deal: auctionDeal({ status: 'AwaitingReceipt' }) }),
    ])
    renderPage('/auctions?tab=bidding')

    expect(await screen.findByRole('link', { name: /Won lot/ })).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: bg.auctions.tabBidding })).toHaveAttribute('aria-selected', 'true')
    // The buyer is told what the deal waits for.
    expect(screen.getByText(bg.auctions.stepConfirmReceipt)).toBeInTheDocument()
    expect(getAuctions).not.toHaveBeenCalled()
  })

  it('tells the seller what each deal waits for, with its deadline', async () => {
    signInCollector()
    vi.mocked(getSellingAuctions).mockResolvedValue([
      auctionCard({
        title: 'Backed out',
        status: 'Sold',
        deal: auctionDeal({ status: 'Cancelled', cancelledByBuyer: true, sellerDecisionDueAt: '2026-12-15T12:00:00Z' }),
      }),
      auctionCard({ title: 'Still running' }),
    ])
    renderPage('/auctions?tab=selling')

    const due = formatMoment('2026-12-15T12:00:00Z', i18n.t.bind(i18n), 'bg')
    expect(await screen.findByText(i18n.t('auctions.stepDecideBy', { date: due }))).toBeInTheDocument()
    // A running auction without a deal gets no footer.
    expect(screen.getAllByText(i18n.t('auctions.stepDecideBy', { date: due }))).toHaveLength(1)
    expect(screen.getByRole('link', { name: /Still running/ })).toBeInTheDocument()
  })

  it('filters by category through the URL', async () => {
    vi.mocked(getAuctions).mockResolvedValue(paged([auctionCard()]))
    const { location } = renderPage()
    await screen.findAllByRole('link')

    await userEvent.click(pill('Rum'))

    await waitFor(() => expect(getAuctions).toHaveBeenLastCalledWith({ category: 'Rum', page: 1 }))
    expect(location()).toBe('/auctions?category=Rum')
    expect(pill('Rum')).toHaveAttribute('aria-pressed', 'true')
  })

  it('reads the category from the URL', async () => {
    vi.mocked(getAuctions).mockResolvedValue(paged([]))
    renderPage('/auctions?category=Gin')

    await waitFor(() => expect(getAuctions).toHaveBeenCalledWith({ category: 'Gin', page: 1 }))
  })

  it('loads the next page with "Покажи още"', async () => {
    vi.mocked(getAuctions)
      .mockResolvedValueOnce(paged([auctionCard({ title: 'First page' })], true))
      .mockResolvedValueOnce(paged([auctionCard({ title: 'Second page' })]))
    renderPage()

    await userEvent.click(await screen.findByRole('button', { name: bg.auctions.loadMore }))

    expect(await screen.findByRole('link', { name: /Second page/ })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /First page/ })).toBeInTheDocument()
    expect(getAuctions).toHaveBeenLastCalledWith({ category: undefined, page: 2 })
    expect(screen.queryByRole('button', { name: bg.auctions.loadMore })).not.toBeInTheDocument()
  })

  it('says so when the auctions cannot be loaded', async () => {
    vi.mocked(getAuctions).mockRejectedValue(networkError())
    renderPage()

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.auctions.errorLoad)
  })

  it('leads a collector without auctions to their bar', async () => {
    signInCollector()
    vi.mocked(getSellingAuctions).mockResolvedValue([])
    renderPage('/auctions?tab=selling')

    expect(await screen.findByText(bg.auctions.emptySelling)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: bg.auctions.toMyBar })).toHaveAttribute('href', '/dashboard')
  })

  it('says when the collector has bid on nothing', async () => {
    signInCollector()
    vi.mocked(getBiddingAuctions).mockResolvedValue([])
    renderPage('/auctions?tab=bidding')

    expect(await screen.findByText(bg.auctions.emptyBidding)).toBeInTheDocument()
  })

  it('says so when a list of the collector cannot be loaded', async () => {
    signInCollector()
    vi.mocked(getBiddingAuctions).mockRejectedValue(networkError())
    renderPage('/auctions?tab=bidding')

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.auctions.errorLoad)
  })
})
