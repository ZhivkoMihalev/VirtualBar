import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getUserBadges } from '@/api/badgesApi'
import { getBottlesByUser } from '@/api/bottlesApi'
import { getNotifications } from '@/api/notificationsApi'
import { followUser, getUserProfile, getUserRatings, unfollowUser } from '@/api/usersApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import PublicBarPage from '@/pages/PublicBarPage'
import type { UserProfile, UserRatings } from '@/types'
import { dealRating } from '../fixtures/offers'
import { networkError, renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/badgesApi')
vi.mock('@/api/bottlesApi')
vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/usersApi')

const COLLECTOR: UserProfile = {
  id: '00000000-0000-4000-b000-000000000001',
  displayName: 'Rum Hunter',
  bottleCount: 0,
  followerCount: 0,
  followingCount: 0,
  isFollowedByMe: false,
}

const ratings = (overrides: Partial<UserRatings> = {}): UserRatings => ({
  average: null,
  count: 0,
  asSellerCount: 0,
  asBuyerCount: 0,
  items: [],
  hasMore: false,
  ...overrides,
})

/** Opens the collector's public bar, as a logged-in collector unless `visitor`. */
function renderBar({ visitor = false } = {}) {
  if (!visitor) signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  return renderWithProviders(<PublicBarPage />, { route: `/bar/${COLLECTOR.id}`, path: '/bar/:userId' })
}

describe('PublicBarPage — deal ratings (#128)', () => {
  beforeEach(() => {
    vi.mocked(getUserProfile).mockResolvedValue(COLLECTOR)
    vi.mocked(getBottlesByUser).mockResolvedValue([])
    vi.mocked(getUserBadges).mockResolvedValue([])
  })

  it("shows a logged-in collector the bar owner's ratings in short, and the list behind them", async () => {
    vi.mocked(getUserRatings).mockResolvedValue(
      ratings({
        average: 4.5,
        count: 2,
        asSellerCount: 1,
        asBuyerCount: 1,
        items: [
          dealRating({ stars: 5, comment: 'Perfectly packed.', raterDisplayName: 'Malt Fan', isShown: true }),
          dealRating({ stars: 4, ratedAs: 'Buyer', dealCompleted: false, raterDisplayName: 'Cask Seller', isShown: true }),
        ],
      }),
    )
    renderBar()

    const summary = await screen.findByRole('button', { name: `4,5 (${i18n.t('ratings.count', { count: 2 })})` })
    expect(getUserRatings).toHaveBeenCalledWith(COLLECTOR.id)
    await userEvent.click(summary)

    const dialog = await screen.findByRole('dialog', { name: bg.ratings.listTitle })
    expect(within(dialog).getByText(i18n.t('ratings.asSellerCount', { count: 1 }))).toBeInTheDocument()
    const list = await within(dialog).findByRole('list', { name: bg.ratings.listTitle })
    const [first, second] = within(list).getAllByRole('listitem')
    expect(within(first).getByRole('img', { name: i18n.t('ratings.starsOutOf', { stars: 5 }) })).toBeInTheDocument()
    expect(within(first).getByText('Perfectly packed.')).toBeInTheDocument()
    expect(within(first).getByText(`${bg.ratings.asSeller} · ${bg.ratings.dealCompleted}`)).toBeInTheDocument()
    expect(within(first).getByRole('link', { name: /Malt Fan/ })).toHaveAttribute('href', expect.stringMatching(/^\/bar\//))
    expect(within(second).getByText(`${bg.ratings.asBuyer} · ${bg.ratings.dealCancelled}`)).toBeInTheDocument()
  })

  it('pages the list with "Покажи още"', async () => {
    vi.mocked(getUserRatings).mockImplementation(async (_userId, page = 1) =>
      page === 1
        ? ratings({ average: 4, count: 2, items: [dealRating({ comment: 'First page', isShown: true })], hasMore: true })
        : ratings({ average: 4, count: 2, items: [dealRating({ comment: 'Second page', isShown: true })] }),
    )
    renderBar()

    await userEvent.click(await screen.findByRole('button', { name: /4,0/ }))
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('First page')).toBeInTheDocument()
    await userEvent.click(within(dialog).getByRole('button', { name: bg.ratings.showMore }))

    expect(await within(dialog).findByText('Second page')).toBeInTheDocument()
    expect(getUserRatings).toHaveBeenLastCalledWith(COLLECTOR.id, 2, 10)
    expect(within(dialog).queryByRole('button', { name: bg.ratings.showMore })).not.toBeInTheDocument()
  })

  it('says that the collector has no deal ratings yet', async () => {
    vi.mocked(getUserRatings).mockResolvedValue(ratings())
    renderBar()

    expect(await screen.findByText(bg.ratings.noRatings)).toBeInTheDocument()
  })

  it('shows a visitor nothing of the ratings, and asks the API for none', async () => {
    renderBar({ visitor: true })

    expect(await screen.findByRole('heading', { name: COLLECTOR.displayName })).toBeInTheDocument()
    await waitFor(() => expect(getBottlesByUser).toHaveBeenCalled())
    expect(getUserRatings).not.toHaveBeenCalled()
    expect(screen.queryByText(bg.ratings.noRatings)).not.toBeInTheDocument()
  })
})

describe('PublicBarPage — following a collector', () => {
  beforeEach(() => {
    vi.mocked(getBottlesByUser).mockResolvedValue([])
    vi.mocked(getUserBadges).mockResolvedValue([])
    vi.mocked(getUserRatings).mockResolvedValue(ratings())
  })

  /** The button stayed as it was, with no word that nothing had happened (#257). */
  it.each([
    ['following', false, bg.publicBar.follow, followUser],
    ['unfollowing', true, bg.publicBar.unfollow, unfollowUser],
  ])('says when %s failed, and forgets it once it works (#257)', async (_what, isFollowedByMe, button, request) => {
    vi.mocked(getUserProfile).mockResolvedValue({ ...COLLECTOR, isFollowedByMe })
    vi.mocked(request).mockRejectedValueOnce(networkError()).mockResolvedValue(undefined)
    renderBar()

    await userEvent.click(await screen.findByRole('button', { name: new RegExp(button) }))
    expect(await screen.findByRole('alert')).toHaveTextContent(bg.publicBar.followFailed)

    await userEvent.click(screen.getByRole('button', { name: new RegExp(button) }))
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
    expect(request).toHaveBeenCalledTimes(2)
  })
})
