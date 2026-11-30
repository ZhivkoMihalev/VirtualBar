import { describe, expect, it } from 'vitest'
import { editProblem, numberOf, payloadOf, valuesOf } from '@/lib/productEdit'
import type { ProductEditValues } from '@/lib/productEdit'
import { productEdit } from '../fixtures/products'

/** A valid form: an undated whisky with every number filled. */
const values = (overrides: Partial<ProductEditValues> = {}): ProductEditValues => ({
  name: 'Uigeadail',
  brand: 'Ardbeg',
  distilleryId: null,
  category: 'Whisky',
  country: 'Scotland',
  region: 'Islay',
  age: '',
  yearKind: 'none',
  year: '',
  abv: '54,2',
  volume: '700',
  barcode: '',
  description: '',
  ...overrides,
})

describe('productEdit (#126)', () => {
  describe('valuesOf', () => {
    it('turns the stored product into text, an empty box for every missing value', () => {
      const form = valuesOf(
        productEdit({ name: 'Uigeadail', brand: null, age: 10, abvPercent: 54.2, volumeMl: null, country: null }),
      )

      expect(form).toMatchObject({ name: 'Uigeadail', brand: '', age: '10', abv: '54.2', volume: '', country: '' })
      expect(form).toMatchObject({ yearKind: 'none', year: '' })
    })

    it('reads the kind of year from the field that holds it', () => {
      expect(valuesOf(productEdit({ vintageYear: 1988 }))).toMatchObject({ yearKind: 'vintage', year: '1988' })
      expect(valuesOf(productEdit({ releaseYear: 2021 }))).toMatchObject({ yearKind: 'release', year: '2021' })
    })
  })

  describe('numberOf', () => {
    it('reads a decimal comma as a point, and an empty box as no number', () => {
      expect(numberOf(' 54,2 ')).toBe(54.2)
      expect(numberOf('700')).toBe(700)
      expect(numberOf('   ')).toBeNull()
    })
  })

  describe('editProblem', () => {
    it('finds nothing wrong with a valid form', () => {
      expect(editProblem(values())).toBeNull()
      expect(editProblem(values({ abv: '', volume: '', age: '' }))).toBeNull()
    })

    it.each([
      ['a blank name', { name: '  ' }, 'product.editNameRequired'],
      ['an age that is not whole', { age: '10.5' }, 'product.editAgeInvalid'],
      ['an age of 0', { age: '0' }, 'product.editAgeInvalid'],
      ['an age over 100', { age: '101' }, 'product.editAgeInvalid'],
      ['an ABV that is not a number', { abv: 'strong' }, 'product.editAbvInvalid'],
      ['an ABV under 1', { abv: '0,5' }, 'product.editAbvInvalid'],
      ['an ABV over 96', { abv: '97' }, 'product.editAbvInvalid'],
      ['a volume that is not whole', { volume: '700.5' }, 'product.editVolumeInvalid'],
      ['a volume under 20', { volume: '10' }, 'product.editVolumeInvalid'],
      ['a volume over 6000', { volume: '7000' }, 'product.editVolumeInvalid'],
      ['a barcode with letters', { barcode: '50104941952AB' }, 'product.editBarcodeInvalid'],
      ['a barcode too short', { barcode: '1234567' }, 'product.editBarcodeInvalid'],
      ['a year kind with no year', { yearKind: 'vintage' as const }, 'product.editYearInvalid'],
      ['a year before 1800', { name: 'Old 1799', yearKind: 'vintage' as const, year: '1799' }, 'product.editYearInvalid'],
      ['a year after next year', { name: 'Future 3000', yearKind: 'release' as const, year: '3000' }, 'product.editYearInvalid'],
      ['a year the name does not show', { yearKind: 'vintage' as const, year: '1988' }, 'product.editYearNotInName'],
      ['a year that is only part of a number in the name', { name: 'Cask 19885', yearKind: 'vintage' as const, year: '1988' }, 'product.editYearNotInName'],
    ])('refuses %s', (_, overrides, key) => {
      expect(editProblem(values(overrides))?.key).toBe(key)
    })

    it('gives the bounds with the message', () => {
      expect(editProblem(values({ age: '0' }))).toEqual({ key: 'product.editAgeInvalid', values: { min: 1, max: 100 } })
      expect(editProblem(values({ yearKind: 'vintage', year: 'x' }))?.values).toEqual({
        min: 1800,
        max: new Date().getFullYear() + 1,
      })
    })

    it('accepts a year the name shows', () => {
      expect(editProblem(values({ name: 'Millésime 1988', yearKind: 'vintage', year: '1988' }))).toBeNull()
    })
  })

  describe('payloadOf', () => {
    it('sends every field trimmed, an empty one as null', () => {
      expect(payloadOf(values({ name: '  Uigeadail ', brand: ' ', region: '', barcode: ' 5010494195286 ' }))).toEqual({
        name: 'Uigeadail',
        brand: null,
        distilleryId: null,
        category: 'Whisky',
        country: 'Scotland',
        region: null,
        age: null,
        vintageYear: null,
        releaseYear: null,
        abvPercent: 54.2,
        volumeMl: 700,
        barcode: '5010494195286',
        description: null,
      })
    })

    it('puts the year in the field of its kind, and drops it with no kind', () => {
      const dated = { name: 'Edition 2021', year: '2021' }
      expect(payloadOf(values({ ...dated, yearKind: 'vintage' }))).toMatchObject({ vintageYear: 2021, releaseYear: null })
      expect(payloadOf(values({ ...dated, yearKind: 'release' }))).toMatchObject({ vintageYear: null, releaseYear: 2021 })
      expect(payloadOf(values({ ...dated, yearKind: 'none' }))).toMatchObject({ vintageYear: null, releaseYear: null })
    })
  })
})
