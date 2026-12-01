import type { NewsPost } from '@/types'

/** A short news post by Barman, written on 15 December 2026 at midday UTC, unless the test says otherwise. */
export function newsPost(overrides: Partial<NewsPost> = {}): NewsPost {
  return {
    id: 'post-1',
    title: 'Distillery news',
    content: 'A short post.',
    authorId: 'admin',
    authorDisplayName: 'Barman',
    createdAt: '2026-12-15T12:00:00Z',
    updatedAt: '2026-12-15T12:00:00Z',
    translations: [],
    distilleries: [],
    ...overrides,
  }
}
