import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { confirmAuctionReceipt, getBiddingAuctions } from '@/api/auctionsApi'
import { confirmReceipt, getSentOffers } from '@/api/offersApi'
import ReceiptReminder, { RECEIPT_REMINDER_KEY } from '@/components/ReceiptReminder'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { auctionCard, auctionDeal, auctionDetail } from '../fixtures/auctions'
import { offer } from '../fixtures/offers'
import { renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/offersApi')

describe('ReceiptReminder', () => {
  beforeEach(() => {
    sessionStorage.clear()
    vi.mocked(getBiddingAuctions).mockResolvedValue([])
  })

  it('renders nothing for a visitor and asks the API nothing', () => {
    renderWithProviders(<ReceiptReminder />)

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(getSentOffers).not.toHaveBeenCalled()
    expect(getBiddingAuctions).not.toHaveBeenCalled()
  })

  it('renders nothing when no purchase waits for the buyer', async () => {
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'Pending' }), offer({ status: 'Accepted' })])
    renderWithProviders(<ReceiptReminder />)

    await waitFor(() => expect(getSentOffers).toHaveBeenCalled())
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  /** A buyer whose accepted offer waits for them is asked when they log in whether the bottle arrived (#130). */
  it('asks the buyer about each purchase that waits, and confirms the one they received', async () => {
    signIn()
    const waiting = offer({
      status: 'AwaitingReceipt',
      bottleName: 'Springbank 21',
      sellerDisplayName: 'Ivan',
      respondedAt: '2026-11-02T12:00:00Z',
    })
    vi.mocked(getSentOffers).mockResolvedValue([waiting, offer({ status: 'Pending', bottleName: 'Still pending' })])
    vi.mocked(confirmReceipt).mockResolvedValue({ ...waiting, status: 'Accepted' })
    renderWithProviders(<ReceiptReminder />)

    expect(await screen.findByRole('dialog', { name: bg.offers.reminderTitle })).toBeInTheDocument()
    expect(screen.getByText('Springbank 21')).toBeInTheDocument()
    expect(
      screen.getByText(
        i18n.t('offers.reminderFrom', { name: 'Ivan', date: '2.11.2026 г.' }),
      ),
    ).toBeInTheDocument()
    expect(screen.queryByText('Still pending')).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmReceipt }))

    await waitFor(() => expect(confirmReceipt).toHaveBeenCalledWith(waiting.id))
  })

  it('puts the reminder off until the next login with "Още не"', async () => {
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'AwaitingReceipt' })])
    const { unmount } = renderWithProviders(<ReceiptReminder />)

    await userEvent.click(await screen.findByRole('button', { name: bg.offers.reminderLater }))

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(sessionStorage.getItem(RECEIPT_REMINDER_KEY)).toBe('jwt-token')

    // The same session opening the app again: still put off.
    unmount()
    renderWithProviders(<ReceiptReminder />)
    await waitFor(() => expect(getSentOffers).toHaveBeenCalledTimes(2))
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })

  it('asks again after a new login, whose session the reminder was not put off for', async () => {
    sessionStorage.setItem(RECEIPT_REMINDER_KEY, 'an-earlier-token')
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'AwaitingReceipt' })])
    renderWithProviders(<ReceiptReminder />)

    expect(await screen.findByRole('dialog', { name: bg.offers.reminderTitle })).toBeInTheDocument()
  })

  /** A won lot waits for its buyer like a bought bottle (#215): the reminder asks about it too. */
  it('asks the buyer about a won auction lot that waits, and confirms it', async () => {
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([])
    const deal = auctionDeal({ status: 'AwaitingReceipt', acceptedAt: '2026-12-10T12:00:00Z' })
    const won = auctionCard({ title: 'Two Islays', status: 'Sold', deal })
    vi.mocked(getBiddingAuctions).mockResolvedValue([won, auctionCard({ title: 'Still running' })])
    vi.mocked(confirmAuctionReceipt).mockResolvedValue(auctionDetail())
    renderWithProviders(<ReceiptReminder />)

    expect(await screen.findByRole('dialog', { name: bg.offers.reminderTitle })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Two Islays' })).toHaveAttribute('href', `/auction/${won.id}`)
    expect(screen.getByText(i18n.t('offers.reminderAuctionFrom', { date: '10.12.2026 г.' }))).toBeInTheDocument()
    expect(screen.queryByText('Still running')).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmAuctionReceipt }))

    await waitFor(() => expect(confirmAuctionReceipt).toHaveBeenCalledWith(deal.id))
  })
})
