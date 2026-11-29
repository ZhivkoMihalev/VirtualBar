import { client } from './client'
import type { Distillery, DistilleryDetail } from '../types'

export const getDistilleries = (category?: string) =>
  client.get<Distillery[]>('/distilleries', {
    params: category ? { category } : undefined,
  }).then(r => r.data)

/** The distillery page (#129); public, so a visitor may call it. */
export const getDistillery = (id: string) =>
  client.get<DistilleryDetail>(`/distilleries/${id}`).then(r => r.data)
