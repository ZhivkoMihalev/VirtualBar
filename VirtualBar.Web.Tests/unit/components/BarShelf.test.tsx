import { fireEvent, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { VirtualBarScene } from '@/components/BarShelf'
import { bottle } from '../fixtures/bottles'
import bg from '@/i18n/bg.json'
import { renderWithProviders } from '../testUtils'

/** A bar of `count` bottles named "Bottle 1" to "Bottle <count>", in that order. */
const barOf = (count: number) => Array.from({ length: count }, (_, i) => bottle({ name: `Bottle ${i + 1}` }))

/** The names on each shelf, top shelf first. */
function shelves(container: HTMLElement) {
  return Array.from(container.querySelectorAll<HTMLElement>('.vb-shelf-row')).map(row =>
    Array.from(row.children, card => within(card as HTMLElement).getByText(/^Bottle \d+$/).textContent),
  )
}

/** A drag's data, which jsdom does not give a drag event. */
const dragData = () => ({ dataTransfer: { setData: vi.fn(), effectAllowed: '', dropEffect: '' } })

describe('VirtualBarScene — every bottle of the bar (#155)', () => {
  it('shows every bottle of a bar of 20 and opens the 17th', async () => {
    const bottles = barOf(20)
    const onSelect = vi.fn()
    renderWithProviders(<VirtualBarScene bottles={bottles} onSelect={onSelect} />)

    for (const { name } of bottles) expect(screen.getByText(name)).toBeInTheDocument()

    await userEvent.click(screen.getByText('Bottle 17'))
    expect(onSelect).toHaveBeenCalledWith(bottles[16])
  })

  it('puts eight bottles on a shelf, in order, and adds a shelf for the rest', () => {
    const { container } = renderWithProviders(<VirtualBarScene bottles={barOf(20)} onSelect={vi.fn()} />)

    const [top, middle, bottom, ...more] = shelves(container)
    expect(top).toEqual(barOf(8).map(b => b.name))
    expect(middle).toEqual(['Bottle 9', 'Bottle 10', 'Bottle 11', 'Bottle 12', 'Bottle 13', 'Bottle 14', 'Bottle 15', 'Bottle 16'])
    expect(bottom).toEqual(['Bottle 17', 'Bottle 18', 'Bottle 19', 'Bottle 20'])
    expect(more).toEqual([])
  })

  it('keeps two shelves for a bar of a few bottles', () => {
    const { container } = renderWithProviders(<VirtualBarScene bottles={barOf(3)} onSelect={vi.fn()} />)

    expect(shelves(container)).toEqual([['Bottle 1', 'Bottle 2', 'Bottle 3'], []])
  })

  it('lets the owner drag the 20th bottle to the front of the bar', () => {
    const bottles = barOf(20)
    const onReorder = vi.fn()
    renderWithProviders(<VirtualBarScene bottles={bottles} onSelect={vi.fn()} onReorder={onReorder} />)

    fireEvent.dragStart(screen.getByText('Bottle 20'), dragData())
    fireEvent.dragOver(screen.getByText('Bottle 1'), dragData())
    fireEvent.drop(screen.getByText('Bottle 1'), dragData())

    expect(onReorder).toHaveBeenCalledWith([bottles[19].id, ...bottles.slice(0, 19).map(b => b.id)])
  })
})

describe('VirtualBarScene — auctions (#215)', () => {
  it('marks a bottle on a running auction, and only that one', () => {
    renderWithProviders(
      <VirtualBarScene bottles={[bottle({ name: 'On auction', auctionId: 'auction-1' }), bottle({ name: 'At home' })]} onSelect={vi.fn()} />,
    )

    expect(screen.getAllByRole('img', { name: bg.bottle.onAuction })).toHaveLength(1)
  })
})

describe('VirtualBarScene — the brand of a bottle (#298)', () => {
  it("shows on the hover card, but not on the shelf's plate, which is small", () => {
    renderWithProviders(
      <VirtualBarScene bottles={[bottle({ name: 'Vida', productBrand: 'Del Maguey' })]} onSelect={vi.fn()} />,
    )

    const plate = screen.getByText('Vida')
    expect(screen.queryByText('Del Maguey · Vida')).not.toBeInTheDocument()

    fireEvent.mouseEnter(plate.parentElement!)

    expect(screen.getByText('Del Maguey · Vida')).toBeInTheDocument()
    expect(plate).toHaveTextContent(/^Vida$/)
  })
})

describe('VirtualBarScene — the brass plaque (#251)', () => {
  it('carries the caskly.bar emblem next to "EST. MMXXVI", as decoration', () => {
    const { container } = renderWithProviders(<VirtualBarScene bottles={barOf(3)} onSelect={vi.fn()} />)

    const mark = container.querySelector('img[src="/brand/caskly-mark.webp"]')
    expect(mark).toBeInTheDocument()
    expect(mark).toHaveAttribute('alt', '')
    expect(screen.getByText('EST. MMXXVI')).toBeInTheDocument()
  })
})
