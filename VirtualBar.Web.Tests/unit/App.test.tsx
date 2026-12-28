import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { getAuction } from '@/api/auctionsApi'
import { login, register } from '@/api/authApi'
import { getNotifications } from '@/api/notificationsApi'
import App from '@/App'
import '@/i18n'
import bg from '@/i18n/bg.json'
import { auctionDetail } from './fixtures/auctions'
import { fill, signedInUser } from './testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/authApi')
vi.mock('@/api/notificationsApi')

// The pages around the login are stand-ins: these tests are about the routes and the browser's history.
vi.mock('@/pages/HomePage', () => ({ default: () => <h1>Home</h1> }))
vi.mock('@/pages/DashboardPage', () => ({ default: () => <h1>Dashboard</h1> }))
vi.mock('@/pages/AuctionsPage', () => ({ default: () => <h1>Auctions</h1> }))
vi.mock('@/pages/PublicBarPage', async () => {
  const { Link } = await import('react-router-dom')
  return {
    default: () => (
      <>
        <h1>Bar</h1>
        <Link to="/login">to login</Link>
        <Link to="/register">to register</Link>
      </>
    ),
  }
})
vi.mock('@/components/ChatWidget', () => ({ default: () => null }))
vi.mock('@/components/ReceiptReminder', () => ({ default: () => null }))
vi.mock('@/components/Footer', () => ({ default: () => null }))

/** Opens the app as a visitor who went through `paths`, one after the other, and is on the last of them. */
function openAt(...paths: string[]) {
  for (const path of paths) window.history.pushState(null, '', path)
  render(<App />)
}

/** Presses the browser's back button once and waits until the app has followed it. */
const pressBack = () =>
  act(async () => {
    const followed = new Promise(resolve => window.addEventListener('popstate', resolve, { once: true }))
    window.history.back()
    await followed
  })

const heading = (name: string) => screen.findByRole('heading', { name })

const submitLogin = async () => {
  await fill(await screen.findByPlaceholderText(bg.login.emailPlaceholder), 'me@example.com')
  await fill(screen.getByPlaceholderText(bg.login.passwordPlaceholder), 'secret-password')
  await userEvent.click(screen.getByRole('button', { name: bg.login.submitBtn }))
}

const submitRegistration = async () => {
  await fill(await screen.findByLabelText(bg.register.displayNameLabel), 'Collector')
  await fill(screen.getByLabelText(bg.register.emailLabel), 'me@example.com')
  await fill(screen.getByLabelText(bg.register.passwordLabel), 'Secret-password1')
  await fill(screen.getByLabelText(bg.register.confirmPasswordLabel), 'Secret-password1')
  await userEvent.click(screen.getByRole('button', { name: bg.register.submitBtn }))
}

/**
 * The login form stayed in the browser's history after a login, and going back to it led forward again: the first press
 * of back showed the same page, and only the second one left it (#285).
 */
describe('The back button after a login (#285)', () => {
  beforeEach(() => {
    vi.mocked(login).mockResolvedValue({ token: 'jwt', user: signedInUser })
    vi.mocked(register).mockResolvedValue({ requiresEmailConfirmation: false, token: 'jwt', user: signedInUser })
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  })

  afterEach(() => vi.clearAllMocks())

  it('goes back to the bar the login started from', async () => {
    openAt('/bar/collector-1')
    await userEvent.click(await screen.findByRole('link', { name: 'to login' }))
    await submitLogin()
    await heading('Home')

    await pressBack()

    expect(await heading('Bar')).toBeInTheDocument()
  })

  it('goes back to the bar the registration started from', async () => {
    openAt('/bar/collector-1')
    await userEvent.click(await screen.findByRole('link', { name: 'to register' }))
    await submitRegistration()
    await heading('Home')

    await pressBack()

    expect(await heading('Bar')).toBeInTheDocument()
  })

  it('goes back to the bar when the registration was opened from the login form', async () => {
    openAt('/bar/collector-1')
    await userEvent.click(await screen.findByRole('link', { name: 'to login' }))
    await userEvent.click(await screen.findByRole('link', { name: bg.login.registerLink }))
    await submitRegistration()
    await heading('Home')

    await pressBack()

    expect(await heading('Bar')).toBeInTheDocument()
  })

  it('goes back to the bar when the login was opened from the registration form', async () => {
    openAt('/bar/collector-1')
    await userEvent.click(await screen.findByRole('link', { name: 'to register' }))
    await userEvent.click(await screen.findByRole('link', { name: bg.register.loginLink }))
    await submitLogin()
    await heading('Home')

    await pressBack()

    expect(await heading('Bar')).toBeInTheDocument()
  })

  it('returns to the auction that asked for the login, and from there goes back to the page before it', async () => {
    const auction = auctionDetail({ title: 'Two Islays' })
    vi.mocked(getAuction).mockResolvedValue(auction)
    openAt('/auctions', `/auction/${auction.id}`)
    await userEvent.click(await screen.findByRole('link', { name: bg.auctions.loginToBid }))
    await submitLogin()
    await heading('Two Islays')
    await waitFor(() => expect(window.location.pathname).toBe(`/auction/${auction.id}`))
    expect(screen.queryByRole('link', { name: bg.auctions.loginToBid })).not.toBeInTheDocument()

    await pressBack()

    expect(await heading('Auctions')).toBeInTheDocument()
  })
})
