import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useInfiniteQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getUserRatings } from '../../api/usersApi'
import type { DealRating } from '../../types'
import Avatar from '../Avatar'
import RatingSummaryBadge from './RatingSummaryBadge'
import { Stars } from './Stars'
import { useUserRatings } from './useUserRatings'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'

/** Ratings per page of the list. */
const PAGE_SIZE = 10

function formatDate(iso: string, language: string): string {
  return new Date(iso).toLocaleDateString(language, { year: 'numeric', month: 'short', day: 'numeric' })
}

/**
 * A collector's deal ratings on their bar (#128): "★ 4,8 (12 оценки)", which opens the list. Render it only for a
 * logged-in collector; a visitor sees nothing of the ratings.
 */
export default function UserRatingsSummary({ userId, displayName }: { userId: string; displayName: string }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const { data } = useUserRatings(userId, true)

  if (!data) return null

  if (data.average == null)
    return <div className="mt-2 text-sm text-muted-foreground italic">{t('ratings.noRatings')}</div>

  return (
    <>
      <button
        type="button"
        onClick={() => setOpen(true)}
        className="mt-2 rounded-sm hover:underline focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
      >
        <RatingSummaryBadge summary={{ average: data.average, count: data.count }} />
      </button>

      <Dialog open={open} onOpenChange={setOpen}>
        <DialogContent className="max-h-[85vh] overflow-y-auto sm:max-w-lg">
          <DialogHeader>
            <DialogTitle>{t('ratings.listTitle')}</DialogTitle>
            <DialogDescription>{t('ratings.listDescription', { name: displayName })}</DialogDescription>
          </DialogHeader>
          <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm text-muted-foreground">
            <RatingSummaryBadge summary={{ average: data.average, count: data.count }} />
            <span>{t('ratings.asSellerCount', { count: data.asSellerCount })}</span>
            <span>{t('ratings.asBuyerCount', { count: data.asBuyerCount })}</span>
          </div>
          {open && <RatingsList userId={userId} onLeave={() => setOpen(false)} />}
        </DialogContent>
      </Dialog>
    </>
  )
}

function RatingsList({ userId, onLeave }: { userId: string; onLeave: () => void }) {
  const { t } = useTranslation()
  const { data, isLoading, isError, hasNextPage, fetchNextPage, isFetchingNextPage } = useInfiniteQuery({
    queryKey: ['ratings', userId, 'list'],
    queryFn: ({ pageParam }) => getUserRatings(userId, pageParam, PAGE_SIZE),
    initialPageParam: 1,
    getNextPageParam: (last, all) => (last.hasMore ? all.length + 1 : undefined),
  })

  if (isLoading) return <p className="text-sm text-muted-foreground">{t('ratings.loading')}</p>
  if (isError || !data) return <p role="alert" className="text-sm text-destructive">{t('ratings.errorLoading')}</p>

  const ratings = data.pages.flatMap(page => page.items)

  return (
    <div className="flex flex-col gap-3">
      <ul aria-label={t('ratings.listTitle')} className="flex flex-col divide-y divide-border">
        {ratings.map(rating => (
          <RatingItem key={rating.id} rating={rating} onLeave={onLeave} />
        ))}
      </ul>
      {hasNextPage && (
        <Button variant="outline" size="sm" onClick={() => fetchNextPage()} disabled={isFetchingNextPage}>
          {isFetchingNextPage ? t('ratings.loading') : t('ratings.showMore')}
        </Button>
      )}
    </div>
  )
}

function RatingItem({ rating, onLeave }: { rating: DealRating; onLeave: () => void }) {
  const { t, i18n } = useTranslation()

  return (
    <li className="flex flex-col gap-1.5 py-3">
      <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
        <Stars stars={rating.stars} />
        <span className="text-xs text-muted-foreground">
          {rating.ratedAs === 'Seller' ? t('ratings.asSeller') : t('ratings.asBuyer')}
          {' · '}
          {rating.dealCompleted ? t('ratings.dealCompleted') : t('ratings.dealCancelled')}
        </span>
      </div>
      {rating.comment && <p className="text-sm leading-relaxed whitespace-pre-line text-foreground/90">{rating.comment}</p>}
      <div className="flex items-center gap-2 text-xs text-muted-foreground">
        {/* Leaving for another bar closes the list, which would otherwise stay open over that bar. */}
        <Link to={`/bar/${rating.raterId}`} onClick={onLeave} className="flex items-center gap-1.5 hover:text-primary">
          <Avatar displayName={rating.raterDisplayName} avatarUrl={rating.raterAvatarUrl ?? undefined} size={20} />
          {rating.raterDisplayName}
        </Link>
        <span>{formatDate(rating.createdAt, i18n.language)}</span>
      </div>
    </li>
  )
}
