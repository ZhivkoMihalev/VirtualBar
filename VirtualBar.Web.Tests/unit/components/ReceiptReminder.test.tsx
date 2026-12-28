import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { confirmAuctionReceipt, getBiddingAuctions } from '@/api/auctionsApi'
import { login, logout } from '@/api/authApi'
import { confirmReceipt, getSentOffers } from '@/api/offersApi'
import ReceiptReminder, { RECEIPT_REMINDER_KEY } from '@/components/ReceiptReminder'
import { useAuth } from '@/contexts/useAuth'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { auctionCard, auctionDeal, auctionDetail } from '../fixtures/auctions'
import { offer } from '../fixtures/offers'
import { renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/authApi')
vi.mock('@/api/offersApi')

/**
 * The app around the reminder: it reads the reminder's two lists again, as a deal step or a window focus does, logs
 * the collector out and in, and, once both lists have come back, shows how many purchases they hold that wait, so a
 * test knows the page has the lists before it looks at the reminder.
 */
function Session() {
  const queryClient = useQueryClient()
  const { isAuthenticated, login: logIn, logout: logOut } = useAuth()
  const { data: sent } = useQuery({
    queryKey: ['offers', 'sent'],
    queryFn: getSentOffers,
    enabled: isAuthenticated,
  })
  const { data: bidding } = useQuery({
    queryKey: ['auctions', 'bidding'],
    queryFn: getBiddingAuctions,
    enabled: isAuthenticated,
  })
  const waiting =
    sent && bidding
      ? sent.filter(offer => offer.status === 'AwaitingReceipt').length +
        bidding.filter(auction => auction.deal?.status === 'AwaitingReceipt').length
      : null

  const readAgain = () => {
    queryClient.invalidateQueries({ queryKey: ['offers'] })
    queryClient.invalidateQueries({ queryKey: ['auctions'] })
  }

  return (
    <>
      {waiting !== null && <p>{`waiting: ${waiting}`}</p>}
      <button onClick={readAgain}>read again</button>
      <button onClick={logOut}>log out</button>
      <button onClick={() => logIn(signedInUser.email, 'password')}>log in</button>
    </>
  )
}

/**
 * Clicks one of the Session's buttons. They are not the reminder's, and an open dialog hides the page behind it from
 * user-event, so they are found hidden and clicked with fireEvent.
 */
function press(name: string) {
  fireEvent.click(screen.getByRole('button', { name, hidden: true }))
}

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
    expect(screen.getByRole('link', { name: bg.offers.reminderAll })).toHaveAttribute('href', '/offers')

    await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmReceipt }))

    await waitFor(() => expect(confirmReceipt).toHaveBeenCalledWith(waiting.id))
  })

  /** "16 Year Old" alone did not say whose bottle the buyer waits for, beside an auction's title that does (#287). */
  it('names a catalog bottle with its brand, once', async () => {
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([
      offer({ status: 'AwaitingReceipt', bottleName: '16 Year Old', productBrand: 'Lagavulin' }),
      offer({ status: 'AwaitingReceipt', bottleName: 'Roku Gin', productBrand: 'Roku' }),
    ])
    renderWithProviders(<ReceiptReminder />)

    expect(await screen.findByText('Lagavulin · 16 Year Old')).toBeInTheDocument()
    expect(screen.getByText('Roku Gin')).toBeInTheDocument()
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
    // The offers page lists no auction lot, so a reminder with only lots does not send the buyer there (#235).
    expect(screen.queryByRole('link', { name: bg.offers.reminderAll })).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmAuctionReceipt }))

    await waitFor(() => expect(confirmAuctionReceipt).toHaveBeenCalledWith(deal.id))
  })

  /** A lot the seller offered to the next bidder was bought by them, not won (#235). */
  it('says a lot the next bidder accepted was bought on the day they accepted it, not won', async () => {
    signIn()
    vi.mocked(getSentOffers).mockResolvedValue([])
    const deal = auctionDeal({
      status: 'AwaitingReceipt',
      offeredAt: '2026-12-11T12:00:00Z',
      acceptedAt: '2026-12-12T12:00:00Z',
    })
    vi.mocked(getBiddingAuctions).mockResolvedValue([auctionCard({ title: 'Two Islays', status: 'Sold', deal })])
    renderWithProviders(<ReceiptReminder />)

    const reminder = await screen.findByRole('dialog', { name: bg.offers.reminderTitle })
    expect(within(reminder).getByText(i18n.t('offers.reminderAuctionBought', { date: '12.12.2026 г.' }))).toBeInTheDocument()
    expect(within(reminder).queryByText(/спечелен/)).not.toBeInTheDocument()
  })

  /**
   * The reminder asks when the session starts, after a login or when the app opens with a saved one, about the
   * purchases waiting then (#130). A purchase that starts waiting later in the session, as the buyer accepts a lot or
   * a seller accepts their offer, waits for the next session: it opened over the page a second after the buyer's own
   * click (#235).
   */
  describe('once per session (#235)', () => {
    it('does not open for purchases that start waiting during the session, and asks about them after a reload', async () => {
      signIn()
      vi.mocked(getSentOffers).mockResolvedValue([])
      const { unmount } = renderWithProviders(
        <>
          <ReceiptReminder />
          <Session />
        </>,
      )
      expect(await screen.findByText('waiting: 0')).toBeInTheDocument()

      // The buyer accepts a lot offered to them, and a seller accepts their offer.
      const lot = auctionCard({
        title: 'Two Islays',
        status: 'Sold',
        deal: auctionDeal({ status: 'AwaitingReceipt', offeredAt: '2026-12-11T12:00:00Z' }),
      })
      vi.mocked(getBiddingAuctions).mockResolvedValue([lot])
      vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'AwaitingReceipt', bottleName: 'Springbank 21' })])
      press('read again')

      expect(await screen.findByText('waiting: 2')).toBeInTheDocument()
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()

      // The app opens again with the saved session: a new session, which asks about both.
      unmount()
      renderWithProviders(<ReceiptReminder />)
      const reminder = await screen.findByRole('dialog', { name: bg.offers.reminderTitle })
      expect(within(reminder).getByText('Springbank 21')).toBeInTheDocument()
      expect(within(reminder).getByRole('link', { name: 'Two Islays' })).toBeInTheDocument()
    })

    it('keeps to the purchases that waited when the session started', async () => {
      signIn()
      const springbank = offer({ status: 'AwaitingReceipt', bottleName: 'Springbank 21' })
      vi.mocked(getSentOffers).mockResolvedValue([springbank])
      renderWithProviders(
        <>
          <ReceiptReminder />
          <Session />
        </>,
      )
      const reminder = await screen.findByRole('dialog', { name: bg.offers.reminderTitle })
      expect(within(reminder).getByText('Springbank 21')).toBeInTheDocument()

      vi.mocked(getSentOffers).mockResolvedValue([
        springbank,
        offer({ status: 'AwaitingReceipt', bottleName: 'Hibiki 17' }),
      ])
      press('read again')

      expect(await screen.findByText('waiting: 2')).toBeInTheDocument()
      expect(within(reminder).getByText('Springbank 21')).toBeInTheDocument()
      expect(within(reminder).queryByText('Hibiki 17')).not.toBeInTheDocument()
    })

    it('asks at the next login about what waits then, reading the lists again though they were just read', async () => {
      signIn()
      vi.mocked(getSentOffers).mockResolvedValue([])
      vi.mocked(logout).mockResolvedValue()
      vi.mocked(login).mockResolvedValue({ token: 'a-new-jwt-token', user: signedInUser })
      // The app keeps a list for 30 s: the lists read just before the login are still fresh at the login.
      renderWithProviders(
        <>
          <ReceiptReminder />
          <Session />
        </>,
        { staleTime: 30_000 },
      )
      expect(await screen.findByText('waiting: 0')).toBeInTheDocument()

      vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'AwaitingReceipt', bottleName: 'Springbank 21' })])
      press('read again')
      expect(await screen.findByText('waiting: 1')).toBeInTheDocument()
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()

      press('log out')
      press('log in')

      const reminder = await screen.findByRole('dialog', { name: bg.offers.reminderTitle })
      expect(within(reminder).getByText('Springbank 21')).toBeInTheDocument()
    })
  })
})
