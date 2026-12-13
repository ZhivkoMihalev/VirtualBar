import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import PhotoLightbox from '@/components/PhotoLightbox'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import type { LightboxPhoto } from '@/types'
import { renderWithProviders } from '../testUtils'

const photos: LightboxPhoto[] = [
  { url: '/first.jpg', alt: 'First' },
  { url: '/second.jpg', alt: 'Second' },
  { url: '/third.jpg', alt: 'Third' },
]

/** The lightbox as a page holds it: the page keeps which photo is open. */
function Gallery({ shown, start }: { shown: LightboxPhoto[]; start: number | null }) {
  const [index, setIndex] = useState<number | null>(start)
  return <PhotoLightbox photos={shown} index={index} onIndexChange={setIndex} />
}

describe('PhotoLightbox (#237)', () => {
  it('shows the photo asked for, and goes round with previous, next and the arrow keys', async () => {
    renderWithProviders(<Gallery shown={photos} start={2} />)

    const dialog = await screen.findByRole('dialog', { name: 'Third' })
    expect(dialog).toHaveTextContent(i18n.t('photos.counter', { number: 3, count: 3 }))

    // Past the last photo comes the first, and before the first the last.
    await userEvent.click(screen.getByRole('button', { name: bg.photos.next }))
    expect(screen.getByRole('img', { name: 'First' })).toHaveAttribute('src', '/first.jpg')

    await userEvent.keyboard('{ArrowLeft}')
    expect(screen.getByRole('img', { name: 'Third' })).toBeInTheDocument()

    await userEvent.keyboard('{ArrowRight}{ArrowRight}')
    expect(screen.getByRole('img', { name: 'Second' })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.photos.previous }))
    expect(screen.getByRole('img', { name: 'First' })).toBeInTheDocument()
  })

  it('tells the page when it closes', async () => {
    const onIndexChange = vi.fn()
    renderWithProviders(<PhotoLightbox photos={photos} index={0} onIndexChange={onIndexChange} />)

    await screen.findByRole('dialog', { name: 'First' })
    await userEvent.keyboard('{Escape}')

    expect(onIndexChange).toHaveBeenCalledExactlyOnceWith(null)
  })

  it('offers no previous or next for a single photo', async () => {
    renderWithProviders(<Gallery shown={photos.slice(0, 1)} start={0} />)

    expect(await screen.findByRole('img', { name: 'First' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.photos.next })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.photos.previous })).not.toBeInTheDocument()
  })

  it.each([null, 3])('stays closed for the index %s', index => {
    renderWithProviders(<PhotoLightbox photos={photos} index={index} onIndexChange={() => {}} />)

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
  })
})
