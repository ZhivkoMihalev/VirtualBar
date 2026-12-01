import { act, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import NewsPostCard from '@/components/NewsPostCard'
import i18n from '@/i18n'
import { newsPost } from '../fixtures/news'
import { renderWithProviders, setBrowserLocale } from '../testUtils'

describe('NewsPostCard — the date of a post (#152)', () => {
  afterEach(async () => {
    await i18n.changeLanguage('bg')
  })

  /** The news dates were always in English ("December 15, 2026"), whatever the interface's language (#152). */
  it('dates a post in Bulgarian on a browser set to English, and in English once the interface switches', async () => {
    setBrowserLocale('en-US')
    renderWithProviders(<NewsPostCard post={newsPost({ createdAt: '2026-12-15T12:00:00Z' })} />)

    expect(screen.getByText(/15 декември 2026 г\./)).toBeInTheDocument()

    await act(() => i18n.changeLanguage('en'))

    expect(screen.getByText(/15 December 2026/)).toBeInTheDocument()
    expect(screen.queryByText(/декември/)).not.toBeInTheDocument()
  })
})
