import type { ProductEdit, SpiritCategory, UpdateProductPayload } from '../types'

/**
 * The admin's edit of a catalog product (#126) as the form holds it: text for every field, so an empty box means "none".
 * The bounds are the API's (`ProductEditLimits`); the form checks them first, so the message is in the page's language.
 */
export const PRODUCT_EDIT_LIMITS = {
  minAge: 1,
  maxAge: 100,
  minAbv: 1,
  maxAbv: 96,
  minVolume: 20,
  maxVolume: 6000,
  earliestYear: 1800,
} as const

/** Which year the product has (#59): the vintage, the edition, or none. */
export type YearKind = 'none' | 'vintage' | 'release'

export interface ProductEditValues {
  name: string
  brand: string
  distilleryId: string | null
  category: SpiritCategory
  country: string
  region: string
  age: string
  yearKind: YearKind
  year: string
  abv: string
  volume: string
  barcode: string
  description: string
}

/** A problem as an i18n key of the `product` namespace with its values. */
export interface ProductEditProblem {
  key: string
  values?: Record<string, number>
}

const text = (value: string | number | null) => (value == null ? '' : String(value))

/** The form's starting values, from the product as stored. */
export function valuesOf(product: ProductEdit): ProductEditValues {
  return {
    name: product.name,
    brand: text(product.brand),
    distilleryId: product.distilleryId,
    category: product.category,
    country: text(product.country),
    region: text(product.region),
    age: text(product.age),
    yearKind: product.vintageYear != null ? 'vintage' : product.releaseYear != null ? 'release' : 'none',
    year: text(product.vintageYear ?? product.releaseYear),
    abv: text(product.abvPercent),
    volume: text(product.volumeMl),
    barcode: text(product.barcode),
    description: text(product.description),
  }
}

/** A number typed in the form, a decimal comma included (54,2), or null for an empty box. */
export function numberOf(value: string): number | null {
  const trimmed = value.trim()
  return trimmed ? Number(trimmed.replace(',', '.')) : null
}

const isWhole = (value: number) => Number.isInteger(value)

/** Whether `year` stands in `name` as a whole number, as the API requires of a dated product. */
const yearInName = (name: string, year: number) => new RegExp(`(?<!\\d)${year}(?!\\d)`).test(name)

/** The first problem with the edit as typed, or null when it can be sent. */
export function editProblem(values: ProductEditValues): ProductEditProblem | null {
  const limits = PRODUCT_EDIT_LIMITS
  if (!values.name.trim()) return { key: 'product.editNameRequired' }

  const age = numberOf(values.age)
  if (age != null && (!isWhole(age) || age < limits.minAge || age > limits.maxAge))
    return { key: 'product.editAgeInvalid', values: { min: limits.minAge, max: limits.maxAge } }

  const abv = numberOf(values.abv)
  if (abv != null && (Number.isNaN(abv) || abv < limits.minAbv || abv > limits.maxAbv))
    return { key: 'product.editAbvInvalid', values: { min: limits.minAbv, max: limits.maxAbv } }

  const volume = numberOf(values.volume)
  if (volume != null && (!isWhole(volume) || volume < limits.minVolume || volume > limits.maxVolume))
    return { key: 'product.editVolumeInvalid', values: { min: limits.minVolume, max: limits.maxVolume } }

  if (values.barcode.trim() && !/^\d{8,14}$/.test(values.barcode.trim())) return { key: 'product.editBarcodeInvalid' }

  if (values.yearKind !== 'none') {
    const latest = new Date().getFullYear() + 1
    const year = numberOf(values.year)
    if (year == null || !isWhole(year) || year < limits.earliestYear || year > latest)
      return { key: 'product.editYearInvalid', values: { min: limits.earliestYear, max: latest } }
    if (!yearInName(values.name, year)) return { key: 'product.editYearNotInName' }
  }

  return null
}

const optional = (value: string) => value.trim() || null

/** What the API gets for a form that passed `editProblem`: every field, an empty one as null. */
export function payloadOf(values: ProductEditValues): UpdateProductPayload {
  const year = values.yearKind === 'none' ? null : numberOf(values.year)
  return {
    name: values.name.trim(),
    brand: optional(values.brand),
    distilleryId: values.distilleryId,
    category: values.category,
    country: optional(values.country),
    region: optional(values.region),
    age: numberOf(values.age),
    vintageYear: values.yearKind === 'vintage' ? year : null,
    releaseYear: values.yearKind === 'release' ? year : null,
    abvPercent: numberOf(values.abv),
    volumeMl: numberOf(values.volume),
    barcode: optional(values.barcode),
    description: optional(values.description),
  }
}
