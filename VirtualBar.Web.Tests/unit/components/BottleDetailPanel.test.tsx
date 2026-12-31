import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import {
  deleteBottleImage,
  getBottleComments,
  getBottlesByUser,
  listBottleForSale,
  updateBottle,
  uploadBottleImage,
} from '@/api/bottlesApi'
import { getNotifications } from '@/api/notificationsApi'
import { getBottleEstimate } from '@/api/pricesApi'
import { getReviews } from '@/api/reviewsApi'
import { getUserRatings } from '@/api/usersApi'
import BottleDetailPanel from '@/components/BottleDetailPanel'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import type { Bottle } from '@/types'
import { cameraReads, setCameraSupported } from '../fakeCamera'
import { bottle, bottlePhoto, noReviews } from '../fixtures/bottles'
import { apiError, fill, NBSP, renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/bottlesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/offersApi')
vi.mock('@/api/pricesApi')
vi.mock('@/api/reviewsApi')
vi.mock('@/api/usersApi')
vi.mock('@zxing/browser', async () => (await import('../fakeCamera')).zxingBrowserMock())
vi.mock('@zxing/library', async () => (await import('../fakeCamera')).zxingLibraryMock())

/** Opens the panel on another collector's bottle, as a public bar does. */
function renderPanel(shown: Bottle, currentUserId = '') {
  return renderWithProviders(
    <BottleDetailPanel bottle={shown} userId={shown.userId} currentUserId={currentUserId} onClose={() => {}} />,
  )
}

/** Logs a collector in, with the NavBar's notifications and the price estimate answered. */
function signInCollector() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  vi.mocked(getBottleEstimate).mockResolvedValue(null)
}

describe('BottleDetailPanel', () => {
  beforeEach(() => {
    vi.mocked(getBottleComments).mockResolvedValue([])
    vi.mocked(getReviews).mockResolvedValue(noReviews())
    vi.mocked(getUserRatings).mockResolvedValue({
      average: null,
      count: 0,
      asSellerCount: 0,
      asBuyerCount: 0,
      items: [],
      hasMore: false,
    })
  })

  it("links the bottle's distillery to its page (#129)", async () => {
    const lagavulin = '00000000-0000-4000-a000-000000000001'
    renderPanel(bottle({ distilleryId: lagavulin, distilleryName: 'Lagavulin' }))

    expect(await screen.findByRole('link', { name: 'Lagavulin' })).toHaveAttribute('href', `/distillery/${lagavulin}`)
  })

  it('names a distillery without an id but links nowhere', async () => {
    renderPanel(bottle({ distilleryId: null, distilleryName: 'Lagavulin' }))

    expect(await screen.findByText('Lagavulin')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Lagavulin' })).not.toBeInTheDocument()
  })

  /** A product with a brand and no distillery showed neither: "Vida" said nothing about whose bottle it is (#298). */
  it.each([
    ['Vida', 'Del Maguey', null, 'Del Maguey · Vida'],
    ['Black Label', 'Johnnie Walker', 'Cameronbridge', 'Johnnie Walker · Black Label'],
    // The brand is said once: here by the distillery under the name, there by the name itself.
    ['16 Year Old', 'Lagavulin', 'Lagavulin', '16 Year Old'],
    ['Roku Gin', 'Roku', null, 'Roku Gin'],
    ['Home blend', null, null, 'Home blend'],
  ])('titles %s of %s (distillery %s) "%s" (#298)', async (name, productBrand, distilleryName, title) => {
    renderPanel(bottle({ name, productBrand, distilleryName }))

    expect(await screen.findByRole('dialog', { name: title })).toBeInTheDocument()
  })

  it('names the photos, and the bottle an offer is for, with the brand too (#298)', async () => {
    signInCollector()
    renderPanel(
      bottle({ name: '16 Year Old', productBrand: 'Lagavulin', distilleryName: 'Lagavulin', images: [bottlePhoto()] }),
      signedInUser.id,
    )

    expect(await screen.findByRole('img', { name: 'Lagavulin · 16 Year Old' })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.offers.makeOffer }))
    expect(await screen.findByRole('dialog', { name: bg.offers.offerModalTitle })).toHaveAccessibleDescription(
      'Lagavulin · 16 Year Old',
    )
  })

  /** The age read "12 yr" in the Bulgarian interface, while the catalog wrote "12 год." (#175). */
  it("writes the bottle's age in the language of the interface (#175)", async () => {
    renderPanel(bottle({ age: 12 }))

    expect(await screen.findByText(i18n.t('products.ageSuffix', { age: 12 }))).toBeInTheDocument()
    expect(screen.queryByText('12 yr')).not.toBeInTheDocument()
  })

  /** A visitor sees that the bottle is for sale and how many, but a login link instead of the price (#103). */
  it('shows a visitor a listed bottle without its price, with a link to log in', async () => {
    // The API sends a visitor no price.
    renderPanel(bottle({ isForSale: true, forSaleQuantity: 2, quantity: 3 }))

    expect(await screen.findByText(bg.bottle.forSale)).toBeInTheDocument()
    expect(screen.getByRole('link', { name: bg.bottle.loginToSeePrice })).toHaveAttribute('href', '/login')
    expect(screen.getByText(i18n.t('bottle.availableForSale', { count: 2 }))).toBeInTheDocument()
    expect(screen.queryByText(bg.bottle.perBottle)).not.toBeInTheDocument()
    // The seller's deal ratings are for logged-in collectors only (#128): a visitor's panel asks for none.
    expect(getUserRatings).not.toHaveBeenCalled()
  })

  it('shows a logged-in collector the price of a listed bottle, and no login link', async () => {
    signInCollector()
    renderPanel(
      bottle({ isForSale: true, forSaleQuantity: 2, quantity: 3, askingPrice: 150, currency: 'GBP' }),
      signedInUser.id,
    )

    // A no-break space keeps "GBP" and the amount on one line (#241).
    expect((await screen.findByText(/GBP 150/)).textContent).toContain(`GBP${NBSP}150`)
    expect(screen.getByText(bg.bottle.perBottle)).toBeInTheDocument()
    expect(screen.getByText(i18n.t('bottle.availableForSale', { count: 2 }))).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: bg.bottle.loginToSeePrice })).not.toBeInTheDocument()
  })

  /** "EUR" and the amount were joined by a plain space, so a narrow line could break between them (#241). */
  it("keeps the currency and the amount of the owner's asking price on one line (#241)", async () => {
    signInCollector()
    renderPanel(
      bottle({
        userId: signedInUser.id,
        isForSale: true,
        forSaleQuantity: 1,
        askingPrice: 12345.5,
        currency: 'EUR',
        images: [bottlePhoto({ isPrimary: true })],
      }),
      signedInUser.id,
    )

    expect((await screen.findByText(/EUR 12 345,5/)).textContent).toContain(`EUR${NBSP}12${NBSP}345,5`)
  })

  /** The estimate's range, "EUR 80 – 120", was joined by a plain space after the currency as well (#241). */
  it('keeps the currency and the low end of the price estimate on one line (#241)', async () => {
    signInCollector()
    vi.mocked(getBottleEstimate).mockResolvedValue({
      estimatedPrice: 100,
      lowEstimate: 80,
      highEstimate: 120,
      currency: 'EUR',
      sampleSize: 3,
      source: 'Internal',
      confidence: 'Medium',
      asOf: '2026-12-14T12:00:00Z',
      sources: [],
    })
    renderPanel(bottle(), signedInUser.id)

    expect((await screen.findByText('EUR 80 – 120')).textContent).toBe(`EUR${NBSP}80 – 120`)
  })

  it("shows a logged-in collector the seller's deal ratings in short next to the price (#128)", async () => {
    signInCollector()
    vi.mocked(getUserRatings).mockResolvedValue({
      average: 4.7,
      count: 3,
      asSellerCount: 3,
      asBuyerCount: 0,
      items: [],
      hasMore: false,
    })
    const listed = bottle({ isForSale: true, forSaleQuantity: 1, askingPrice: 150, currency: 'EUR', userDisplayName: 'Cask Seller' })
    renderPanel(listed, signedInUser.id)

    expect(await screen.findByText(`4,7 (${i18n.t('ratings.count', { count: 3 })})`)).toBeInTheDocument()
    expect(screen.getByText(i18n.t('marketplace.by', { name: 'Cask Seller' }))).toBeInTheDocument()
    expect(getUserRatings).toHaveBeenCalledWith(listed.userId)
  })

  it('shows a visitor no sale box for a bottle that is not for sale', async () => {
    renderPanel(bottle())

    expect(await screen.findByRole('heading', { name: 'Lagavulin 16' })).toBeInTheDocument()
    expect(screen.queryByText(bg.bottle.askingPrice)).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: bg.bottle.loginToSeePrice })).not.toBeInTheDocument()
  })

  /** A quantity-only change echoes the whole bottle, its barcode too, or the update would clear it (#49). */
  it('keeps the barcode when the owner changes the quantity', async () => {
    signInCollector()
    const owned = bottle({ userId: signedInUser.id, quantity: 2, barcode: '5000267014203' })
    vi.mocked(updateBottle).mockResolvedValue({ ...owned, quantity: 3 })
    renderPanel(owned, signedInUser.id)

    await userEvent.click(await screen.findByRole('button', { name: bg.addBottle.quantityIncrease }))

    expect(updateBottle).toHaveBeenCalledWith(
      owned.id,
      expect.objectContaining({ quantity: 3, barcode: '5000267014203' }),
    )
  })

  describe('barcode (#49)', () => {
    const BARCODE = '5000267014203'

    /** Opens the panel on the collector's own bottle, with the update answered. */
    function openOwnBottle(overrides: Partial<Bottle> = {}) {
      signInCollector()
      const owned = bottle({ userId: signedInUser.id, quantity: 2, productId: 'product-1', ...overrides })
      vi.mocked(updateBottle).mockImplementation(async (_id, payload) => ({ ...owned, ...payload }) as Bottle)
      renderPanel(owned, signedInUser.id)
      return owned
    }

    it('saves a typed barcode and echoes the rest of the bottle', async () => {
      const owned = openOwnBottle()

      expect(await screen.findByText(bg.bottle.noBarcode)).toBeInTheDocument()
      await userEvent.type(screen.getByLabelText(bg.bottle.barcode), ` ${BARCODE} `)
      await userEvent.click(screen.getByRole('button', { name: bg.bottle.saveBarcode }))

      expect(await screen.findByText(bg.bottle.barcodeSaved)).toBeInTheDocument()
      expect(updateBottle).toHaveBeenCalledWith(
        owned.id,
        expect.objectContaining({ barcode: BARCODE, quantity: 2, productId: 'product-1', name: owned.name }),
      )
    })

    it('saves the barcode the camera reads', async () => {
      setCameraSupported(true)
      cameraReads(BARCODE)
      const owned = openOwnBottle()

      await userEvent.click(await screen.findByRole('button', { name: bg.addBottle.scanBarcode }))

      expect(await screen.findByText(bg.bottle.barcodeSaved)).toBeInTheDocument()
      expect(updateBottle).toHaveBeenCalledWith(owned.id, expect.objectContaining({ barcode: BARCODE }))
      expect(screen.getByLabelText(bg.bottle.barcode)).toHaveValue(BARCODE)
    })

    it('refuses a barcode that is not 8 to 14 digits without sending it', async () => {
      openOwnBottle()

      await userEvent.type(await screen.findByLabelText(bg.bottle.barcode), '50002670142AB')
      await userEvent.click(screen.getByRole('button', { name: bg.bottle.saveBarcode }))

      expect(await screen.findByText(bg.addBottle.barcodeInvalid)).toBeInTheDocument()
      expect(updateBottle).not.toHaveBeenCalled()
    })

    it('clears the barcode when the field is emptied', async () => {
      const owned = openOwnBottle({ barcode: BARCODE })

      await userEvent.clear(await screen.findByLabelText(bg.bottle.barcode))
      await userEvent.click(screen.getByRole('button', { name: bg.bottle.saveBarcode }))

      await vi.waitFor(() => expect(updateBottle).toHaveBeenCalledWith(owned.id, expect.objectContaining({ barcode: null })))
    })

    it('shows the barcode section only to the owner', async () => {
      renderPanel(bottle({ barcode: BARCODE }))

      expect(await screen.findByRole('heading', { name: 'Lagavulin 16' })).toBeInTheDocument()
      expect(screen.queryByLabelText(bg.bottle.barcode)).not.toBeInTheDocument()
    })
  })
  describe('deals (#130)', () => {
    it('shows who the bottle was bought from, linked to their bar', async () => {
      signInCollector()
      renderPanel(
        bottle({ userId: signedInUser.id, acquiredFromUserId: 'seller-1', acquiredFromDisplayName: 'Ivan' }),
        signedInUser.id,
      )

      expect(await screen.findByText(bg.bottle.acquiredFrom, { exact: false })).toBeInTheDocument()
      expect(screen.getByRole('link', { name: 'Ivan' })).toHaveAttribute('href', '/bar/seller-1')
    })

    it('shows nothing about a deal on a bottle added by hand', async () => {
      signInCollector()
      renderPanel(bottle({ userId: signedInUser.id }), signedInUser.id)

      expect(await screen.findByRole('heading', { name: 'Lagavulin 16' })).toBeInTheDocument()
      expect(screen.queryByText(bg.bottle.acquiredFrom, { exact: false })).not.toBeInTheDocument()
    })

    /** A reserved bottle leaves the bar when the buyer confirms receipt, so the owner can neither remove nor resell it. */
    it('tells the owner a reserved bottle can be neither removed nor sold again', async () => {
      signInCollector()
      renderPanel(bottle({ userId: signedInUser.id, quantity: 1, reservedQuantity: 1 }), signedInUser.id)

      expect(await screen.findByText(i18n.t('bottle.quantityReserved', { count: 1 }))).toBeInTheDocument()
      expect(screen.getByText(bg.bottle.removeReserved)).toBeInTheDocument()
      expect(screen.getByText(bg.bottle.allReserved)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.bottle.remove })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.bottle.listForSale })).not.toBeInTheDocument()
      expect(screen.getByRole('button', { name: bg.addBottle.quantityDecrease })).toBeDisabled()
    })

    it('offers only the free bottles of a stack for sale', async () => {
      signInCollector()
      renderPanel(
        bottle({ userId: signedInUser.id, quantity: 3, reservedQuantity: 1, images: [bottlePhoto({ isPrimary: true })] }),
        signedInUser.id,
      )

      const increase = await screen.findByRole('button', { name: bg.bottle.forSaleIncrease })
      await userEvent.click(increase)

      // Two of the three are free: the count stops there, and the stack stays in the bar while one is reserved.
      expect(increase).toBeDisabled()
      expect(screen.getByText(bg.bottle.removeReserved)).toBeInTheDocument()
    })
  })

  describe('auctions (#215)', () => {
    it('lets the owner put a free bottle up for auction', async () => {
      signInCollector()
      vi.mocked(getBottlesByUser).mockResolvedValue([])
      renderPanel(bottle({ userId: signedInUser.id, images: [bottlePhoto({ isPrimary: true })] }), signedInUser.id)

      await userEvent.click(await screen.findByRole('button', { name: bg.bottle.startAuction }))

      expect(await screen.findByRole('dialog', { name: bg.auctions.startTitle })).toBeInTheDocument()
    })

    it('offers no auction when every bottle is reserved', async () => {
      signInCollector()
      renderPanel(bottle({ userId: signedInUser.id, quantity: 2, reservedQuantity: 2 }), signedInUser.id)

      expect(await screen.findByText(bg.bottle.allReserved)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.bottle.startAuction })).not.toBeInTheDocument()
    })

    it('links a bottle on a running auction to it, for everyone', async () => {
      renderPanel(bottle({ auctionId: 'auction-1', reservedQuantity: 1 }))

      expect(await screen.findByRole('link', { name: bg.bottle.onAuction })).toHaveAttribute('href', '/auction/auction-1')
    })

    it("offers no auction of another collector's bottle", async () => {
      signInCollector()
      renderPanel(bottle())

      expect(await screen.findByRole('heading', { name: 'Lagavulin 16' })).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.bottle.startAuction })).not.toBeInTheDocument()
    })
  })

  describe('photos (#237)', () => {
    const owned = (overrides: Partial<Bottle> = {}) => bottle({ userId: signedInUser.id, ...overrides })
    const lightbox = () => screen.findByRole('dialog', { description: /\d/ })

    it('asks the owner for a photo before the bottle can be listed or auctioned', async () => {
      signInCollector()
      renderPanel(owned(), signedInUser.id)

      expect(await screen.findByText(bg.bottle.photoRequiredToSell)).toBeInTheDocument()
      expect(screen.getByText(bg.bottle.noPhotos)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: bg.bottle.listForSale })).not.toBeInTheDocument()
      const auction = screen.getByRole('button', { name: bg.bottle.startAuction })
      expect(auction).toBeDisabled()
      expect(auction).toHaveAccessibleDescription(bg.bottle.photoRequiredToAuction)
    })

    it('says a sale needs a photo when the API refuses the listing for it', async () => {
      signInCollector()
      vi.mocked(listBottleForSale).mockRejectedValue(apiError(409, { error: 'English text', reason: 'PhotoRequired' }))
      renderPanel(owned({ images: [bottlePhoto({ isPrimary: true })] }), signedInUser.id)

      await fill(await screen.findByPlaceholderText(bg.bottle.askingPrice), '120')
      await userEvent.click(screen.getByRole('button', { name: bg.bottle.listForSale }))

      expect(await screen.findByText(bg.bottle.photoRequiredToSell)).toBeInTheDocument()
      expect(screen.queryByText(bg.bottle.errorSale)).not.toBeInTheDocument()
    })

    it('uploads every photo the owner picks, one at a time, in the order picked', async () => {
      signInCollector()
      vi.mocked(uploadBottleImage).mockResolvedValue()
      const shown = owned()
      renderPanel(shown, signedInUser.id)
      const first = new File(['1'], 'first.png', { type: 'image/png' })
      const second = new File(['2'], 'second.jpg', { type: 'image/jpeg' })

      await userEvent.upload(await screen.findByTestId('bottle-photo-input'), [first, second])

      await waitFor(() => expect(uploadBottleImage).toHaveBeenCalledTimes(2))
      expect(vi.mocked(uploadBottleImage).mock.calls).toEqual([
        [shown.id, first],
        [shown.id, second],
      ])
    })

    it('refuses a photo the server would not take, before sending it', async () => {
      signInCollector()
      renderPanel(owned(), signedInUser.id)
      const tooLarge = new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'huge.png', { type: 'image/png' })

      await userEvent.upload(await screen.findByTestId('bottle-photo-input'), tooLarge)

      expect(await screen.findByRole('alert')).toHaveTextContent(bg.bottle.photoInvalid)
      expect(uploadBottleImage).not.toHaveBeenCalled()
    })

    it('says when a photo could not be uploaded', async () => {
      signInCollector()
      vi.mocked(uploadBottleImage).mockRejectedValue(apiError(400))
      renderPanel(owned(), signedInUser.id)

      await userEvent.upload(
        await screen.findByTestId('bottle-photo-input'),
        new File(['1'], 'a.png', { type: 'image/png' }),
      )

      expect(await screen.findByRole('alert')).toHaveTextContent(bg.bottle.photoUploadFailed)
    })

    it('removes a photo after asking', async () => {
      signInCollector()
      vi.mocked(deleteBottleImage).mockResolvedValue()
      const cover = bottlePhoto({ isPrimary: true })
      const shown = owned({ images: [bottlePhoto({ sortOrder: 1 }), cover] })
      renderPanel(shown, signedInUser.id)

      // The cover comes first, whatever order the API sent the photos in.
      await userEvent.click(await screen.findByRole('button', { name: i18n.t('bottle.removePhoto', { number: 1 }) }))
      const question = await screen.findByRole('alertdialog')
      await userEvent.click(within(question).getByRole('button', { name: bg.bottle.removePhotoAction }))

      await waitFor(() => expect(deleteBottleImage).toHaveBeenCalledExactlyOnceWith(shown.id, cover.id))
    })

    it.each([
      ['for sale', { isForSale: true, forSaleQuantity: 1, askingPrice: 100, currency: 'EUR' }],
      ['on auction', { auctionId: 'auction-1', reservedQuantity: 1 }],
    ])('keeps the last photo of a bottle %s and says why', async (_, sale) => {
      signInCollector()
      renderPanel(owned({ ...sale, images: [bottlePhoto({ isPrimary: true })] }), signedInUser.id)

      expect(await screen.findByText(bg.bottle.keepLastPhoto)).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: i18n.t('bottle.removePhoto', { number: 1 }) })).not.toBeInTheDocument()
    })

    it('says why when the API keeps the last photo', async () => {
      signInCollector()
      vi.mocked(deleteBottleImage).mockRejectedValue(apiError(409, { error: 'English text', reason: 'PhotoRequired' }))
      renderPanel(owned({ images: [bottlePhoto({ isPrimary: true })] }), signedInUser.id)

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('bottle.removePhoto', { number: 1 }) }))
      await userEvent.click(
        within(await screen.findByRole('alertdialog')).getByRole('button', { name: bg.bottle.removePhotoAction }),
      )

      expect(await screen.findByRole('alert')).toHaveTextContent(bg.bottle.keepLastPhoto)
    })

    it("opens a visitor every photo at full size, the cover first", async () => {
      const cover = bottlePhoto({ isPrimary: true, sortOrder: 2 })
      const back = bottlePhoto({ sortOrder: 1 })
      renderPanel(bottle({ name: 'Lagavulin 16', images: [back, cover] }))

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('photos.open', { number: 2 }) }))
      const open = await lightbox()
      expect(within(open).getByRole('img', { name: 'Lagavulin 16' })).toHaveAttribute('src', back.url)
      expect(open).toHaveTextContent(i18n.t('photos.counter', { number: 2, count: 2 }))

      await userEvent.click(within(open).getByRole('button', { name: bg.photos.next }))
      expect(within(open).getByRole('img', { name: 'Lagavulin 16' })).toHaveAttribute('src', cover.url)
    })

    it('opens the header photo at full size', async () => {
      const cover = bottlePhoto({ isPrimary: true })
      renderPanel(bottle({ name: 'Lagavulin 16', images: [cover] }))

      await userEvent.click(await screen.findByRole('button', { name: i18n.t('photos.open', { number: 1 }) }))

      expect(within(await lightbox()).getByRole('img', { name: 'Lagavulin 16' })).toHaveAttribute('src', cover.url)
    })
  })
})
