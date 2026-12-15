import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import bg from '@/i18n/bg.json'
import ForgotPasswordPage from '@/pages/ForgotPasswordPage'
import LoginPage from '@/pages/LoginPage'
import RegisterPage from '@/pages/RegisterPage'
import { renderWithProviders } from '../testUtils'

/** The full logo above the card, linked to the home page: these pages have no menu. */
function expectLogo() {
  const logo = screen.getByRole('img', { name: bg.nav.brand })
  expect(logo).toHaveAttribute('src', '/brand/caskly-full.webp')
  expect(logo.closest('a')).toHaveAttribute('href', '/')
}

describe('AuthLayout — the caskly.bar logo above the card (#251)', () => {
  it('login: the logo names the site, the card no longer says VirtualBar', () => {
    renderWithProviders(<LoginPage />, { route: '/login' })

    expectLogo()
    expect(screen.getByText(bg.login.subtitle)).toBeInTheDocument()
    expect(screen.queryByText('VirtualBar')).not.toBeInTheDocument()
  })

  it('register: the logo names the site, the card no longer says VirtualBar', () => {
    renderWithProviders(<RegisterPage />, { route: '/register' })

    expectLogo()
    expect(screen.getByText(bg.register.subtitle)).toBeInTheDocument()
    expect(screen.queryByText('VirtualBar')).not.toBeInTheDocument()
  })

  it('a page with a title of its own keeps it under the logo', () => {
    renderWithProviders(<ForgotPasswordPage />, { route: '/forgot-password' })

    expectLogo()
    expect(screen.getByText(bg.forgotPassword.title)).toBeInTheDocument()
  })
})
