import { useRef } from 'react'
import { Link, useParams, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isAxiosError } from 'axios'
import { Check, Heart } from 'lucide-react'
import { getDistillery } from '../api/distilleriesApi'
import { browseProducts } from '../api/productsApi'
import { addWishListItem, getWishList } from '../api/wishListApi'
import { useAuth } from '../contexts/useAuth'
import type { DistilleryDetail, ProductSort } from '../types'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import NavBar from '../components/NavBar'
import OwnerChip from '../components/OwnerChip'
import Section from '../components/PageSection'
import ProductCardView from '../components/ProductCardView'
import ReviewsAggregate from '../components/reviews/ReviewsAggregate'
import { cn } from '@/lib/utils'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'

const PAGE_SIZE = 24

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

function DistilleryHeader({ distillery }: { distillery: DistilleryDetail }) {
  const { t } = useTranslation()
  const { isAuthenticated } = useAuth()
  const origin = [distillery.region, distillery.country].filter(Boolean).join(', ')

  return (
    <div>
      <div className="mb-2 text-xs font-medium uppercase tracking-widest text-muted-foreground">
        {t('distillery.eyebrow')}
      </div>
      <h1 className="font-heading text-3xl font-bold leading-tight text-primary sm:text-4xl">{distillery.name}</h1>
      {origin && <div className="mt-1.5 text-lg italic text-primary/85">{origin}</div>}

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
  const { t } = useTranslation()
  const [searchParams, setSearchParams] = useSearchParams()
  const sort = parseSort(searchParams.get('sort'))
  const productsRef = useRef<HTMLDivElement>(null)

  const distilleryQuery = useQuery({
    queryKey: ['distilleries', 'detail', id],
    queryFn: () => getDistillery(id),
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
            <DistilleryHeader distillery={distillery} />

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
