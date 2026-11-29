import { client } from './client'
import type {
  BottleReview,
  PagedResult,
  Product,
  ProductCard,
  ProductDetail,
  ProductEdit,
  ProductMergeResult,
  ProductSort,
  SpiritCategory,
  UpdateProductPayload,
} from '../types'

export async function searchProducts(
  search: string,
  category?: SpiritCategory,
  limit?: number,
): Promise<Product[]> {
  const params: Record<string, string | number> = { search }
  if (category) params.category = category
  // Explicit null check: 0 is falsy but is still a value the caller meant to send.
  if (limit != null) params.limit = limit
  const { data } = await client.get<Product[]>('/products', { params })
  return data
}

export interface BrowseProductsParams {
  /** Omitted or empty lists the whole catalog; the server rejects 1 character, so never send one. */
  search?: string
  category?: SpiritCategory
  /** Only this distillery's products (the distillery page, #129); an unknown one answers 404. */
  distilleryId?: string
  /** Omitted: the server's default (`Name`, or `Relevance` with a search term). */
  sort?: ProductSort
  page: number
  pageSize?: number
}

export async function browseProducts({
  search,
  category,
  distilleryId,
  sort,
  page,
  pageSize,
}: BrowseProductsParams): Promise<PagedResult<ProductCard>> {
  const params: Record<string, string | number> = { page }
  if (search) params.search = search
  if (category) params.category = category
  if (distilleryId) params.distilleryId = distilleryId
  if (sort) params.sort = sort
  if (pageSize != null) params.pageSize = pageSize
  const { data } = await client.get<PagedResult<ProductCard>>('/products/browse', { params })
  return data
}

export async function getProduct(id: string): Promise<ProductDetail> {
  const { data } = await client.get<ProductDetail>(`/products/${id}`)
  return data
}

export async function getProductReviews(
  id: string,
  page: number,
  pageSize?: number,
): Promise<PagedResult<BottleReview>> {
  const params: Record<string, number> = { page }
  if (pageSize != null) params.pageSize = pageSize
  const { data } = await client.get<PagedResult<BottleReview>>(`/products/${id}/reviews`, { params })
  return data
}

/** The product's own fields as stored, for the admin's edit form (#126). Admin only. */
export const getProductForEdit = (id: string) =>
  client.get<ProductEdit>(`/products/${id}/edit`).then(r => r.data)

/**
 * Replaces the product's fields (#126). Admin only. A 409 with reason `DuplicateProduct` means another product already
 * has these fields: the two are one bottle, to be merged instead.
 */
export const updateProduct = (id: string, payload: UpdateProductPayload) =>
  client.put<ProductEdit>(`/products/${id}`, payload).then(r => r.data)

/** Uploads a JPEG, PNG or WebP (≤ 10 MB) as the product's image, in place of the one it had (#126). Admin only. */
export function uploadProductImage(id: string, file: File): Promise<ProductEdit> {
  const formData = new FormData()
  formData.append('file', file)
  return client
    .post<ProductEdit>(`/products/${id}/image`, formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    })
    .then(r => r.data)
}

/** Takes the image off the product; bottles that linked it keep showing it (#126). Admin only. */
export const removeProductImage = (id: string) =>
  client.delete<ProductEdit>(`/products/${id}/image`).then(r => r.data)

/**
 * Merges the product (a duplicate) into `targetProductId`, the one that stays (#126). A dry run only counts what would
 * move. Admin only.
 */
export const mergeProduct = (id: string, targetProductId: string, dryRun: boolean) =>
  client.post<ProductMergeResult>(`/products/${id}/merge`, { targetProductId, dryRun }).then(r => r.data)
