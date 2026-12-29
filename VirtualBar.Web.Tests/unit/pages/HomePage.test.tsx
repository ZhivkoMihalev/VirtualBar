import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getDistilleries } from '@/api/distilleriesApi'
import { getFeed } from '@/api/feedApi'
import { createNewsPost, deleteNewsPost } from '@/api/newsApi'
import { getNotifications } from '@/api/notificationsApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { PHOTO_TYPES } from '@/lib/bottlePhotos'
import HomePage from '@/pages/HomePage'
import type { FeedItem } from '@/types'
import { forSaleItem, reviewedItem } from '../fixtures/feed'
import { fill, NBSP, networkError, renderWithProviders, setBrowserLocale, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/distilleriesApi')
vi.mock('@/api/feedApi')
vi.mock('@/api/newsApi')
vi.mock('@/api/notificationsApi')

/** The home page of a logged-in collector whose feed holds `items`. */
function renderFeed(...items: FeedItem[]) {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  vi.mocked(getFeed).mockResolvedValue(items)
  return renderWithProviders(<HomePage />)
}

describe('HomePage — a followed collector rated a bottle (#57)', () => {
  it('shows the reviewer, the score, the summary and the flavors', async () => {
    const item = reviewedItem({
      actorDisplayName: 'Maria',
      reviewScore: 94,
      reviewSummary: 'Brine, smoke and a long sweet finish.',
      reviewFlavors: ['Smoky', 'Maritime', 'Honey'],
    })
    renderFeed(item)

    const reviewer = await screen.findByRole('link', { name: 'Maria' })
    expect(reviewer).toHaveAttribute('href', `/bar/${item.actorUserId}`)
    expect(screen.getByText(bg.home.rated)).toBeInTheDocument()
    expect(screen.getByText('94')).toBeInTheDocument()
    expect(screen.getByRole('blockquote')).toHaveTextContent('Brine, smoke and a long sweet finish.')
    expect(screen.getByText(bg.flavors.Smoky)).toBeInTheDocument()
    expect(screen.getByText(bg.flavors.Maritime)).toBeInTheDocument()
    expect(screen.getByText(bg.flavors.Honey)).toBeInTheDocument()
  })

  it('links a review of a catalog-linked bottle to the product page, under the product name and brand', async () => {
    const item = reviewedItem({
      bottleName: 'My Lagavulin',
      productId: 'product-1',
      productName: '16 Year Old',
      productBrand: 'Lagavulin',
    })
    renderFeed(item)

    const title = await screen.findByRole('link', { name: '16 Year Old' })
    expect(title).toHaveAttribute('href', '/product/product-1')
    expect(screen.getByText('Lagavulin')).toBeInTheDocument()
    expect(screen.queryByText('My Lagavulin')).not.toBeInTheDocument()
    expect(screen.queryByText(i18n.t('home.fromBarOf', { name: item.bottleUserDisplayName }))).not.toBeInTheDocument()
  })

  /** A product name that already starts with its brand is not followed by the brand again, as on the catalog (#189). */
  it('names the brand once when the product name starts with it (#189)', async () => {
    renderFeed(
      reviewedItem({ productId: 'product-1', productName: 'Jameson 18 Year Old', productBrand: 'Jameson' }),
      reviewedItem({ productId: 'product-2', productName: 'Aperol', productBrand: 'Aperol', bottleCategory: 'Other' }),
    )

    expect(await screen.findByRole('link', { name: 'Jameson 18 Year Old' })).toHaveAttribute('href', '/product/product-1')
    expect(screen.queryByText('Jameson')).not.toBeInTheDocument()
    expect(screen.getAllByText('Aperol')).toHaveLength(1)
  })

  it("links a review of an unlinked bottle to the owner's bar, and names that bar", async () => {
    const item = reviewedItem({ bottleName: 'Old Pulteney 12', bottleUserDisplayName: 'Ivan' })
    renderFeed(item)

    const title = await screen.findByRole('link', { name: 'Old Pulteney 12' })
    expect(title).toHaveAttribute('href', `/bar/${item.bottleUserId}`)
    expect(screen.getByText(i18n.t('home.fromBarOf', { name: 'Ivan' }))).toBeInTheDocument()
  })

  it('does not name the bar when collectors rated a bottle of their own', async () => {
    const item = reviewedItem({ actorDisplayName: 'Ivan', bottleUserDisplayName: 'Ivan' })
    item.bottleUserId = item.actorUserId!
    renderFeed(item)

    expect(await screen.findByRole('link', { name: item.bottleName })).toHaveAttribute('href', `/bar/${item.actorUserId}`)
    expect(screen.queryByText(i18n.t('home.fromBarOf', { name: 'Ivan' }))).not.toBeInTheDocument()
  })

  it('shows no summary when the review has none', async () => {
    renderFeed(reviewedItem({ reviewSummary: null }))

    await screen.findByText(bg.home.rated)
    expect(screen.queryByRole('blockquote')).not.toBeInTheDocument()
  })
})

/** `count` reviews, newest first, named `Bottle 01`, `Bottle 02`, … so the order on the page can be read back. */
function reviews(count: number, first = 1): FeedItem[] {
  return Array.from({ length: count }, (_, i) =>
    reviewedItem({ bottleName: `Bottle ${String(first + i).padStart(2, '0')}` }),
  )
}

/** The home page of a logged-in collector, with an API that pages `feed` by `skip` and `take` as the server does. */
function renderPagedFeed(feed: FeedItem[]) {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  vi.mocked(getFeed).mockImplementation(async (skip, take) => feed.slice(skip, skip + take))
  return renderWithProviders(<HomePage />)
}

/**
 * The bottles of the review cards on the page, in the order shown.
 *
 * `hidden: true` skips the check that each link is visible, which in jsdom reads the computed style of every ancestor
 * of every link: with 20 to 45 cards that took about 0.4 s a call, and `vi.waitFor` calls this again and again (#140).
 * No card is hidden in these tests, so the links found are the same.
 */
const shownBottles = () =>
  screen.queryAllByRole('link', { name: /^Bottle \d+$/, hidden: true }).map(link => link.textContent)

const showMore = () => screen.queryByRole('button', { name: bg.home.loadMore })

describe('HomePage — "Покажи още" pages the feed (#127)', () => {
  it('asks for one item more than a page, and appends each next page in order until there is no more', async () => {
    renderPagedFeed(reviews(45))

    await vi.waitFor(() => expect(shownBottles()).toHaveLength(20))
    expect(getFeed).toHaveBeenLastCalledWith(0, 21, 'bg')
    expect(shownBottles()).toEqual(reviews(20).map(item => item.bottleName))

    await userEvent.click(showMore()!)
    await vi.waitFor(() => expect(shownBottles()).toHaveLength(40))
    expect(getFeed).toHaveBeenLastCalledWith(20, 21, 'bg')
    expect(shownBottles()[20]).toBe('Bottle 21')

    await userEvent.click(showMore()!)
    await vi.waitFor(() => expect(shownBottles()).toHaveLength(45))
    expect(getFeed).toHaveBeenLastCalledWith(40, 21, 'bg')
    expect(shownBottles().at(-1)).toBe('Bottle 45')
    expect(showMore()).not.toBeInTheDocument()
  })

  it('shows no button when the feed has 20 items or fewer', async () => {
    renderPagedFeed(reviews(20))

    await vi.waitFor(() => expect(shownBottles()).toHaveLength(20))
    expect(showMore()).not.toBeInTheDocument()
  })

  it('shows the button with exactly 21 items, and the 21st only on the next page', async () => {
    renderPagedFeed(reviews(21))

    await vi.waitFor(() => expect(shownBottles()).toHaveLength(20))
    expect(screen.queryByRole('link', { name: 'Bottle 21' })).not.toBeInTheDocument()

    await userEvent.click(showMore()!)
    expect(await screen.findByRole('link', { name: 'Bottle 21' })).toBeInTheDocument()
    expect(showMore()).not.toBeInTheDocument()
  })

  it('shows an item once when a new one arrives between two pages and pushes it onto the next page', async () => {
    const feed = reviews(30)
    renderPagedFeed(feed)
    await vi.waitFor(() => expect(shownBottles()).toHaveLength(20))

    // A followed collector rates another bottle: everything moves down one place, so the next page starts with the
    // 20th item, already on the page.
    feed.unshift(reviewedItem({ bottleName: 'Bottle 00' }))
    await userEvent.click(showMore()!)

    await vi.waitFor(() => expect(shownBottles()).toHaveLength(30))
    expect(screen.getAllByRole('link', { name: 'Bottle 20' })).toHaveLength(1)
    expect(shownBottles().slice(18, 22)).toEqual(['Bottle 19', 'Bottle 20', 'Bottle 21', 'Bottle 22'])
  })
})

describe('HomePage — news about distilleries (#142)', () => {
  const ARDBEG = { id: '00000000-0000-4000-a000-000000000001', name: 'Ardbeg', country: 'Scotland', region: 'Islay', categories: ['Whisky'] }
  const LAGAVULIN = { id: '00000000-0000-4000-a000-000000000002', name: 'Lagavulin', country: 'Scotland', region: 'Islay', categories: ['Whisky'] }

  // The distillery picker and the sheet are Radix components; jsdom has no layout or pointer capture.
  beforeEach(() => {
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
    Element.prototype.scrollIntoView ??= () => {}
    Element.prototype.hasPointerCapture ??= () => false
  })

  const newsItem = (overrides: Partial<FeedItem> = {}): FeedItem => ({
    type: 'News',
    timestamp: '2026-11-20T10:00:00Z',
    postId: '00000000-0000-4000-b000-000000000001',
    postTitle: 'Ardbeg Day',
    postContent: 'A new release.',
    postAuthorDisplayName: 'Barman',
    ...overrides,
  })

  it("names the distilleries a news item is about, each linked to its page", async () => {
    renderFeed(newsItem({ postDistilleries: [{ id: ARDBEG.id, name: 'Ardbeg' }, { id: LAGAVULIN.id, name: 'Lagavulin' }] }))

    expect(await screen.findByRole('link', { name: 'Ardbeg' })).toHaveAttribute('href', `/distillery/${ARDBEG.id}`)
    expect(screen.getByRole('link', { name: 'Lagavulin' })).toHaveAttribute('href', `/distillery/${LAGAVULIN.id}`)
  })

  it('names no distillery on a news item that is about none', async () => {
    renderFeed(newsItem({ postDistilleries: [] }))

    expect(await screen.findByRole('heading', { name: 'Ardbeg Day' })).toBeInTheDocument()
    expect(screen.queryAllByRole('link').filter(l => l.getAttribute('href')?.startsWith('/distillery/'))).toHaveLength(0)
  })

  it('lets an admin pick the distilleries of a new post one at a time, remove one, and sends the rest', async () => {
    signIn({ ...signedInUser, isAdmin: true })
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getFeed).mockResolvedValue([])
    vi.mocked(getDistilleries).mockResolvedValue([ARDBEG, LAGAVULIN])
    vi.mocked(createNewsPost).mockImplementation(async payload => ({
      id: 'new', title: '', content: '', authorId: '', authorDisplayName: '', createdAt: '', updatedAt: '',
      translations: payload.translations,
    }))
    renderWithProviders(<HomePage />)

    await userEvent.click(await screen.findByRole('button', { name: bg.home.newPost }))
    await fill(screen.getAllByPlaceholderText(bg.home.postTitlePlaceholder)[0], 'Islay festival')
    await fill(screen.getAllByPlaceholderText(bg.home.postContentPlaceholder)[0], 'Three days on Islay.')

    const pick = async (name: string) => {
      // A combobox takes no accessible name from its text, so the picker is found by its placeholder.
      await userEvent.click(screen.getByText(bg.home.addPostDistillery).closest('button')!)
      await userEvent.click(await screen.findByRole('option', { name: new RegExp(name) }))
    }
    await pick('Ardbeg')
    await pick('Lagavulin')

    const chosen = screen.getByRole('list', { name: bg.home.postDistilleriesLabel })
    expect(within(chosen).getAllByRole('listitem').map(item => item.textContent)).toEqual(['Ardbeg', 'Lagavulin'])
    await userEvent.click(screen.getByRole('button', { name: i18n.t('home.removePostDistillery', { name: 'Lagavulin' }) }))

    await userEvent.click(screen.getByRole('button', { name: bg.home.submitPost }))

    await waitFor(() => expect(createNewsPost).toHaveBeenCalledTimes(1))
    expect(vi.mocked(createNewsPost).mock.calls[0][0]).toMatchObject({ distilleryIds: [ARDBEG.id] })
  })
})

describe('HomePage — the news form asks for what the API requires (#157)', () => {
  // The sheet is a Radix component; jsdom has no layout or pointer capture.
  beforeEach(() => {
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
    Element.prototype.scrollIntoView ??= () => {}
    Element.prototype.hasPointerCapture ??= () => false
  })

  async function openNewPostForm() {
    signIn({ ...signedInUser, isAdmin: true })
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getFeed).mockResolvedValue([])
    vi.mocked(getDistilleries).mockResolvedValue([])
    vi.mocked(createNewsPost).mockImplementation(async payload => ({
      id: 'new', title: '', content: '', authorId: '', authorDisplayName: '', createdAt: '', updatedAt: '',
      translations: payload.translations,
    }))
    renderWithProviders(<HomePage />)
    await userEvent.click(await screen.findByRole('button', { name: bg.home.newPost }))
  }

  const titleField = () => screen.getByPlaceholderText(bg.home.postTitlePlaceholder)
  const contentField = () => screen.getByPlaceholderText(bg.home.postContentPlaceholder)
  const publish = () => userEvent.click(screen.getByRole('button', { name: bg.home.submitPost }))
  const openTab = (name: string) => userEvent.click(screen.getByRole('tab', { name: new RegExp(name) }))

  it('stops a post with a Bulgarian title and no content, says so under the content, and sends nothing', async () => {
    await openNewPostForm()
    await fill(titleField(), 'Islay festival')

    await publish()

    expect(await screen.findByText(bg.home.postValidationContentRequired)).toBeInTheDocument()
    expect(createNewsPost).not.toHaveBeenCalled()
  })

  it('stops an English title without English content, opens the English tab and says so under the content', async () => {
    await openNewPostForm()
    await fill(titleField(), 'Фестивал на Айла')
    await fill(contentField(), 'Три дни на Айла.')
    await openTab(bg.lang.en)
    await fill(titleField(), 'Islay festival')
    await openTab(bg.lang.bg)

    await publish()

    expect(await screen.findByText(bg.home.postValidationEnContentRequired)).toBeInTheDocument()
    expect(screen.getByRole('tab', { name: new RegExp(bg.lang.en) })).toHaveAttribute('aria-selected', 'true')
    expect(createNewsPost).not.toHaveBeenCalled()
  })

  it('stops English content without an English title, and says so under the title', async () => {
    await openNewPostForm()
    await fill(titleField(), 'Фестивал на Айла')
    await fill(contentField(), 'Три дни на Айла.')
    await openTab(bg.lang.en)
    await fill(contentField(), 'Three days on Islay.')

    await publish()

    expect(await screen.findByText(bg.home.postValidationEnTitleRequired)).toBeInTheDocument()
    expect(createNewsPost).not.toHaveBeenCalled()
  })

  it('sends a post with both fields in Bulgarian, and in English both or neither', async () => {
    await openNewPostForm()
    await fill(titleField(), 'Фестивал на Айла')
    await fill(contentField(), 'Три дни на Айла.')

    await publish()

    await waitFor(() => expect(createNewsPost).toHaveBeenCalledTimes(1))
    expect(vi.mocked(createNewsPost).mock.calls[0][0].translations).toEqual([
      { languageCode: 'bg', title: 'Фестивал на Айла', content: 'Три дни на Айла.' },
    ])
  })

  it('offers only the types of image the API takes for the cover (#299)', async () => {
    await openNewPostForm()

    expect(document.querySelector('input[type="file"]')).toHaveAttribute('accept', PHOTO_TYPES.join(','))
  })
})

describe('HomePage — a followed collector listed a bottle for sale', () => {
  /** The price was written with a decimal point ("EUR 12345.50") in the Bulgarian interface (#171). */
  it('writes the asking price in Bulgarian, with its cents, on a browser set to English (#171)', async () => {
    setBrowserLocale('en-US')
    renderFeed(forSaleItem({ bottleName: 'Springbank 15', askingPrice: 12345.5, currency: 'EUR' }))

    // Testing Library reads the no-break space Bulgarian groups thousands with as a plain space.
    const price = await screen.findByText('EUR 12 345,50')
    // A no-break space also joins the currency and the amount, so the price never breaks between them (#241).
    expect(price.textContent).toBe(`EUR${NBSP}12${NBSP}345,50`)
  })
})

describe('HomePage — a followed collector added or listed a catalog bottle (#205)', () => {
  /** The cards read "16 Year Old": a catalog name often leaves the brand out, so it did not say whose bottle it is. */
  it.each(['NewBottle', 'ForSale'] as const)('names a linked bottle with its brand on a %s card', async (type) => {
    renderFeed(forSaleItem({ type, bottleName: '16 Year Old', productBrand: 'Lagavulin' }))

    expect(await screen.findByRole('heading', { name: 'Lagavulin · 16 Year Old' })).toBeInTheDocument()
  })

  it('names the brand once when the bottle name starts with it', async () => {
    renderFeed(forSaleItem({ type: 'NewBottle', bottleName: 'Aperol', productBrand: 'Aperol' }))

    expect(await screen.findByRole('heading', { name: 'Aperol' })).toBeInTheDocument()
  })

  it('names an unlinked bottle by its own name', async () => {
    renderFeed(forSaleItem({ bottleName: 'Springbank 15', productBrand: null }))

    expect(await screen.findByRole('heading', { name: 'Springbank 15' })).toBeInTheDocument()
  })
})

describe('HomePage — the full logo for a visitor (#251)', () => {
  const logoSources = () => screen.getAllByRole('img', { name: bg.nav.brand }).map(logo => logo.getAttribute('src'))

  it('a visitor meets the full logo above the chronicle', async () => {
    vi.mocked(getFeed).mockResolvedValue([])
    renderWithProviders(<HomePage />)

    await screen.findByText(bg.hero.title)
    expect(logoSources()).toContain('/brand/caskly-full.webp')
  })

  it('a logged-in collector has the logo only in the menu', async () => {
    renderFeed()

    await screen.findByText(bg.hero.title)
    expect(logoSources()).toEqual(['/brand/caskly-horizontal.webp'])
  })
})

describe('HomePage — an admin deletes a news post', () => {
  const post: FeedItem = {
    type: 'News',
    timestamp: '2026-11-20T10:00:00Z',
    postId: '00000000-0000-4000-b000-000000000001',
    postTitle: 'Ardbeg Day',
    postContent: 'A new release.',
    postAuthorDisplayName: 'Barman',
  }

  /** The dialog stayed open without a reason (#257). */
  it('says in the dialog when the post was not deleted, and not again when it is reopened (#257)', async () => {
    signIn({ ...signedInUser, isAdmin: true })
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getFeed).mockResolvedValue([post])
    vi.mocked(deleteNewsPost).mockRejectedValue(networkError())
    renderWithProviders(<HomePage />)

    await userEvent.click(await screen.findByRole('button', { name: bg.home.deleteBtn }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).queryByRole('alert')).not.toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: bg.home.confirmDeleteBtn }))

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(bg.home.deleteFailed)
    await userEvent.click(within(dialog).getByRole('button', { name: bg.home.cancelBtn }))

    await userEvent.click(screen.getByRole('button', { name: bg.home.deleteBtn }))
    expect(within(await screen.findByRole('alertdialog')).queryByRole('alert')).not.toBeInTheDocument()
  })
})
