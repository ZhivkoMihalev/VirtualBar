import { useEffect, type ReactElement } from 'react'
import { render } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { vi } from 'vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { AxiosError, AxiosHeaders } from 'axios'
import { TOKEN_KEY, USER_KEY } from '@/api/client'
import { TooltipProvider } from '@/components/ui/tooltip'
import { AuthProvider } from '@/contexts/AuthContext'
import { ChatProvider } from '@/contexts/ChatContext'
import type { ApiErrorBody, User } from '@/types'
import '@/i18n'

/** Reports the router's current path and query string, so a test can check what a page wrote into the URL. */
function LocationProbe({ onChange }: { onChange: (location: string) => void }) {
  const location = useLocation()
  useEffect(() => {
    onChange(location.pathname + location.search)
  }, [location, onChange])
  return null
}

/**
 * Renders a component inside the providers App.tsx gives it (auth, router, chat, tooltips) with a fresh query client
 * and the router opened at `route`. Queries do not retry unless the component asks to, and a retry it asks for
 * happens at once. i18n starts in Bulgarian, as on a first visit. Pass `path` (e.g. `/product/:id`) for a page that
 * reads route parameters. `location()` returns the current path and query string. Lists are stale at once unless
 * `staleTime` says otherwise; App.tsx keeps them 30 s, which a test about a cached list passes here.
 */
export function renderWithProviders(
  ui: ReactElement,
  { route = '/', path, staleTime = 0 }: { route?: string; path?: string; staleTime?: number } = {},
) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, retryDelay: 0, staleTime }, mutations: { retry: false } },
  })
  let current = route

  const result = render(
    <QueryClientProvider client={queryClient}>
      <AuthProvider>
        <MemoryRouter initialEntries={[route]}>
          <ChatProvider>
            <TooltipProvider>
              {path ? (
                <Routes>
                  <Route path={path} element={ui} />
                </Routes>
              ) : (
                ui
              )}
              <LocationProbe onChange={location => (current = location)} />
            </TooltipProvider>
          </ChatProvider>
        </MemoryRouter>
      </AuthProvider>
    </QueryClientProvider>,
  )

  return { ...result, location: () => current }
}

export const signedInUser: User = {
  id: '99999999-9999-9999-9999-999999999999',
  email: 'collector@example.com',
  displayName: 'Collector',
  createdAt: '2026-10-31T10:00:00Z',
  isAdmin: false,
}

/** Saves a session the way a login does; render afterwards, since AuthProvider reads it while it mounts. */
export function signIn(user: User = signedInUser) {
  localStorage.setItem(TOKEN_KEY, 'jwt-token')
  localStorage.setItem(USER_KEY, JSON.stringify(user))
}

/** The error axios rejects with when the API answers `status`. */
export function apiError(status: number, data: ApiErrorBody = {}): AxiosError<ApiErrorBody> {
  const config = { headers: new AxiosHeaders() }
  return new AxiosError(`Request failed with status code ${status}`, AxiosError.ERR_BAD_REQUEST, config, null, {
    status,
    statusText: '',
    headers: {},
    config,
    data,
  })
}

/**
 * Sets the browser's own language to `locale`: a date or a number written with no locale (`toLocaleDateString()`,
 * `toLocaleString()`, or `[]`) comes out in it, whatever the machine running the tests is set to. A page must never
 * write one that way (#152, #171), so a test sets the browser to one language and the page to the other, and checks
 * that the page's language wins.
 */
export function setBrowserLocale(locale: string) {
  const inBrowserLocale = (locales: Intl.LocalesArgument) =>
    locales === undefined || (Array.isArray(locales) && locales.length === 0) ? locale : locales

  const dateMethods = ['toLocaleDateString', 'toLocaleTimeString', 'toLocaleString'] as const
  for (const method of dateMethods) {
    const original = Date.prototype[method] as (this: Date, ...args: unknown[]) => string
    vi.spyOn(Date.prototype, method).mockImplementation(function (
      this: Date,
      locales?: Intl.LocalesArgument,
      options?: Intl.DateTimeFormatOptions,
    ) {
      return original.call(this, inBrowserLocale(locales), options)
    })
  }

  const originalNumber = Number.prototype.toLocaleString as (this: number, ...args: unknown[]) => string
  vi.spyOn(Number.prototype, 'toLocaleString').mockImplementation(function (
    this: number,
    locales?: Intl.LocalesArgument,
    options?: Intl.NumberFormatOptions,
  ) {
    return originalNumber.call(this, inBrowserLocale(locales), options)
  })
}

/**
 * U+00A0, the no-break space: Bulgarian groups thousands with it, and a price joins its currency and amount with it
 * (#241). Testing Library's text queries read it as a plain space, so a test that checks it reads `textContent`.
 */
export const NBSP = '\u00a0'

/** The error axios rejects with when no answer arrives at all. */
export function networkError(): AxiosError<ApiErrorBody> {
  return new AxiosError('Network Error', AxiosError.ERR_NETWORK)
}

/** A promise the test settles itself, to look at a component while its request is still pending. */
export function deferred<T>() {
  let resolve!: (value: T) => void
  let reject!: (reason: unknown) => void
  const promise = new Promise<T>((res, rej) => {
    resolve = res
    reject = rej
  })
  return { promise, resolve, reject }
}

/**
 * Puts `text` in a field in one paste rather than key by key. Each typed key re-renders the page that holds the
 * field's state, so typing a barcode or a sentence took seconds and, under a full run, went past Vitest's limits
 * (#140). Use `userEvent.type` only where the typing itself is under test (a search that waits for the term to settle,
 * a field that reacts to one more key).
 */
export async function fill(field: HTMLElement, text: string) {
  await userEvent.click(field)
  await userEvent.paste(text)
}
