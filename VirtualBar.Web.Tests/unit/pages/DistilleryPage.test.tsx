import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getDistillery } from '@/api/distilleriesApi'
import { getNotifications } from '@/api/notificationsApi'
import { browseProducts } from '@/api/productsApi'
import { addWishListItem, getWishList } from '@/api/wishListApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { CATEGORY_COLORS } from '@/lib/bottlePalette'
import DistilleryPage from '@/pages/DistilleryPage'
import type { DistilleryDetail } from '@/types'
import { distilleryDetail } from '../fixtures/distilleries'
import { owner, paged, productCard } from '../fixtures/products'
import { wishListItem } from '../fixtures/wishList'
import { apiError, renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/distilleriesApi')
vi.mock('@/api/productsApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/wishListApi')

const PAGE_SIZE = 24

function renderDistillery(detail: DistilleryDetail, query = '') {
  vi.mocked(getDistillery).mockResolvedValue(detail)
  return renderWithProviders(<DistilleryPage />, {
    route: `/distillery/${detail.id}${query}`,
    path: '/distillery/:id',
  })
}

/** Logs a collector in, with the NavBar's notifications and their own wish list answered. */
function signInCollector() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  vi.mocked(getWishList).mockResolvedValue([])
}

/** A section of the page, found by its heading once the distillery has loaded. */
const findSection = async (title: string) =>
  (await screen.findByRole('heading', { level: 2, name: title })).closest('section')!

const productLinks = () =>
  screen.queryAllByRole('link').filter(link => link.getAttribute('href')?.startsWith('/product/'))

describe('DistilleryPage (#129)', () => {
  // The sort control is a Radix select. jsdom has no pointer capture or layout, so give it what it calls.
  beforeEach(() => {
    Element.prototype.scrollIntoView ??= () => {}
    Element.prototype.hasPointerCapture ??= () => false
    Element.prototype.releasePointerCapture ??= () => {}
  })

  it('shows the distillery with its origin, categories and numbers', async () => {
    renderDistillery(
      distilleryDetail({
        name: 'Bruichladdich',
        region: 'Islay',
        country: 'Scotland',
        categories: ['Whisky', 'Gin'],
        productsCount: 12,
        ownersCount: 4,
        listingsCount: 3,
      }),
    )

    expect(await screen.findByRole('heading', { level: 1, name: 'Bruichladdich' })).toBeInTheDocument()
    expect(screen.getByText('Islay, Scotland')).toBeInTheDocument()
    expect(screen.getByText(CATEGORY_COLORS.Whisky.label)).toBeInTheDocument()
    expect(screen.getByText(CATEGORY_COLORS.Gin.label)).toBeInTheDocument()
    expect(screen.getByText(bg.distillery.productsStat, { selector: 'span' }).nextSibling).toHaveTextContent('12')
    expect(screen.getByText(bg.distillery.ownersStat, { selector: 'span' }).nextSibling).toHaveTextContent('4')
    expect(screen.getByText(bg.distillery.listingsStat, { selector: 'span' }).nextSibling).toHaveTextContent('3')
    expect(screen.getAllByRole('link', { name: bg.distillery.backToCatalog })[0]).toHaveAttribute('href', '/catalog')
  })

  it("sums up the community's average score, review count and top flavors", async () => {
    renderDistillery(distilleryDetail({ averageScore: 91.2, reviewsCount: 7, topFlavors: ['Peaty', 'Smoky'] }))

    const community = await findSection(bg.distillery.community)
    expect(community).toHaveTextContent('91.2')
    expect(community).toHaveTextContent(i18n.t('reviews.count', { count: 7 }))
    const flavors = within(community).getAllByText(/./, { selector: '[data-slot="badge"]' })
    expect(flavors.map(f => f.textContent)).toEqual([bg.flavors.Peaty, bg.flavors.Smoky])
  })

  it('says when nobody has reviewed, sold or added a bottle, and asks for no products when it has none', async () => {
    renderDistillery(distilleryDetail())

    expect(await screen.findByText(bg.distillery.noReviews)).toBeInTheDocument()
    expect(screen.getByText(bg.distillery.nobodySelling)).toBeInTheDocument()
    expect(screen.getByText(bg.distillery.noOwners)).toBeInTheDocument()
    expect(screen.getByText(bg.distillery.noProducts)).toBeInTheDocument()
    expect(browseProducts).not.toHaveBeenCalled()
  })

  it('lists the collectors with their bottle counts, and how many more there are', async () => {
    renderDistillery(
      distilleryDetail({
        ownersCount: 5,
        owners: [owner({ displayName: 'Stacked Collector', bottleCount: 3 }), owner({ displayName: 'Single Collector' })],
      }),
    )

    const owners = await findSection(bg.distillery.owners)
    expect(within(owners).getByRole('link', { name: /Stacked Collector/ })).toHaveTextContent('×3')
    expect(within(owners).getByRole('link', { name: /Single Collector/ })).not.toHaveTextContent('×')
    expect(owners).toHaveTextContent(i18n.t('distillery.andMore', { count: 3 }))
  })

  it('lists its catalog products by name, without a distillery link on each card', async () => {
    const detail = distilleryDetail({ productsCount: 2 })
    vi.mocked(browseProducts).mockResolvedValue(
      paged([
        productCard({ name: 'Ardbeg 10', brand: 'Ardbeg', distilleryId: detail.id, distilleryName: 'Ardbeg' }),
        productCard({ name: 'Ardbeg Uigeadail', brand: 'Ardbeg', distilleryId: detail.id, distilleryName: 'Ardbeg' }),
      ]),
    )

    renderDistillery(detail)

    expect(await screen.findByRole('link', { name: /Ardbeg 10/ })).toBeInTheDocument()
    expect(productLinks()).toHaveLength(2)
    expect(browseProducts).toHaveBeenCalledExactlyOnceWith({
      distilleryId: detail.id,
      sort: 'Name',
      page: 1,
      pageSize: PAGE_SIZE,
    })
    expect(screen.queryAllByRole('link').filter(l => l.getAttribute('href')?.startsWith('/distillery/'))).toHaveLength(0)
  })

  it('appends the next page of products on "show more"', async () => {
    const detail = distilleryDetail({ productsCount: 30 })
    vi.mocked(browseProducts)
      .mockResolvedValueOnce(paged([productCard({ name: 'First Page' })], true))
      .mockResolvedValueOnce(paged([productCard({ name: 'Second Page' })]))

    renderDistillery(detail)
    await userEvent.click(await screen.findByRole('button', { name: bg.catalog.loadMore }))

    expect(await screen.findByRole('link', { name: /Second Page/ })).toBeInTheDocument()
    expect(productLinks()).toHaveLength(2)
    expect(browseProducts).toHaveBeenLastCalledWith({ distilleryId: detail.id, sort: 'Name', page: 2, pageSize: PAGE_SIZE })
    expect(screen.queryByRole('button', { name: bg.catalog.loadMore })).not.toBeInTheDocument()
  })

  it('orders the products as the URL says, and writes a new order to it', async () => {
    const detail = distilleryDetail({ productsCount: 1 })
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))

    const { location } = renderDistillery(detail, '?sort=TopRated')
    const sortControl = await screen.findByRole('combobox', { name: bg.catalog.sortLabel })
    expect(sortControl).toHaveTextContent(bg.catalog.sortTopRated)
    expect(browseProducts).toHaveBeenLastCalledWith(expect.objectContaining({ sort: 'TopRated' }))

    await userEvent.click(sortControl)
    const options = (await screen.findAllByRole('option')).map(option => option.textContent)
    // No search term on this page, so no "best match".
    expect(options).toEqual([
      bg.catalog.sortName,
      bg.catalog.sortTopRated,
      bg.catalog.sortMostReviewed,
      bg.catalog.sortPopular,
      bg.catalog.sortForSale,
    ])
    await userEvent.click(screen.getByRole('option', { name: bg.catalog.sortPopular }))

    await waitFor(() => expect(browseProducts).toHaveBeenLastCalledWith(expect.objectContaining({ sort: 'Popular' })))
    expect(location()).toBe(`/distillery/${detail.id}?sort=Popular`)

    // Name order is the default and stays out of the URL.
    await userEvent.click(screen.getByRole('combobox', { name: bg.catalog.sortLabel }))
    await userEvent.click(await screen.findByRole('option', { name: bg.catalog.sortName }))
    await waitFor(() => expect(location()).toBe(`/distillery/${detail.id}`))
  })

  it('shows how many bottles are for sale, and can put the products with listings first', async () => {
    const detail = distilleryDetail({ productsCount: 2, listingsCount: 3 })
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))

    const { location } = renderDistillery(detail)

    const forSale = await findSection(bg.distillery.forSale)
    expect(forSale).toHaveTextContent(i18n.t('distillery.listingsCount', { count: 3 }))
    await userEvent.click(within(forSale).getByRole('button', { name: bg.distillery.sortByListings }))

    await waitFor(() => expect(browseProducts).toHaveBeenLastCalledWith(expect.objectContaining({ sort: 'ForSale' })))
    expect(location()).toBe(`/distillery/${detail.id}?sort=ForSale`)
    // Already in that order, so the button has nothing left to do.
    expect(within(forSale).queryByRole('button', { name: bg.distillery.sortByListings })).not.toBeInTheDocument()
  })

  it('says the distillery is not found, and does not retry', async () => {
    vi.mocked(getDistillery).mockRejectedValue(apiError(404))

    renderWithProviders(<DistilleryPage />, { route: '/distillery/missing', path: '/distillery/:id' })

    expect(await screen.findByRole('heading', { level: 1, name: bg.distillery.notFound })).toBeInTheDocument()
    expect(screen.getByText(bg.distillery.notFoundHint)).toBeInTheDocument()
    expect(getDistillery).toHaveBeenCalledExactlyOnceWith('missing')
  })

  it('retries any other error three times before saying the distillery could not load', async () => {
    vi.mocked(getDistillery).mockRejectedValue(apiError(500))

    renderWithProviders(<DistilleryPage />, { route: '/distillery/broken', path: '/distillery/:id' })

    expect(await screen.findByText(bg.distillery.error)).toBeInTheDocument()
    expect(getDistillery).toHaveBeenCalledTimes(4)
  })

  describe('"I want a bottle from …"', () => {
    const wantIt = (name: string) => i18n.t('distillery.wantIt', { name })

    it('is not offered to a visitor, who sends no wish list request', async () => {
      renderDistillery(distilleryDetail({ name: 'Ardbeg' }))

      expect(await screen.findByRole('heading', { level: 1, name: 'Ardbeg' })).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: wantIt('Ardbeg') })).not.toBeInTheDocument()
      expect(getWishList).not.toHaveBeenCalled()
    })

    it('adds a wish for the distillery, then says it is on the wish list', async () => {
      signInCollector()
      const detail = distilleryDetail({ name: 'Ardbeg' })
      vi.mocked(addWishListItem).mockResolvedValue(wishListItem({ distilleryId: detail.id, category: null }))

      renderDistillery(detail)
      await userEvent.click(await screen.findByRole('button', { name: wantIt('Ardbeg') }))

      expect(addWishListItem).toHaveBeenCalledExactlyOnceWith({ distilleryId: detail.id })
      expect(await screen.findByText(i18n.t('distillery.wanted', { name: 'Ardbeg' }))).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: wantIt('Ardbeg') })).not.toBeInTheDocument()
    })

    it('says so when the wish list already holds the distillery alone', async () => {
      signInCollector()
      const detail = distilleryDetail({ name: 'Ardbeg' })
      vi.mocked(getWishList).mockResolvedValue([wishListItem({ distilleryId: detail.id, category: null })])

      renderDistillery(detail)

      expect(await screen.findByText(i18n.t('distillery.wanted', { name: 'Ardbeg' }))).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: wantIt('Ardbeg') })).not.toBeInTheDocument()
    })

    it('is still offered when the only wish narrows the distillery to a category', async () => {
      signInCollector()
      const detail = distilleryDetail({ name: 'Ardbeg' })
      vi.mocked(getWishList).mockResolvedValue([wishListItem({ distilleryId: detail.id, category: 'Whisky' })])

      renderDistillery(detail)

      await waitFor(() => expect(screen.getByRole('button', { name: wantIt('Ardbeg') })).toBeEnabled())
      expect(screen.getByText(i18n.t('distillery.wantItHint', { name: 'Ardbeg' }))).toBeInTheDocument()
    })

    it('says when the wish could not be added, and offers the button again', async () => {
      signInCollector()
      vi.mocked(addWishListItem).mockRejectedValue(apiError(500))

      renderDistillery(distilleryDetail({ name: 'Ardbeg' }))
      await userEvent.click(await screen.findByRole('button', { name: wantIt('Ardbeg') }))

      expect(await screen.findByText(bg.distillery.wantItError)).toBeInTheDocument()
      expect(screen.getByRole('button', { name: wantIt('Ardbeg') })).toBeEnabled()
    })
  })
})
