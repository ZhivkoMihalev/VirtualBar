import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { browseProducts } from '@/api/productsApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import CatalogPage from '@/pages/CatalogPage'
import { paged, productCard } from '../fixtures/products'
import { networkError, renderWithProviders, setBrowserLocale } from '../testUtils'

vi.mock('@/api/productsApi')

const PAGE_SIZE = 24

function renderCatalog(route = '/catalog') {
  return renderWithProviders(<CatalogPage />, { route })
}

const cards = () => screen.queryAllByRole('link').filter(link => link.getAttribute('href')?.startsWith('/product/'))

const pill = (label: string) =>
  within(screen.getByRole('group', { name: bg.catalog.categoryFilter })).getByRole('button', { name: label })

/** The search box debounces for 300 ms; wait past that before saying a term was never sent. */
const pastTheDebounce = () => new Promise(resolve => setTimeout(resolve, 400))

describe('CatalogPage', () => {
  it('lists the whole catalog when nothing is typed', async () => {
    const lagavulin = productCard({ name: 'Lagavulin 16' })
    vi.mocked(browseProducts).mockResolvedValue(paged([lagavulin, productCard({ name: 'Talisker 10' })]))

    renderCatalog()

    expect(await screen.findByRole('link', { name: /Lagavulin 16/ })).toHaveAttribute('href', `/product/${lagavulin.id}`)
    expect(cards()).toHaveLength(2)
    expect(browseProducts).toHaveBeenCalledExactlyOnceWith({
      search: undefined,
      category: undefined,
      sort: 'Name',
      page: 1,
      pageSize: PAGE_SIZE,
    })
  })

  /**
   * The distillery has a link of its own under the card (#129), outside the product link, which cannot hold another
   * link. The card itself names the brand only when the label says something other than the distillery.
   */
  it('links the distillery under the card, and names the brand only when it is a different name', async () => {
    const balmenach = '00000000-0000-4000-a000-000000000001'
    const lagavulin = '00000000-0000-4000-a000-000000000002'
    vi.mocked(browseProducts).mockResolvedValue(
      paged([
        productCard({
          name: 'Small Batch Gin',
          brand: 'Caorunn',
          distilleryId: balmenach,
          distilleryName: 'Balmenach',
          category: 'Gin',
        }),
        productCard({ name: 'Lagavulin 16', brand: 'Lagavulin', distilleryId: lagavulin, distilleryName: 'Lagavulin' }),
        productCard({ name: 'Black Label 12 Year Old', brand: 'Johnnie Walker', distilleryName: null }),
      ]),
    )

    renderCatalog()

    const caorunn = await screen.findByRole('link', { name: /Small Batch Gin/ })
    expect(caorunn).toHaveTextContent('Caorunn')
    expect(caorunn).not.toHaveTextContent('Balmenach')
    expect(screen.getByRole('link', { name: 'Balmenach' })).toHaveAttribute('href', `/distillery/${balmenach}`)

    // The brand is the distillery's name, so the card shows it only once: as the distillery link.
    expect(within(screen.getByRole('link', { name: /Lagavulin 16/ })).queryByText('Lagavulin')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Lagavulin' })).toHaveAttribute('href', `/distillery/${lagavulin}`)

    // A blend with no distillery names its brand and links nowhere else.
    expect(screen.getByRole('link', { name: /Black Label 12 Year Old/ })).toHaveTextContent('Johnnie Walker')
    expect(screen.queryAllByRole('link').filter(l => l.getAttribute('href')?.startsWith('/distillery/'))).toHaveLength(2)
  })

  /**
   * A name that starts with its brand already says it, so the card does not repeat the brand under it (#183): with no
   * distillery (Aperol) and with a distillery of another name (Jameson 18 Year Old, made at Jameson Distillery).
   */
  it('names the brand once when the product name starts with it (#183)', async () => {
    const jamesonDistillery = '00000000-0000-4000-a000-000000000003'
    vi.mocked(browseProducts).mockResolvedValue(
      paged([
        productCard({ name: 'Aperol', brand: 'Aperol', distilleryId: null, distilleryName: null, category: 'Other' }),
        productCard({
          name: 'Jameson 18 Year Old',
          brand: 'Jameson',
          distilleryId: jamesonDistillery,
          distilleryName: 'Jameson Distillery',
        }),
      ]),
    )

    renderCatalog()

    const aperol = await screen.findByRole('link', { name: /Aperol/ })
    expect(within(aperol).getAllByText('Aperol')).toHaveLength(1)

    expect(within(screen.getByRole('link', { name: /Jameson 18 Year Old/ })).queryByText('Jameson')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Jameson Distillery' })).toHaveAttribute(
      'href',
      `/distillery/${jamesonDistillery}`,
    )
  })

  it('shows the community numbers on a card, and nothing on a product nobody has touched', async () => {
    vi.mocked(browseProducts).mockResolvedValue(
      paged([
        productCard({ name: 'Popular', averageScore: 91.5, reviewsCount: 3, ownersCount: 2, listingsCount: 1 }),
        productCard({ name: 'Untouched' }),
      ]),
    )

    renderCatalog()

    const popular = await screen.findByRole('link', { name: /Popular/ })
    expect(popular).toHaveTextContent('★ 91,5')
    expect(popular).toHaveTextContent(`(${i18n.t('catalog.reviews', { count: 3 })})`)
    expect(popular).toHaveTextContent(i18n.t('catalog.owners', { count: 2 }))
    expect(popular).toHaveTextContent(i18n.t('catalog.forSale', { count: 1 }))

    const untouched = screen.getByRole('link', { name: /Untouched/ })
    expect(untouched).not.toHaveTextContent('★')
    expect(untouched).not.toHaveTextContent(i18n.t('catalog.owners', { count: 0 }))
  })

  it('never sends a single character, and says why', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
    renderCatalog()
    await screen.findByRole('link', { name: /Lagavulin/ })

    await userEvent.type(screen.getByRole('searchbox', { name: bg.catalog.searchLabel }), 'L')
    await pastTheDebounce()

    expect(screen.getByText(bg.catalog.minChars)).toBeInTheDocument()
    expect(browseProducts).toHaveBeenCalledTimes(1)
    expect(browseProducts).not.toHaveBeenCalledWith(expect.objectContaining({ search: 'L' }))
  })

  it('searches once the typed term settles, and keeps the term in the URL', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
    const { location } = renderCatalog()
    await screen.findByRole('link', { name: /Lagavulin/ })

    await userEvent.type(screen.getByRole('searchbox', { name: bg.catalog.searchLabel }), 'La')

    await waitFor(() =>
      expect(browseProducts).toHaveBeenLastCalledWith({ search: 'La', category: undefined, sort: 'Relevance', page: 1, pageSize: PAGE_SIZE }),
    )
    expect(location()).toBe('/catalog?q=La')
    expect(screen.queryByText(bg.catalog.minChars)).not.toBeInTheDocument()
  })

  it('opens a shared link with its search and category', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard({ name: 'Plantation Rum', category: 'Rum' })]))

    renderCatalog('/catalog?q=plan&category=Rum')

    expect(await screen.findByRole('link', { name: /Plantation Rum/ })).toBeInTheDocument()
    expect(screen.getByRole('searchbox', { name: bg.catalog.searchLabel })).toHaveValue('plan')
    expect(pill('Rum')).toHaveAttribute('aria-pressed', 'true')
    expect(pill(bg.catalog.allCategories)).toHaveAttribute('aria-pressed', 'false')
    expect(browseProducts).toHaveBeenCalledWith({ search: 'plan', category: 'Rum', sort: 'Relevance', page: 1, pageSize: PAGE_SIZE })
  })

  it('ignores a category the app does not know', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))

    renderCatalog('/catalog?category=Beer')

    await screen.findByRole('link', { name: /Lagavulin/ })
    expect(pill(bg.catalog.allCategories)).toHaveAttribute('aria-pressed', 'true')
    expect(browseProducts).toHaveBeenCalledWith(expect.objectContaining({ category: undefined }))
  })

  it('filters by a category, and a second click on it shows every category again', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
    const { location } = renderCatalog()
    await screen.findByRole('link', { name: /Lagavulin/ })

    await userEvent.click(pill('Rum'))

    await waitFor(() => expect(browseProducts).toHaveBeenLastCalledWith(expect.objectContaining({ category: 'Rum' })))
    expect(location()).toBe('/catalog?category=Rum')
    expect(pill('Rum')).toHaveAttribute('aria-pressed', 'true')

    await userEvent.click(pill('Rum'))

    expect(location()).toBe('/catalog')
    expect(pill('Rum')).toHaveAttribute('aria-pressed', 'false')
    expect(pill(bg.catalog.allCategories)).toHaveAttribute('aria-pressed', 'true')
  })

  it('appends the next page with "show more" until the last one', async () => {
    vi.mocked(browseProducts)
      .mockResolvedValueOnce(paged([productCard({ name: 'First' }), productCard({ name: 'Second' })], true))
      .mockResolvedValueOnce(paged([productCard({ name: 'Third' })], false))
    renderCatalog()
    await screen.findByRole('link', { name: /First/ })

    await userEvent.click(screen.getByRole('button', { name: bg.catalog.loadMore }))

    expect(await screen.findByRole('link', { name: /Third/ })).toBeInTheDocument()
    expect(cards()).toHaveLength(3)
    expect(browseProducts).toHaveBeenLastCalledWith({
      search: undefined,
      category: undefined,
      sort: 'Name',
      page: 2,
      pageSize: PAGE_SIZE,
    })
    expect(screen.queryByRole('button', { name: bg.catalog.loadMore })).not.toBeInTheDocument()
  })

  it('says so when nothing matches', async () => {
    vi.mocked(browseProducts).mockResolvedValue(paged([]))

    renderCatalog('/catalog?q=zzzz')

    expect(await screen.findByText(bg.catalog.empty)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.catalog.loadMore })).not.toBeInTheDocument()
  })

  it('says so when the catalog cannot load', async () => {
    vi.mocked(browseProducts).mockRejectedValue(networkError())

    renderCatalog()

    expect(await screen.findByText(bg.catalog.error)).toBeInTheDocument()
    expect(cards()).toHaveLength(0)
  })

  describe('sort (#56)', () => {
    // The sort control is a Radix select. jsdom has no pointer capture or layout, so give it what it calls; the
    // select itself behaves as in the browser.
    beforeEach(() => {
      Element.prototype.scrollIntoView ??= () => {}
      Element.prototype.hasPointerCapture ??= () => false
      Element.prototype.releasePointerCapture ??= () => {}
    })

    const sortControl = () => screen.getByRole('combobox', { name: bg.catalog.sortLabel })

    async function chooseSort(label: string) {
      await userEvent.click(sortControl())
      await userEvent.click(await screen.findByRole('option', { name: label }))
    }

    const lastSort = () => vi.mocked(browseProducts).mock.lastCall?.[0].sort

    it('orders by name without a term, and offers every order but "best match"', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
      renderCatalog()
      await screen.findByRole('link', { name: /Lagavulin/ })

      expect(sortControl()).toHaveTextContent(bg.catalog.sortName)
      await userEvent.click(sortControl())

      const options = (await screen.findAllByRole('option')).map(option => option.textContent)
      expect(options).toEqual([
        bg.catalog.sortName,
        bg.catalog.sortTopRated,
        bg.catalog.sortMostReviewed,
        bg.catalog.sortPopular,
        bg.catalog.sortForSale,
      ])
    })

    it('reloads from the first page in the chosen order, and keeps the order in the URL', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
      const { location } = renderCatalog()
      await screen.findByRole('link', { name: /Lagavulin/ })

      await chooseSort(bg.catalog.sortTopRated)

      await waitFor(() =>
        expect(browseProducts).toHaveBeenLastCalledWith({
          search: undefined,
          category: undefined,
          sort: 'TopRated',
          page: 1,
          pageSize: PAGE_SIZE,
        }),
      )
      expect(location()).toBe('/catalog?sort=TopRated')
      expect(sortControl()).toHaveTextContent(bg.catalog.sortTopRated)
    })

    it('starts again from page 1 when the order changes after "show more"', async () => {
      vi.mocked(browseProducts)
        .mockResolvedValueOnce(paged([productCard({ name: 'First' })], true))
        .mockResolvedValueOnce(paged([productCard({ name: 'Second' })], false))
        .mockResolvedValue(paged([productCard({ name: 'Most Collected' })], false))
      renderCatalog()
      await userEvent.click(await screen.findByRole('button', { name: bg.catalog.loadMore }))
      await screen.findByRole('link', { name: /Second/ })

      await chooseSort(bg.catalog.sortPopular)

      expect(await screen.findByRole('link', { name: /Most Collected/ })).toBeInTheDocument()
      expect(browseProducts).toHaveBeenLastCalledWith(expect.objectContaining({ sort: 'Popular', page: 1 }))
      expect(cards()).toHaveLength(1)
    })

    it('opens a shared link in its order', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))

      renderCatalog('/catalog?category=Rum&sort=ForSale')

      await screen.findByRole('link', { name: /Lagavulin/ })
      expect(sortControl()).toHaveTextContent(bg.catalog.sortForSale)
      expect(browseProducts).toHaveBeenCalledWith(expect.objectContaining({ category: 'Rum', sort: 'ForSale' }))
    })

    it('leaves the default order out of the URL', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
      const { location } = renderCatalog('/catalog?sort=MostReviewed')
      await screen.findByRole('link', { name: /Lagavulin/ })

      await chooseSort(bg.catalog.sortName)

      await waitFor(() => expect(location()).toBe('/catalog'))
      expect(lastSort()).toBe('Name')
    })

    it('ranks by best match with a term, and keeps an explicit name order in the URL', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))
      const { location } = renderCatalog('/catalog?q=Laga')
      await screen.findByRole('link', { name: /Lagavulin/ })

      expect(sortControl()).toHaveTextContent(bg.catalog.sortRelevance)
      expect(lastSort()).toBe('Relevance')

      await chooseSort(bg.catalog.sortName)

      await waitFor(() => expect(location()).toBe('/catalog?q=Laga&sort=Name'))
      expect(lastSort()).toBe('Name')
    })

    it('ignores an order the app does not know, and "best match" without a term', async () => {
      vi.mocked(browseProducts).mockResolvedValue(paged([productCard()]))

      renderCatalog('/catalog?sort=Cheapest')
      await screen.findByRole('link', { name: /Lagavulin/ })
      expect(lastSort()).toBe('Name')

      vi.mocked(browseProducts).mockClear()
      renderCatalog('/catalog?sort=Relevance')
      await waitFor(() => expect(browseProducts).toHaveBeenCalled())
      expect(lastSort()).toBe('Name')
    })
  })
})

describe('CatalogPage — a score in the language of the interface (#171)', () => {
  afterEach(async () => {
    await i18n.changeLanguage('bg')
  })

  /** A score with a fraction was always written with a decimal point ("★ 91.5"), whatever the language (#171). */
  it('writes a score with a fraction in Bulgarian on a browser set to English, and in English once the interface switches', async () => {
    setBrowserLocale('en-US')
    vi.mocked(browseProducts).mockResolvedValue(
      paged([productCard({ name: 'Popular', averageScore: 91.5, reviewsCount: 3 })]),
    )

    renderCatalog()

    const card = await screen.findByRole('link', { name: /Popular/ })
    expect(card).toHaveTextContent('★ 91,5')

    await act(() => i18n.changeLanguage('en'))

    expect(card).toHaveTextContent('★ 91.5')
  })
})
