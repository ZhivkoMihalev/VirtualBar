import { screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { getMyProgress } from '@/api/badgesApi'
import { getNotifications } from '@/api/notificationsApi'
import { getMyProductRequests } from '@/api/productRequestsApi'
import bg from '@/i18n/bg.json'
import { PHOTO_TYPES } from '@/lib/bottlePhotos'
import ProfilePage from '@/pages/ProfilePage'
import { renderWithProviders, signIn } from '../testUtils'

vi.mock('@/api/badgesApi')
vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/productRequestsApi')
vi.mock('@/api/usersApi')

describe('ProfilePage: the avatar', () => {
  /** It offered any image, so a GIF or an SVG could be chosen, and the API refused it (#299). */
  it('offers only the types of image the API takes', async () => {
    signIn()
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getMyProgress).mockResolvedValue([])
    vi.mocked(getMyProductRequests).mockResolvedValue([])
    renderWithProviders(<ProfilePage />, { route: '/profile' })

    expect(await screen.findByRole('button', { name: bg.profile.uploadAvatar })).toBeInTheDocument()
    expect(document.querySelector('input[type="file"]')).toHaveAttribute('accept', PHOTO_TYPES.join(','))
  })
})
