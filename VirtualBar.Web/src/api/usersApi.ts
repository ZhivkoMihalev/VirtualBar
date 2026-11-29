import { client } from './client'
import type { UpdatedProfile, UserProfile, UserRatings, UserSearchResult } from '../types'

export async function getUserProfile(userId: string): Promise<UserProfile> {
  const { data } = await client.get<UserProfile>(`/users/${userId}`)
  return data
}

export async function searchUsers(q?: string): Promise<UserSearchResult[]> {
  const { data } = await client.get<UserSearchResult[]>('/users', { params: q ? { q } : undefined })
  return data
}

export async function followUser(userId: string): Promise<void> {
  await client.post(`/users/${userId}/follow`)
}

export async function unfollowUser(userId: string): Promise<void> {
  await client.delete(`/users/${userId}/follow`)
}

export const updateProfile = (data: { displayName: string; bio?: string; country?: string; city?: string }): Promise<UpdatedProfile> =>
  client.put('/users/me', data).then(r => r.data)

export const uploadAvatar = (file: File): Promise<UpdatedProfile> => {
  const form = new FormData()
  form.append('file', file)
  return client.post('/users/me/avatar', form, {
    headers: { 'Content-Type': 'multipart/form-data' },
  }).then(r => r.data)
}

/** A collector's shown deal ratings (#128), for logged-in collectors only: the API answers a visitor 401. */
export const getUserRatings = (userId: string, page = 1, pageSize = 10): Promise<UserRatings> =>
  client.get<UserRatings>(`/users/${userId}/ratings`, { params: { page, pageSize } }).then(r => r.data)
