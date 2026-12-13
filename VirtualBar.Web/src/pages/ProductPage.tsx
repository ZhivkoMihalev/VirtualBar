import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isAxiosError } from 'axios'
import { Check, Heart, Lock, Merge, Pencil } from 'lucide-react'
import { getProduct, getProductReviews } from '../api/productsApi'
import { getProductEstimate } from '../api/pricesApi'
import { getBottle } from '../api/bottlesApi'
import { addWishListItem, getWishList } from '../api/wishListApi'
import { useAuth } from '../contexts/useAuth'
import type { ProductDetail, ProductListing } from '../types'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { formatNumber } from '@/lib/localeFormat'
import { brandToShow } from '@/lib/productName'
import NavBar from '../components/NavBar'
import Avatar from '../components/Avatar'
import OwnerChip from '../components/OwnerChip'
import Section from '../components/PageSection'
import RatingSummaryBadge from '../components/ratings/RatingSummaryBadge'
import BottleDetailPanel from '../components/BottleDetailPanel'
import AuctionCardView from '../components/auctions/AuctionCardView'
import ProductEditDialog from '../components/ProductEditDialog'
import ProductMergeDialog from '../components/ProductMergeDialog'
import PriceEstimateView from '../components/PriceEstimateView'
import ReviewsAggregate from '../components/reviews/ReviewsAggregate'
import ReviewCard from '../components/reviews/ReviewCard'
import { BottleSvg } from '../components/BarShelf'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'

const REVIEWS_PAGE_SIZE = 10

const isNotFound = (error: unknown) => isAxiosError(error) && error.response?.status === 404

/** The bottle opened in the panel, plus its owner: the panel invalidates `['bottles', ownerId]`. */
interface OpenBottle {
  bottleId: string
  ownerId: string
}

function Fact({ label, value }: { label: string; value: string | number }) {
  return (
    <div className="flex flex-col gap-0.5">
      <span className="text-xs uppercase tracking-wide text-muted-foreground">{label}</span>
      <span className="text-base text-foreground">{value}</span>
    </div>
  )
}

/**
 * Puts the product on the collector's wish list, so a listing of a bottle linked to it notifies them. Rendered
 * only for a logged-in collector: `/api/wishlist` is [Authorize], and an anonymous call would redirect to /login.
 */
function WantItButton({ productId }: { productId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const wishListQuery = useQuery({ queryKey: ['wishlist', 'mine'], queryFn: getWishList })

  const addMutation = useMutation({
    mutationFn: () => addWishListItem({ productId }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['wishlist'] }),
  })

  // isSuccess covers the refetch after adding: the old list would otherwise offer the button a second time.
  const wanted = addMutation.isSuccess || (wishListQuery.data?.some(w => w.productId === productId) ?? false)

  if (wanted) {
    return (
      <div className="mt-5 flex items-center gap-2 text-sm text-primary">
        <Check className="size-4" />
        {t('product.wanted')}
      </div>
    )
  }

  return (
    <div className="mt-5 space-y-2">
      <Button onClick={() => addMutation.mutate()} disabled={wishListQuery.isPending || addMutation.isPending}>
        <Heart className="size-4" />
        {addMutation.isPending ? t('product.wantItAdding') : t('product.wantIt')}
      </Button>
      <p className="text-xs text-muted-foreground">{t('product.wantItHint')}</p>
      {addMutation.isError && <p className="text-sm text-destructive">{t('product.wantItError')}</p>}
    </div>
  )
}

function ProductHeader({ product }: { product: ProductDetail }) {
  const { t, i18n } = useTranslation()
  const { isAuthenticated } = useAuth()
  const cat = CATEGORY_COLORS[product.category]
  // The brand is worth a mention only when it is not the distillery's name, and the name does not already start with it
  // ("Aperol", "Jameson 18 Year Old", #183).
  const brand = brandToShow(product.name, product.brand !== product.distilleryName ? product.brand : null)
  const origin = [product.region, product.country].filter(Boolean).join(', ')

  return (
    <div className="grid gap-8 md:grid-cols-[280px_1fr]">
      <div
        className="flex h-72 items-center justify-center overflow-hidden rounded-xl border border-border"
        style={{ background: `radial-gradient(ellipse at 50% 45%, ${cat.glow}22, var(--background))` }}
      >
        {product.imageUrl ? (
          <img src={product.imageUrl} alt={product.name} className="size-full object-contain p-4" />
        ) : (
          <div className="w-[80px]">
            <BottleSvg category={product.category} condition="Sealed" />
          </div>
        )}
      </div>

      <div>
        <div className="flex flex-wrap items-center gap-2">
          <Badge
            variant="outline"
            style={{ backgroundColor: `${cat.glass}22`, borderColor: `${cat.glass}66`, color: cat.glass }}
          >
            {cat.label}
          </Badge>
          {product.vintageYear != null && (
            <Badge variant="outline" className="border-primary/40 text-primary">
              {t('product.vintageBadge', { year: product.vintageYear })}
            </Badge>
          )}
          {product.releaseYear != null && (
            <Badge variant="outline" className="border-primary/40 text-primary">
              {t('product.releaseBadge', { year: product.releaseYear })}
            </Badge>
          )}
        </div>
        <h1 className="mt-3 font-heading text-3xl font-bold leading-tight text-primary sm:text-4xl">
          {product.name}
        </h1>
        {(brand || product.distilleryName) && (
          <div className="mt-1.5 text-lg italic text-primary/85">
            {brand}
            {brand && product.distilleryName && ' · '}
            {/* The distillery leads to its own page (#129). */}
            {product.distilleryName && product.distilleryId ? (
              <Link
                to={`/distillery/${product.distilleryId}`}
                className="underline-offset-4 hover:text-primary hover:underline"
              >
                {product.distilleryName}
              </Link>
            ) : (
              product.distilleryName
            )}
          </div>
        )}

        {/* Keyed, so moving to another product's page does not carry over "added" from this one. */}
        {isAuthenticated && <WantItButton key={product.id} productId={product.id} />}

        {(product.age != null || product.abvPercent != null || product.volumeMl != null || origin) && (
          <div className="mt-6 grid grid-cols-[repeat(auto-fit,minmax(110px,1fr))] gap-x-6 gap-y-4 rounded-md border border-primary/10 bg-primary/[0.04] p-5">
            {product.age != null && <Fact label={t('bottle.age')} value={t('products.ageSuffix', { age: product.age })} />}
            {product.abvPercent != null && <Fact label={t('bottle.abv')} value={`${formatNumber(product.abvPercent, i18n.language)}%`} />}
            {product.volumeMl != null && (
              <Fact label={t('bottle.volume')} value={t('products.volumeSuffix', { volume: product.volumeMl })} />
            )}
            {origin && <Fact label={t('bottle.origin')} value={origin} />}
          </div>
        )}

        {product.description && (
          <p className="mt-6 text-base italic leading-relaxed text-foreground/90">{product.description}</p>
        )}
      </div>
    </div>
  )
}

/**
 * The vintages, or the editions, of the product's line (#59), oldest first, with this product in its place among them
 * and the others linked to their own pages. Rendered only when the line has other years.
 */
function LineYears({ product }: { product: ProductDetail }) {
  const { t, i18n } = useTranslation()
  const year = product.vintageYear ?? product.releaseYear
  if (year == null || product.otherYears.length === 0) return null

  const years = [
    ...product.otherYears.map(y => ({ ...y, current: false })),
    { id: product.id, name: product.name, year, averageScore: product.averageScore, listingsCount: product.listingsCount, current: true },
  ].sort((a, b) => a.year - b.year)

  return (
    <Section title={product.vintageYear != null ? t('product.otherVintages') : t('product.otherReleases')}>
      <ul className="flex flex-wrap gap-2.5">
        {years.map(y => {
          const content = (
            <>
              <span className="font-heading text-lg font-semibold tabular-nums leading-none">{y.year}</span>
              <span className="text-xs text-muted-foreground">
                {y.current
                  ? t('product.thisYear')
                  : [
                      y.averageScore != null ? `★ ${formatNumber(y.averageScore, i18n.language)}` : null,
                      y.listingsCount > 0 ? t('catalog.forSale', { count: y.listingsCount }) : null,
                    ]
                      .filter(Boolean)
                      .join(' · ')}
              </span>
            </>
          )
          const box = 'flex min-w-24 flex-col gap-1 rounded-lg border px-3.5 py-2.5'
          return (
            <li key={y.id}>
              {y.current ? (
                <span aria-current="page" className={`${box} border-primary bg-primary/10 text-primary`}>
                  {content}
                </span>
              ) : (
                <Link
                  to={`/product/${y.id}`}
                  aria-label={y.name}
                  className={`${box} border-border text-foreground transition-colors hover:border-primary/60 hover:text-primary`}
                >
                  {content}
                </Link>
              )}
            </li>
          )
        })}
      </ul>
    </Section>
  )
}

function ListingRow({
  listing,
  opening,
  onOpen,
}: {
  listing: ProductListing
  opening: boolean
  onOpen: () => void
}) {
  const { t, i18n } = useTranslation()

  return (
    <li className="flex flex-wrap items-center gap-x-4 gap-y-2 px-4 py-3">
      <Link to={`/bar/${listing.sellerId}`} className="flex min-w-0 items-center gap-2.5 hover:text-primary">
        <Avatar displayName={listing.sellerDisplayName} avatarUrl={listing.sellerAvatarUrl} size={32} />
        <span className="truncate text-sm font-medium">{listing.sellerDisplayName}</span>
      </Link>
      {listing.sellerRating && <RatingSummaryBadge summary={listing.sellerRating} />}

      <div className="flex flex-wrap items-center gap-1.5">
        <Badge variant="outline">{t(`addBottle.condition${listing.condition}`)}</Badge>
        {listing.vintageYear != null && (
          <Badge variant="outline">
            {t('bottle.vintage')} {listing.vintageYear}
          </Badge>
        )}
        {listing.forSaleQuantity > 1 && (
          <Badge variant="outline" className="border-primary/40 text-primary">
            ×{listing.forSaleQuantity}
          </Badge>
        )}
      </div>

      <div className="ml-auto flex items-center gap-3">
        <span className="font-heading text-base font-semibold text-primary">
          {listing.askingPrice != null
            ? `${listing.currency ?? ''} ${formatNumber(listing.askingPrice, i18n.language)}`.trim()
            : t('marketplace.priceOnRequest')}
          {listing.askingPrice != null && listing.forSaleQuantity > 1 && (
            <span className="ml-1 text-xs font-normal text-muted-foreground">{t('bottle.perBottle')}</span>
          )}
        </span>
        <Button size="sm" variant="outline" onClick={onOpen} disabled={opening}>
          {opening ? t('product.opening') : t('product.open')}
        </Button>
      </div>
    </li>
  )
}

/**
 * A visitor sees only how many listings there are: sellers and prices are for logged-in collectors,
 * as on the marketplace (its `LoginGate`), and the API sends a visitor no listings (#102).
 */
function ListingsLoginGate({ count }: { count: number }) {
  const { t } = useTranslation()

  return (
    <Card className="flex-row flex-wrap items-center gap-4 px-5 py-4">
      <Lock className="size-6 shrink-0 text-primary" aria-hidden />
      <div className="min-w-0 flex-1">
        <p className="font-heading text-lg font-semibold text-primary">
          {t('product.listingsCount', { count })}
        </p>
        <p className="text-sm text-muted-foreground">{t('product.listingsLoginText')}</p>
      </div>
      <Button asChild>
        <Link to="/login">{t('product.listingsLogin')}</Link>
      </Button>
    </Card>
  )
}

function ProductReviews({ product }: { product: ProductDetail }) {
  const { t } = useTranslation()
  // The page starts with the newest 5 from the detail; "show more" switches to the paged endpoint from
  // page 1, so its first page replaces those 5 instead of appending duplicates.
  const [paged, setPaged] = useState(false)

  const reviewsQuery = useInfiniteQuery({
    queryKey: ['products', product.id, 'reviews'],
    queryFn: ({ pageParam }) => getProductReviews(product.id, pageParam, REVIEWS_PAGE_SIZE),
    initialPageParam: 1,
    getNextPageParam: (last, all) => (last.hasMore ? all.length + 1 : undefined),
    enabled: paged,
  })

  const reviews = paged && reviewsQuery.data
    ? reviewsQuery.data.pages.flatMap(p => p.items)
    : product.latestReviews

  const canShowMore = paged
    ? reviewsQuery.hasNextPage || reviewsQuery.isFetching
    : product.reviewsCount > product.latestReviews.length

  if (product.reviewsCount === 0) return null

  return (
    <Section title={t('product.reviews')}>
      <div className="flex flex-col gap-3">
        {reviews.map(review => (
          <ReviewCard key={review.id} review={review} />
        ))}
      </div>

      {reviewsQuery.isError && <p className="mt-4 text-sm text-destructive">{t('product.error')}</p>}

      {canShowMore && (
        <div className="mt-5 flex justify-center">
          <Button
            variant="outline"
            disabled={reviewsQuery.isFetching}
            onClick={() => (paged ? reviewsQuery.fetchNextPage() : setPaged(true))}
          >
            {reviewsQuery.isFetching ? t('catalog.loadingMore') : t('product.showMore')}
          </Button>
        </div>
      )}
    </Section>
  )
}

export default function ProductPage() {
  const { id = '' } = useParams()
  const { t } = useTranslation()
  const { user, isAuthenticated } = useAuth()
  const queryClient = useQueryClient()
  const [openBottle, setOpenBottle] = useState<OpenBottle | null>(null)
  // The admin's tools (#126): only an admin gets the buttons, and the API refuses everyone else anyway.
  const isAdmin = user?.isAdmin === true
  const [editing, setEditing] = useState(false)
  const [merging, setMerging] = useState(false)

  const productQuery = useQuery({
    queryKey: ['products', id],
    queryFn: () => getProduct(id),
    // A missing product will not appear on a retry.
    retry: (failureCount, error) => !isNotFound(error) && failureCount < 3,
  })
  const product = productQuery.data

  // /api/prices is [Authorize]: an anonymous call would 401 and redirect to /login.
  const estimateQuery = useQuery({
    queryKey: ['prices', 'product', id],
    queryFn: () => getProductEstimate(id),
    enabled: isAuthenticated && product != null,
  })

  // Keyed under the owner's bottles, so the panel's own invalidations (like, offer, …) refresh it too.
  const bottleQuery = useQuery({
    queryKey: ['bottles', openBottle?.ownerId, openBottle?.bottleId],
    queryFn: () => getBottle(openBottle!.bottleId),
    enabled: openBottle != null,
  })

  const closePanel = () => {
    setOpenBottle(null)
    queryClient.invalidateQueries({ queryKey: ['products', id] })
  }

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-[1100px] px-6 py-10">
        <Link to="/catalog" className="mb-6 inline-block text-sm text-muted-foreground hover:text-primary">
          {t('product.backToCatalog')}
        </Link>

        {productQuery.isPending && (
          <div className="grid gap-8 md:grid-cols-[280px_1fr]">
            <Skeleton className="h-72 rounded-xl" />
            <div className="space-y-4">
              <Skeleton className="h-6 w-24" />
              <Skeleton className="h-10 w-3/4" />
              <Skeleton className="h-24 w-full" />
            </div>
          </div>
        )}

        {productQuery.isError && (
          <div className="mx-auto max-w-md py-16 text-center">
            {isNotFound(productQuery.error) ? (
              <>
                <h1 className="font-heading text-2xl font-semibold text-primary">{t('product.notFound')}</h1>
                <p className="mt-2 text-muted-foreground">{t('product.notFoundHint')}</p>
              </>
            ) : (
              <p className="text-destructive">{t('product.error')}</p>
            )}
            <Button asChild variant="outline" className="mt-6">
              <Link to="/catalog">{t('product.backToCatalog')}</Link>
            </Button>
          </div>
        )}

        {product && (
          <>
            {isAdmin && (
              <div className="mb-4 flex flex-wrap justify-end gap-2">
                <Button variant="outline" size="sm" onClick={() => setEditing(true)}>
                  <Pencil className="size-3.5" />
                  {t('product.edit')}
                </Button>
                <Button variant="outline" size="sm" onClick={() => setMerging(true)}>
                  <Merge className="size-3.5" />
                  {t('product.merge')}
                </Button>
              </div>
            )}

            <ProductHeader product={product} />

            <LineYears product={product} />

            <Section title={t('product.community')}>
              <ReviewsAggregate
                averageScore={product.averageScore}
                reviewsCount={product.reviewsCount}
                topFlavors={product.topFlavors}
                emptyLabel={t('product.noReviews')}
              />
              {isAuthenticated && (
                <PriceEstimateView estimate={estimateQuery.data} isLoading={estimateQuery.isLoading} />
              )}
            </Section>

            <Section title={t('product.forSale')}>
              {product.listingsCount === 0 ? (
                <p className="text-sm text-muted-foreground">{t('product.nobodySelling')}</p>
              ) : !isAuthenticated ? (
                <ListingsLoginGate count={product.listingsCount} />
              ) : (
                <Card className="gap-0 p-0">
                  <ul className="divide-y divide-border">
                    {product.listings.map(listing => (
                      <ListingRow
                        key={listing.bottleId}
                        listing={listing}
                        opening={bottleQuery.isFetching && openBottle?.bottleId === listing.bottleId}
                        onOpen={() => setOpenBottle({ bottleId: listing.bottleId, ownerId: listing.sellerId })}
                      />
                    ))}
                  </ul>
                </Card>
              )}
            </Section>

            {/* Running auctions of the product (#215), public like the auctions themselves; none, no section. */}
            {product.auctions.length > 0 && (
              <Section title={t('product.auctions')}>
                <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
                  {product.auctions.map(auction => (
                    <AuctionCardView key={auction.id} auction={auction} />
                  ))}
                </div>
              </Section>
            )}

            <Section title={t('product.owners')}>
              {product.owners.length === 0 ? (
                <p className="text-sm text-muted-foreground">{t('product.noOwners')}</p>
              ) : (
                <>
                  <div className="grid grid-cols-[repeat(auto-fill,minmax(200px,1fr))] gap-2.5">
                    {product.owners.map(owner => (
                      <OwnerChip key={owner.userId} owner={owner} />
                    ))}
                  </div>
                  {product.ownersCount > product.owners.length && (
                    <p className="mt-3 text-sm text-muted-foreground">
                      {t('product.andMore', { count: product.ownersCount - product.owners.length })}
                    </p>
                  )}
                </>
              )}
            </Section>

            <ProductReviews key={product.id} product={product} />

            {isAdmin && (
              <>
                <ProductEditDialog
                  key={`edit-${product.id}`}
                  productId={product.id}
                  productName={product.name}
                  open={editing}
                  onOpenChange={setEditing}
                  onMerge={() => {
                    setEditing(false)
                    setMerging(true)
                  }}
                />
                <ProductMergeDialog
                  key={`merge-${product.id}`}
                  productId={product.id}
                  productName={product.name}
                  open={merging}
                  onOpenChange={setMerging}
                />
              </>
            )}
          </>
        )}
      </main>

      {openBottle && bottleQuery.data && (
        <BottleDetailPanel
          bottle={bottleQuery.data}
          userId={openBottle.ownerId}
          currentUserId={user?.id ?? ''}
          onClose={closePanel}
        />
      )}
    </div>
  )
}
