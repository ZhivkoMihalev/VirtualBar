import { Link, useSearchParams } from 'react-router-dom'
import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { getAuctions, getBiddingAuctions, getSellingAuctions } from '../api/auctionsApi'
import type { SpiritCategory } from '../types'
import { useAuth } from '../contexts/useAuth'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import NavBar from '../components/NavBar'
import CategoryPill from '../components/CategoryPill'
import AuctionCardView from '../components/auctions/AuctionCardView'
import { dealStep, formatMoment, parseAuctionCategory, parseAuctionTab } from '@/lib/auctions'
import type { AuctionTab, DealStep } from '@/lib/auctions'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'

const CATEGORIES = Object.keys(CATEGORY_COLORS) as SpiritCategory[]

const GRID = 'grid grid-cols-[repeat(auto-fill,minmax(240px,1fr))] gap-5'

/**
 * `/auctions` (#215): the running auctions for everyone, and for a logged-in collector their own ("Продавам") and the
 * ones they bid on or watch ("Наддавам"). The tab and the category are in the URL (`?tab=selling&category=Rum`), so a
 * notification or a shared link opens the same view; a visitor gets the running auctions whatever the URL says.
 */
export default function AuctionsPage() {
  const { t } = useTranslation()
  const { isAuthenticated } = useAuth()
  const [searchParams, setSearchParams] = useSearchParams()
  const tab: AuctionTab = isAuthenticated ? parseAuctionTab(searchParams.get('tab')) : 'current'
  const category = parseAuctionCategory(searchParams.get('category'), CATEGORIES)

  const update = (key: 'tab' | 'category', value: string | undefined) => {
    setSearchParams(prev => {
      const next = new URLSearchParams(prev)
      if (value) next.set(key, value)
      else next.delete(key)
      return next
    })
  }

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-[1100px] px-6 py-10">
        <div className="mb-7">
          <h1 className="font-heading text-3xl font-bold text-primary sm:text-4xl">{t('auctions.title')}</h1>
          <div className="mt-1.5 text-lg italic text-primary/90">{t('auctions.subtitle')}</div>
        </div>

        <Tabs value={tab} onValueChange={value => update('tab', value === 'current' ? undefined : value)}>
          {isAuthenticated && (
            <TabsList className="mb-6">
              <TabsTrigger value="current">{t('auctions.tabCurrent')}</TabsTrigger>
              <TabsTrigger value="selling">{t('auctions.tabSelling')}</TabsTrigger>
              <TabsTrigger value="bidding">{t('auctions.tabBidding')}</TabsTrigger>
            </TabsList>
          )}

          <TabsContent value="current">
            <div role="group" aria-label={t('auctions.categoryFilter')} className="mb-7 flex flex-wrap gap-2">
              <CategoryPill
                label={t('auctions.allCategories')}
                active={category === undefined}
                onClick={() => update('category', undefined)}
              />
              {CATEGORIES.map(cat => (
                <CategoryPill
                  key={cat}
                  label={CATEGORY_COLORS[cat].label}
                  active={category === cat}
                  color={CATEGORY_COLORS[cat].glass}
                  onClick={() => update('category', category === cat ? undefined : cat)}
                />
              ))}
            </div>
            <CurrentAuctions category={category} />
          </TabsContent>

          {isAuthenticated && (
            <>
              <TabsContent value="selling">
                <MyAuctions kind="selling" />
              </TabsContent>
              <TabsContent value="bidding">
                <MyAuctions kind="bidding" />
              </TabsContent>
            </>
          )}
        </Tabs>
      </main>
    </div>
  )
}

function LoadingGrid() {
  return (
    <div className={GRID}>
      {Array.from({ length: 4 }).map((_, i) => (
        <Skeleton key={i} className="h-80 rounded-xl" />
      ))}
    </div>
  )
}

function ErrorText() {
  const { t } = useTranslation()
  return (
    <div
      role="alert"
      className="mx-auto max-w-md rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-center text-sm text-destructive"
    >
      {t('auctions.errorLoad')}
    </div>
  )
}

/** The running auctions, the soonest to end first, a page at a time with "Покажи още". */
function CurrentAuctions({ category }: { category: SpiritCategory | undefined }) {
  const { t } = useTranslation()
  const { data, isPending, isError, isPlaceholderData, hasNextPage, fetchNextPage, isFetchingNextPage } =
    useInfiniteQuery({
      queryKey: ['auctions', 'list', category ?? 'all'],
      queryFn: ({ pageParam }) => getAuctions({ category, page: pageParam }),
      initialPageParam: 1,
      getNextPageParam: (last, all) => (last.hasMore ? all.length + 1 : undefined),
      placeholderData: keepPreviousData,
    })

  if (isPending) return <LoadingGrid />
  if (isError && !data) return <ErrorText />

  const auctions = data.pages.flatMap(p => p.items)
  if (auctions.length === 0) {
    return <div className="py-16 text-center text-muted-foreground">{t('auctions.emptyCurrent')}</div>
  }

  return (
    <>
      <div aria-busy={isPlaceholderData} className={cn(GRID, 'transition-opacity', isPlaceholderData && 'opacity-60')}>
        {auctions.map(auction => (
          <AuctionCardView key={auction.id} auction={auction} />
        ))}
      </div>
      {hasNextPage && !isPlaceholderData && (
        <div className="mt-8 flex justify-center">
          <Button variant="outline" onClick={() => fetchNextPage()} disabled={isFetchingNextPage}>
            {isFetchingNextPage ? t('auctions.loadingMore') : t('auctions.loadMore')}
          </Button>
        </div>
      )}
    </>
  )
}

/** The caller's own auctions, or the ones they bid on or watch, each card saying what its deal waits for. */
function MyAuctions({ kind }: { kind: 'selling' | 'bidding' }) {
  const { t } = useTranslation()
  const { data, isPending, isError } = useQuery({
    queryKey: ['auctions', kind],
    queryFn: kind === 'selling' ? getSellingAuctions : getBiddingAuctions,
  })

  if (isPending) return <LoadingGrid />
  if (isError) return <ErrorText />

  if (data.length === 0) {
    return (
      <div className="py-16 text-center text-muted-foreground">
        <p>{t(kind === 'selling' ? 'auctions.emptySelling' : 'auctions.emptyBidding')}</p>
        {kind === 'selling' && (
          <Button asChild variant="link" className="mt-2">
            <Link to="/dashboard">{t('auctions.toMyBar')}</Link>
          </Button>
        )}
      </div>
    )
  }

  return (
    <div className={GRID}>
      {data.map(auction => {
        const step = auction.deal ? dealStep(auction.deal, kind === 'selling') : null
        return <AuctionCardView key={auction.id} auction={auction} footer={step && <DealStepText step={step} />} />
      })}
    </div>
  )
}

/** The next step of a card's deal, with its deadline when it has one. */
function DealStepText({ step }: { step: DealStep }) {
  const { t, i18n } = useTranslation()
  return (
    <span className="font-medium text-primary">
      {step.due ? t(step.key, { date: formatMoment(step.due, t, i18n.language) }) : t(step.key)}
    </span>
  )
}
