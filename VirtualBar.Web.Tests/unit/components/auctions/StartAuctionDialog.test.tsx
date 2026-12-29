import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { startAuction } from '@/api/auctionsApi'
import { getBottlesByUser } from '@/api/bottlesApi'
import StartAuctionDialog from '@/components/auctions/StartAuctionDialog'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import type { Bottle } from '@/types'
import { auctionDetail } from '../../fixtures/auctions'
import { bottle, bottlePhoto } from '../../fixtures/bottles'
import { apiError, fill, renderWithProviders, signIn, signedInUser } from '../../testUtils'

vi.mock('@/api/auctionsApi')
vi.mock('@/api/bottlesApi')

// The bottle picker is a Radix select: jsdom has no pointer capture or scrolling, so give it what it calls.
beforeEach(() => {
  Element.prototype.scrollIntoView ??= () => {}
  Element.prototype.hasPointerCapture ??= () => false
})

/** A bottle of the owner's bar with a photo, which every bottle of a lot needs (#237). */
const own = (overrides: Partial<Bottle> = {}) =>
  bottle({ userId: signedInUser.id, images: [bottlePhoto({ isPrimary: true })], ...overrides })

/** Opens the form for `first`, the owner's bar holding `bar`. */
function openForm(first: Bottle, bar: Bottle[] = [first]) {
  signIn()
  vi.mocked(getBottlesByUser).mockResolvedValue(bar)
  return renderWithProviders(<StartAuctionDialog bottle={first} open onOpenChange={() => {}} />, { route: '/dashboard' })
}

const submit = () => userEvent.click(screen.getByRole('button', { name: bg.auctions.submit }))
const tick = () => userEvent.click(screen.getByRole('checkbox'))
const lotRows = () => within(screen.getByRole('region', { name: bg.auctions.lot })).getAllByRole('listitem')

async function addBottle(name: string) {
  await userEvent.click(screen.getByRole('button', { name: bg.auctions.addBottle }))
  await userEvent.click(await screen.findByRole('combobox', { name: bg.auctions.pickBottle }))
  await userEvent.click(await screen.findByRole('option', { name }))
}

describe('StartAuctionDialog (#215)', () => {
  it('starts an auction of the panel bottle and opens its page', async () => {
    const first = own({ name: 'Lagavulin 16', currency: 'GBP' })
    const started = auctionDetail()
    vi.mocked(startAuction).mockResolvedValue(started)
    const { location } = openForm(first)

    // A lot of one bottle may go without a title: the field shows the name the API will give it.
    expect(screen.getByLabelText(bg.auctions.titleLabel)).toHaveAttribute('placeholder', 'Lagavulin 16')
    await fill(screen.getByLabelText(bg.auctions.startingPriceLabel), '120')
    await fill(screen.getByLabelText(new RegExp(bg.auctions.reserveLabel)), '150')
    await tick()
    await submit()

    await waitFor(() =>
      expect(startAuction).toHaveBeenCalledExactlyOnceWith({
        title: null,
        description: null,
        currency: 'GBP',
        startingPrice: 120,
        minIncrement: null,
        reservePrice: 150,
        durationDays: 7,
        items: [{ bottleId: first.id, quantity: 1 }],
        acceptLegalNotice: true,
      }),
    )
    await waitFor(() => expect(location()).toBe(`/auction/${started.id}`))
  })

  /** The API names an untitled auction of a catalog bottle with its brand, once, so the field shows that name (#259). */
  it.each([
    ['16 Year Old', 'Lagavulin', 'Lagavulin · 16 Year Old'],
    ['Roku Gin', 'Roku', 'Roku Gin'],
    ['Springbank 15', null, 'Springbank 15'],
  ])('shows the title an untitled auction of %s (%s) gets', (name, productBrand, title) => {
    openForm(own({ name, productBrand }))

    expect(screen.getByLabelText(bg.auctions.titleLabel)).toHaveAttribute('placeholder', title)
  })

  /** The rows named "Vida" and "16 Year Old" without saying whose they are (#298). */
  it('names the bottles of the lot, and those to add, with their brand (#298)', async () => {
    const first = own({ name: 'Vida', productBrand: 'Del Maguey' })
    openForm(first, [first, own({ name: '16 Year Old', productBrand: 'Lagavulin' }), own({ name: 'Home blend' })])

    expect(lotRows()[0]).toHaveTextContent('Del Maguey · Vida')
    expect(screen.getByRole('button', { name: i18n.t('auctions.increase', { name: 'Del Maguey · Vida' }) })).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: bg.auctions.addBottle }))
    await userEvent.click(await screen.findByRole('combobox', { name: bg.auctions.pickBottle }))
    expect(screen.getByRole('option', { name: 'Home blend' })).toBeInTheDocument()
    await userEvent.click(screen.getByRole('option', { name: 'Lagavulin · 16 Year Old' }))

    expect(lotRows()[1]).toHaveTextContent('Lagavulin · 16 Year Old')
    expect(
      screen.getByRole('button', { name: i18n.t('auctions.removeBottle', { name: 'Lagavulin · 16 Year Old' }) }),
    ).toBeInTheDocument()
  })

  it('does not start without the legal notice ticked', async () => {
    openForm(own())
    await fill(screen.getByLabelText(bg.auctions.startingPriceLabel), '100')

    await submit()

    expect(screen.getByRole('alert')).toHaveTextContent(bg.auctions.legalRequired)
    expect(startAuction).not.toHaveBeenCalled()
  })

  it('adds the owner\'s free bottles to the lot and removes them again', async () => {
    const first = own({ name: 'Lagavulin 16' })
    const second = own({ name: 'Talisker 10', quantity: 2 })
    const reserved = own({ name: 'All reserved', quantity: 1, reservedQuantity: 1 })
    openForm(first, [first, second, reserved])

    await userEvent.click(screen.getByRole('button', { name: bg.auctions.addBottle }))
    await userEvent.click(await screen.findByRole('combobox', { name: bg.auctions.pickBottle }))
    // Only a bottle with a free bottle, not yet in the lot, can be picked.
    expect(screen.queryByRole('option', { name: 'All reserved' })).not.toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'Lagavulin 16' })).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('option', { name: 'Talisker 10' }))

    expect(lotRows()).toHaveLength(2)
    expect(screen.getByText(i18n.t('auctions.lotTotal', { count: 2, max: 50 }))).toBeInTheDocument()
    expect(screen.getByText(bg.auctions.titleHint)).toBeInTheDocument()

    // Its quantity goes up to its free bottles.
    const more = screen.getByRole('button', { name: i18n.t('auctions.increase', { name: 'Talisker 10' }) })
    await userEvent.click(more)
    expect(more).toBeDisabled()

    await userEvent.click(screen.getByRole('button', { name: i18n.t('auctions.removeBottle', { name: 'Talisker 10' }) }))
    expect(lotRows()).toHaveLength(1)
    // The last bottle of the lot cannot be removed.
    expect(screen.queryByRole('button', { name: i18n.t('auctions.removeBottle', { name: 'Lagavulin 16' }) })).not.toBeInTheDocument()
  })

  it('does not offer a bottle without a photo for the lot (#237)', async () => {
    const first = own({ name: 'Lagavulin 16' })
    openForm(first, [first, own({ name: 'No photo', images: [] }), own({ name: 'Talisker 10' })])

    await userEvent.click(screen.getByRole('button', { name: bg.auctions.addBottle }))
    await userEvent.click(await screen.findByRole('combobox', { name: bg.auctions.pickBottle }))

    expect(screen.getByRole('option', { name: 'Talisker 10' })).toBeInTheDocument()
    expect(screen.queryByRole('option', { name: 'No photo' })).not.toBeInTheDocument()
  })

  it('says so when no other bottle is free', async () => {
    const first = own()
    openForm(first, [first])

    await userEvent.click(screen.getByRole('button', { name: bg.auctions.addBottle }))

    expect(await screen.findByText(bg.auctions.noMoreBottles)).toBeInTheDocument()
  })

  it('requires a title for a lot of two entries', async () => {
    const first = own({ name: 'Lagavulin 16' })
    const second = own({ name: 'Talisker 10' })
    openForm(first, [first, second])
    await addBottle('Talisker 10')
    await fill(screen.getByLabelText(bg.auctions.startingPriceLabel), '100')
    await tick()

    await submit()

    expect(screen.getByRole('alert')).toHaveTextContent(bg.auctions.titleRequired)
    expect(startAuction).not.toHaveBeenCalled()

    vi.mocked(startAuction).mockResolvedValue(auctionDetail())
    await fill(screen.getByLabelText(bg.auctions.titleLabel), 'Two Islays')
    await submit()

    await waitFor(() =>
      expect(vi.mocked(startAuction).mock.lastCall?.[0]).toMatchObject({
        title: 'Two Islays',
        items: [
          { bottleId: first.id, quantity: 1 },
          { bottleId: second.id, quantity: 1 },
        ],
      }),
    )
  })

  it('stops at 50 bottles in a lot', async () => {
    const first = own({ name: 'Big stack', quantity: 60 })
    openForm(first, [first, own({ name: 'Another' })])
    const more = screen.getByRole('button', { name: i18n.t('auctions.increase', { name: 'Big stack' }) })

    // Synchronous clicks: 49 of them through userEvent would take most of the test's time.
    for (let i = 1; i < 50; i++) fireEvent.click(more)

    expect(screen.getByText(i18n.t('auctions.lotTotal', { count: 50, max: 50 }))).toBeInTheDocument()
    expect(more).toBeDisabled()
    expect(screen.getByRole('button', { name: bg.auctions.addBottle })).toBeDisabled()
  })

  it('checks the amounts before sending', async () => {
    openForm(own())
    await fill(screen.getByLabelText(bg.auctions.startingPriceLabel), '100')
    await fill(screen.getByLabelText(new RegExp(bg.auctions.reserveLabel)), '50')
    await tick()

    await submit()

    expect(screen.getByRole('alert')).toHaveTextContent(bg.auctions.reserveBelowStart)
    expect(startAuction).not.toHaveBeenCalled()
  })

  it.each([
    ['NoBottleLeft', bg.auctions.errorNoBottleLeft],
    ['TooManyRunning', bg.auctions.errorTooManyRunning],
    ['PhotoRequired', bg.auctions.errorPhotoRequired],
  ])('says why the API refused with %s', async (reason, text) => {
    vi.mocked(startAuction).mockRejectedValue(apiError(409, { error: 'English text', reason }))
    openForm(own())
    await fill(screen.getByLabelText(bg.auctions.startingPriceLabel), '100')
    await tick()

    await submit()

    expect(await screen.findByRole('alert')).toHaveTextContent(text)
  })
})
