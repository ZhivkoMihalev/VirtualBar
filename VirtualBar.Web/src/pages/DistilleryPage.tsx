import { useRef, useState } from 'react'
import type { KeyboardEvent } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isAxiosError } from 'axios'
import { Check, ChevronDown, ChevronLeft, ChevronRight, ExternalLink, Heart, Pencil } from 'lucide-react'
import { getDistillery } from '../api/distilleriesApi'
import { getDistilleryNews } from '../api/newsApi'
import { browseProducts } from '../api/productsApi'
import { addWishListItem, getWishList } from '../api/wishListApi'
import { useAuth } from '../contexts/useAuth'
import type { DistilleryDetail, DistilleryPhoto, ProductSort } from '../types'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import NavBar from '../components/NavBar'
import NewsPostCard from '../components/NewsPostCard'
import OwnerChip from '../components/OwnerChip'
import Section from '../components/PageSection'
import ProductCardView from '../components/ProductCardView'
import ReviewsAggregate from '../components/reviews/ReviewsAggregate'
import DistilleryProfileDialog from '../components/DistilleryProfileDialog'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/components/ui/dialog'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'

const PAGE_SIZE = 24

/** How much of the description shows before "Покажи още" (#142). */
const ABOUT_PREVIEW_LENGTH = 600

/** How many news posts a page of the distillery's news shows (#142). */
const NEWS_PAGE_SIZE = 3

/** The orders offered for the distillery's products. There is no search term here, so no "best match". */
const SORTS: ProductSort[] = ['Name', 'TopRated', 'MostReviewed', 'Popular', 'ForSale']

/** The server's order without a term; left out of the URL. */
const DEFAULT_SORT: ProductSort = 'Name'

const isNotFound = (error: unknown) => isAxiosError(error) && error.response?.status === 404

/** The order in the URL, or name order for a missing or unknown one. */
function parseSort(value: string | null): ProductSort {
  return SORTS.find(s => s === value) ?? DEFAULT_SORT
}

function Stat({ label, value }: { label: string; value: number }) {
  return (
    <div className="flex flex-col gap-0.5">
      <span className="text-xs uppercase tracking-wide text-muted-foreground">{label}</span>
      <span className="font-heading text-2xl font-semibold tabular-nums text-foreground">{value}</span>
    </div>
  )
}

/**
 * Puts the distillery on the collector's wish list, so a listing of any bottle of it notifies them. Rendered only for a
 * logged-in collector: `/api/wishlist` is [Authorize], and an anonymous call would redirect to /login.
 */
function WantBottleButton({ distillery }: { distillery: DistilleryDetail }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const wishListQuery = useQuery({ queryKey: ['wishlist', 'mine'], queryFn: getWishList })

  const addMutation = useMutation({
    mutationFn: () => addWishListItem({ distilleryId: distillery.id }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['wishlist'] }),
  })

  // Only a wish for the distillery alone is this one: a product or a category narrows it to fewer listings.
  // isSuccess covers the refetch after adding: the old list would otherwise offer the button a second time.
  const wanted =
    addMutation.isSuccess ||
    (wishListQuery.data?.some(w => w.distilleryId === distillery.id && w.productId == null && w.category == null) ??
      false)

  if (wanted) {
    return (
      <div className="mt-5 flex items-center gap-2 text-sm text-primary">
        <Check className="size-4" />
        {t('distillery.wanted', { name: distillery.name })}
      </div>
    )
  }

  return (
    <div className="mt-5 space-y-2">
      <Button onClick={() => addMutation.mutate()} disabled={wishListQuery.isPending || addMutation.isPending}>
        <Heart className="size-4" />
        {addMutation.isPending ? t('distillery.wantItAdding') : t('distillery.wantIt', { name: distillery.name })}
      </Button>
      <p className="text-xs text-muted-foreground">{t('distillery.wantItHint', { name: distillery.name })}</p>
      {addMutation.isError && <p className="text-sm text-destructive">{t('distillery.wantItError')}</p>}
    </div>
  )
}

function DistilleryHeader({ distillery, onEdit }: { distillery: DistilleryDetail; onEdit?: () => void }) {
  const { t } = useTranslation()
  const { isAuthenticated } = useAuth()
  const origin = [distillery.region, distillery.country].filter(Boolean).join(', ')
  const header = distillery.photos.find(p => p.isPrimary)

  return (
    <div>
      {/* The header photo (#142): the primary one of the gallery, as a wide banner. */}
      {header && (
        <div className="mb-7 h-48 overflow-hidden rounded-xl border border-border sm:h-72">
          <img src={header.url} alt={distillery.name} className="size-full object-cover" />
        </div>
      )}

      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="mb-2 text-xs font-medium uppercase tracking-widest text-muted-foreground">
          {t('distillery.eyebrow')}
        </div>
        {onEdit && (
          <Button variant="outline" size="sm" onClick={onEdit}>
            <Pencil className="size-3.5" />
            {t('distillery.editProfile')}
          </Button>
        )}
      </div>
      <h1 className="font-heading text-3xl font-bold leading-tight text-primary sm:text-4xl">{distillery.name}</h1>
      {(origin || distillery.foundedYear != null || distillery.websiteUrl) && (
        <div className="mt-1.5 flex flex-wrap items-center gap-x-4 gap-y-1 text-lg italic text-primary/85">
          {origin && <span>{origin}</span>}
          {distillery.foundedYear != null && (
            <span>{t('distillery.founded', { year: distillery.foundedYear })}</span>
          )}
          {distillery.websiteUrl && (
            <a
              href={distillery.websiteUrl}
              target="_blank"
              rel="noopener noreferrer"
              className="inline-flex items-center gap-1 text-base not-italic underline-offset-4 hover:underline"
            >
              {t('distillery.website')}
              <ExternalLink className="size-3.5" aria-hidden />
            </a>
          )}
        </div>
      )}

      {distillery.categories.length > 0 && (
        <div className="mt-3 flex flex-wrap items-center gap-2">
          {distillery.categories.map(category => {
            const cat = CATEGORY_COLORS[category]
            return (
              <Badge
                key={category}
                variant="outline"
                style={{ backgroundColor: `${cat.glass}22`, borderColor: `${cat.glass}66`, color: cat.glass }}
              >
                {cat.label}
              </Badge>
            )
          })}
        </div>
      )}

      {/* Keyed, so moving to another distillery's page does not carry over "added" from this one. */}
      {isAuthenticated && <WantBottleButton key={distillery.id} distillery={distillery} />}

      <div className="mt-6 grid grid-cols-[repeat(auto-fit,minmax(140px,1fr))] gap-x-6 gap-y-4 rounded-md border border-primary/10 bg-primary/[0.04] p-5">
        <Stat label={t('distillery.productsStat')} value={distillery.productsCount} />
        <Stat label={t('distillery.ownersStat')} value={distillery.ownersCount} />
        <Stat label={t('distillery.listingsStat')} value={distillery.listingsCount} />
      </div>
    </div>
  )
}

/** The admin-written description (#142), cut after about 600 characters with "show more". */
function About({ about }: { about: string }) {
  const { t } = useTranslation()
  const [expanded, setExpanded] = useState(false)

  const isLong = about.length > ABOUT_PREVIEW_LENGTH
  const lastSpace = about.lastIndexOf(' ', ABOUT_PREVIEW_LENGTH)
  const shown =
    isLong && !expanded ? about.slice(0, lastSpace > 0 ? lastSpace : ABOUT_PREVIEW_LENGTH) + '…' : about

  return (
    <Section title={t('distillery.about')}>
      <p className="whitespace-pre-wrap text-base leading-relaxed text-foreground/90">{shown}</p>
      {isLong && (
        <Button variant="link" size="sm" className="mt-1 h-auto gap-1.5 px-0" onClick={() => setExpanded(e => !e)}>
          {expanded ? t('distillery.readLess') : t('distillery.readMore')}
          <ChevronDown className={cn('size-3.5 transition-transform', expanded && 'rotate-180')} />
        </Button>
      )}
    </Section>
  )
}

/** The photos after the header (#142): thumbnails that open full size, with previous/next and the arrow keys. */
function Photos({ name, photos }: { name: string; photos: DistilleryPhoto[] }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState<number | null>(null)

  const step = (delta: number) => setOpen(current => (current === null ? null : (current + delta + photos.length) % photos.length))

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'ArrowLeft') step(-1)
    if (event.key === 'ArrowRight') step(1)
  }

  const alt = (index: number) => t('distillery.photoAlt', { name, number: index + 1 })

  return (
    <Section title={t('distillery.photos')}>
      <ul className="grid grid-cols-[repeat(auto-fill,minmax(160px,1fr))] gap-3">
        {photos.map((photo, index) => (
          <li key={photo.id}>
            <button
              type="button"
              onClick={() => setOpen(index)}
              className="block h-32 w-full overflow-hidden rounded-md border border-border transition-colors hover:border-primary/60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              <img src={photo.url} alt={alt(index)} loading="lazy" className="size-full object-cover" />
            </button>
          </li>
        ))}
      </ul>

      <Dialog open={open !== null} onOpenChange={o => !o && setOpen(null)}>
        <DialogContent className="sm:max-w-4xl" onKeyDown={onKeyDown}>
          {open !== null && (
            <>
              <DialogTitle className="sr-only">{alt(open)}</DialogTitle>
              <DialogDescription className="sr-only">
                {t('distillery.photoCounter', { number: open + 1, count: photos.length })}
              </DialogDescription>
              <img src={photos[open].url} alt={alt(open)} className="max-h-[75vh] w-full rounded-md object-contain" />
              {photos.length > 1 && (
                <div className="flex items-center justify-between">
                  <Button variant="outline" size="sm" onClick={() => step(-1)}>
                    <ChevronLeft className="size-4" />
                    {t('distillery.previousPhoto')}
                  </Button>
                  <span className="text-sm text-muted-foreground">
                    {t('distillery.photoCounter', { number: open + 1, count: photos.length })}
                  </span>
                  <Button variant="outline" size="sm" onClick={() => step(1)}>
                    {t('distillery.nextPhoto')}
                    <ChevronRight className="size-4" />
                  </Button>
                </div>
              )}
            </>
          )}
        </DialogContent>
      </Dialog>
    </Section>
  )
}

/**
 * The news posts that name the distillery (#142), newest first, three at a time with "show more". Each request asks for
 * one more than a page, so a fourth post means there is more. Rendered only once the distillery has some.
 */
function News({ distilleryId, lang }: { distilleryId: string; lang: string }) {
  const { t } = useTranslation()

  const { data, hasNextPage, fetchNextPage, isFetchingNextPage, isFetchNextPageError } = useInfiniteQuery({
    queryKey: ['news', 'distillery', distilleryId, lang],
    queryFn: ({ pageParam }) => getDistilleryNews(distilleryId, lang, pageParam * NEWS_PAGE_SIZE, NEWS_PAGE_SIZE + 1),
    initialPageParam: 0,
    getNextPageParam: (last, all) => (last.length > NEWS_PAGE_SIZE ? all.length : undefined),
  })

  const posts = data?.pages.flatMap(page => page.slice(0, NEWS_PAGE_SIZE)) ?? []
  if (posts.length === 0) return null

  return (
    <Section title={t('distillery.news')}>
      <div className="flex flex-col gap-5">
        {posts.map(post => (
          <NewsPostCard key={post.id} post={post} />
        ))}
      </div>
      {isFetchNextPageError && <p className="mt-4 text-sm text-destructive">{t('distillery.newsError')}</p>}
      {hasNextPage && (
        <div className="mt-5 flex justify-center">
          <Button variant="outline" onClick={() => fetchNextPage()} disabled={isFetchingNextPage}>
            {isFetchingNextPage ? t('catalog.loadingMore') : t('catalog.loadMore')}
          </Button>
        </div>
      )}
    </Section>
  )
}

/** The distillery's catalog products, as on `/catalog`: sortable, paged with "show more". */
function DistilleryProducts({ distilleryId, sort }: { distilleryId: string; sort: ProductSort }) {
  const { t } = useTranslation()
  const [, setSearchParams] = useSearchParams()

  const setSort = (value: string) =>
    setSearchParams(
      prev => {
        const next = new URLSearchParams(prev)
        if (value === DEFAULT_SORT) next.delete('sort')
        else next.set('sort', value)
        return next
      },
      { replace: false },
    )

  const {
    data,
    isPending,
    isError,
    isPlaceholderData,
    hasNextPage,
    fetchNextPage,
    isFetchingNextPage,
    isFetchNextPageError,
  } = useInfiniteQuery({
    // A new sort is a new query, so the list starts again from page 1.
    queryKey: ['products', 'browse', 'distillery', distilleryId, sort],
    queryFn: ({ pageParam }) => browseProducts({ distilleryId, sort, page: pageParam, pageSize: PAGE_SIZE }),
    initialPageParam: 1,
    getNextPageParam: (last, all) => (last.hasMore ? all.length + 1 : undefined),
    // Keeps the current cards on screen while another order loads, instead of flashing skeletons.
    placeholderData: keepPreviousData,
  })

  const products = data?.pages.flatMap(p => p.items) ?? []

  return (
    <>
      <Select value={sort} onValueChange={setSort}>
        <SelectTrigger aria-label={t('catalog.sortLabel')} className="mb-5 h-10 w-auto min-w-52">
          <SelectValue />
        </SelectTrigger>
        <SelectContent>
          {SORTS.map(s => (
            <SelectItem key={s} value={s}>
              {t(`catalog.sort${s}`)}
            </SelectItem>
          ))}
        </SelectContent>
      </Select>

      {isPending && (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(240px,1fr))] gap-5">
          {Array.from({ length: 4 }).map((_, i) => (
            <Skeleton key={i} className="h-80 rounded-xl" />
          ))}
        </div>
      )}

      {isError && !data && <p className="text-sm text-destructive">{t('catalog.error')}</p>}

      {products.length > 0 && (
        <>
          <div
            aria-busy={isPlaceholderData}
            className={cn(
              'grid grid-cols-[repeat(auto-fill,minmax(240px,1fr))] gap-5 transition-opacity',
              isPlaceholderData && 'opacity-60',
            )}
          >
            {products.map(product => (
              <ProductCardView key={product.id} product={product} showDistillery={false} />
            ))}
          </div>

          {isFetchNextPageError && <p className="mt-6 text-center text-sm text-destructive">{t('catalog.error')}</p>}

          {hasNextPage && !isPlaceholderData && (
            <div className="mt-8 flex justify-center">
              <Button variant="outline" onClick={() => fetchNextPage()} disabled={isFetchingNextPage}>
                {isFetchingNextPage ? t('catalog.loadingMore') : t('catalog.loadMore')}
              </Button>
            </div>
          )}
        </>
      )}
    </>
  )
}

export default function DistilleryPage() {
  const { id = '' } = useParams()
  const { t, i18n } = useTranslation()
  const { user } = useAuth()
  const lang = i18n.language?.startsWith('bg') ? 'bg' : 'en'
  const [searchParams, setSearchParams] = useSearchParams()
  const sort = parseSort(searchParams.get('sort'))
  const productsRef = useRef<HTMLDivElement>(null)
  const [editing, setEditing] = useState(false)

  const distilleryQuery = useQuery({
    // The description comes in the page's language, so another language is another query (#142).
    queryKey: ['distilleries', 'detail', id, lang],
    queryFn: () => getDistillery(id, lang),
    // A missing distillery will not appear on a retry.
    retry: (failureCount, error) => !isNotFound(error) && failureCount < 3,
  })
  const distillery = distilleryQuery.data

  // The listings themselves are on the products' pages: this puts the products that have some at the top.
  const showListingsFirst = () => {
    setSearchParams(
      prev => {
        const next = new URLSearchParams(prev)
        next.set('sort', 'ForSale')
        return next
      },
      { replace: false },
    )
    // Optional call: jsdom has no scrollIntoView.
    productsRef.current?.scrollIntoView?.({ behavior: 'smooth', block: 'start' })
  }

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-[1100px] px-6 py-10">
        <Link to="/catalog" className="mb-6 inline-block text-sm text-muted-foreground hover:text-primary">
          {t('distillery.backToCatalog')}
        </Link>

        {distilleryQuery.isPending && (
          <div className="space-y-4">
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-10 w-2/3" />
            <Skeleton className="h-24 w-full" />
          </div>
        )}

        {distilleryQuery.isError && (
          <div className="mx-auto max-w-md py-16 text-center">
            {isNotFound(distilleryQuery.error) ? (
              <>
                <h1 className="font-heading text-2xl font-semibold text-primary">{t('distillery.notFound')}</h1>
                <p className="mt-2 text-muted-foreground">{t('distillery.notFoundHint')}</p>
              </>
            ) : (
              <p className="text-destructive">{t('distillery.error')}</p>
            )}
            <Button asChild variant="outline" className="mt-6">
              <Link to="/catalog">{t('distillery.backToCatalog')}</Link>
            </Button>
          </div>
        )}

        {distillery && (
          <>
            <DistilleryHeader
              distillery={distillery}
              onEdit={user?.isAdmin === true ? () => setEditing(true) : undefined}
            />

            {/* The profile (#142): each section shows only when it has something, so a distillery without a profile
                looks as it did before. */}
            {distillery.about && <About key={`${distillery.id}-${lang}`} about={distillery.about} />}

            {distillery.photos.some(p => !p.isPrimary) && (
              <Photos name={distillery.name} photos={distillery.photos.filter(p => !p.isPrimary)} />
            )}

            <News key={distillery.id} distilleryId={distillery.id} lang={lang} />

            {user?.isAdmin === true && (
              <DistilleryProfileDialog distillery={distillery} open={editing} onOpenChange={setEditing} />
            )}

            <Section title={t('distillery.community')}>
              <ReviewsAggregate
                averageScore={distillery.averageScore}
                reviewsCount={distillery.reviewsCount}
                topFlavors={distillery.topFlavors}
                emptyLabel={t('distillery.noReviews')}
              />
            </Section>

            <Section title={t('distillery.forSale')}>
              {distillery.listingsCount === 0 ? (
                <p className="text-sm text-muted-foreground">{t('distillery.nobodySelling')}</p>
              ) : (
                <Card className="flex-row flex-wrap items-center gap-4 px-5 py-4">
                  <div className="min-w-0 flex-1">
                    <p className="font-heading text-lg font-semibold text-primary">
                      {t('distillery.listingsCount', { count: distillery.listingsCount })}
                    </p>
                    <p className="text-sm text-muted-foreground">{t('distillery.listingsHint')}</p>
                  </div>
                  {distillery.productsCount > 0 && sort !== 'ForSale' && (
                    <Button variant="outline" onClick={showListingsFirst}>
                      {t('distillery.sortByListings')}
                    </Button>
                  )}
                </Card>
              )}
            </Section>

            <Section title={t('distillery.owners')}>
              {distillery.owners.length === 0 ? (
                <p className="text-sm text-muted-foreground">{t('distillery.noOwners')}</p>
              ) : (
                <>
                  <div className="grid grid-cols-[repeat(auto-fill,minmax(200px,1fr))] gap-2.5">
                    {distillery.owners.map(owner => (
                      <OwnerChip key={owner.userId} owner={owner} />
                    ))}
                  </div>
                  {distillery.ownersCount > distillery.owners.length && (
                    <p className="mt-3 text-sm text-muted-foreground">
                      {t('distillery.andMore', { count: distillery.ownersCount - distillery.owners.length })}
                    </p>
                  )}
                </>
              )}
            </Section>

            <div ref={productsRef} className="scroll-mt-24">
              <Section title={t('distillery.products')}>
                {distillery.productsCount === 0 ? (
                  <p className="text-sm text-muted-foreground">{t('distillery.noProducts')}</p>
                ) : (
                  // Keyed, so another distillery's page never shows this one's cards while its own load.
                  <DistilleryProducts key={distillery.id} distilleryId={distillery.id} sort={sort} />
                )}
              </Section>
            </div>
          </>
        )}
      </main>
    </div>
  )
}
