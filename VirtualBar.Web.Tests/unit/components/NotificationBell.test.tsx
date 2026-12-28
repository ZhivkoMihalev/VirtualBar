import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getNotifications, markNotificationRead } from '@/api/notificationsApi'
import { addAuctionLotToBar, getBiddingAuctions } from '@/api/auctionsApi'
import { addToBar, getSentOffers, skipAddToBar } from '@/api/offersApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import NotificationBell from '@/components/NotificationBell'
import type { NotificationItem } from '@/types'
import { auctionCard, auctionDeal, auctionDetail } from '../fixtures/auctions'
import { offer } from '../fixtures/offers'
import { renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/offersApi')

/** The question a buyer gets once they confirmed receiving a bottle (#218): sent by the buyer's own action. */
function addToBarQuestion(offerId: string, overrides: Partial<NotificationItem> = {}): NotificationItem {
  return {
    id: 'notification-1',
    type: 'AddToBarOffered',
    actorId: 'buyer',
    actorDisplayName: 'Me Myself',
    resourceId: offerId,
    resourceName: 'Lagavulin 16',
    isRead: false,
    createdAt: new Date().toISOString(),
    ...overrides,
  }
}

async function openBell(notifications: NotificationItem[]) {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({
    notifications,
    unreadCount: notifications.filter(n => !n.isRead).length,
  })
  const view = renderWithProviders(<NotificationBell />)
  await userEvent.click(await screen.findByRole('button', { name: bg.notifications.title }))
  return view
}

describe('NotificationBell — the focus once the list closes (#272)', () => {
  const message: NotificationItem = {
    id: 'notification-1',
    type: 'NewMessage',
    actorId: 'maria',
    actorDisplayName: 'Maria',
    isRead: true,
    createdAt: new Date().toISOString(),
  }

  beforeEach(() => {
    // The list is a Radix scroll area, which measures itself; jsdom has no layout to measure.
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
  })

  /** The closing list gave the focus back to the bell, so the text typed in the message field was lost. */
  it('stays in a field the collector has moved to', async () => {
    await openBell([message])
    const item = await screen.findByRole('button', { name: new RegExp(bg.notifications.newMessage) })
    const field = document.body.appendChild(document.createElement('textarea'))

    fireEvent.click(item)
    act(() => field.focus())
    // The list gives the focus back in a timer of its own.
    await act(() => new Promise(resolve => setTimeout(resolve, 50)))

    expect(item).not.toBeInTheDocument()
    expect(field).toHaveFocus()
    field.remove()
  })

  it('goes back to the bell when the list is closed with Escape', async () => {
    await openBell([message])
    await screen.findByRole('button', { name: new RegExp(bg.notifications.newMessage) })

    await userEvent.keyboard('{Escape}')

    await waitFor(() => expect(screen.getByRole('button', { name: bg.notifications.title })).toHaveFocus())
  })
})

describe('NotificationBell — adding a bought bottle (#218)', () => {
  beforeEach(() => {
    vi.mocked(getSentOffers).mockResolvedValue([])
    // The list is a Radix scroll area, which measures itself; jsdom has no layout to measure.
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
  })

  it('asks about the bottle without naming the buyer, and adds it from the notification', async () => {
    const bought = offer({ status: 'Accepted', barChoice: 'Pending' })
    vi.mocked(getSentOffers).mockResolvedValue([bought])
    vi.mocked(addToBar).mockResolvedValue({ ...bought, barChoice: 'Added' })
    await openBell([addToBarQuestion(bought.id)])

    expect(await screen.findByText('Получи Lagavulin 16. Да я добавя ли в бара ти?')).toBeInTheDocument()
    expect(screen.queryByText('Me Myself')).not.toBeInTheDocument()
    await userEvent.click(await screen.findByRole('button', { name: bg.offers.addToBar }))

    await waitFor(() => expect(addToBar).toHaveBeenCalledWith(bought.id))
    await waitFor(() => expect(vi.mocked(markNotificationRead).mock.calls[0]?.[0]).toBe('notification-1'))
  })

  it('says no from the notification', async () => {
    const bought = offer({ status: 'Accepted', barChoice: 'Pending' })
    vi.mocked(getSentOffers).mockResolvedValue([bought])
    vi.mocked(skipAddToBar).mockResolvedValue({ ...bought, barChoice: 'Skipped' })
    await openBell([addToBarQuestion(bought.id, { isRead: true })])

    await userEvent.click(await screen.findByRole('button', { name: bg.offers.skipAddToBar }))

    await waitFor(() => expect(skipAddToBar).toHaveBeenCalledWith(bought.id))
    expect(markNotificationRead).not.toHaveBeenCalled()
  })

  it('shows the question as plain text once the bottle is in the bar', async () => {
    const bought = offer({ status: 'Accepted', barChoice: 'Added' })
    vi.mocked(getSentOffers).mockResolvedValue([bought])
    await openBell([addToBarQuestion(bought.id, { resourceName: undefined })])

    expect(await screen.findByText(bg.notifications.addToBarOfferedNoName)).toBeInTheDocument()
    await waitFor(() => expect(getSentOffers).toHaveBeenCalled())
    expect(screen.queryByRole('button', { name: bg.offers.addToBar })).not.toBeInTheDocument()
  })

  it('reads no offers when no notification asks about a bottle', async () => {
    await openBell([addToBarQuestion('x', { type: 'NewFollower', resourceId: undefined })])

    expect(await screen.findByText(bg.notifications.newFollower)).toBeInTheDocument()
    expect(getSentOffers).not.toHaveBeenCalled()
  })
})

describe('NotificationBell — auctions (#215)', () => {
  beforeEach(() => {
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
  })

  const about = (type: NotificationItem['type'], overrides: Partial<NotificationItem> = {}) =>
    addToBarQuestion('x', { type, actorDisplayName: 'Ivan', resourceId: 'auction-1', resourceName: 'Two Islays', ...overrides })

  it('names the bidder of a first bid and opens the auction', async () => {
    const { location } = await openBell([about('AuctionFirstBid')])

    expect(await screen.findByText('Ivan')).toBeInTheDocument()
    await userEvent.click(screen.getByText(i18n.t('notifications.auctionFirstBid', { title: 'Two Islays' })))

    await waitFor(() => expect(location()).toBe('/auction/auction-1'))
  })

  it('names nobody when the bidder was outbid', async () => {
    await openBell([about('AuctionOutbid')])

    expect(await screen.findByText(i18n.t('notifications.auctionOutbid', { title: 'Two Islays' }))).toBeInTheDocument()
    expect(screen.queryByText('Ivan')).not.toBeInTheDocument()
  })

  it('opens the auctions when the notification names none', async () => {
    const { location } = await openBell([about('AuctionWon', { resourceId: undefined })])

    await userEvent.click(await screen.findByText(i18n.t('notifications.auctionWon', { title: 'Two Islays' })))

    await waitFor(() => expect(location()).toBe('/auctions'))
  })

  it('asks the buyer of a received lot whether to add it, and adds it from the notification', async () => {
    const deal = auctionDeal({ status: 'Completed', barChoice: 'Pending' })
    const won = auctionCard({ id: 'auction-1', status: 'Sold', deal })
    vi.mocked(getBiddingAuctions).mockResolvedValue([won])
    vi.mocked(addAuctionLotToBar).mockResolvedValue(auctionDetail())
    await openBell([about('AuctionAddToBarOffered')])

    expect(await screen.findByText(i18n.t('notifications.auctionAddToBarOffered', { title: 'Two Islays' }))).toBeInTheDocument()
    expect(screen.queryByText('Ivan')).not.toBeInTheDocument()
    expect(await screen.findByText(bg.auctions.addLotQuestion)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.offers.addToBar }))

    await waitFor(() => expect(addAuctionLotToBar).toHaveBeenCalledWith(deal.id))
    await waitFor(() => expect(vi.mocked(markNotificationRead).mock.calls[0]?.[0]).toBe('notification-1'))
  })

  it('offers nothing once the lot is in the bar', async () => {
    vi.mocked(getBiddingAuctions).mockResolvedValue([
      auctionCard({ id: 'auction-1', status: 'Sold', deal: auctionDeal({ status: 'Completed', barChoice: 'Added' }) }),
    ])
    await openBell([about('AuctionAddToBarOffered')])

    await waitFor(() => expect(getBiddingAuctions).toHaveBeenCalled())
    expect(screen.queryByRole('button', { name: bg.offers.addToBar })).not.toBeInTheDocument()
  })

  it('reads no auctions when no notification asks about a lot', async () => {
    await openBell([about('AuctionOutbid')])

    await screen.findByText(i18n.t('notifications.auctionOutbid', { title: 'Two Islays' }))
    expect(getBiddingAuctions).not.toHaveBeenCalled()
  })
})
