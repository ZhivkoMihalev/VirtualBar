import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import Footer from '@/components/Footer'
import bg from '@/i18n/bg.json'
import { renderWithProviders } from '../testUtils'

describe('Footer — the caskly.bar brand (#251)', () => {
  it('shows the full logo and the rights under the new name', () => {
    renderWithProviders(<Footer />)

    expect(screen.getByRole('img', { name: bg.nav.brand })).toHaveAttribute('src', '/brand/caskly-full.webp')
    expect(screen.getByText(bg.footer.rights)).toBeInTheDocument()
    expect(screen.queryByText(/VirtualBar|VIRTUALBAR|^VB$/)).not.toBeInTheDocument()
  })
})
