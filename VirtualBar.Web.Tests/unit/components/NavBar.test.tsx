import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import NavBar from '@/components/NavBar'
import bg from '@/i18n/bg.json'
import { renderWithProviders } from '../testUtils'

describe('NavBar — the caskly.bar logo (#251)', () => {
  it('shows the emblem and the name, linked to the home page, instead of "VB" and VIRTUALBAR', () => {
    renderWithProviders(<NavBar />)

    const logo = screen.getByRole('img', { name: bg.nav.brand })
    expect(logo).toHaveAttribute('src', '/brand/caskly-horizontal.webp')
    expect(logo.closest('a')).toHaveAttribute('href', '/')
    expect(screen.queryByText(/VIRTUALBAR|^VB$/)).not.toBeInTheDocument()
  })
})
