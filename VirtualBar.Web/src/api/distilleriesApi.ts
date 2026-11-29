import { client } from './client'
import type { Distillery, DistilleryDetail, DistilleryPhoto, DistilleryProfile } from '../types'

export const getDistilleries = (category?: string) =>
  client.get<Distillery[]>('/distilleries', {
    params: category ? { category } : undefined,
  }).then(r => r.data)

/** The distillery page (#129), with its description in `lang`, falling back to Bulgarian (#142); public. */
export const getDistillery = (id: string, lang: string) =>
  client.get<DistilleryDetail>(`/distilleries/${id}`, { params: { lang } }).then(r => r.data)

/** The profile with every translation, for the admin's form (#142). Admin only. */
export const getDistilleryProfile = (id: string) =>
  client.get<DistilleryProfile>(`/distilleries/${id}/profile`).then(r => r.data)

/** Replaces the founding year, the website and the descriptions (#142). Admin only. */
export const updateDistilleryProfile = (id: string, profile: DistilleryProfile) =>
  client.put<DistilleryProfile>(`/distilleries/${id}/profile`, profile).then(r => r.data)

/** Uploads a JPEG, PNG or WebP (≤ 10 MB), added last in the gallery (#142). Admin only. */
export function uploadDistilleryPhoto(id: string, file: File): Promise<DistilleryPhoto> {
  const formData = new FormData()
  formData.append('file', file)
  return client
    .post<DistilleryPhoto>(`/distilleries/${id}/photos`, formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    })
    .then(r => r.data)
}

/** Deletes a photo and its file (#142). Admin only. */
export const deleteDistilleryPhoto = (id: string, photoId: string) =>
  client.delete(`/distilleries/${id}/photos/${photoId}`).then(() => undefined)

/** Puts every live photo in the given order; the first becomes the header (#142). Admin only. */
export const reorderDistilleryPhotos = (id: string, photoIds: string[]) =>
  client.put<DistilleryPhoto[]>(`/distilleries/${id}/photos/order`, { photoIds }).then(r => r.data)
