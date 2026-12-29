import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getMarketplace } from '@/api/bottlesApi'
import { getDistilleries } from '@/api/distilleriesApi'
import { getNotifications } from '@/api/notificationsApi'
import { searchProducts } from '@/api/productsApi'
import { addWishListItem, getAllWishListItems, removeWishListItem, uploadWishListImage } from '@/api/wishListApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { MAX_WISH_IMAGE_BYTES } from '@/lib/bottlePhotos'
import MarketplacePage from '@/pages/MarketplacePage'
import type { PublicWishListItem } from '@/types'
import { bottle, bottlePhoto } from '../fixtures/bottles'
import { catalogProduct, productCard } from '../fixtures/products'
import { publicWishListItem, wishListItem } from '../fixtures/wishList'
import { fill, NBSP, networkError, renderWithProviders, setBrowserLocale, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/bottlesApi')
vi.mock('@/api/distilleriesApi')
vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/productsApi')
vi.mock('@/api/wishListApi')

// The product picker is a Radix popover around a cmdk list. jsdom has neither layout nor pointer capture, so give
// both what they call; the picker itself behaves as in the browser.
beforeEach(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  }
  Element.prototype.scrollIntoView ??= () => {}
  Element.prototype.hasPointerCapture ??= () => false
})

/** Logs a collector in, with the NavBar's notifications answered: the marketplace is for logged-in collectors. */
function signInCollector() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
}

/** Opens the marketplace as a logged-in collector on its "Looking for" tab, listing `wishes`. */
async function openLookingFor(wishes: PublicWishListItem[]) {
  signInCollector()
  vi.mocked(getMarketplace).mockResolvedValue([])
  vi.mocked(getAllWishListItems).mockResolvedValue(wishes)
  renderWithProviders(<MarketplacePage />, { route: '/marketplace' })
  await userEvent.click(screen.getByRole('tab', { name: bg.marketplace.tabSearch }))
}

describe('MarketplacePage', () => {
  /**
   * A visitor opening the "Търсене" tab was sent to /login by the 401 of the wish list request (#100). The marketplace
   * is for logged-in collectors: a visitor sees a login gate, and the page sends none of the requests that answer 401.
   */
  it('shows a visitor the login gate and loads neither listings nor wishes (#100)', () => {
    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    expect(screen.getByRole('heading', { name: bg.marketplace.loginGateTitle })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: bg.marketplace.loginGateLogin })).toHaveAttribute('href', '/login')
    expect(screen.getByRole('link', { name: bg.marketplace.loginGateRegister })).toHaveAttribute('href', '/register')
    expect(screen.queryByRole('tab', { name: bg.marketplace.tabSearch })).not.toBeInTheDocument()
    expect(getMarketplace).not.toHaveBeenCalled()
    expect(getAllWishListItems).not.toHaveBeenCalled()
  })

  it('shows a logged-in collector the tabs and the listings, and no login gate', async () => {
    signInCollector()
    vi.mocked(getMarketplace).mockResolvedValue([])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    expect(await screen.findByText(bg.marketplace.empty)).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: bg.marketplace.tabSearch })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: bg.marketplace.loginGateTitle })).not.toBeInTheDocument()
    expect(getMarketplace).toHaveBeenCalled()
  })

  it("names each listing's seller with their deal ratings in short (#128)", async () => {
    signInCollector()
    vi.mocked(getMarketplace).mockResolvedValue([
      bottle({ name: 'Rated listing', isForSale: true, askingPrice: 90, userDisplayName: 'Cask Seller', ownerRating: { average: 4.5, count: 2 } }),
      bottle({ name: 'New seller listing', isForSale: true, askingPrice: 80, userDisplayName: 'New Seller', ownerRating: null }),
    ])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    const rated = (await screen.findByText(i18n.t('marketplace.by', { name: 'Cask Seller' }))).parentElement!
    expect(rated).toHaveTextContent(`4,5 (${i18n.t('ratings.count', { count: 2 })})`)
    const unrated = screen.getByText(i18n.t('marketplace.by', { name: 'New Seller' })).parentElement!
    expect(unrated).not.toHaveTextContent(i18n.t('ratings.count', { count: 2 }))
  })

  /** A price and an alcohol content follow the page's language, not the browser's (#171). */
  it('writes the price and the alcohol content in Bulgarian on a browser set to English (#171)', async () => {
    setBrowserLocale('en-US')
    signInCollector()
    vi.mocked(getMarketplace).mockResolvedValue([
      bottle({ name: 'Cask strength', isForSale: true, askingPrice: 12345.5, currency: 'EUR', abvPercent: 46.3 }),
    ])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    // Testing Library reads the no-break space Bulgarian groups thousands with as a plain space.
    const price = await screen.findByText('EUR 12 345,5')
    // A no-break space also joins the currency and the amount, so the price never breaks between them (#241).
    expect(price.textContent).toBe(`EUR${NBSP}12${NBSP}345,5`)
    expect(screen.getByText('46,3% ABV')).toBeInTheDocument()
  })

  /** The age read "12 yr" in the Bulgarian interface, while the catalog wrote "12 год." (#175). */
  it("writes a listing's age in the language of the interface (#175)", async () => {
    signInCollector()
    vi.mocked(getMarketplace).mockResolvedValue([bottle({ name: 'Aged listing', isForSale: true, askingPrice: 90, age: 12 })])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    expect(await screen.findByText(i18n.t('products.ageSuffix', { age: 12 }))).toBeInTheDocument()
    expect(screen.queryByText('12 yr')).not.toBeInTheDocument()
  })

  /** The card read "16 Year Old": a catalog name often leaves the brand out, so it did not say whose bottle it is (#205). */
  it('names a linked listing with its brand, once, and an unlinked one by its own name (#205)', async () => {
    signInCollector()
    vi.mocked(getMarketplace).mockResolvedValue([
      bottle({ name: '16 Year Old', isForSale: true, askingPrice: 90, productBrand: 'Lagavulin' }),
      bottle({ name: 'Aperol', isForSale: true, askingPrice: 20, productBrand: 'Aperol' }),
      bottle({ name: 'Springbank 15', isForSale: true, askingPrice: 150, productBrand: null }),
    ])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    expect(await screen.findByText('Lagavulin · 16 Year Old')).toBeInTheDocument()
    expect(screen.getByText('Aperol')).toBeInTheDocument()
    expect(screen.queryByText('Aperol · Aperol')).not.toBeInTheDocument()
    expect(screen.getByText('Springbank 15')).toBeInTheDocument()
  })

  /** A listing showed only its cover; a buyer sees every photo of the bottle on sale (#237). */
  it("browses every photo of a listing, the cover first (#237)", async () => {
    signInCollector()
    const cover = bottlePhoto({ isPrimary: true, sortOrder: 3 })
    const label = bottlePhoto({ sortOrder: 1 })
    const back = bottlePhoto({ sortOrder: 2 })
    vi.mocked(getMarketplace).mockResolvedValue([
      bottle({ name: 'Photographed', isForSale: true, askingPrice: 90, images: [back, cover, label] }),
      bottle({ name: 'One photo', isForSale: true, askingPrice: 50, images: [bottlePhoto({ isPrimary: true })] }),
    ])

    renderWithProviders(<MarketplacePage />, { route: '/marketplace' })

    const photo = await screen.findByRole('img', { name: 'Photographed' })
    const card = photo.parentElement!
    expect(photo).toHaveAttribute('src', cover.url)
    expect(card).toHaveTextContent(i18n.t('photos.counter', { number: 1, count: 3 }))

    await userEvent.click(within(card).getByRole('button', { name: bg.photos.next }))
    expect(photo).toHaveAttribute('src', label.url)
    expect(card).toHaveTextContent(i18n.t('photos.counter', { number: 2, count: 3 }))

    await userEvent.click(within(card).getByRole('button', { name: bg.photos.previous }))
    await userEvent.click(within(card).getByRole('button', { name: bg.photos.previous }))
    expect(photo).toHaveAttribute('src', back.url)

    // One photo needs no browsing.
    const single = screen.getByRole('img', { name: 'One photo' }).parentElement!
    expect(within(single).queryByRole('button', { name: bg.photos.next })).not.toBeInTheDocument()
  })
})

describe('MarketplacePage — wish list by product (#51)', () => {
  describe('the "Looking for" tab', () => {
    it('titles a product wish with no label of its own by the product, linked to its page', async () => {
      await openLookingFor([
        publicWishListItem({ productId: 'lagavulin-16', productName: 'Lagavulin 16', category: null }),
      ])

      expect(await screen.findByRole('link', { name: 'Lagavulin 16' })).toHaveAttribute(
        'href',
        '/product/lagavulin-16',
      )
    })

    it("keeps the collector's own label as the title and links the product next to it", async () => {
      await openLookingFor([
        publicWishListItem({
          bottleName: 'A birthday dram',
          productId: 'lagavulin-16',
          productName: 'Lagavulin 16',
          category: null,
        }),
      ])

      expect(await screen.findByText('A birthday dram')).toBeInTheDocument()
      expect(screen.queryByRole('link', { name: 'A birthday dram' })).not.toBeInTheDocument()
      expect(screen.getByRole('link', { name: 'Lagavulin 16' })).toHaveAttribute('href', '/product/lagavulin-16')
    })

    /** The catalog's names leave the brand out, so "16 Year Old" alone did not say whose bottle was wanted (#159). */
    it("shows the product's brand under a product wish titled by the product (#159)", async () => {
      await openLookingFor([
        publicWishListItem({
          productId: 'lagavulin-16',
          productName: '16 Year Old',
          productBrand: 'Lagavulin',
          category: null,
        }),
      ])

      const title = await screen.findByRole('link', { name: '16 Year Old' })
      expect(title).toHaveAttribute('href', '/product/lagavulin-16')
      expect(screen.getByText('Lagavulin')).toBeInTheDocument()
    })

    it("names the product with its brand next to the collector's own label (#159)", async () => {
      await openLookingFor([
        publicWishListItem({
          bottleName: 'A birthday dram',
          productId: 'lagavulin-16',
          productName: '16 Year Old',
          productBrand: 'Lagavulin',
          category: null,
        }),
      ])

      expect(await screen.findByRole('link', { name: 'Lagavulin · 16 Year Old' })).toHaveAttribute(
        'href',
        '/product/lagavulin-16',
      )
    })

    /** Some catalog names already start with the brand: the card read "Aperol" with "Aperol" under it (#181). */
    it('shows the brand once on a wish titled by a product whose name starts with it (#181)', async () => {
      await openLookingFor([
        publicWishListItem({ productId: 'aperol', productName: 'Aperol', productBrand: 'Aperol', category: null }),
      ])

      expect(await screen.findByRole('link', { name: 'Aperol' })).toHaveAttribute('href', '/product/aperol')
      expect(screen.getAllByText('Aperol')).toHaveLength(1)
    })

    /** The badge read "Jameson · Jameson 18 Year Old" (#181). */
    it("names the product on its badge without a brand its name already starts with (#181)", async () => {
      await openLookingFor([
        publicWishListItem({
          bottleName: 'A birthday dram',
          productId: 'jameson-18',
          productName: 'Jameson 18 Year Old',
          productBrand: 'Jameson',
          category: null,
        }),
      ])

      expect(await screen.findByRole('link', { name: 'Jameson 18 Year Old' })).toHaveAttribute(
        'href',
        '/product/jameson-18',
      )
    })

    it('links no product once it has left the catalog', async () => {
      await openLookingFor([
        publicWishListItem({ bottleName: 'An old wish', productId: 'removed', productName: null, category: null }),
      ])

      expect(await screen.findByText('An old wish')).toBeInTheDocument()
      const hrefs = screen.getAllByRole('link').map(link => link.getAttribute('href'))
      expect(hrefs).not.toContain('/product/removed')
    })
  })

  describe('posting a search', () => {
    const lagavulin = productCard({ id: 'lagavulin-16', name: 'Lagavulin 16' })

    /** Opens the "post a search" dialog as a logged-in collector and returns it. */
    async function openPublishDialog() {
      vi.mocked(getDistilleries).mockResolvedValue([])
      vi.mocked(searchProducts).mockResolvedValue([lagavulin])
      vi.mocked(addWishListItem).mockResolvedValue(wishListItem({ productId: lagavulin.id }))
      await openLookingFor([])
      await userEvent.click(screen.getByRole('button', { name: bg.wishList.publishSearch }))
      return screen.findByRole('dialog')
    }

    async function pickProduct(dialog: HTMLElement) {
      await userEvent.click(within(dialog).getByRole('combobox', { name: bg.products.searchLabel }))
      await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), 'Laga')
      await userEvent.click(await screen.findByRole('option', { name: /Lagavulin 16/ }))
    }

    it('posts a wish for the picked product alone, without a distillery or a category', async () => {
      const dialog = await openPublishDialog()

      await pickProduct(dialog)

      expect(within(dialog).getByText(bg.wishList.productChip)).toBeInTheDocument()
      expect(within(dialog).getByText(bg.wishList.productHint)).toBeInTheDocument()
      expect(within(dialog).queryByText(bg.wishList.distillery)).not.toBeInTheDocument()
      expect(within(dialog).queryByText(bg.wishList.category)).not.toBeInTheDocument()

      await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.addBtn }))

      await waitFor(() =>
        expect(addWishListItem).toHaveBeenCalledExactlyOnceWith({
          bottleName: undefined,
          productId: lagavulin.id,
          distilleryId: null,
          category: undefined,
          imageUrl: undefined,
        }),
      )
    })

    /**
     * The form took any address as the wish's image, and every collector who opened the wishes loaded it from there
     * (#297). The image is now always uploaded.
     */
    it('takes an uploaded image and offers no field for an address (#297)', async () => {
      const uploaded = '/uploads/wishlist/label.png'
      vi.mocked(uploadWishListImage).mockResolvedValue({ url: uploaded })
      const dialog = await openPublishDialog()
      expect(within(dialog).queryByPlaceholderText(/https?:/)).not.toBeInTheDocument()
      expect(within(dialog).queryByRole('switch')).not.toBeInTheDocument()
      const photo = new File(['1'], 'label.png', { type: 'image/png' })

      await userEvent.upload(within(dialog).getByTestId('wish-image-input'), photo)
      expect(await within(dialog).findByRole('button', { name: bg.wishList.removeImage })).toBeInTheDocument()
      await pickProduct(dialog)
      await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.addBtn }))

      await waitFor(() =>
        expect(addWishListItem).toHaveBeenCalledExactlyOnceWith(
          expect.objectContaining({ productId: lagavulin.id, imageUrl: uploaded }),
        ),
      )
      expect(uploadWishListImage).toHaveBeenCalledExactlyOnceWith(photo)
    })

    it.each([
      ['an SVG', new File(['<svg/>'], 'label.svg', { type: 'image/svg+xml' })],
      ['an image over 5 MB', new File([new Uint8Array(MAX_WISH_IMAGE_BYTES + 1)], 'big.png', { type: 'image/png' })],
    ])('refuses %s without sending it, and says which images it takes (#297)', async (_, file) => {
      const dialog = await openPublishDialog()
      const input = within(dialog).getByTestId('wish-image-input')

      await userEvent.setup({ applyAccept: false }).upload(input, file)

      expect(within(dialog).getByRole('alert')).toHaveTextContent(bg.wishList.imageInvalid)
      expect(uploadWishListImage).not.toHaveBeenCalled()

      vi.mocked(uploadWishListImage).mockResolvedValue({ url: '/uploads/wishlist/label.png' })
      await userEvent.upload(input, new File(['1'], 'label.png', { type: 'image/png' }))

      expect(await within(dialog).findByRole('button', { name: bg.wishList.removeImage })).toBeInTheDocument()
      expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument()
    })

    it('says so when the upload fails, and still posts the wish without an image', async () => {
      vi.mocked(uploadWishListImage).mockRejectedValue(networkError())
      const dialog = await openPublishDialog()

      await userEvent.upload(
        within(dialog).getByTestId('wish-image-input'),
        new File(['1'], 'label.png', { type: 'image/png' }),
      )

      expect(await within(dialog).findByRole('alert')).toHaveTextContent(bg.wishList.uploadError)
      await pickProduct(dialog)
      await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.addBtn }))
      await waitFor(() =>
        expect(addWishListItem).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ imageUrl: undefined })),
      )
    })

    /** Posted meanwhile, the wish would be stored without the image its collector chose. */
    it('cannot be posted while its image is uploading', async () => {
      let finish: (result: { url: string }) => void = () => {}
      vi.mocked(uploadWishListImage).mockReturnValue(new Promise(resolve => (finish = resolve)))
      const dialog = await openPublishDialog()

      await userEvent.upload(
        within(dialog).getByTestId('wish-image-input'),
        new File(['1'], 'label.png', { type: 'image/png' }),
      )

      const post = within(dialog).getByRole('button', { name: bg.wishList.addBtn })
      expect(post).toBeDisabled()
      expect(within(dialog).getByRole('button', { name: bg.wishList.uploading })).toBeDisabled()
      finish({ url: '/uploads/wishlist/label.png' })
      await waitFor(() => expect(post).toBeEnabled())
    })

    /** The chip read "Точен продукт: 16 Year Old", with no brand (#159). */
    it("names the picked product with its brand on the form's chip (#159)", async () => {
      vi.mocked(getDistilleries).mockResolvedValue([])
      vi.mocked(searchProducts).mockResolvedValue([catalogProduct({ name: '16 Year Old', brand: 'Lagavulin' })])
      await openLookingFor([])
      await userEvent.click(screen.getByRole('button', { name: bg.wishList.publishSearch }))
      const dialog = await screen.findByRole('dialog')

      await userEvent.click(within(dialog).getByRole('combobox', { name: bg.products.searchLabel }))
      await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), '16 Year')
      await userEvent.click(await screen.findByRole('option', { name: /16 Year Old/ }))

      expect(within(dialog).getByText(bg.wishList.productChip).parentElement).toHaveTextContent(
        `${bg.wishList.productChip} Lagavulin · 16 Year Old`,
      )
    })

    /** The chip read "Точен продукт: Campari · Campari" (#181). */
    it("names the picked product on the form's chip without a brand its name already starts with (#181)", async () => {
      vi.mocked(getDistilleries).mockResolvedValue([])
      vi.mocked(searchProducts).mockResolvedValue([catalogProduct({ name: 'Campari', brand: 'Campari' })])
      await openLookingFor([])
      await userEvent.click(screen.getByRole('button', { name: bg.wishList.publishSearch }))
      const dialog = await screen.findByRole('dialog')

      await userEvent.click(within(dialog).getByRole('combobox', { name: bg.products.searchLabel }))
      await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), 'Campari')
      await userEvent.click(await screen.findByRole('option', { name: /Campari/ }))

      expect(within(dialog).getByText(bg.wishList.productChip).parentElement).toHaveTextContent(
        new RegExp(`^${bg.wishList.productChip} Campari$`),
      )
    })

    it('brings the distillery and the category back when the product is removed', async () => {
      const dialog = await openPublishDialog()
      await pickProduct(dialog)

      await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.removeProduct }))

      expect(within(dialog).queryByText(bg.wishList.productChip)).not.toBeInTheDocument()
      expect(within(dialog).getByText(bg.wishList.distillery)).toBeInTheDocument()
      expect(within(dialog).getByText(bg.wishList.category)).toBeInTheDocument()
    })

    it('refuses a wish with no product, distillery or category', async () => {
      const dialog = await openPublishDialog()

      await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.addBtn }))

      expect(await within(dialog).findByText(bg.wishList.atLeastOne)).toBeInTheDocument()
      expect(addWishListItem).not.toHaveBeenCalled()
    })
  })
})

describe('MarketplacePage — removing a wish', () => {
  /** The dialog stayed open without a reason (#257). */
  it('says in the dialog when the wish was not removed, and not again when it is reopened (#257)', async () => {
    vi.mocked(removeWishListItem).mockRejectedValue(networkError())
    await openLookingFor([publicWishListItem({ userId: signedInUser.id, bottleName: 'A birthday dram' })])

    await userEvent.click(await screen.findByRole('button', { name: bg.wishList.remove }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.removeConfirm }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(bg.wishList.removeFailed)
    await userEvent.click(within(dialog).getByRole('button', { name: bg.wishList.contactCancel }))
    expect(screen.getByText('A birthday dram')).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.wishList.remove }))
    expect(within(await screen.findByRole('alertdialog')).queryByRole('alert')).not.toBeInTheDocument()
  })
})
