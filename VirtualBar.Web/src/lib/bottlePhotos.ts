import { isAxiosError } from 'axios'
import type { ApiErrorBody, Bottle, BottleImage } from '../types'

/** The types an uploaded image may have, as `ImageUploadTypes` on the server allows them for every upload. */
export const PHOTO_TYPES = ['image/jpeg', 'image/png', 'image/webp']

/** The largest bottle photo the server takes: 10 MB. */
export const MAX_PHOTO_BYTES = 10 * 1024 * 1024

/** The bottle's photos as every page shows them: the cover first, then in gallery order (#237). */
export function orderedPhotos(images: BottleImage[]): BottleImage[] {
  return [...images].sort((a, b) => Number(b.isPrimary) - Number(a.isPrimary) || a.sortOrder - b.sortOrder)
}

/** Whether every file is a photo the server takes: JPEG, PNG or WebP of at most 10 MB. */
export function arePhotos(files: File[]): boolean {
  return files.every(file => PHOTO_TYPES.includes(file.type) && file.size <= MAX_PHOTO_BYTES)
}

/** Whether the bottle is being sold: listed, or in a running auction's lot. Such a bottle keeps its last photo (#237). */
export function isOnSale(bottle: Bottle): boolean {
  return bottle.isForSale || bottle.auctionId != null
}

/** Whether the API refused because a sale needs a photo of the bottle (`409` `PhotoRequired`, #237). */
export function isPhotoRequired(error: unknown): boolean {
  return isAxiosError<ApiErrorBody>(error) && error.response?.data?.reason === 'PhotoRequired'
}
