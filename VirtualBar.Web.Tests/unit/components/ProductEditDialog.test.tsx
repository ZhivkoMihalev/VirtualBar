import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { getDistilleries } from '@/api/distilleriesApi'
import { getProductForEdit, removeProductImage, updateProduct, uploadProductImage } from '@/api/productsApi'
import ProductEditDialog from '@/components/ProductEditDialog'
import bg from '@/i18n/bg.json'
import i18n from '@/i18n'
import type { ProductEdit } from '@/types'
import { productEdit } from '../fixtures/products'
import { apiError, fill, renderWithProviders } from '../testUtils'

vi.mock('@/api/productsApi')
vi.mock('@/api/distilleriesApi')

/** Opens the editor with `stored` as the product's fields, and returns the callbacks it was given. */
async function renderEditor(stored: ProductEdit = productEdit({ name: 'Uigedail', brand: 'Ardbeg', abvPercent: 54.2 })) {
  vi.mocked(getProductForEdit).mockResolvedValue(stored)
  vi.mocked(getDistilleries).mockResolvedValue([])
  const onOpenChange = vi.fn()
  const onMerge = vi.fn()
  renderWithProviders(
    <ProductEditDialog productId={stored.id} productName={stored.name} open onOpenChange={onOpenChange} onMerge={onMerge} />,
  )
  await screen.findByRole('button', { name: bg.product.save })
  return { stored, onOpenChange, onMerge }
}

const nameField = () => screen.getByLabelText(bg.product.fieldName)

async function rename(name: string) {
  await userEvent.clear(nameField())
  await fill(nameField(), name)
}

const save = () => userEvent.click(screen.getByRole('button', { name: bg.product.save }))

describe('ProductEditDialog (#126)', () => {
  // Radix selects and dialogs: jsdom has no pointer capture or layout.
  beforeEach(() => {
    Element.prototype.scrollIntoView ??= () => {}
    Element.prototype.hasPointerCapture ??= () => false
    Element.prototype.releasePointerCapture ??= () => {}
  })

  it('fills the form from the stored product, its year included', async () => {
    await renderEditor(productEdit({ name: 'Millésime 1988', brand: 'Frapin', category: 'Cognac', vintageYear: 1988, abvPercent: 41.5 }))

    expect(nameField()).toHaveValue('Millésime 1988')
    expect(screen.getByLabelText(bg.product.fieldBrand)).toHaveValue('Frapin')
    expect(screen.getByLabelText(bg.product.fieldAbv)).toHaveValue('41.5')
    expect(screen.getByRole('combobox', { name: bg.product.fieldYearKind })).toHaveTextContent(bg.product.year_vintage)
    expect(screen.getByLabelText(bg.product.fieldYear)).toHaveValue('1988')
  })

  it('saves every field and closes', async () => {
    const { stored, onOpenChange } = await renderEditor()
    vi.mocked(updateProduct).mockImplementation(async (id, payload) => ({ ...stored, ...payload, id }))

    await rename('  Uigeadail  ')
    await save()

    await waitFor(() =>
      expect(updateProduct).toHaveBeenCalledExactlyOnceWith(stored.id, {
        name: 'Uigeadail',
        brand: 'Ardbeg',
        distilleryId: null,
        category: 'Whisky',
        country: null,
        region: null,
        age: null,
        vintageYear: null,
        releaseYear: null,
        abvPercent: 54.2,
        volumeMl: null,
        barcode: null,
        description: null,
      }),
    )
    await waitFor(() => expect(onOpenChange).toHaveBeenCalledWith(false))
  })

  it('turns an undated product into an edition when a year kind and the year are given', async () => {
    const { stored } = await renderEditor(productEdit({ name: 'Special Release 2021' }))
    vi.mocked(updateProduct).mockResolvedValue(stored)

    await userEvent.click(screen.getByRole('combobox', { name: bg.product.fieldYearKind }))
    await userEvent.click(await screen.findByRole('option', { name: bg.product.year_release }))
    await fill(screen.getByLabelText(bg.product.fieldYear), '2021')
    await save()

    await waitFor(() =>
      expect(vi.mocked(updateProduct).mock.lastCall?.[1]).toMatchObject({ vintageYear: null, releaseYear: 2021 }),
    )
  })

  it('says what is wrong before sending anything', async () => {
    await renderEditor()

    await userEvent.clear(nameField())
    await save()

    expect(await screen.findByRole('alert')).toHaveTextContent(bg.product.editNameRequired)
    expect(updateProduct).not.toHaveBeenCalled()
  })

  it('names the bounds of a number out of range', async () => {
    await renderEditor()

    await fill(screen.getByLabelText(bg.product.fieldAge), '150')
    await save()

    expect(await screen.findByRole('alert')).toHaveTextContent(i18n.t('product.editAgeInvalid', { min: 1, max: 100 }))
    expect(updateProduct).not.toHaveBeenCalled()
  })

  /** Another product already has the corrected fields: the two are one bottle, so the form offers the merge. */
  it('offers the merge when another product already has these fields', async () => {
    const { onMerge, onOpenChange } = await renderEditor()
    vi.mocked(updateProduct).mockRejectedValue(apiError(409, { error: 'Exists.', reason: 'DuplicateProduct' }))

    await rename('Uigeadail')
    await save()

    expect(await screen.findByText(bg.product.editDuplicate)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.product.mergeInstead }))
    expect(onMerge).toHaveBeenCalledOnce()
    expect(onOpenChange).not.toHaveBeenCalled()
  })

  it('says the save failed on any other error, and offers no merge', async () => {
    await renderEditor()
    vi.mocked(updateProduct).mockRejectedValue(apiError(400, { error: 'Invalid.' }))

    await save()

    expect(await screen.findByText(bg.product.editError)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: bg.product.mergeInstead })).not.toBeInTheDocument()
  })

  it('uploads an image in place of the current one', async () => {
    const { stored } = await renderEditor()
    vi.mocked(uploadProductImage).mockResolvedValue({ ...stored, imageUrl: '/uploads/products/new.png' })
    const file = new File([new Uint8Array([1, 2, 3])], 'label.png', { type: 'image/png' })

    await userEvent.upload(screen.getByTestId('product-image-input'), file)

    expect(uploadProductImage).toHaveBeenCalledExactlyOnceWith(stored.id, file)
    expect(await screen.findByRole('img', { name: stored.name })).toHaveAttribute('src', '/uploads/products/new.png')
  })

  it('takes the image off the product', async () => {
    const { stored } = await renderEditor(productEdit({ imageUrl: '/uploads/products/old.png' }))
    vi.mocked(removeProductImage).mockResolvedValue({ ...stored, imageUrl: null })

    await userEvent.click(screen.getByRole('button', { name: bg.product.removeImage }))

    expect(await screen.findByText(bg.product.noImage)).toBeInTheDocument()
    expect(removeProductImage).toHaveBeenCalledExactlyOnceWith(stored.id)
  })

  it('says the image could not be saved when the upload fails', async () => {
    await renderEditor()
    vi.mocked(uploadProductImage).mockRejectedValue(apiError(400, { error: 'Too big.' }))

    await userEvent.upload(
      screen.getByTestId('product-image-input'),
      new File([new Uint8Array([1])], 'label.png', { type: 'image/png' }),
    )

    expect(await screen.findByText(bg.product.imageError)).toBeInTheDocument()
  })
})
