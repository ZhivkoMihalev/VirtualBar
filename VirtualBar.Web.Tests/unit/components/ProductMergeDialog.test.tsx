import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { mergeProduct, searchProducts } from '@/api/productsApi'
import ProductMergeDialog from '@/components/ProductMergeDialog'
import bg from '@/i18n/bg.json'
import type { Product, ProductMergeResult } from '@/types'
import { catalogProduct } from '../fixtures/products'
import { apiError, fill, renderWithProviders } from '../testUtils'

vi.mock('@/api/productsApi')

// The product picker is a Radix popover around a cmdk list. jsdom has neither layout nor pointer capture, so give
// both what they call; the picker itself behaves as in the browser.
beforeEach(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  }
  Element.prototype.scrollIntoView ??= () => {}
  Element.prototype.hasPointerCapture ??= () => false
})

const duplicate = catalogProduct({ name: 'Uigedail' })
const kept = catalogProduct({ name: 'Uigeadail' })

const counts = (overrides: Partial<ProductMergeResult> = {}): ProductMergeResult => ({
  productId: duplicate.id,
  targetProductId: kept.id,
  dryRun: true,
  bottlesMoved: 3,
  barcodesMoved: 1,
  wishesMoved: 2,
  requestsMoved: 1,
  wishesRemoved: 0,
  ...overrides,
})

function renderMerge() {
  const onOpenChange = vi.fn()
  const view = renderWithProviders(
    <ProductMergeDialog productId={duplicate.id} productName={duplicate.name} open onOpenChange={onOpenChange} />,
  )
  return { ...view, onOpenChange }
}

/** Picks `product` as the one that stays, through the catalog search. */
async function pick(product: Product) {
  vi.mocked(searchProducts).mockResolvedValue([product])
  await userEvent.click(screen.getByRole('combobox', { name: bg.products.searchLabel }))
  await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), 'Uig')
  await userEvent.click(await screen.findByRole('option', { name: new RegExp(product.name) }))
}

const confirmButton = () => screen.getByRole('button', { name: bg.product.mergeConfirm })

/** The count the dry run reported next to `label`. */
const countOf = (label: string) => screen.getByText(label).nextElementSibling?.textContent

describe('ProductMergeDialog (#126)', () => {
  it('cannot merge before a product to keep is picked', () => {
    renderMerge()

    expect(confirmButton()).toBeDisabled()
    expect(mergeProduct).not.toHaveBeenCalled()
  })

  it('shows what a dry run would move, without merging', async () => {
    renderMerge()
    vi.mocked(mergeProduct).mockResolvedValue(counts({ wishesRemoved: 1 }))

    await pick(kept)

    expect(await screen.findByText(bg.product.mergeSummary)).toBeInTheDocument()
    expect(mergeProduct).toHaveBeenCalledExactlyOnceWith(duplicate.id, kept.id, true)
    expect(countOf(bg.product.mergeBottles)).toBe('3')
    expect(countOf(bg.product.mergeBarcodes)).toBe('1')
    expect(countOf(bg.product.mergeWishes)).toBe('2')
    expect(countOf(bg.product.mergeRequests)).toBe('1')
    expect(countOf(bg.product.mergeWishesRemoved)).toBe('1')
    expect(confirmButton()).toBeEnabled()
  })

  it('merges on confirm and goes to the product that stays', async () => {
    const { location, onOpenChange } = renderMerge()
    vi.mocked(mergeProduct).mockImplementation(async (_, __, dryRun) => counts({ dryRun }))
    await pick(kept)
    await screen.findByText(bg.product.mergeSummary)

    await userEvent.click(confirmButton())

    await waitFor(() => expect(mergeProduct).toHaveBeenLastCalledWith(duplicate.id, kept.id, false))
    await waitFor(() => expect(location()).toBe(`/product/${kept.id}`))
    expect(onOpenChange).toHaveBeenCalledWith(false)
  })

  it('refuses the product itself as the one to keep, and asks nothing', async () => {
    renderMerge()

    await pick(duplicate)

    expect(await screen.findByText(bg.product.mergeSelf)).toBeInTheDocument()
    expect(mergeProduct).not.toHaveBeenCalled()
    expect(confirmButton()).toBeDisabled()
  })

  it('says the merge failed when the dry run is refused', async () => {
    renderMerge()
    vi.mocked(mergeProduct).mockRejectedValue(apiError(400, { error: 'The product to keep was not found.' }))

    await pick(kept)

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.product.mergeError)
    expect(confirmButton()).toBeDisabled()
  })

  it('says the merge failed when the merge itself is refused, and stays open', async () => {
    const { onOpenChange } = renderMerge()
    vi.mocked(mergeProduct).mockImplementation(async (_, __, dryRun) => {
      if (dryRun) return counts()
      throw apiError(400, { error: 'Failed.' })
    })
    await pick(kept)
    await screen.findByText(bg.product.mergeSummary)

    await userEvent.click(confirmButton())

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.product.mergeError)
    expect(onOpenChange).not.toHaveBeenCalled()
  })

  it('forgets the pick when cancelled', async () => {
    const { onOpenChange } = renderMerge()
    vi.mocked(mergeProduct).mockResolvedValue(counts())
    await pick(kept)
    await screen.findByText(bg.product.mergeSummary)

    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: bg.product.cancel }))

    expect(onOpenChange).toHaveBeenCalledWith(false)
    expect(screen.queryByText(bg.product.mergeTarget)).not.toBeInTheDocument()
  })
})
