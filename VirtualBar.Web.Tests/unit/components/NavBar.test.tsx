import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getNotifications } from '@/api/notificationsApi'
import NavBar from '@/components/NavBar'
import { useChat } from '@/contexts/useChat'
import bg from '@/i18n/bg.json'
import type { NotificationItem } from '@/types'
import { renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/notificationsApi')

describe('NavBar — the caskly.bar logo (#251)', () => {
  it('shows the emblem and the name, linked to the home page, instead of "VB" and VIRTUALBAR', () => {
    renderWithProviders(<NavBar />)

    const logo = screen.getByRole('img', { name: bg.nav.brand })
    expect(logo).toHaveAttribute('src', '/brand/caskly-horizontal.webp')
    expect(logo.closest('a')).toHaveAttribute('href', '/')
    expect(screen.queryByText(/VIRTUALBAR|^VB$/)).not.toBeInTheDocument()
  })
})

describe('NavBar — a notification opened from the mobile menu (#272)', () => {
  beforeEach(() => {
    // The list is a Radix scroll area, which measures itself; jsdom has no layout to measure.
    globalThis.ResizeObserver ??= class {
      observe() {}
      unobserve() {}
      disconnect() {}
    }
  })

  /** The menu stayed open: over the page the notification led to, or behind the chat, where it took the first tap. */
  it.each<[NotificationItem['type'], string]>([
    ['NewMessage', bg.notifications.newMessage],
    ['NewFollower', bg.notifications.newFollower],
  ])('closes the menu for a %s notification, also when its page is already open', async (type, text) => {
    signIn()
    const item: NotificationItem = {
      id: 'notification-1',
      type,
      actorId: 'maria',
      actorDisplayName: 'Maria',
      isRead: true,
      createdAt: new Date().toISOString(),
    }
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [item], unreadCount: 0 })
    renderWithProviders(<NavBar />, { route: '/bar/maria' })
    await userEvent.click(screen.getByRole('button', { name: 'Toggle menu' }))
    const menu = await screen.findByRole('dialog', { name: bg.nav.brand })

    await userEvent.click(within(menu).getByRole('button', { name: bg.notifications.title }))
    await userEvent.click(await screen.findByRole('button', { name: new RegExp(text) }))

    await waitFor(() => expect(menu).not.toBeInTheDocument())
  })

  /** The menu took the focus from the message field once it had closed, and the text went to its button. */
  it('leaves the focus in a field the collector has moved to while the menu closes', async () => {
    renderWithProviders(
      <>
        <NavBar />
        <textarea />
      </>,
    )
    await userEvent.click(screen.getByRole('button', { name: 'Toggle menu' }))
    const menu = await screen.findByRole('dialog', { name: bg.nav.brand })
    const field = document.querySelector('textarea')!

    fireEvent.click(within(menu).getByRole('link', { name: bg.nav.catalog }))
    act(() => field.focus())
    // The menu gives the focus back in a timer of its own.
    await act(() => new Promise(resolve => setTimeout(resolve, 50)))

    expect(menu).not.toBeInTheDocument()
    expect(field).toHaveFocus()
  })

  it('gives the focus back to its button when it is closed with Escape', async () => {
    renderWithProviders(<NavBar />)
    const button = screen.getByRole('button', { name: 'Toggle menu' })
    await userEvent.click(button)
    await screen.findByRole('dialog', { name: bg.nav.brand })

    await userEvent.keyboard('{Escape}')

    await waitFor(() => expect(button).toHaveFocus())
  })
})

describe('NavBar — "messages" in the mobile menu (#277)', () => {
  /** Shows whether the chat is open, and opens it as a click on its round button does. */
  function Chat() {
    const { inboxOpen, openInbox } = useChat()
    return <button onClick={openInbox}>{inboxOpen ? 'chat open' : 'chat closed'}</button>
  }

  /** It closed a chat that was open, although the collector who presses it wants to see the chat. */
  it.each(['chat closed', 'chat open'])('opens the chat and leaves it open: %s before', async before => {
    signIn()
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    renderWithProviders(
      <>
        <NavBar />
        <Chat />
      </>,
    )
    if (before === 'chat open') await userEvent.click(screen.getByRole('button', { name: 'chat closed' }))
    await userEvent.click(screen.getByRole('button', { name: 'Toggle menu' }))
    const menu = await screen.findByRole('dialog', { name: bg.nav.brand })

    await userEvent.click(within(menu).getByRole('button', { name: bg.nav.messages }))

    await waitFor(() => expect(menu).not.toBeInTheDocument())
    expect(screen.getByRole('button', { name: 'chat open' })).toBeInTheDocument()
  })
})
