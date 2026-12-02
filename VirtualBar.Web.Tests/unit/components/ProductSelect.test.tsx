import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { searchProducts } from '@/api/productsApi'
import ProductSelect from '@/components/ProductSelect'
import bg from '@/i18n/bg.json'
import type { Product } from '@/types'
import { catalogProduct } from '../fixtures/products'
import { fill, renderWithProviders } from '../testUtils'

vi.mock('@/api/productsApi')

// The picker is a Radix popover around a cmdk list. jsdom has neither layout nor pointer capture, so give both what
// they call; the picker itself behaves as in the browser.
beforeEach(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  }
  Element.prototype.scrollIntoView ??= () => {}
  Element.prototype.hasPointerCapture ??= () => false
})

/** Opens the picker, searches for `term` with `results` found, and gives the line under each result's name. */
async function metaLinesFor(term: string, results: Product[]) {
  vi.mocked(searchProducts).mockResolvedValue(results)
  renderWithProviders(<ProductSelect onSelect={vi.fn()} />)

  await userEvent.click(screen.getByRole('combobox', { name: bg.products.searchLabel }))
  await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), term)
  const options = await screen.findAllByRole('option')
  return options.map(option => option.querySelector('.uppercase')?.textContent)
}

describe('ProductSelect', () => {
  it('names under each result its distillery, or else its brand, then its volume and category', async () => {
    const lines = await metaLinesFor('black', [
      catalogProduct({ name: 'Black Label 12 Year Old', brand: 'Johnnie Walker', distilleryName: null, volumeMl: 700 }),
      catalogProduct({
        name: 'Small Batch Gin',
        brand: 'Caorunn',
        distilleryName: 'Balmenach',
        category: 'Gin',
        volumeMl: null,
      }),
    ])

    expect(lines).toEqual(['Johnnie Walker · 700 мл · Whisky', 'Balmenach · Gin'])
  })

  /** A product named after its brand, with no distillery, does not repeat the brand under its name (#189). */
  it('leaves out a brand the product name already starts with (#189)', async () => {
    const lines = await metaLinesFor('aperol', [
      catalogProduct({ name: 'Aperol', brand: 'Aperol', distilleryName: null, category: 'Other', volumeMl: 700 }),
      catalogProduct({ name: 'Jameson 18 Year Old', brand: 'Jameson', distilleryName: 'Jameson Distillery', age: 18 }),
    ])

    expect(lines).toEqual(['700 мл · Other', 'Jameson Distillery · Whisky'])
  })
})
