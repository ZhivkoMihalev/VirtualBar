import type { ReactNode } from 'react'
import { act, renderHook, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query'
import { describe, expect, it, vi } from 'vitest'
import * as authApi from '@/api/authApi'
import { getBottlesByUser } from '@/api/bottlesApi'
import { TOKEN_KEY, USER_KEY } from '@/api/client'
import { getSentOffers } from '@/api/offersApi'
import { AuthProvider } from '@/contexts/AuthContext'
import { useAuth } from '@/contexts/useAuth'
import type { RegisterOutcome, User } from '@/types'
import { bottle } from '../fixtures/bottles'
import { offer } from '../fixtures/offers'
import { networkError, renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/authApi')
vi.mock('@/api/bottlesApi')
vi.mock('@/api/offersApi')

const user: User = {
  id: '11111111-1111-1111-1111-111111111111',
  email: 'collector@example.com',
  displayName: 'Collector',
  createdAt: '2026-10-31T10:00:00Z',
  isAdmin: false,
}

/** The auth context inside a query client, as App.tsx nests them. */
function renderAuth() {
  const queryClient = new QueryClient()
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={queryClient}>
      <AuthProvider>{children}</AuthProvider>
    </QueryClientProvider>
  )
  return renderHook(() => useAuth(), { wrapper })
}

async function register(result: ReturnType<typeof renderAuth>['result']): Promise<RegisterOutcome> {
  let outcome: RegisterOutcome | undefined
  await act(async () => {
    outcome = await result.current.register(user.email, 'Passw0rd!', user.displayName, 'en')
  })
  return outcome!
}

describe('AuthContext.register', () => {
  it('stores nothing and stays logged out when the API asks for email confirmation', async () => {
    vi.mocked(authApi.register).mockResolvedValue({ token: '', user: null, requiresEmailConfirmation: true })
    const { result } = renderAuth()

    const outcome = await register(result)

    expect(outcome).toBe('emailConfirmationRequired')
    expect(localStorage.getItem(TOKEN_KEY)).toBeNull()
    expect(localStorage.getItem(USER_KEY)).toBeNull()
    expect(result.current.isAuthenticated).toBe(false)
    expect(result.current.user).toBeNull()
  })

  it('stores the session and signs in when the API issues a token', async () => {
    vi.mocked(authApi.register).mockResolvedValue({ token: 'jwt-token', user, requiresEmailConfirmation: false })
    const { result } = renderAuth()

    const outcome = await register(result)

    expect(outcome).toBe('signedIn')
    expect(localStorage.getItem(TOKEN_KEY)).toBe('jwt-token')
    expect(JSON.parse(localStorage.getItem(USER_KEY)!)).toEqual(user)
    expect(result.current.isAuthenticated).toBe(true)
    expect(result.current.user).toEqual(user)
  })

  it('sends the email language to the API', async () => {
    vi.mocked(authApi.register).mockResolvedValue({ token: '', user: null, requiresEmailConfirmation: true })
    const { result } = renderAuth()

    await register(result)

    expect(authApi.register).toHaveBeenCalledWith(user.email, 'Passw0rd!', user.displayName, 'en')
  })
})

describe('AuthContext saved session', () => {
  it('is signed in on the first render when a session is saved', () => {
    localStorage.setItem(TOKEN_KEY, 'jwt-token')
    localStorage.setItem(USER_KEY, JSON.stringify(user))

    const { result } = renderAuth()

    expect(result.current.isAuthenticated).toBe(true)
    expect(result.current.user).toEqual(user)
  })

  it('drops a saved session whose user cannot be read', () => {
    localStorage.setItem(TOKEN_KEY, 'jwt-token')
    localStorage.setItem(USER_KEY, '{not json')

    const { result } = renderAuth()

    expect(result.current.isAuthenticated).toBe(false)
    expect(localStorage.getItem(TOKEN_KEY)).toBeNull()
    expect(localStorage.getItem(USER_KEY)).toBeNull()
  })
})

/** A page of the logged-in collector's sent offers, with the NavBar's logout and the login form's login. */
function SentOffers() {
  const { isAuthenticated, login, logout } = useAuth()
  const { data: sent = [] } = useQuery({
    queryKey: ['offers', 'sent'],
    queryFn: getSentOffers,
    enabled: isAuthenticated,
  })

  return (
    <>
      {isAuthenticated && (
        <ul>
          {sent.map(sentOffer => (
            <li key={sentOffer.id}>{sentOffer.bottleName}</li>
          ))}
        </ul>
      )}
      <button onClick={logout}>log out</button>
      <button onClick={() => login('other@example.com', 'password')}>log in</button>
    </>
  )
}

/** A public bar, which a visitor sees without the prices, with the login form's login and the registration. */
function PublicBar() {
  const { login, register } = useAuth()
  const { data: bottles = [] } = useQuery({ queryKey: ['bottles', 'owner'], queryFn: () => getBottlesByUser('owner') })

  return (
    <>
      <ul>
        {bottles.map(b => (
          <li key={b.id}>{b.askingPrice ?? 'no price'}</li>
        ))}
      </ul>
      <button onClick={() => login(user.email, 'password')}>log in</button>
      <button onClick={() => register(user.email, 'password', user.displayName, 'en')}>register</button>
    </>
  )
}

/**
 * An answer is kept 30 s and its key does not say who asked, so a page seen just before logging in went on showing what a
 * visitor sees: a bar without its prices, the home page without the bottles of the collectors one follows (#282).
 */
describe('AuthContext after a visitor signs in (#282)', () => {
  it.each(['log in', 'register'])('reads again what the visitor saw: %s', async way => {
    vi.mocked(authApi.login).mockResolvedValue({ token: 'jwt-token', user })
    vi.mocked(authApi.register).mockResolvedValue({ token: 'jwt-token', user, requiresEmailConfirmation: false })
    vi.mocked(getBottlesByUser).mockResolvedValue([bottle({ askingPrice: undefined })])
    renderWithProviders(<PublicBar />, { staleTime: 30_000 })
    expect(await screen.findByText('no price')).toBeInTheDocument()

    vi.mocked(getBottlesByUser).mockResolvedValue([bottle({ askingPrice: 120 })])
    await userEvent.click(screen.getByRole('button', { name: way }))

    expect(await screen.findByText('120')).toBeInTheDocument()
    expect(screen.queryByText('no price')).not.toBeInTheDocument()
  })
})

describe('AuthContext.logout', () => {
  /**
   * The API revokes a token by rotating the user's security stamp, but only when the logout request carries the
   * token. The token was removed before the request was sent, so the API answered 401 and the token kept working for a
   * day after "ИЗХОД" (#246).
   */
  it("ends the session at once and sends the logout with the session's token", () => {
    localStorage.setItem(TOKEN_KEY, 'jwt-token')
    localStorage.setItem(USER_KEY, JSON.stringify(user))
    vi.mocked(authApi.logout).mockResolvedValue()
    const { result } = renderAuth()

    act(() => result.current.logout())

    expect(result.current.isAuthenticated).toBe(false)
    expect(result.current.token).toBeNull()
    expect(localStorage.getItem(TOKEN_KEY)).toBeNull()
    expect(localStorage.getItem(USER_KEY)).toBeNull()
    expect(authApi.logout).toHaveBeenCalledWith('jwt-token')
  })

  it('stays logged out when the logout request fails', async () => {
    localStorage.setItem(TOKEN_KEY, 'jwt-token')
    localStorage.setItem(USER_KEY, JSON.stringify(user))
    vi.mocked(authApi.logout).mockRejectedValue(networkError())
    const { result } = renderAuth()

    act(() => result.current.logout())
    await act(async () => {})

    expect(result.current.isAuthenticated).toBe(false)
    expect(localStorage.getItem(TOKEN_KEY)).toBeNull()
  })

  /**
   * A list is kept 30 s and its key names no collector, so the next collector to log in on the same tab was shown the
   * last one's lists. Logout used to reload the page, by accident, which emptied them; it no longer does (#246).
   */
  it("shows the next collector to log in on the tab none of the last one's lists", async () => {
    signIn()
    vi.mocked(authApi.logout).mockResolvedValue()
    vi.mocked(authApi.login).mockResolvedValue({ token: 'other-jwt-token', user })
    vi.mocked(getSentOffers).mockResolvedValue([offer({ bottleName: 'Springbank 21' })])
    renderWithProviders(<SentOffers />, { staleTime: 30_000 })
    expect(await screen.findByText('Springbank 21')).toBeInTheDocument()

    vi.mocked(getSentOffers).mockResolvedValue([offer({ bottleName: 'Hibiki 17' })])
    await userEvent.click(screen.getByRole('button', { name: 'log out' }))
    await userEvent.click(screen.getByRole('button', { name: 'log in' }))

    expect(await screen.findByText('Hibiki 17')).toBeInTheDocument()
    expect(screen.queryByText('Springbank 21')).not.toBeInTheDocument()
  })
})
