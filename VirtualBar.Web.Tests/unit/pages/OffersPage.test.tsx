import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getNotifications } from '@/api/notificationsApi'
import {
  acceptOffer,
  addToBar,
  cancelDeal,
  confirmReceipt,
  getReceivedOffers,
  getSentOffers,
  rateDeal,
  skipAddToBar,
  updateDealRating,
} from '@/api/offersApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import OffersPage from '@/pages/OffersPage'
import { dealRating, offer } from '../fixtures/offers'
import { apiError, fill, NBSP, renderWithProviders, setBrowserLocale, signIn } from '../testUtils'

vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/offersApi')

/** Opens "ОФЕРТИ" as a logged-in collector; the received tab shows first. */
function renderOffers() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  return renderWithProviders(<OffersPage />, { route: '/offers' })
}

describe('OffersPage', () => {
  beforeEach(() => {
    vi.mocked(getReceivedOffers).mockResolvedValue([])
    vi.mocked(getSentOffers).mockResolvedValue([])
  })

  it('shows the seller what accepting does, and accepts the offer', async () => {
    const pending = offer()
    vi.mocked(getReceivedOffers).mockResolvedValue([pending])
    vi.mocked(acceptOffer).mockResolvedValue({ ...pending, status: 'AwaitingReceipt' })
    renderOffers()

    expect(await screen.findByText(bg.offers.acceptHint)).toBeInTheDocument()
    // The offered price, "EUR" and the amount joined by a no-break space (#241).
    expect(screen.getByText('EUR 100').textContent).toBe(`EUR${NBSP}100`)
    await userEvent.click(screen.getByRole('button', { name: bg.offers.accept }))

    expect(acceptOffer).toHaveBeenCalledWith(pending.id)
  })

  /** The catalog's names often leave the brand out: "16 Year Old" did not say whose bottle the offer is for (#287). */
  it('names a catalog bottle with its brand, once, in both tabs', async () => {
    const offers = [
      offer({ bottleName: '16 Year Old', productBrand: 'Lagavulin' }),
      offer({ bottleName: 'Roku Gin', productBrand: 'Roku' }),
      offer({ bottleName: 'Springbank 15', productBrand: null }),
    ]
    vi.mocked(getReceivedOffers).mockResolvedValue(offers)
    vi.mocked(getSentOffers).mockResolvedValue(offers)
    renderOffers()

    expect(await screen.findByText('Lagavulin · 16 Year Old')).toBeInTheDocument()
    expect(screen.getByText('Roku Gin')).toBeInTheDocument()
    expect(screen.getByText('Springbank 15')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))

    expect(await screen.findAllByRole('button', { name: bg.offers.withdraw })).toHaveLength(3)
    expect(screen.getByText('Lagavulin · 16 Year Old')).toBeInTheDocument()
  })

  /** Every bottle reserved for buyers (#130): the API refuses with a reason, and the page says why. */
  it('says that no bottle is left when the API refuses the accept for that reason', async () => {
    vi.mocked(getReceivedOffers).mockResolvedValue([offer()])
    vi.mocked(acceptOffer).mockRejectedValue(
      apiError(409, { error: 'No bottle left to sell.', reason: 'NoBottleLeft' }),
    )
    renderOffers()

    await userEvent.click(await screen.findByRole('button', { name: bg.offers.accept }))

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.offers.errorNoBottleLeft)
  })

  it('shows the generic text for any other refusal', async () => {
    vi.mocked(getReceivedOffers).mockResolvedValue([offer()])
    vi.mocked(acceptOffer).mockRejectedValue(apiError(409, { error: 'Only pending offers can be accepted.' }))
    renderOffers()

    await userEvent.click(await screen.findByRole('button', { name: bg.offers.accept }))

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.offers.errorRespond)
  })

  it('lets the seller cancel a deal that waits for the buyer', async () => {
    const waiting = offer({ status: 'AwaitingReceipt', respondedAt: '2026-11-02T10:00:00Z' })
    vi.mocked(getReceivedOffers).mockResolvedValue([waiting])
    vi.mocked(cancelDeal).mockResolvedValue({ ...waiting, status: 'Cancelled' })
    renderOffers()

    expect(await screen.findByText(bg.offers.statusAwaitingReceipt)).toBeInTheDocument()
    expect(screen.getByText(bg.offers.awaitingSeller)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.offers.confirmReceipt })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.offers.cancelDeal }))

    expect(cancelDeal).toHaveBeenCalledWith(waiting.id)
  })

  it('lets the buyer confirm receiving the bottle, or cancel the deal', async () => {
    const waiting = offer({ status: 'AwaitingReceipt' })
    vi.mocked(getSentOffers).mockResolvedValue([waiting])
    vi.mocked(confirmReceipt).mockResolvedValue({ ...waiting, status: 'Accepted' })
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    expect(await screen.findByText(bg.offers.awaitingBuyer)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: bg.offers.cancelDeal })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmReceipt }))

    await waitFor(() => expect(confirmReceipt).toHaveBeenCalledWith(waiting.id))
  })

  /** A completed purchase asks the buyer whether to add the bottle to their bar (#218). */
  it('asks the buyer about the bottle of a completed purchase, and adds it', async () => {
    const bought = offer({ status: 'Accepted', barChoice: 'Pending' })
    vi.mocked(getSentOffers).mockResolvedValue([bought])
    vi.mocked(addToBar).mockResolvedValue({ ...bought, barChoice: 'Added' })
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    expect(await screen.findByText(bg.offers.addToBarQuestion)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: bg.offers.skipAddToBar })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.offers.addToBar }))

    await waitFor(() => expect(addToBar).toHaveBeenCalledWith(bought.id))
    await waitFor(() => expect(getSentOffers).toHaveBeenCalledTimes(2))
  })

  it('lets the buyer say no to adding the bottle', async () => {
    const bought = offer({ status: 'Accepted', barChoice: 'Pending' })
    vi.mocked(getSentOffers).mockResolvedValue([bought])
    vi.mocked(skipAddToBar).mockResolvedValue({ ...bought, barChoice: 'Skipped' })
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    await userEvent.click(await screen.findByRole('button', { name: bg.offers.skipAddToBar }))

    await waitFor(() => expect(skipAddToBar).toHaveBeenCalledWith(bought.id))
  })

  it('still offers to add a bottle the buyer said no to, but not to say no again', async () => {
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'Accepted', barChoice: 'Skipped' })])
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))

    expect(await screen.findByText(bg.offers.skippedHint)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: bg.offers.addToBar })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.offers.skipAddToBar })).not.toBeInTheDocument()
  })

  it('says when the answer was not saved', async () => {
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'Accepted', barChoice: 'Pending' })])
    vi.mocked(addToBar).mockRejectedValue(apiError(409, { error: 'This bottle is not waiting to be added to your bar.' }))
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    await userEvent.click(await screen.findByRole('button', { name: bg.offers.addToBar }))

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.offers.errorRespond)
  })

  it('asks nothing about a bottle already in the bar', async () => {
    vi.mocked(getSentOffers).mockResolvedValue([offer({ status: 'Accepted', barChoice: 'Added', bottleName: 'In my bar' })])
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))

    expect(await screen.findByText('In my bar')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.offers.addToBar })).not.toBeInTheDocument()
  })

  it('labels a completed deal and a cancelled one, with nothing left to do', async () => {
    vi.mocked(getReceivedOffers).mockResolvedValue([
      offer({ status: 'Accepted', bottleName: 'Completed bottle' }),
      offer({ status: 'Cancelled', bottleName: 'Cancelled bottle' }),
    ])
    renderOffers()

    expect(await screen.findByText(bg.offers.statusAccepted)).toBeInTheDocument()
    expect(screen.getByText(bg.offers.statusCancelled)).toBeInTheDocument()
    for (const action of [bg.offers.accept, bg.offers.decline, bg.offers.cancelDeal, bg.offers.confirmReceipt]) {
      expect(screen.queryByRole('button', { name: action })).not.toBeInTheDocument()
    }
  })
})

describe('OffersPage — rating a deal (#128)', () => {
  // Midday UTC, so the date is the same in every time zone a test machine may be in.
  const OPEN = '2099-01-01T12:00:00Z'
  const CLOSED = '2020-01-01T12:00:00Z'
  /** OPEN as the Bulgarian page writes it. */
  const OPEN_BG = '1.01.2099 г.'

  beforeEach(() => {
    vi.mocked(getReceivedOffers).mockResolvedValue([])
    vi.mocked(getSentOffers).mockResolvedValue([])
  })

  /** The rating window's end was written in the browser's language: "До Jan 1, 2099 можеш да оцениш …" (#152). */
  it('dates the rating window in Bulgarian on a browser set to English', async () => {
    setBrowserLocale('en-US')
    vi.mocked(getReceivedOffers).mockResolvedValue([offer({ status: 'Accepted', ratingClosesAt: OPEN })])
    renderOffers()

    expect(
      await screen.findByText(i18n.t('ratings.rateHint', { name: 'Buyer', date: OPEN_BG })),
    ).toBeInTheDocument()
  })

  /** The other way round (#152): "Until 1.01.2099 г. you can rate …" on a browser set to Bulgarian. */
  it('dates the rating window in English on a browser set to Bulgarian once the page is in English', async () => {
    setBrowserLocale('bg-BG')
    await i18n.changeLanguage('en')
    try {
      vi.mocked(getReceivedOffers).mockResolvedValue([offer({ status: 'Accepted', ratingClosesAt: OPEN })])
      renderOffers()

      expect(
        await screen.findByText(i18n.t('ratings.rateHint', { name: 'Buyer', date: '1 Jan 2099' })),
      ).toBeInTheDocument()
    } finally {
      await i18n.changeLanguage('bg')
    }
  })

  it('lets the seller rate a completed deal, and sends the stars and the trimmed comment', async () => {
    const completed = offer({ status: 'Accepted', ratingClosesAt: OPEN })
    vi.mocked(getReceivedOffers).mockResolvedValue([completed])
    vi.mocked(rateDeal).mockResolvedValue(dealRating({ offerId: completed.id }))
    renderOffers()

    expect(
      await screen.findByText(i18n.t('ratings.rateHint', { name: 'Buyer', date: OPEN_BG })),
    ).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.ratings.rate }))

    const dialog = await screen.findByRole('dialog', { name: i18n.t('ratings.rateTitle', { name: 'Buyer' }) })
    expect(
      within(dialog).getByText(i18n.t('ratings.rateExplanation', { name: 'Buyer', date: OPEN_BG })),
    ).toBeInTheDocument()
    const save = within(dialog).getByRole('button', { name: bg.ratings.save })
    expect(save).toBeDisabled()
    await userEvent.click(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 4 }) }))
    await fill(within(dialog).getByLabelText(bg.ratings.commentLabel), '  Paid at once.  ')
    await userEvent.click(save)

    await waitFor(() => expect(rateDeal).toHaveBeenCalledWith(completed.id, { stars: 4, comment: 'Paid at once.' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(updateDealRating).not.toHaveBeenCalled()
  })

  it('lets a cancelled deal be rated too, and sends no comment when none is written', async () => {
    const cancelled = offer({ status: 'Cancelled', ratingClosesAt: OPEN })
    vi.mocked(getSentOffers).mockResolvedValue([cancelled])
    vi.mocked(rateDeal).mockResolvedValue(dealRating({ offerId: cancelled.id, dealCompleted: false }))
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    await userEvent.click(await screen.findByRole('button', { name: bg.ratings.rate }))
    const dialog = await screen.findByRole('dialog', { name: i18n.t('ratings.rateTitle', { name: 'Seller' }) })
    await userEvent.click(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 1 }) }))
    await userEvent.click(within(dialog).getByRole('button', { name: bg.ratings.save }))

    await waitFor(() => expect(rateDeal).toHaveBeenCalledWith(cancelled.id, { stars: 1, comment: undefined }))
  })

  it('shows the buyer their hidden rating, and lets them change it', async () => {
    const rating = dealRating({ stars: 3, comment: 'Slow, but well packed.' })
    const completed = offer({ status: 'Accepted', ratingClosesAt: OPEN, myRating: rating })
    vi.mocked(getSentOffers).mockResolvedValue([completed])
    vi.mocked(updateDealRating).mockResolvedValue({ ...rating, stars: 5 })
    renderOffers()

    await userEvent.click(screen.getByRole('tab', { name: bg.offers.tabSent }))
    expect(await screen.findByRole('img', { name: i18n.t('ratings.starsOutOf', { stars: 3 }) })).toBeInTheDocument()
    expect(
      screen.getByText(i18n.t('ratings.hiddenUntil', { name: 'Seller', date: OPEN_BG })),
    ).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.ratings.rate })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.ratings.edit }))

    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 3 }) })).toBeChecked()
    expect(within(dialog).getByLabelText(bg.ratings.commentLabel)).toHaveValue('Slow, but well packed.')
    await userEvent.click(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 5 }) }))
    await userEvent.click(within(dialog).getByRole('button', { name: bg.ratings.save }))

    await waitFor(() =>
      expect(updateDealRating).toHaveBeenCalledWith(completed.id, { stars: 5, comment: 'Slow, but well packed.' }),
    )
    expect(rateDeal).not.toHaveBeenCalled()
  })

  it('shows a rating that already shows, with no way to change it', async () => {
    const completed = offer({
      status: 'Accepted',
      ratingClosesAt: OPEN,
      myRating: dealRating({ stars: 5, isShown: true }),
    })
    vi.mocked(getReceivedOffers).mockResolvedValue([completed])
    renderOffers()

    expect(await screen.findByText(bg.ratings.shown)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.ratings.edit })).not.toBeInTheDocument()
  })

  it('offers no rating once the rating window has closed, nor for an offer that never became a deal', async () => {
    vi.mocked(getReceivedOffers).mockResolvedValue([
      offer({ status: 'Accepted', ratingClosesAt: CLOSED, bottleName: 'Old deal' }),
      offer({ status: 'Declined', bottleName: 'Declined offer' }),
    ])
    renderOffers()

    expect(await screen.findByText('Old deal')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.ratings.rate })).not.toBeInTheDocument()
  })

  it('says when the rating was not saved, and reloads the offers to show where the deal stands', async () => {
    const completed = offer({ status: 'Accepted', ratingClosesAt: OPEN })
    vi.mocked(getReceivedOffers).mockResolvedValue([completed])
    vi.mocked(rateDeal).mockRejectedValue(apiError(409, { error: 'You have already rated this deal.' }))
    renderOffers()

    await userEvent.click(await screen.findByRole('button', { name: bg.ratings.rate }))
    const dialog = await screen.findByRole('dialog')
    await userEvent.click(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 2 }) }))
    await userEvent.click(within(dialog).getByRole('button', { name: bg.ratings.save }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(bg.ratings.errorSave)
    await waitFor(() => expect(getReceivedOffers).toHaveBeenCalledTimes(2))
  })
})
