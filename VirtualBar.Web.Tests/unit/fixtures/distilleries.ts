import type { DistilleryDetail } from '@/types'

let sequence = 0
const nextId = () => `00000000-0000-4000-b000-${String(++sequence).padStart(12, '0')}`

/** A distillery page with nothing in the catalog and nobody owning, selling or reviewing it unless the test says so. */
export function distilleryDetail(overrides: Partial<DistilleryDetail> = {}): DistilleryDetail {
  return {
    id: nextId(),
    name: 'Ardbeg',
    country: 'Scotland',
    region: 'Islay',
    categories: ['Whisky'],
    productsCount: 0,
    averageScore: null,
    reviewsCount: 0,
    topFlavors: [],
    ownersCount: 0,
    owners: [],
    listingsCount: 0,
    about: null,
    foundedYear: null,
    websiteUrl: null,
    photos: [],
    ...overrides,
  }
}
