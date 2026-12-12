import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getNotifications, markNotificationRead } from '@/api/notificationsApi'
import { addToBar, getSentOffers, skipAddToBar } from '@/api/offersApi'
import bg from '@/i18n/bg.json'
import NotificationBell from '@/components/NotificationBell'
import type { NotificationItem } from '@/types'
import { offer } from '../fixtures/offers'
import { renderWithProviders, signIn } from '../testUtils'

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
  renderWithProviders(<NotificationBell />)
  await userEvent.click(await screen.findByRole('button', { name: bg.notifications.title }))
}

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
