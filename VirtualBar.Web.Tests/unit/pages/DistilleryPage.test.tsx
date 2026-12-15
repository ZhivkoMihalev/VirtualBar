import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getDistillery, getDistilleryProfile } from '@/api/distilleriesApi'
import { getDistilleryNews } from '@/api/newsApi'
import { getNotifications } from '@/api/notificationsApi'
import { browseProducts } from '@/api/productsApi'
import { addWishListItem, getWishList } from '@/api/wishListApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { CATEGORY_COLORS } from '@/lib/bottlePalette'
import DistilleryPage from '@/pages/DistilleryPage'
import type { DistilleryDetail, DistilleryPhoto, NewsPost } from '@/types'
import { distilleryDetail } from '../fixtures/distilleries'
import { owner, paged, productCard } from '../fixtures/products'
import { wishListItem } from '../fixtures/wishList'
import { apiError, renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/distilleriesApi')
vi.mock('@/api/newsApi')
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
    // The news section asks on every page; most tests are not about it.
    vi.mocked(getDistilleryNews).mockResolvedValue([])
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
    expect(community).toHaveTextContent('91,2')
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
    expect(getDistillery).toHaveBeenCalledExactlyOnceWith('missing', 'bg')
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

describe('DistilleryPage — the profile (#142)', () => {
  beforeEach(() => {
    vi.mocked(getDistilleryNews).mockResolvedValue([])
  })

  let photoSequence = 0
  const photo = (overrides: Partial<DistilleryPhoto> = {}): DistilleryPhoto => ({
    id: `00000000-0000-4000-c000-${String(++photoSequence).padStart(12, '0')}`,
    url: `/uploads/distilleries/photo-${photoSequence}.png`,
    isPrimary: false,
    sortOrder: photoSequence,
    ...overrides,
  })

  const newsPost = (title: string): NewsPost => ({
    id: `post-${title}`,
    title,
    content: `${title} content`,
    authorId: 'admin',
    authorDisplayName: 'Barman',
    createdAt: '2026-11-20T10:00:00Z',
    updatedAt: '2026-11-20T10:00:00Z',
    translations: [],
    distilleries: [],
  })

  /** The titles of the news cards in a section, without the section's own title. */
  const postTitles = (section: HTMLElement) =>
    within(section)
      .getAllByRole('heading', { level: 2 })
      .map(h => h.textContent)
      .filter(text => text !== bg.distillery.news)

  it('shows the header photo, the founding year, the website and the description', async () => {
    const header = photo({ isPrimary: true })
    renderDistillery(
      distilleryDetail({
        name: 'Ardbeg',
        photos: [header],
        foundedYear: 1815,
        websiteUrl: 'https://www.ardbeg.com',
        about: 'A distillery on the south coast of Islay.',
      }),
    )

    expect(await screen.findByRole('img', { name: 'Ardbeg' })).toHaveAttribute('src', header.url)
    expect(screen.getByText(i18n.t('distillery.founded', { year: 1815 }))).toBeInTheDocument()
    const website = screen.getByRole('link', { name: bg.distillery.website })
    expect(website).toHaveAttribute('href', 'https://www.ardbeg.com')
    expect(website).toHaveAttribute('target', '_blank')
    expect(website).toHaveAttribute('rel', 'noopener noreferrer')
    const about = (await screen.findByRole('heading', { level: 2, name: bg.distillery.about })).closest('section')!
    expect(about).toHaveTextContent('A distillery on the south coast of Islay.')
  })

  it('cuts a long description after about 600 characters, with show more and show less', async () => {
    const about = `${'word '.repeat(150)}THE END`
    renderDistillery(distilleryDetail({ about }))

    expect(await screen.findByText(/…$/)).toBeInTheDocument()
    expect(screen.queryByText(/THE END/)).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.distillery.readMore }))
    expect(screen.getByText(/THE END/)).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.distillery.readLess }))
    expect(screen.queryByText(/THE END/)).not.toBeInTheDocument()
  })

  it('shows the other photos as thumbnails that open full size, with previous, next and the arrow keys', async () => {
    renderDistillery(
      distilleryDetail({ name: 'Ardbeg', photos: [photo({ isPrimary: true }), photo(), photo()] }),
    )
    const alt = (number: number) => i18n.t('distillery.photoAlt', { name: 'Ardbeg', number })
    const counter = (number: number) => i18n.t('photos.counter', { number, count: 2 })

    const gallery = (await screen.findByRole('heading', { level: 2, name: bg.distillery.photos })).closest('section')!
    expect(within(gallery).getAllByRole('img').map(img => img.getAttribute('alt'))).toEqual([alt(1), alt(2)])

    await userEvent.click(within(gallery).getByRole('button', { name: alt(1) }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByRole('img', { name: alt(1) })).toBeInTheDocument()
    expect(dialog).toHaveTextContent(counter(1))

    await userEvent.click(within(dialog).getByRole('button', { name: bg.photos.next }))
    expect(within(dialog).getByRole('img', { name: alt(2) })).toBeInTheDocument()

    await userEvent.keyboard('{ArrowRight}')
    expect(within(dialog).getByRole('img', { name: alt(1) })).toBeInTheDocument()

    await userEvent.keyboard('{ArrowLeft}')
    expect(within(dialog).getByRole('img', { name: alt(2) })).toBeInTheDocument()

    await userEvent.click(within(dialog).getByRole('button', { name: bg.photos.previous }))
    expect(within(dialog).getByRole('img', { name: alt(1) })).toBeInTheDocument()

    await userEvent.keyboard('{Escape}')
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('shows none of the profile sections for a distillery without a profile', async () => {
    renderDistillery(distilleryDetail({ name: 'Ardbeg' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Ardbeg' })).toBeInTheDocument()
    await waitFor(() => expect(getDistilleryNews).toHaveBeenCalled())
    for (const title of [bg.distillery.about, bg.distillery.photos, bg.distillery.news])
      expect(screen.queryByRole('heading', { level: 2, name: title })).not.toBeInTheDocument()
    // The page's own content: the menu above it shows the site's logo (#251).
    expect(within(screen.getByRole('main')).queryByRole('img')).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: bg.distillery.website })).not.toBeInTheDocument()
  })

  it("lists the distillery's news three at a time, asking for one more to know there is a next page", async () => {
    const detail = distilleryDetail()
    vi.mocked(getDistilleryNews)
      .mockResolvedValueOnce([newsPost('One'), newsPost('Two'), newsPost('Three'), newsPost('Four')])
      .mockResolvedValueOnce([newsPost('Four')])
    renderDistillery(detail)

    const news = (await screen.findByRole('heading', { level: 2, name: bg.distillery.news })).closest('section')!
    expect(postTitles(news)).toEqual(['One', 'Two', 'Three'])
    expect(getDistilleryNews).toHaveBeenCalledWith(detail.id, 'bg', 0, 4)

    await userEvent.click(within(news).getByRole('button', { name: bg.catalog.loadMore }))

    await waitFor(() =>
      expect(postTitles(news)).toEqual(['One', 'Two', 'Three', 'Four']),
    )
    expect(getDistilleryNews).toHaveBeenLastCalledWith(detail.id, 'bg', 3, 4)
    expect(within(news).queryByRole('button', { name: bg.catalog.loadMore })).not.toBeInTheDocument()
  })

  it('asks for the description in English when the page is in English', async () => {
    await i18n.changeLanguage('en')
    try {
      renderDistillery(distilleryDetail({ id: 'english' }))
      await waitFor(() => expect(getDistillery).toHaveBeenCalledWith('english', 'en'))
    } finally {
      await i18n.changeLanguage('bg')
    }
  })

  it('offers "edit the profile" to an admin only, and opens the editor', async () => {
    signIn()
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getWishList).mockResolvedValue([])
    const { unmount } = renderDistillery(distilleryDetail({ name: 'Ardbeg' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Ardbeg' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.distillery.editProfile })).not.toBeInTheDocument()
    unmount()

    signIn({ ...signedInUser, isAdmin: true })
    vi.mocked(getDistilleryProfile).mockResolvedValue({ foundedYear: null, websiteUrl: null, translations: [] })
    renderDistillery(distilleryDetail({ name: 'Ardbeg' }))
    await userEvent.click(await screen.findByRole('button', { name: bg.distillery.editProfile }))

    expect(
      await screen.findByRole('dialog', { name: i18n.t('distillery.profileTitle', { name: 'Ardbeg' }) }),
    ).toBeInTheDocument()
  })
})
