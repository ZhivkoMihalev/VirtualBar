import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import {
  deleteDistilleryPhoto,
  getDistilleryProfile,
  reorderDistilleryPhotos,
  updateDistilleryProfile,
  uploadDistilleryPhoto,
} from '@/api/distilleriesApi'
import DistilleryProfileDialog from '@/components/DistilleryProfileDialog'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import type { DistilleryDetail, DistilleryPhoto, DistilleryProfile } from '@/types'
import { distilleryDetail } from '../fixtures/distilleries'
import { apiError, renderWithProviders } from '../testUtils'

vi.mock('@/api/distilleriesApi')

const aboutLabel = (language: 'bg' | 'en') => `${bg.distillery.aboutLabel} (${bg.lang[language]})`

/**
 * Puts `text` in a field in one paste rather than key by key: typing a sentence a key at a time took seconds, too close
 * to Vitest's 5 s limit under a full run (#140). What the tests check is the form's handling, not the typing.
 */
async function fill(field: HTMLElement, text: string) {
  await userEvent.click(field)
  await userEvent.paste(text)
}

let photoSequence = 0
const photo = (overrides: Partial<DistilleryPhoto> = {}): DistilleryPhoto => ({
  id: `00000000-0000-4000-c000-${String(++photoSequence).padStart(12, '0')}`,
  url: `/uploads/distilleries/photo-${photoSequence}.png`,
  isPrimary: false,
  sortOrder: photoSequence,
  ...overrides,
})

/** Opens the editor of `detail` with `profile` stored. */
async function renderEditor(
  detail: DistilleryDetail = distilleryDetail({ name: 'Ardbeg' }),
  profile: DistilleryProfile = { foundedYear: null, websiteUrl: null, translations: [] },
) {
  vi.mocked(getDistilleryProfile).mockResolvedValue(profile)
  renderWithProviders(<DistilleryProfileDialog distillery={detail} open onOpenChange={() => {}} />)
  await screen.findByRole('button', { name: bg.distillery.saveProfile })
  return detail
}

describe('DistilleryProfileDialog (#142)', () => {
  // Radix tabs and dialogs: jsdom has no pointer capture.
  beforeEach(() => {
    Element.prototype.hasPointerCapture ??= () => false
    Element.prototype.releasePointerCapture ??= () => {}
  })

  it('fills the form from the stored profile', async () => {
    await renderEditor(undefined, {
      foundedYear: 1815,
      websiteUrl: 'https://www.ardbeg.com',
      translations: [
        { languageCode: 'bg', about: 'Дестилерия на Айла.' },
        { languageCode: 'en', about: 'An Islay distillery.' },
      ],
    })

    expect(screen.getByLabelText(aboutLabel('bg'))).toHaveValue('Дестилерия на Айла.')
    expect(screen.getByLabelText(bg.distillery.foundedLabel)).toHaveValue('1815')
    expect(screen.getByLabelText(bg.distillery.websiteLabel)).toHaveValue('https://www.ardbeg.com')

    await userEvent.click(screen.getByRole('tab', { name: bg.lang.en }))
    expect(screen.getByLabelText(aboutLabel('en'))).toHaveValue('An Islay distillery.')
  })

  it('saves the profile, trimmed, leaving a blank language out', async () => {
    const detail = await renderEditor()
    vi.mocked(updateDistilleryProfile).mockImplementation(async (_, profile) => profile)

    await fill(screen.getByLabelText(aboutLabel('bg')), '  Дестилерия на Айла.  ')
    await fill(screen.getByLabelText(bg.distillery.foundedLabel), '1815')
    await fill(screen.getByLabelText(bg.distillery.websiteLabel), 'https://www.ardbeg.com')
    await userEvent.click(screen.getByRole('button', { name: bg.distillery.saveProfile }))

    await waitFor(() =>
      expect(updateDistilleryProfile).toHaveBeenCalledExactlyOnceWith(detail.id, {
        foundedYear: 1815,
        websiteUrl: 'https://www.ardbeg.com',
        translations: [{ languageCode: 'bg', about: 'Дестилерия на Айла.' }],
      }),
    )
  })

  it('clears the facts when the fields are left blank', async () => {
    const detail = await renderEditor(undefined, {
      foundedYear: 1815,
      websiteUrl: 'https://www.ardbeg.com',
      translations: [{ languageCode: 'bg', about: 'Текст.' }],
    })
    vi.mocked(updateDistilleryProfile).mockImplementation(async (_, profile) => profile)

    await userEvent.clear(screen.getByLabelText(bg.distillery.foundedLabel))
    await userEvent.clear(screen.getByLabelText(bg.distillery.websiteLabel))
    await userEvent.clear(screen.getByLabelText(aboutLabel('bg')))
    await userEvent.click(screen.getByRole('button', { name: bg.distillery.saveProfile }))

    await waitFor(() =>
      expect(updateDistilleryProfile).toHaveBeenCalledExactlyOnceWith(detail.id, {
        foundedYear: null,
        websiteUrl: null,
        translations: [],
      }),
    )
  })

  it.each([
    ['a website that is not https', { website: 'http://www.ardbeg.com' }, bg.distillery.websiteInvalid],
    ['a website that is no address', { website: 'ardbeg' }, bg.distillery.websiteInvalid],
    ['a year before 1500', { founded: '1499' }, i18n.t('distillery.foundedInvalid', { min: 1500, max: new Date().getFullYear() })],
    ['a year that is not a number', { founded: '18a5' }, i18n.t('distillery.foundedInvalid', { min: 1500, max: new Date().getFullYear() })],
    ['English text without Bulgarian', { english: 'Only English.' }, bg.distillery.bgRequired],
  ])('refuses %s before sending anything', async (_, input: { website?: string; founded?: string; english?: string }, message) => {
    await renderEditor()

    if (input.website) await fill(screen.getByLabelText(bg.distillery.websiteLabel), input.website)
    if (input.founded) await fill(screen.getByLabelText(bg.distillery.foundedLabel), input.founded)
    if (input.english) {
      await userEvent.click(screen.getByRole('tab', { name: bg.lang.en }))
      await fill(screen.getByLabelText(aboutLabel('en')), input.english)
    }
    await userEvent.click(screen.getByRole('button', { name: bg.distillery.saveProfile }))

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
    expect(updateDistilleryProfile).not.toHaveBeenCalled()
  })

  it('says when the profile could not be saved', async () => {
    await renderEditor()
    vi.mocked(updateDistilleryProfile).mockRejectedValue(apiError(500))

    await userEvent.click(screen.getByRole('button', { name: bg.distillery.saveProfile }))

    expect(await screen.findByText(bg.distillery.profileError)).toBeInTheDocument()
  })

  it('says when there are no photos yet', async () => {
    await renderEditor()

    expect(screen.getByText(bg.distillery.noPhotos)).toBeInTheDocument()
  })

  it('uploads the chosen photos one at a time, in the order picked', async () => {
    const detail = await renderEditor()
    vi.mocked(uploadDistilleryPhoto).mockImplementation(async () => photo())
    const first = new File(['1'], 'first.png', { type: 'image/png' })
    const second = new File(['2'], 'second.png', { type: 'image/png' })

    await userEvent.upload(screen.getByTestId('distillery-photo-input'), [first, second])

    await waitFor(() => expect(uploadDistilleryPhoto).toHaveBeenCalledTimes(2))
    expect(vi.mocked(uploadDistilleryPhoto).mock.calls).toEqual([
      [detail.id, first],
      [detail.id, second],
    ])
  })

  it('says when a photo could not be uploaded', async () => {
    await renderEditor()
    vi.mocked(uploadDistilleryPhoto).mockRejectedValue(apiError(400))

    await userEvent.upload(screen.getByTestId('distillery-photo-input'), new File(['1'], 'a.png', { type: 'image/png' }))

    expect(await screen.findByText(bg.distillery.uploadError)).toBeInTheDocument()
  })

  it('marks the header, and makes another photo the header or moves it by sending the new order', async () => {
    const header = photo({ isPrimary: true })
    const second = photo()
    const third = photo()
    const detail = await renderEditor(distilleryDetail({ name: 'Ardbeg', photos: [header, second, third] }))
    vi.mocked(reorderDistilleryPhotos).mockResolvedValue([])
    const tile = (number: number) =>
      screen.getByRole('img', { name: i18n.t('distillery.photoAlt', { name: 'Ardbeg', number }) }).closest('li')!

    expect(within(tile(1)).getByText(bg.distillery.headerPhoto)).toBeInTheDocument()
    expect(within(tile(1)).queryByRole('button', { name: bg.distillery.makeHeader })).not.toBeInTheDocument()
    expect(within(tile(1)).getByRole('button', { name: bg.distillery.moveEarlier })).toBeDisabled()
    expect(within(tile(3)).getByRole('button', { name: bg.distillery.moveLater })).toBeDisabled()

    await userEvent.click(within(tile(3)).getByRole('button', { name: bg.distillery.makeHeader }))
    await waitFor(() => expect(reorderDistilleryPhotos).toHaveBeenLastCalledWith(detail.id, [third.id, header.id, second.id]))

    await userEvent.click(within(tile(1)).getByRole('button', { name: bg.distillery.moveLater }))
    await waitFor(() => expect(reorderDistilleryPhotos).toHaveBeenLastCalledWith(detail.id, [second.id, header.id, third.id]))

    await userEvent.click(within(tile(3)).getByRole('button', { name: bg.distillery.moveEarlier }))
    await waitFor(() => expect(reorderDistilleryPhotos).toHaveBeenLastCalledWith(detail.id, [header.id, third.id, second.id]))
  })

  it('deletes a photo only after the admin confirms it', async () => {
    const header = photo({ isPrimary: true })
    const detail = await renderEditor(distilleryDetail({ name: 'Ardbeg', photos: [header] }))
    vi.mocked(deleteDistilleryPhoto).mockResolvedValue(undefined)

    await userEvent.click(screen.getByRole('button', { name: bg.distillery.deletePhoto }))
    const confirm = await screen.findByRole('alertdialog')
    expect(confirm).toHaveTextContent(bg.distillery.deletePhotoConfirm)
    expect(deleteDistilleryPhoto).not.toHaveBeenCalled()

    await userEvent.click(within(confirm).getByRole('button', { name: bg.distillery.deletePhotoConfirmBtn }))

    await waitFor(() => expect(deleteDistilleryPhoto).toHaveBeenCalledExactlyOnceWith(detail.id, header.id))
  })
})
