import { fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { addBottle, getBottlesByUser, linkBottleImage, lookupBarcode, uploadBottleImage } from '@/api/bottlesApi'
import { getDistilleries } from '@/api/distilleriesApi'
import { getNotifications } from '@/api/notificationsApi'
import { getCollectionValue } from '@/api/pricesApi'
import { searchProducts } from '@/api/productsApi'
import i18n from '@/i18n'
import bg from '@/i18n/bg.json'
import { PHOTO_TYPES } from '@/lib/bottlePhotos'
import DashboardPage from '@/pages/DashboardPage'
import type { BarcodeLookup, BarcodeSuggestion, Product } from '@/types'
import { cameraReads, setCameraSupported } from '../fakeCamera'
import { bottle } from '../fixtures/bottles'
import { catalogProduct } from '../fixtures/products'
import { apiError, fill, NBSP, renderWithProviders, signedInUser, signIn } from '../testUtils'

vi.mock('@/api/bottlesApi')
vi.mock('@/api/distilleriesApi')
vi.mock('@/api/messagesApi')
vi.mock('@/api/notificationsApi')
vi.mock('@/api/pricesApi')
vi.mock('@/api/productsApi')
vi.mock('@zxing/browser', async () => (await import('../fakeCamera')).zxingBrowserMock())
vi.mock('@zxing/library', async () => (await import('../fakeCamera')).zxingLibraryMock())

const BARCODE = '5000267014203'

const DISTILLERY = { id: '00000000-0000-4000-a000-000000000001', name: 'Foursquare', country: 'Barbados', region: null, categories: ['Rum'] }

// The product picker and the sheet are Radix components. jsdom has neither layout nor pointer capture, so give
// both what they call; the components themselves behave as in the browser.
beforeEach(() => {
  globalThis.ResizeObserver ??= class {
    observe() {}
    unobserve() {}
    disconnect() {}
  }
  Element.prototype.scrollIntoView ??= () => {}
  Element.prototype.hasPointerCapture ??= () => false
})

/** Opens the own bar of a logged-in collector with an empty shelf, and the add-bottle form on it. */
async function openAddForm() {
  signIn()
  vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
  vi.mocked(getBottlesByUser).mockResolvedValue([])
  vi.mocked(getCollectionValue).mockResolvedValue({ totalValue: 0, currency: 'EUR', pricedCount: 0, totalCount: 0, items: [] })
  vi.mocked(getDistilleries).mockResolvedValue([DISTILLERY])
  vi.mocked(addBottle).mockImplementation(async payload => bottle({ ...payload, userId: signedInUser.id }))
  renderWithProviders(<DashboardPage />, { route: '/dashboard' })
  await userEvent.click(await screen.findByRole('button', { name: bg.dashboard.addBottle }))
}

/** The lookup's answer when the catalog product itself has the barcode. */
const fromCatalog = (product: Product): BarcodeLookup => ({ source: 'Catalog', product, suggestion: null, collectors: 0 })

/** Puts `barcode` in the field and presses "find": the form looks a barcode up only then, never while it is typed. */
async function findByBarcode(barcode: string) {
  await fill(screen.getByLabelText(bg.addBottle.barcodeLookup), barcode)
  await userEvent.click(screen.getByRole('button', { name: bg.addBottle.barcodeFind }))
}

describe('DashboardPage: add a bottle by barcode', () => {
  /**
   * A barcode hit fills the form from the catalog product, like a catalog pick: the bottle used to be saved linked to
   * a rum while keeping the form's default category, and no distillery or age (#120).
   */
  it('fills the category, distillery and age from the product the barcode belongs to', async () => {
    const rum = catalogProduct({
      name: 'Foursquare 2005 Vintage',
      brand: 'Foursquare',
      distilleryId: DISTILLERY.id,
      distilleryName: DISTILLERY.name,
      category: 'Rum',
      country: 'Barbados',
      region: 'Caribbean',
      age: 12,
      abvPercent: 62,
      volumeMl: 700,
      barcode: BARCODE,
    })
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(rum))
    await openAddForm()

    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    await vi.waitFor(() => expect(addBottle).toHaveBeenCalled())
    expect(addBottle).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Foursquare 2005 Vintage',
        productId: rum.id,
        category: 'Rum',
        distilleryId: DISTILLERY.id,
        age: 12,
        abvPercent: 62,
        volumeMl: 700,
        country: 'Barbados',
        region: 'Caribbean',
        barcode: BARCODE,
      }),
    )
  })

  it('asks to pick the bottle from the catalog when nobody has the barcode yet, and keeps the barcode', async () => {
    vi.mocked(lookupBarcode).mockRejectedValue(apiError(404, { error: 'Product not found.' }))
    await openAddForm()

    await findByBarcode(BARCODE)

    expect(await screen.findByText(bg.addBottle.barcodeNotFound)).toBeInTheDocument()
    await fill(screen.getByLabelText(bg.addBottle.name), 'Unknown Single Cask')
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    await vi.waitFor(() => expect(addBottle).toHaveBeenCalled())
    expect(addBottle).toHaveBeenCalledWith(expect.objectContaining({ productId: null, barcode: BARCODE }))
  })

  it('looks up a barcode read by the camera and saves it with the bottle (#49)', async () => {
    setCameraSupported(true)
    cameraReads(BARCODE)
    const rum = catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum' })
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(rum))
    await openAddForm()

    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.scanBarcode }))

    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    expect(lookupBarcode).toHaveBeenCalledWith(BARCODE)
    expect(screen.getByLabelText(bg.addBottle.barcodeLookup)).toHaveValue(BARCODE)
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    await vi.waitFor(() => expect(addBottle).toHaveBeenCalled())
    expect(addBottle).toHaveBeenCalledWith(expect.objectContaining({ productId: rum.id, barcode: BARCODE }))
  })

  it('drops the link a barcode made when another barcode is not found, so it is not given to that product', async () => {
    vi.mocked(lookupBarcode)
      .mockResolvedValueOnce(fromCatalog(catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum' })))
      .mockRejectedValueOnce(apiError(404, { error: 'Product not found.' }))
    await openAddForm()
    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.products.linkedChip)).toBeInTheDocument()

    await userEvent.clear(screen.getByLabelText(bg.addBottle.barcodeLookup))
    await findByBarcode('5000267014210')

    expect(await screen.findByText(bg.addBottle.barcodeNotFound)).toBeInTheDocument()
    expect(screen.queryByText(bg.products.linkedChip)).not.toBeInTheDocument()
  })

  it('drops the link a barcode made when the barcode is changed', async () => {
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum' })))
    await openAddForm()
    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.products.linkedChip)).toBeInTheDocument()

    await userEvent.type(screen.getByLabelText(bg.addBottle.barcodeLookup), '9')

    expect(screen.queryByText(bg.products.linkedChip)).not.toBeInTheDocument()
    expect(screen.queryByText(bg.addBottle.barcodeSuccess)).not.toBeInTheDocument()
  })

  it.each([
    [400, bg.addBottle.barcodeInvalid],
    [500, bg.addBottle.barcodeError],
  ])('tells a refused lookup (%i) apart from a barcode nobody has', async (status, message) => {
    vi.mocked(lookupBarcode).mockRejectedValue(apiError(status, { error: 'refused' }))
    await openAddForm()

    await findByBarcode('1234567')

    expect(await screen.findByText(message)).toBeInTheDocument()
    expect(screen.queryByText(bg.addBottle.barcodeNotFound)).not.toBeInTheDocument()
  })

  it.each([1, 3])('says how many collectors gave the barcode to the product (%i)', async collectors => {
    const rum = catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum' })
    vi.mocked(lookupBarcode).mockResolvedValue({ source: 'Collectors', product: rum, suggestion: null, collectors })
    await openAddForm()

    await findByBarcode(BARCODE)

    expect(await screen.findByText(i18n.t('addBottle.barcodeFromCollectors', { count: collectors }))).toBeInTheDocument()
    expect(screen.getByText(bg.products.linkedChip)).toBeInTheDocument()
  })

  it('fills the form from other collectors\' bottles of a barcode the catalog lacks, without linking anything', async () => {
    const suggestion: BarcodeSuggestion = {
      name: 'Foursquare Exceptional Cask',
      category: 'Rum',
      distilleryId: DISTILLERY.id,
      distilleryName: DISTILLERY.name,
      age: 12,
      vintageYear: 2008,
      abvPercent: 62,
      volumeMl: 700,
      country: 'Barbados',
      region: 'Caribbean',
    }
    vi.mocked(lookupBarcode).mockResolvedValue({ source: 'Bottles', product: null, suggestion, collectors: 2 })
    await openAddForm()

    await findByBarcode(BARCODE)

    expect(await screen.findByText(i18n.t('addBottle.barcodeSuggested', { count: 2 }))).toBeInTheDocument()
    expect(screen.queryByText(bg.products.linkedChip)).not.toBeInTheDocument()
    expect(screen.getByLabelText(bg.addBottle.name)).toHaveValue('Foursquare Exceptional Cask')
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    await vi.waitFor(() => expect(addBottle).toHaveBeenCalled())
    expect(addBottle).toHaveBeenCalledWith(
      expect.objectContaining({
        name: 'Foursquare Exceptional Cask',
        productId: null,
        category: 'Rum',
        distilleryId: DISTILLERY.id,
        age: 12,
        vintageYear: 2008,
        abvPercent: 62,
        volumeMl: 700,
        country: 'Barbados',
        region: 'Caribbean',
        barcode: BARCODE,
      }),
    )
  })

  it('drops the link of an earlier barcode when the next one only has a suggestion', async () => {
    vi.mocked(lookupBarcode)
      .mockResolvedValueOnce(fromCatalog(catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum' })))
      .mockResolvedValueOnce({
        source: 'Bottles',
        product: null,
        suggestion: {
          name: 'Unknown Cask',
          category: 'Rum',
          distilleryId: null,
          distilleryName: null,
          age: null,
          vintageYear: null,
          abvPercent: null,
          volumeMl: null,
          country: null,
          region: null,
        },
        collectors: 1,
      })
    await openAddForm()
    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.products.linkedChip)).toBeInTheDocument()

    await userEvent.clear(screen.getByLabelText(bg.addBottle.barcodeLookup))
    await findByBarcode('5000267014210')

    expect(await screen.findByText(i18n.t('addBottle.barcodeSuggested', { count: 1 }))).toBeInTheDocument()
    expect(screen.queryByText(bg.products.linkedChip)).not.toBeInTheDocument()
    expect(screen.getByLabelText(bg.addBottle.name)).toHaveValue('Unknown Cask')
  })
})

describe('DashboardPage: the vintage of a catalog product', () => {
  const millesime = catalogProduct({ name: 'Millésime 1988', brand: 'Frapin', category: 'Cognac', vintageYear: 1988 })
  // An edition year is not a vintage, so this product has none.
  const edition = catalogProduct({ name: '12 Year Old Special Release 2021', brand: 'Lagavulin' })

  const vintageField = () => screen.getByLabelText(bg.addBottle.vintage)

  async function pick(product: Product) {
    vi.mocked(searchProducts).mockResolvedValue([product])
    await userEvent.click(screen.getByRole('combobox', { name: bg.products.searchLabel }))
    await fill(await screen.findByPlaceholderText(bg.products.searchPlaceholder), product.name)
    await userEvent.click(await screen.findByRole('option', { name: new RegExp(product.name) }))
  }

  /**
   * The vintage the first product filled stayed when another one was picked instead, so a Lagavulin was saved with the
   * vintage of a cognac (#59).
   */
  it('clears the vintage an earlier pick filled when the next product has none', async () => {
    await openAddForm()
    await pick(millesime)
    expect(vintageField()).toHaveValue('1988')

    await pick(edition)

    expect(vintageField()).toHaveValue('')
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))
    await vi.waitFor(() => expect(addBottle).toHaveBeenCalled())
    expect(addBottle).toHaveBeenCalledWith(expect.objectContaining({ productId: edition.id, vintageYear: undefined }))
  })

  it('clears it for a barcode hit too, also after the first link was removed (#59)', async () => {
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(edition))
    await openAddForm()
    await pick(millesime)
    await userEvent.click(screen.getByRole('button', { name: bg.products.unlink }))
    expect(vintageField()).toHaveValue('1988')

    await findByBarcode(BARCODE)

    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    expect(vintageField()).toHaveValue('')
  })

  it("clears the one a barcode's suggestion filled (#59)", async () => {
    const suggestion: BarcodeSuggestion = {
      name: 'Unknown Cask',
      category: 'Rum',
      distilleryId: null,
      distilleryName: null,
      age: null,
      vintageYear: 2008,
      abvPercent: null,
      volumeMl: null,
      country: null,
      region: null,
    }
    vi.mocked(lookupBarcode).mockResolvedValue({ source: 'Bottles', product: null, suggestion, collectors: 1 })
    await openAddForm()
    await findByBarcode(BARCODE)
    await vi.waitFor(() => expect(vintageField()).toHaveValue('2008'))

    await pick(edition)

    expect(vintageField()).toHaveValue('')
  })

  it('keeps a vintage the collector typed', async () => {
    await openAddForm()
    await fill(vintageField(), '2005')

    await pick(edition)

    expect(vintageField()).toHaveValue('2005')
  })

  it('keeps a vintage the collector typed over the one a pick filled', async () => {
    await openAddForm()
    await pick(millesime)
    await userEvent.clear(vintageField())
    await fill(vintageField(), '1983')

    await pick(edition)

    expect(vintageField()).toHaveValue('1983')
  })

  it('keeps a vintage the collector typed before picking the product of that very year', async () => {
    await openAddForm()
    await fill(vintageField(), '1988')
    await pick(millesime)

    await pick(edition)

    expect(vintageField()).toHaveValue('1988')
  })
})

describe('DashboardPage: the image of a catalog product', () => {
  /**
   * Linking used to send the product's image address, and the API stored whatever address it got, so anyone could
   * make a bottle's viewers load any address (#131). The form now names the product and the server takes its image.
   */
  it('links the picked product\'s image by naming the product, never by sending an address', async () => {
    const rum = catalogProduct({
      name: 'Foursquare 2005 Vintage',
      category: 'Rum',
      barcode: BARCODE,
      imageUrl: 'https://images.example.test/foursquare-2005.png',
    })
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(rum))
    await openAddForm()

    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    await vi.waitFor(() => expect(linkBottleImage).toHaveBeenCalled())
    const saved = await vi.mocked(addBottle).mock.results[0].value
    expect(linkBottleImage).toHaveBeenCalledWith(saved.id, rum.id)
  })

  it('links no image when the picked product has none', async () => {
    const rum = catalogProduct({ name: 'Foursquare 2005 Vintage', category: 'Rum', barcode: BARCODE })
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(rum))
    await openAddForm()

    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

    // Saving closes the form once the whole mutation is done, link included.
    await vi.waitFor(() =>
      expect(screen.queryByRole('button', { name: bg.addBottle.submit })).not.toBeInTheDocument(),
    )
    expect(addBottle).toHaveBeenCalled()
    expect(linkBottleImage).not.toHaveBeenCalled()
  })
})

/**
 * Adding a bottle with a photo is two requests. When the second one failed, the form asked to try again although the
 * bottle was already in the bar, and a second press added it twice (#299).
 */
describe('DashboardPage: the photo of a new bottle (#299)', () => {
  const PHOTO = new File(['1'], 'label.png', { type: 'image/png' })

  // jsdom cannot make an address for a file, which the preview shows.
  beforeEach(() => {
    URL.createObjectURL = () => 'blob:preview'
  })

  const photoInput = () => document.querySelector<HTMLInputElement>('#bottle-image-input')!

  const submit = () => userEvent.click(screen.getByRole('button', { name: bg.addBottle.submit }))

  /** Resolves once the form has closed, which it does only for a bottle that was added. */
  const formCloses = () =>
    vi.waitFor(() => expect(screen.queryByRole('button', { name: bg.addBottle.submit })).not.toBeInTheDocument())

  it('uploads the chosen photo to the bottle it added', async () => {
    vi.mocked(uploadBottleImage).mockResolvedValue()
    await openAddForm()

    await userEvent.upload(photoInput(), PHOTO)
    expect(screen.getByAltText('preview')).toHaveAttribute('src', 'blob:preview')
    await fill(screen.getByLabelText(bg.addBottle.name), 'Lagavulin 16')
    await submit()

    await formCloses()
    const saved = await vi.mocked(addBottle).mock.results[0].value
    expect(uploadBottleImage).toHaveBeenCalledExactlyOnceWith(saved.id, PHOTO)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('closes the form when the photo fails after the bottle was added, and says the photo is missing', async () => {
    vi.mocked(uploadBottleImage).mockRejectedValue(apiError(400, { error: 'English text' }))
    await openAddForm()

    await userEvent.upload(photoInput(), PHOTO)
    await fill(screen.getByLabelText(bg.addBottle.name), 'Lagavulin 16')
    await submit()

    await formCloses()
    expect(screen.getByRole('alert')).toHaveTextContent(bg.addBottle.photoFailed)
    expect(addBottle).toHaveBeenCalledTimes(1)
    // The shelf is read again, so the bottle shows.
    expect(vi.mocked(getBottlesByUser).mock.calls.length).toBeGreaterThan(1)

    await userEvent.click(screen.getByRole('button', { name: bg.dashboard.addBottle }))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it("closes the form when the catalog's image fails after the bottle was added", async () => {
    const rum = catalogProduct({ category: 'Rum', barcode: BARCODE, imageUrl: 'https://images.example.test/rum.png' })
    vi.mocked(lookupBarcode).mockResolvedValue(fromCatalog(rum))
    vi.mocked(linkBottleImage).mockRejectedValue(apiError(500))
    await openAddForm()

    await findByBarcode(BARCODE)
    expect(await screen.findByText(bg.addBottle.barcodeSuccess)).toBeInTheDocument()
    await submit()

    await formCloses()
    expect(screen.getByRole('alert')).toHaveTextContent(bg.addBottle.photoFailed)
    expect(addBottle).toHaveBeenCalledTimes(1)
  })

  it('keeps the form and what was typed when the bottle itself was not added', async () => {
    await openAddForm()
    vi.mocked(addBottle).mockRejectedValue(apiError(500))

    await userEvent.upload(photoInput(), PHOTO)
    await fill(screen.getByLabelText(bg.addBottle.name), 'Lagavulin 16')
    await submit()

    expect(await screen.findByText(bg.addBottle.error)).toBeInTheDocument()
    expect(screen.getByLabelText(bg.addBottle.name)).toHaveValue('Lagavulin 16')
    expect(uploadBottleImage).not.toHaveBeenCalled()
  })

  it.each([
    ['a GIF', new File(['1'], 'label.gif', { type: 'image/gif' })],
    ['an SVG', new File(['<svg/>'], 'label.svg', { type: 'image/svg+xml' })],
    ['a photo over 10 MB', new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'huge.png', { type: 'image/png' })],
  ])('refuses %s, chosen or dropped, before anything is sent', async (_, file) => {
    await openAddForm()

    // The browser's "all files" filter lets any file through `accept`, and so does this.
    await userEvent.setup({ applyAccept: false }).upload(photoInput(), file)
    expect(screen.getByRole('alert')).toHaveTextContent(bg.bottle.photoInvalid)
    expect(screen.queryByAltText('preview')).not.toBeInTheDocument()

    // A photo the API takes clears the message, and a refused one dropped after it brings the message back.
    const dropZone = screen.getByText(bg.addBottle.clickOrDrag)
    fireEvent.drop(dropZone, { dataTransfer: { files: [PHOTO] } })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    fireEvent.drop(screen.getByAltText('preview'), { dataTransfer: { files: [file] } })
    expect(screen.getByRole('alert')).toHaveTextContent(bg.bottle.photoInvalid)

    // The good photo chosen before it stays, and it is the one that is sent.
    await fill(screen.getByLabelText(bg.addBottle.name), 'Lagavulin 16')
    await submit()
    await formCloses()
    expect(vi.mocked(uploadBottleImage).mock.calls.map(call => call[1])).toEqual([PHOTO])
  })

  it('offers only the types the API takes', async () => {
    await openAddForm()

    expect(photoInput()).toHaveAttribute('accept', PHOTO_TYPES.join(','))
  })
})

describe('DashboardPage: the collection value', () => {
  /** "EUR" and the amount were joined by a plain space, so a narrow screen could break the value between them (#241). */
  it('keeps the currency and the amount of the collection value on one line (#241)', async () => {
    signIn()
    vi.mocked(getNotifications).mockResolvedValue({ notifications: [], unreadCount: 0 })
    vi.mocked(getBottlesByUser).mockResolvedValue([bottle({ userId: signedInUser.id })])
    vi.mocked(getCollectionValue).mockResolvedValue({ totalValue: 12345.5, currency: 'EUR', pricedCount: 1, totalCount: 1, items: [] })
    renderWithProviders(<DashboardPage />, { route: '/dashboard' })

    // Testing Library reads every no-break space as a plain one, so the text is checked on `textContent`.
    expect((await screen.findByText('EUR 12 345,5')).textContent).toBe(`EUR${NBSP}12${NBSP}345,5`)
  })
})
