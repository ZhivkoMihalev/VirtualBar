import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route, Routes } from 'react-router-dom'
import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  acceptAuctionLot,
  addAuctionLotToBar,
  adminCancelAuction,
  cancelAuction,
  confirmAuctionReceipt,
  editAuction,
  getAuction,
  offerToNextBidder,
  placeBid,
  rateAuctionDeal,
  releaseAuctionLot,
  unwatchAuction,
  watchAuction,
} from '@/api/auctionsApi'
import { login } from '@/api/authApi'
import { getNotifications } from '@/api/notificationsApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import AuctionPage from '@/pages/AuctionPage'
import LoginPage from '@/pages/LoginPage'
import type { AuctionDeal, AuctionDetail, BidRefusal } from '@/types'
import { auctionBid, auctionDeal, auctionDetail, auctionItem } from '../fixtures/auctions'
import { dealRating } from '../fixtures/offers'
import { apiError, fill, NBSP, networkError, renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/authApi')
vi.mock('@/api/notificationsApi')

/** Opens the auction's page, with the login page next to it for the visitor's link. */
function openAuction(auction: AuctionDetail) {
  vi.mocked(getAuction).mockResolvedValue(auction)
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  return renderWithProviders(
    <Routes>
      <Route path="/auction/:id" element={<AuctionPage />} />
      <Route path="/login" element={<LoginPage />} />
    </Routes>,
    { route: `/auction/${auction.id}` },
  )
}

/** The seller's own auction: the signed-in collector sells it. */
const asSeller = (overrides: Partial<AuctionDetail> = {}) =>
  auctionDetail({ seller: { id: signedInUser.id, displayName: 'Me', avatarUrl: null, rating: null }, ...overrides })

/** An auction with one bid of 100, the next minimum 105 by a step of 5 the seller set. */
const withOneBid = (overrides: Partial<AuctionDetail> = {}) =>
  auctionDetail({
    bidsCount: 1,
    currentPrice: 100,
    minIncrement: 5,
    incrementIsAutomatic: false,
    nextMinimumBid: 105,
    bids: [auctionBid({ amount: 100, bidderNumber: 1 })],
    ...overrides,
  })

const confirmIn = async (dialogName: string, button: string) => {
  const dialog = await screen.findByRole('alertdialog', { name: dialogName })
  await userEvent.click(within(dialog).getByRole('button', { name: button }))
}

describe('AuctionPage (#215)', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  describe('a visitor', () => {
    it('sees the lot, the price and the bids under pseudonyms, without bidding', async () => {
      openAuction(
        auctionDetail({
          title: 'Two Islays',
          items: [auctionItem({ name: 'Talisker 10', productId: 'product-1', quantity: 2 })],
          bidsCount: 2,
          currentPrice: 110,
          bids: [auctionBid({ amount: 110, bidderNumber: 2 }), auctionBid({ amount: 100, bidderNumber: 1 })],
        }),
      )

      expect(await screen.findByRole('heading', { name: 'Two Islays' })).toBeInTheDocument()
      expect(screen.getByRole('link', { name: 'Talisker 10' })).toHaveAttribute('href', '/product/product-1')
      expect(screen.getByText(i18n.t('auctions.quantity', { quantity: '2' }))).toBeInTheDocument()
      expect(screen.getByText(i18n.t('auctions.bidder', { number: 2 }))).toBeInTheDocument()
      expect(screen.getByText(i18n.t('auctions.bidder', { number: 1 }))).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.auctions.bid })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.auctions.watch })).not.toBeInTheDocument()
    })

    it('logs in from "Влез, за да наддаваш" and comes back to the auction', async () => {
      const auction = auctionDetail()
      vi.mocked(login).mockResolvedValue({ token: 'jwt', user: signedInUser })
      const { location } = openAuction(auction)

      await userEvent.click(await screen.findByRole('link', { name: bg.auctions.loginToBid }))
      await fill(await screen.findByPlaceholderText(bg.login.emailPlaceholder), 'me@example.com')
      await fill(screen.getByPlaceholderText(bg.login.passwordPlaceholder), 'secret-password')
      await userEvent.click(screen.getByRole('button', { name: bg.login.submitBtn }))

      await waitFor(() => expect(location()).toBe(`/auction/${auction.id}`))
    })
  })

  describe('bidding', () => {
    it('bids exactly the next minimum with "Наддай +X"', async () => {
      signIn()
      const auction = withOneBid()
      vi.mocked(placeBid).mockResolvedValue({ ...auction, currentPrice: 105, bidsCount: 2, isLeading: true })
      openAuction(auction)

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('auctions.bidStep', { amount: '5' }) }))

      await waitFor(() => expect(placeBid).toHaveBeenCalledExactlyOnceWith(auction.id, 105))
      expect(await screen.findByRole('status')).toHaveTextContent(bg.auctions.bidPlaced)
      expect(screen.getByText(bg.auctions.youLead)).toBeInTheDocument()
    })

    it('bids the starting price first', async () => {
      signIn()
      openAuction(auctionDetail({ startingPrice: 100, nextMinimumBid: 100 }))

      expect(
        await screen.findByRole('button', { name: i18n.t('auctions.bidFirst', { amount: `EUR${NBSP}100` }) }),
      ).toBeInTheDocument()
    })

    it('refuses a typed amount below the minimum before sending it', async () => {
      signIn()
      const auction = withOneBid()
      vi.mocked(placeBid).mockResolvedValue(auction)
      openAuction(auction)
      const field = await screen.findByLabelText(bg.auctions.amountLabel)

      await fill(field, '101')
      await userEvent.click(screen.getByRole('button', { name: bg.auctions.bid }))

      expect(screen.getByRole('alert')).toHaveTextContent(i18n.t('auctions.amountTooLow', { amount: 'EUR 105' }))
      expect(placeBid).not.toHaveBeenCalled()

      await userEvent.clear(field)
      await fill(field, '120')
      await userEvent.click(screen.getByRole('button', { name: bg.auctions.bid }))
      await waitFor(() => expect(placeBid).toHaveBeenCalledExactlyOnceWith(auction.id, 120))
    })

    it('shows the price someone else bid first, from the refused bid', async () => {
      signIn()
      const auction = withOneBid()
      const fresh: AuctionDetail = { ...auction, currentPrice: 130, nextMinimumBid: 135, bidsCount: 2 }
      vi.mocked(placeBid).mockRejectedValue(
        apiError(409, { error: 'Bid too low.', reason: 'BidTooLow', auction: fresh } as BidRefusal),
      )
      openAuction(auction)

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('auctions.bidStep', { amount: '5' }) }))

      expect(await screen.findByRole('alert')).toHaveTextContent(
        i18n.t('auctions.outbidBy', { price: 'EUR 130', minimum: 'EUR 135' }),
      )
      // A no-break space joins "EUR" and the amount, so the message never breaks between them (#241).
      expect(screen.getByRole('alert').textContent).toContain(`EUR${NBSP}130`)
      expect(screen.getByRole('alert').textContent).toContain(`EUR${NBSP}135`)
      expect(screen.getByText(i18n.t('auctions.bidStepHint', { amount: 'EUR 135' }))).toBeInTheDocument()
    })

    it('says the auction ended when a bid comes too late, and reads it again', async () => {
      signIn()
      vi.mocked(placeBid).mockRejectedValue(apiError(409, { error: 'Ended.', reason: 'AuctionEnded' }))
      openAuction(withOneBid())

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('auctions.bidStep', { amount: '5' }) }))

      expect(await screen.findByRole('alert')).toHaveTextContent(bg.auctions.errorEnded)
      await waitFor(() => expect(getAuction).toHaveBeenCalledTimes(2))
    })

    it('says when the collector was outbid', async () => {
      signIn()
      openAuction(withOneBid({ bids: [auctionBid({ amount: 100, isMine: true })], isLeading: false }))

      expect(await screen.findByText(bg.auctions.youAreOutbid)).toBeInTheDocument()
      expect(screen.getByText(`(${bg.auctions.you})`)).toBeInTheDocument()
    })

    it('watches and stops watching', async () => {
      signIn()
      const auction = auctionDetail()
      openAuction(auction)
      const watch = await screen.findByRole('button', { name: bg.auctions.watch })
      expect(watch).toHaveAttribute('aria-pressed', 'false')

      // The page is read again after the change, and says so.
      vi.mocked(getAuction).mockResolvedValue({ ...auction, isWatching: true })
      await userEvent.click(watch)
      await waitFor(() => expect(watchAuction).toHaveBeenCalledWith(auction.id))

      const watching = await screen.findByRole('button', { name: bg.auctions.watching })
      expect(watching).toHaveAttribute('aria-pressed', 'true')
      await userEvent.click(watching)
      await waitFor(() => expect(unwatchAuction).toHaveBeenCalledWith(auction.id))
    })

    /** The star stayed as it was, with no word that nothing had happened (#257). */
    it.each([
      ['watching', false, bg.auctions.watch, watchAuction],
      ['stopping to watch', true, bg.auctions.watching, unwatchAuction],
    ])('says when %s failed, and forgets it once it works (#257)', async (_what, isWatching, button, request) => {
      signIn()
      vi.mocked(request).mockRejectedValueOnce(networkError()).mockResolvedValue(undefined)
      openAuction(auctionDetail({ isWatching }))

      await userEvent.click(await screen.findByRole('button', { name: button }))
      expect(await screen.findByRole('alert')).toHaveTextContent(bg.auctions.errorGeneric)

      await userEvent.click(screen.getByRole('button', { name: button }))
      await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
      expect(request).toHaveBeenCalledTimes(2)
    })
  })

  it.each([
    [null, null],
    [false, bg.auctions.reserveNotMet],
    [true, bg.auctions.reserveMet],
  ])('shows the reserve state %s', async (reserveMet, text) => {
    openAuction(auctionDetail({ reserveMet }))

    await screen.findByRole('heading', { name: 'Lagavulin 16' })
    for (const other of [bg.auctions.reserveMet, bg.auctions.reserveNotMet].filter(t => t !== text)) {
      expect(screen.queryByText(other)).not.toBeInTheDocument()
    }
    if (text) expect(screen.getByText(text)).toBeInTheDocument()
  })

  it("counts down on the server's clock, not the viewer's", async () => {
    // The viewer's clock is an hour behind the server's: by it, two hours would be left.
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-13T12:00:00Z'))
    openAuction(auctionDetail({ serverNow: '2026-12-13T13:00:00Z', endsAt: '2026-12-13T14:00:00Z' }))

    expect(await screen.findByText(i18n.t('auctions.endsIn', { time: '01:00:00' }))).toBeInTheDocument()
  })

  /** The lot showed a gavel or a glass, not the bottles on sale: every photo of every bottle shows now (#237). */
  it('shows every photo of every bottle of the lot, one large, and opens it at full size (#237)', async () => {
    openAuction(
      auctionDetail({
        items: [
          auctionItem({ name: 'Lagavulin 16', imageUrls: ['/l-cover.jpg', '/l-back.jpg'], coverImageUrl: '/l-cover.jpg' }),
          auctionItem({ name: 'Talisker 10', imageUrls: ['/t-cover.jpg'], coverImageUrl: '/t-cover.jpg' }),
        ],
      }),
    )
    const alt = (name: string, number: number) => i18n.t('photos.alt', { name, number })

    const gallery = await screen.findByRole('region', { name: bg.auctions.lotPhotos })
    expect(within(gallery).getByRole('img', { name: alt('Lagavulin 16', 1) })).toHaveAttribute('src', '/l-cover.jpg')
    const thumbnails = within(within(gallery).getByRole('list')).getAllByRole('button')
    expect(thumbnails).toHaveLength(3)
    expect(thumbnails[0]).toHaveAttribute('aria-pressed', 'true')

    await userEvent.click(within(gallery).getByRole('button', { name: i18n.t('photos.show', { number: 3 }) }))
    expect(within(gallery).getByRole('img', { name: alt('Talisker 10', 1) })).toHaveAttribute('src', '/t-cover.jpg')

    await userEvent.click(within(gallery).getByRole('button', { name: i18n.t('photos.open', { number: 3 }) }))
    const lightbox = await screen.findByRole('dialog', { name: alt('Talisker 10', 1) })
    expect(lightbox).toHaveTextContent(i18n.t('photos.counter', { number: 3, count: 3 }))
    await userEvent.click(within(lightbox).getByRole('button', { name: bg.photos.next }))
    expect(within(lightbox).getByRole('img')).toHaveAttribute('src', '/l-cover.jpg')
  })

  /** "Vida" of a product with a brand and no distillery said nothing about whose bottle it is (#298). */
  describe('the brand of a bottle in the lot (#298)', () => {
    it('stands in front of the name, in the list and in the names of the photos', async () => {
      openAuction(
        auctionDetail({
          title: 'From my shelf',
          items: [
            auctionItem({
              name: 'Vida',
              productId: 'vida',
              productBrand: 'Del Maguey',
              distilleryName: null,
              imageUrls: ['/vida.jpg'],
            }),
          ],
        }),
      )

      expect(await screen.findByRole('link', { name: 'Del Maguey · Vida' })).toHaveAttribute('href', '/product/vida')
      expect(screen.getByRole('img', { name: i18n.t('photos.alt', { name: 'Del Maguey · Vida', number: 1 }) })).toBeInTheDocument()
    })

    it('is said once: not when the distillery under the name says it, nor when the name does', async () => {
      openAuction(
        auctionDetail({
          title: 'From my shelf',
          items: [
            auctionItem({ name: '16 Year Old', productId: 'l16', productBrand: 'Lagavulin', distilleryName: 'Lagavulin' }),
            auctionItem({ name: 'Roku Gin', productId: 'roku', productBrand: 'Roku', distilleryName: null }),
            auctionItem({ name: 'Black Label', productId: 'black', productBrand: 'Johnnie Walker', distilleryName: 'Cameronbridge' }),
          ],
        }),
      )

      expect(await screen.findByRole('link', { name: '16 Year Old' })).toBeInTheDocument()
      expect(screen.getAllByText(/Lagavulin/)).toHaveLength(1)
      expect(screen.getByRole('link', { name: 'Roku Gin' })).toBeInTheDocument()
      expect(screen.getByRole('link', { name: 'Johnnie Walker · Black Label' })).toBeInTheDocument()
      expect(screen.getByText('Cameronbridge')).toBeInTheDocument()
    })

    it('is not there for a bottle that is not from the catalog', async () => {
      openAuction(auctionDetail({ title: 'From my shelf', items: [auctionItem({ name: 'Home blend', distilleryName: null })] }))

      expect(await screen.findByText('Home blend')).toBeInTheDocument()
    })
  })

  it('shows no gallery for a lot without photos', async () => {
    openAuction(auctionDetail({ title: 'Old lot', items: [auctionItem({ imageUrls: [] })] }))

    expect(await screen.findByRole('heading', { name: 'Old lot' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: bg.auctions.lotPhotos })).not.toBeInTheDocument()
  })

  it('says an unknown auction is not there', async () => {
    vi.mocked(getAuction).mockRejectedValue(apiError(404, { error: 'Auction not found.' }))
    renderWithProviders(<AuctionPage />, { route: '/auction/missing', path: '/auction/:id' })

    expect(await screen.findByRole('heading', { name: bg.auctions.notFound })).toBeInTheDocument()
  })

  describe('the seller', () => {
    it("sees the bidders' names and the reserve, and cannot bid", async () => {
      signIn()
      openAuction(
        asSeller({
          reservePrice: 150,
          reserveMet: false,
          bidsCount: 1,
          bids: [auctionBid({ amount: 100, bidderDisplayName: 'Ivan' })],
        }),
      )

      expect(await screen.findByText('Ivan')).toBeInTheDocument()
      expect(screen.getByText(i18n.t('auctions.yourReserve', { amount: 'EUR 150' }))).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.auctions.bid })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.auctions.watch })).not.toBeInTheDocument()
    })

    it('edits an auction nobody has bid on', async () => {
      signIn()
      const auction = asSeller({ canEdit: true })
      vi.mocked(editAuction).mockResolvedValue({ ...auction, startingPrice: 120, currentPrice: 120 })
      openAuction(auction)

      await userEvent.click(await screen.findByRole('button', { name: bg.auctions.edit }))
      const dialog = await screen.findByRole('dialog', { name: bg.auctions.editTitle })
      const startingPrice = within(dialog).getByLabelText(bg.auctions.startingPriceLabel)
      await userEvent.clear(startingPrice)
      await fill(startingPrice, '120')
      await userEvent.click(within(dialog).getByRole('button', { name: bg.auctions.save }))

      await waitFor(() =>
        expect(editAuction).toHaveBeenCalledExactlyOnceWith(auction.id, {
          title: 'Lagavulin 16',
          description: null,
          startingPrice: 120,
          minIncrement: null,
          reservePrice: null,
        }),
      )
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    })

    it('cancels an auction nobody has bid on, after confirming', async () => {
      signIn()
      const auction = asSeller({ canEdit: true })
      vi.mocked(cancelAuction).mockResolvedValue({ ...auction, status: 'Cancelled', canEdit: false })
      openAuction(auction)

      await userEvent.click(await screen.findByRole('button', { name: bg.auctions.cancelAuction }))
      await confirmIn(bg.auctions.cancelAuctionConfirm, bg.auctions.confirmCancel)

      await waitFor(() => expect(cancelAuction).toHaveBeenCalledExactlyOnceWith(auction.id))
      expect(await screen.findByText(bg.auctions.bannerCancelled)).toBeInTheDocument()
    })

    it('has neither edit nor cancel once someone has bid', async () => {
      signIn()
      openAuction(asSeller({ canEdit: false, bidsCount: 1, bids: [auctionBid()] }))

      await screen.findByRole('heading', { name: 'Lagavulin 16' })
      expect(screen.queryByRole('button', { name: bg.auctions.edit })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.auctions.cancelAuction })).not.toBeInTheDocument()
    })
  })

  it('lets an admin cancel a running auction with bids, after confirming', async () => {
    signIn({ ...signedInUser, isAdmin: true })
    const auction = withOneBid()
    vi.mocked(adminCancelAuction).mockResolvedValue({ ...auction, status: 'Cancelled', cancelledByAdmin: true })
    openAuction(auction)

    await userEvent.click(await screen.findByRole('button', { name: bg.auctions.adminCancel }))
    await confirmIn(bg.auctions.adminCancelConfirm, bg.auctions.confirmCancel)

    await waitFor(() => expect(adminCancelAuction).toHaveBeenCalledExactlyOnceWith(auction.id))
    expect(await screen.findByText(bg.auctions.bannerCancelledByAdmin)).toBeInTheDocument()
  })

  it('gives a collector who is not an admin no admin cancel', async () => {
    signIn()
    openAuction(withOneBid())

    await screen.findByRole('heading', { name: 'Lagavulin 16' })
    expect(screen.queryByRole('button', { name: bg.auctions.adminCancel })).not.toBeInTheDocument()
  })

  describe('after the end', () => {
    const sold = (overrides: Partial<AuctionDetail> = {}) =>
      withOneBid({ status: 'Sold', endedAt: '2026-12-14T12:00:00Z', currentPrice: 120, ...overrides })

    it('tells everyone how it ended', async () => {
      openAuction(sold())

      expect(await screen.findByText(i18n.t('auctions.bannerSold', { price: 'EUR 120' }))).toBeInTheDocument()
      expect(screen.queryByRole('link', { name: bg.auctions.loginToBid })).not.toBeInTheDocument()
    })

    it('says an auction without bids ended unsold', async () => {
      openAuction(auctionDetail({ status: 'Unsold' }))

      expect(await screen.findByText(bg.auctions.bannerUnsoldNoBids)).toBeInTheDocument()
    })

    it('lets the winner confirm receiving the lot', async () => {
      signIn()
      const deal = auctionDeal({ status: 'AwaitingReceipt', price: 120 })
      const auction = sold({ deal })
      vi.mocked(confirmAuctionReceipt).mockResolvedValue({
        ...auction,
        deal: { ...deal, status: 'Completed', barChoice: 'Pending' },
      })
      openAuction(auction)

      expect(await screen.findByText(i18n.t('auctions.buyerAwaiting', { price: 'EUR 120' }))).toBeInTheDocument()
      await userEvent.click(screen.getByRole('button', { name: bg.offers.confirmAuctionReceipt }))

      await waitFor(() => expect(confirmAuctionReceipt).toHaveBeenCalledExactlyOnceWith(deal.id))
      expect(await screen.findByText(bg.auctions.addLotQuestion)).toBeInTheDocument()
    })

    it('asks the buyer of a received lot whether to add it to their bar', async () => {
      signIn()
      const deal = auctionDeal({ status: 'Completed', barChoice: 'Pending' })
      vi.mocked(addAuctionLotToBar).mockResolvedValue(sold({ deal: { ...deal, barChoice: 'Added' } }))
      openAuction(sold({ deal }))

      expect(await screen.findByText(bg.auctions.addLotQuestion)).toBeInTheDocument()
      await userEvent.click(screen.getByRole('button', { name: bg.offers.addToBar }))

      await waitFor(() => expect(addAuctionLotToBar).toHaveBeenCalledExactlyOnceWith(deal.id))
    })

    it('asks the seller nothing about the bar', async () => {
      signIn()
      openAuction(sold({ ...asSeller(), status: 'Sold', deal: auctionDeal({ status: 'Completed', barChoice: 'Pending', buyerDisplayName: 'Ivan' }) }))

      expect(await screen.findByText(i18n.t('auctions.sellerCompleted', { name: 'Ivan' }))).toBeInTheDocument()
      expect(screen.queryByText(bg.auctions.addLotQuestion)).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.offers.addToBar })).not.toBeInTheDocument()
    })

    it('rates the deal through the auction rating endpoint', async () => {
      signIn()
      const deal = auctionDeal({ status: 'Completed', barChoice: 'Added', ratingClosesAt: '2099-01-01T12:00:00Z' })
      vi.mocked(rateAuctionDeal).mockResolvedValue(dealRating({ kind: 'Auction', offerId: null, auctionDealId: deal.id }))
      openAuction(sold({ deal }))

      await userEvent.click(await screen.findByRole('button', { name: bg.ratings.rate }))
      const dialog = await screen.findByRole('dialog', { name: i18n.t('ratings.rateTitle', { name: 'Seller' }) })
      await userEvent.click(within(dialog).getByRole('radio', { name: i18n.t('ratings.star', { count: 5 }) }))
      await userEvent.click(within(dialog).getByRole('button', { name: bg.ratings.save }))

      await waitFor(() => expect(rateAuctionDeal).toHaveBeenCalledExactlyOnceWith(deal.id, { stars: 5, comment: undefined }))
    })

    /**
     * A next bidder who accepted the lot the winner backed out of bought it at their own highest bid: neither they nor
     * the seller read that they won it (#247). The winner still does.
     */
    describe('a lot a next bidder bought (#247)', () => {
      const boughtByNextBidder = (overrides: Partial<AuctionDeal> = {}) =>
        auctionDeal({
          status: 'AwaitingReceipt',
          price: 110,
          buyerDisplayName: 'Petar',
          offeredAt: '2026-12-15T12:00:00Z',
          acceptedAt: '2026-12-15T13:00:00Z',
          ...overrides,
        })

      it('tells the next bidder they bought it, not that they won it', async () => {
        signIn()
        openAuction(sold({ deal: boughtByNextBidder() }))

        await screen.findByRole('heading', { name: bg.auctions.dealTitle })
        expect(screen.queryAllByText(/спечели/i)).toHaveLength(0)
        expect(screen.getByText(i18n.t('auctions.buyerAwaitingBought', { price: 'EUR 110' }))).toBeInTheDocument()
        expect(screen.getByRole('button', { name: bg.offers.confirmAuctionReceipt })).toBeInTheDocument()
      })

      it('tells the seller the next bidder bought it, not that they won it', async () => {
        signIn()
        openAuction(sold({ ...asSeller(), status: 'Sold', deal: boughtByNextBidder() }))

        await screen.findByRole('heading', { name: bg.auctions.dealTitle })
        expect(screen.queryAllByText(/спечели/i)).toHaveLength(0)
        expect(screen.getByText(i18n.t('auctions.sellerAwaitingBought', { name: 'Petar', price: 'EUR 110' }))).toBeInTheDocument()
      })

      it('still tells the seller that the winner won it', async () => {
        signIn()
        openAuction(sold({ ...asSeller(), status: 'Sold', deal: boughtByNextBidder({ offeredAt: null, buyerDisplayName: 'Ivan', price: 120 }) }))

        expect(await screen.findByText(i18n.t('auctions.sellerAwaiting', { name: 'Ivan', price: 'EUR 120' }))).toBeInTheDocument()
      })
    })

    it('offers the next bidder the lot the winner backed out of', async () => {
      signIn()
      const deal = auctionDeal({ status: 'Offered', price: 110, answerDueAt: '2026-12-16T12:00:00Z' })
      const auction = sold({ deal })
      vi.mocked(acceptAuctionLot).mockResolvedValue({ ...auction, deal: { ...deal, status: 'AwaitingReceipt' } })
      openAuction(auction)

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('auctions.acceptLot', { price: `EUR${NBSP}110` }) }))

      await waitFor(() => expect(acceptAuctionLot).toHaveBeenCalledExactlyOnceWith(deal.id))
    })

    it('lets the seller offer the lot to the next bidder, or take the bottles back', async () => {
      signIn()
      const auction = sold({
        ...asSeller(),
        status: 'Sold',
        deal: auctionDeal({ status: 'Cancelled', cancelledByBuyer: true, buyerDisplayName: 'Ivan' }),
        pendingSellerDecision: {
          dueAt: '2026-12-16T12:00:00Z',
          nextBidderId: 'bidder-2',
          nextBidderNumber: 2,
          nextBidderDisplayName: 'Petar',
          nextPrice: 110,
        },
      })
      vi.mocked(offerToNextBidder).mockResolvedValue(auction)
      vi.mocked(releaseAuctionLot).mockResolvedValue(auction)
      openAuction(auction)

      expect(await screen.findByText(i18n.t('auctions.sellerBuyerBackedOut', { name: 'Ivan' }))).toBeInTheDocument()
      await userEvent.click(screen.getByRole('button', { name: i18n.t('auctions.offerNext', { name: 'Petar', price: `EUR${NBSP}110` }) }))
      await waitFor(() => expect(offerToNextBidder).toHaveBeenCalledExactlyOnceWith(auction.id))

      await userEvent.click(screen.getByRole('button', { name: bg.auctions.release }))
      await confirmIn(bg.auctions.releaseConfirm, bg.auctions.release)
      await waitFor(() => expect(releaseAuctionLot).toHaveBeenCalledExactlyOnceWith(auction.id))
    })
  })
})
