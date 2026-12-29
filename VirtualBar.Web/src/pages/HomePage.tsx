import { useMemo, useRef, useState } from 'react'
import type { ChangeEvent } from 'react'
import { Link } from 'react-router-dom'
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useForm, type FieldErrors } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { toast } from 'sonner'
import { Plus, Upload, Loader2, X, Newspaper, Factory } from 'lucide-react'
import { useAuth } from '../contexts/useAuth'
import {
  createNewsPost,
  updateNewsPost,
  deleteNewsPost,
  getNewsPost,
  uploadNewsCover,
} from '../api/newsApi'
import { getFeed } from '../api/feedApi'
import type { CreateNewsPostPayload, DistilleryLink, FeedItem, NewsPost } from '../types'
import { PHOTO_TYPES } from '../lib/bottlePhotos'
import { feedItemKey, uniqueFeedItems } from '../lib/feedItems'
import { formatDate, formatMoney, LONG_DATE, TWO_DECIMALS } from '@/lib/localeFormat'
import { brandToShow, withBrand } from '@/lib/productName'
import { BRAND_FULL } from '@/lib/brand'
import NavBar from '../components/NavBar'
import Avatar from '../components/Avatar'
import DistillerySelect from '../components/DistillerySelect'
import NewsPostCard from '../components/NewsPostCard'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Skeleton } from '@/components/ui/skeleton'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Sheet, SheetClose, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/ui/alert-dialog'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import type { TFn } from '@/lib/validation'

type LangCode = 'bg' | 'en'

/** How many feed items a page of the home feed shows; "Покажи още" appends the next page (#127). */
const FEED_PAGE_SIZE = 20

/** How many distilleries one news post can name; the API refuses more (#142). */
const MAX_POST_DISTILLERIES = 10

/**
 * What the API requires of a post (#157): a Bulgarian title and content, and in English both or neither. A field left
 * empty is named under itself, so the form never sends a post the API would refuse with a bare "something went wrong".
 */
const makeSchema = (t: TFn) =>
  z
    .object({
      coverImageUrl: z.string(),
      bgTitle: z.string().trim().min(1, t('home.postValidationRequired')),
      bgContent: z.string().trim().min(1, t('home.postValidationContentRequired')),
      enTitle: z.string(),
      enContent: z.string(),
    })
    .superRefine((v, ctx) => {
      const hasEnTitle = v.enTitle.trim().length > 0
      const hasEnContent = v.enContent.trim().length > 0
      if (hasEnContent && !hasEnTitle)
        ctx.addIssue({ code: 'custom', path: ['enTitle'], message: t('home.postValidationEnTitleRequired') })
      if (hasEnTitle && !hasEnContent)
        ctx.addIssue({ code: 'custom', path: ['enContent'], message: t('home.postValidationEnContentRequired') })
    })

type Values = z.infer<ReturnType<typeof makeSchema>>

function initialToValues(initial?: NewsPost): Values {
  const bg = initial?.translations.find(tr => tr.languageCode === 'bg')
  const en = initial?.translations.find(tr => tr.languageCode === 'en')
  return {
    coverImageUrl: initial?.coverImageUrl ?? '',
    bgTitle: bg?.title ?? '',
    bgContent: bg?.content ?? '',
    enTitle: en?.title ?? '',
    enContent: en?.content ?? '',
  }
}

function Hero() {
  const { t } = useTranslation()
  const { isAuthenticated } = useAuth()
  return (
    <header className="px-6 pb-8 pt-12 text-center sm:pt-16">
      {/* A visitor meets the site's full logo first; a logged-in collector has it in the menu (#251) */}
      {!isAuthenticated && <img src={BRAND_FULL} alt={t('nav.brand')} className="mx-auto mb-10 w-64 sm:w-80" />}
      <div className="mb-4 text-xs uppercase tracking-[0.35em] text-muted-foreground">{t('hero.vol')}</div>
      <h1 className="font-heading text-4xl font-bold tracking-wide text-primary sm:text-5xl">
        {t('hero.title')}
      </h1>
      <div className="mx-auto my-6 h-0.5 w-44 bg-gradient-to-r from-transparent via-primary to-transparent" />
      <p className="mx-auto max-w-xl text-lg italic text-primary/90">{t('hero.subtitle')}</p>
    </header>
  )
}

function SkeletonCard() {
  return (
    <Card className="gap-4 border-l-[3px] border-l-primary p-7">
      <Skeleton className="h-3 w-28" />
      <Skeleton className="h-7 w-3/4" />
      <Skeleton className="h-3.5 w-full" />
      <Skeleton className="h-3.5 w-5/6" />
      <Skeleton className="h-3.5 w-3/5" />
    </Card>
  )
}

function BottleThumb({ url, category }: { url?: string; category?: string }) {
  if (url) {
    return (
      <div className="size-20 shrink-0 overflow-hidden rounded border border-border">
        <img src={url} alt={category ?? 'Bottle'} className="size-full object-cover" />
      </div>
    )
  }

  return (
    <div className="flex size-20 shrink-0 items-center justify-center rounded border border-border bg-primary/5 font-heading text-3xl text-primary">
      {category ? category.charAt(0).toUpperCase() : '\u{1F943}'}
    </div>
  )
}

function BottleActivityCard({ item }: { item: FeedItem }) {
  const { t, i18n } = useTranslation()
  const forSale = item.type === 'ForSale'
  const headerText = forSale ? t('home.listedForSale') : t('home.addedToCollection')
  const linkTo = forSale ? '/marketplace' : `/bar/${item.bottleUserId}`

  return (
    <Card className="group flex flex-row items-center gap-4 border-l-[3px] border-l-primary p-5 transition-all hover:-translate-y-1 hover:shadow-xl">
      <div className="min-w-0 flex-1">
        <div className="mb-2 flex flex-wrap items-center gap-2 text-sm italic text-muted-foreground">
          <Link to={`/bar/${item.bottleUserId}`} className="text-primary not-italic hover:underline">
            {item.bottleUserDisplayName}
          </Link>
          <span>{headerText}</span>
          {forSale && (
            <Badge className="text-[10px] uppercase tracking-wide">{t('home.forSale')}</Badge>
          )}
        </div>

        <Link to={linkTo} className="hover:underline">
          <h3 className="font-heading text-lg font-semibold text-foreground">
            {withBrand(item.bottleName ?? null, item.productBrand ?? null)}
          </h3>
        </Link>

        <div className="mt-2 flex flex-wrap items-center gap-3">
          {item.bottleCategory && (
            <Badge variant="outline" className="uppercase">
              {item.bottleCategory}
            </Badge>
          )}
          {forSale && item.askingPrice != null && (
            <span className="text-base font-semibold text-primary">
              {formatMoney(item.askingPrice, item.currency, i18n.language, TWO_DECIMALS)}
            </span>
          )}
          <span className="text-xs italic text-muted-foreground">{formatDate(item.timestamp, i18n.language, LONG_DATE)}</span>
        </div>
      </div>

      <BottleThumb url={item.bottlePrimaryImageUrl} category={item.bottleCategory} />
    </Card>
  )
}

/**
 * "X rated Y": a followed collector's review. It links to the product page when the bottle is linked to the catalog,
 * under the product's name and brand as the catalog shows them; otherwise to the bar the bottle stands in, naming that
 * bar when it is not the reviewer's own.
 */
function ReviewActivityCard({ item }: { item: FeedItem }) {
  const { t, i18n } = useTranslation()
  const linked = item.productId != null
  const title = linked ? item.productName : item.bottleName
  const linkTo = linked ? `/product/${item.productId}` : `/bar/${item.bottleUserId}`
  const inOthersBar = !linked && item.bottleUserId !== item.actorUserId
  // A product name that already starts with its brand says it: no "Jameson" under "Jameson 18 Year Old" (#189).
  const brand = linked ? brandToShow(item.productName ?? null, item.productBrand ?? null) : null
  const flavors = item.reviewFlavors ?? []

  return (
    <Card className="group flex flex-row items-start gap-4 border-l-[3px] border-l-primary p-5 transition-all hover:-translate-y-1 hover:shadow-xl">
      <div className="min-w-0 flex-1">
        <div className="mb-2 flex flex-wrap items-center gap-2 text-sm italic text-muted-foreground">
          <Avatar displayName={item.actorDisplayName ?? ''} avatarUrl={item.actorAvatarUrl} size={24} />
          <Link to={`/bar/${item.actorUserId}`} className="text-primary not-italic hover:underline">
            {item.actorDisplayName}
          </Link>
          <span>{t('home.rated')}</span>
        </div>

        <Link to={linkTo} className="hover:underline">
          <h3 className="font-heading text-lg font-semibold text-foreground">{title}</h3>
        </Link>
        {brand && <p className="text-sm italic text-primary/85">{brand}</p>}
        {inOthersBar && (
          <p className="text-xs italic text-muted-foreground">
            {t('home.fromBarOf', { name: item.bottleUserDisplayName })}
          </p>
        )}

        <div className="mt-2 flex flex-wrap items-center gap-3">
          <Badge variant="outline" className="border-primary/40 text-primary">
            <span className="font-heading text-sm font-semibold">{item.reviewScore}</span>
            <span className="text-muted-foreground">/100</span>
          </Badge>
          {item.bottleCategory && (
            <Badge variant="outline" className="uppercase">
              {item.bottleCategory}
            </Badge>
          )}
          <span className="text-xs italic text-muted-foreground">{formatDate(item.timestamp, i18n.language, LONG_DATE)}</span>
        </div>

        {item.reviewSummary && (
          <blockquote className="mt-3 border-l-2 border-primary/30 pl-3 text-sm italic leading-relaxed text-foreground/90">
            {item.reviewSummary}
          </blockquote>
        )}

        {flavors.length > 0 && (
          <div className="mt-3 flex flex-wrap gap-1.5">
            {flavors.map(flavor => (
              <Badge key={flavor} variant="secondary">
                {t(`flavors.${flavor}`)}
              </Badge>
            ))}
          </div>
        )}
      </div>

      {/* On a phone the review's text needs the whole width more than the card needs a picture. */}
      <div className="hidden sm:block">
        <BottleThumb url={item.bottlePrimaryImageUrl} category={item.bottleCategory} />
      </div>
    </Card>
  )
}

function PostFormSheetBody({
  initial,
  isEdit,
  pending,
  isError,
  onSubmit,
}: {
  initial?: NewsPost
  isEdit: boolean
  pending: boolean
  isError: boolean
  onSubmit: (payload: CreateNewsPostPayload) => void
}) {
  const { t } = useTranslation()
  const schema = useMemo(() => makeSchema(t), [t])
  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: initialToValues(initial),
  })

  const [activeTab, setActiveTab] = useState<LangCode>('bg')
  const [coverUploading, setCoverUploading] = useState(false)
  const coverInputRef = useRef<HTMLInputElement>(null)
  // The distilleries the post is about (#142): added one at a time from the picker, removed from their chip.
  const [distilleries, setDistilleries] = useState<DistilleryLink[]>(initial?.distilleries ?? [])

  const addDistillery = (id: string | null, name: string | null) => {
    if (!id || !name || distilleries.length >= MAX_POST_DISTILLERIES) return
    setDistilleries(current => (current.some(d => d.id === id) ? current : [...current, { id, name }]))
  }

  async function handleCoverUpload(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    if (!file) return
    setCoverUploading(true)
    try {
      const url = await uploadNewsCover(file)
      form.setValue('coverImageUrl', url, { shouldDirty: true })
    } catch {
      toast.error(t('home.coverUploadError'))
    } finally {
      setCoverUploading(false)
      e.target.value = ''
    }
  }

  const onValid = (v: Values) => {
    const translations: CreateNewsPostPayload['translations'] = []
    const bgTitle = v.bgTitle.trim()
    const bgContent = v.bgContent.trim()
    if (bgTitle || bgContent) translations.push({ languageCode: 'bg', title: bgTitle, content: bgContent })
    const enTitle = v.enTitle.trim()
    const enContent = v.enContent.trim()
    if (enTitle || enContent) translations.push({ languageCode: 'en', title: enTitle, content: enContent })

    onSubmit({
      coverImageUrl: v.coverImageUrl.trim() || undefined,
      translations,
      distilleryIds: distilleries.map(d => d.id),
    })
  }

  // Opens the tab whose field is wrong, Bulgarian first, so the message under it is in view.
  const onInvalid = (errors: FieldErrors<Values>) => {
    if (errors.bgTitle || errors.bgContent) setActiveTab('bg')
    else if (errors.enTitle || errors.enContent) setActiveTab('en')
  }

  const { errors } = form.formState
  const bgHasError = Boolean(errors.bgTitle || errors.bgContent)
  const enHasError = Boolean(errors.enTitle || errors.enContent)

  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(onValid, onInvalid)} className="space-y-5 px-6 pb-8">
        <Tabs value={activeTab} onValueChange={v => setActiveTab(v as LangCode)}>
          <TabsList className="w-full">
            <TabsTrigger value="bg" className="flex-1">
              {t('lang.bg')}
              {bgHasError && <span className="ml-1 inline-block size-1.5 rounded-full bg-destructive" />}
            </TabsTrigger>
            <TabsTrigger value="en" className="flex-1">
              {t('lang.en')}
              {enHasError && <span className="ml-1 inline-block size-1.5 rounded-full bg-destructive" />}
            </TabsTrigger>
          </TabsList>

          <TabsContent value="bg" className="space-y-4 pt-4">
            <FormField
              control={form.control}
              name="bgTitle"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('home.postTitleLabel')}</FormLabel>
                  <FormControl>
                    <Input className="h-9" placeholder={t('home.postTitlePlaceholder')} {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="bgContent"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('home.postContentLabel')}</FormLabel>
                  <FormControl>
                    <Textarea rows={10} placeholder={t('home.postContentPlaceholder')} {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
          </TabsContent>

          <TabsContent value="en" className="space-y-4 pt-4">
            <FormField
              control={form.control}
              name="enTitle"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('home.postTitleLabel')}</FormLabel>
                  <FormControl>
                    <Input className="h-9" placeholder={t('home.postTitlePlaceholder')} {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="enContent"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('home.postContentLabel')}</FormLabel>
                  <FormControl>
                    <Textarea rows={10} placeholder={t('home.postContentPlaceholder')} {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
          </TabsContent>
        </Tabs>

        <FormField
          control={form.control}
          name="coverImageUrl"
          render={({ field }) => (
            <FormItem>
              <FormLabel>{t('home.postCoverLabel')}</FormLabel>

              {field.value && (
                <div className="relative">
                  <img
                    src={field.value}
                    alt="cover preview"
                    className="max-h-44 w-full rounded-md border border-border object-cover"
                  />
                  <Button
                    type="button"
                    variant="secondary"
                    size="icon-xs"
                    onClick={() => field.onChange('')}
                    className="absolute right-2 top-2"
                    aria-label={t('home.removeCover')}
                  >
                    <X className="size-3.5" />
                  </Button>
                </div>
              )}

              <div className="flex gap-2">
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  className="h-9 shrink-0"
                  disabled={coverUploading}
                  onClick={() => coverInputRef.current?.click()}
                >
                  {coverUploading ? (
                    <Loader2 className="size-3.5 animate-spin" />
                  ) : (
                    <Upload className="size-3.5" />
                  )}
                  {t('home.uploadCover')}
                </Button>
                <FormControl>
                  <Input
                    className="h-9 flex-1"
                    placeholder={t('home.postCoverUrlPlaceholder')}
                    {...field}
                  />
                </FormControl>
              </div>

              <input
                ref={coverInputRef}
                type="file"
                accept={PHOTO_TYPES.join(',')}
                className="hidden"
                onChange={handleCoverUpload}
                disabled={coverUploading}
              />
            </FormItem>
          )}
        />

        <div className="space-y-2">
          <div className="text-sm font-medium">{t('home.postDistilleriesLabel')}</div>
          {distilleries.length > 0 && (
            <ul aria-label={t('home.postDistilleriesLabel')} className="flex flex-wrap gap-2">
              {distilleries.map(distillery => (
                <li
                  key={distillery.id}
                  className="flex items-center gap-1.5 rounded-full border border-primary/40 bg-primary/10 py-0.5 pl-3 pr-1 text-sm text-primary"
                >
                  <Factory className="size-3.5" aria-hidden />
                  {distillery.name}
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon-xs"
                    className="rounded-full"
                    onClick={() => setDistilleries(current => current.filter(d => d.id !== distillery.id))}
                    aria-label={t('home.removePostDistillery', { name: distillery.name })}
                  >
                    <X className="size-3" />
                  </Button>
                </li>
              ))}
            </ul>
          )}
          {distilleries.length < MAX_POST_DISTILLERIES ? (
            // Keyed by the count, so the picker empties itself after each pick.
            <DistillerySelect
              key={distilleries.length}
              value={null}
              onChange={addDistillery}
              placeholder={t('home.addPostDistillery')}
            />
          ) : (
            <p className="text-xs text-muted-foreground">
              {t('home.postDistilleriesMax', { count: MAX_POST_DISTILLERIES })}
            </p>
          )}
          <p className="text-xs text-muted-foreground">{t('home.postDistilleriesHint')}</p>
        </div>

        {isError && (
          <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
            {t('home.errorSubmit')}
          </div>
        )}

        <div className="space-y-2">
          <Button type="submit" size="lg" className="h-10 w-full" disabled={pending}>
            {pending ? '…' : isEdit ? t('home.updatePost') : t('home.submitPost')}
          </Button>
          <SheetClose asChild>
            <Button type="button" variant="outline" size="lg" className="h-10 w-full">
              {t('home.cancelPost')}
            </Button>
          </SheetClose>
        </div>
      </form>
    </Form>
  )
}

export default function HomePage() {
  const { t, i18n } = useTranslation()
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const isAdmin = user?.isAdmin === true
  const lang = i18n.language?.startsWith('bg') ? 'bg' : 'en'

  const [showCreatePanel, setShowCreatePanel] = useState(false)
  const [editingPost, setEditingPost] = useState<NewsPost | null>(null)
  const [confirmDelete, setConfirmDelete] = useState<string | null>(null)

  async function handleEditPost(postId: string) {
    try {
      const full = await getNewsPost(postId, lang)
      setEditingPost(full)
    } catch {
      toast.error(t('home.errorSubmit'))
    }
  }

  const { data, isLoading, isError, hasNextPage, fetchNextPage, isFetchingNextPage, isFetchNextPageError } =
    useInfiniteQuery({
      queryKey: ['feed', lang],
      // One item more than a page: a 21st item means there is more, with no count query (#127).
      queryFn: ({ pageParam }) => getFeed(pageParam * FEED_PAGE_SIZE, FEED_PAGE_SIZE + 1, lang),
      initialPageParam: 0,
      getNextPageParam: (last, all) => (last.length > FEED_PAGE_SIZE ? all.length : undefined),
    })

  // Each page shows its first 20 items; the 21st only says there is more, and starts the next page.
  const feed = useMemo(() => uniqueFeedItems(data?.pages.map(page => page.slice(0, FEED_PAGE_SIZE)) ?? []), [data])

  const invalidate = () => queryClient.invalidateQueries({ queryKey: ['feed'] })

  const createMutation = useMutation({
    mutationFn: createNewsPost,
    onSuccess: () => {
      invalidate()
      setShowCreatePanel(false)
    },
  })

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: CreateNewsPostPayload }) =>
      updateNewsPost(id, payload),
    onSuccess: () => {
      invalidate()
      setEditingPost(null)
    },
  })

  const deleteMutation = useMutation({
    mutationFn: deleteNewsPost,
    onSuccess: () => {
      invalidate()
      setConfirmDelete(null)
    },
  })

  function askToDelete(postId: string) {
    // A failure belongs to the attempt that made it: a reopened dialog starts clean.
    deleteMutation.reset()
    setConfirmDelete(postId)
  }

  const editorOpen = showCreatePanel || editingPost !== null

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <Hero />

      <main className="mx-auto max-w-[760px] px-6 pb-20">
        {isAdmin && (
          <div className="mb-7 flex justify-end">
            <Button onClick={() => setShowCreatePanel(true)}>
              <Plus className="size-4" />
              {t('home.newPost')}
            </Button>
          </div>
        )}

        {isLoading && (
          <div className="flex flex-col gap-7">
            <SkeletonCard />
            <SkeletonCard />
            <SkeletonCard />
          </div>
        )}

        {isError && !data && (
          <div className="py-16 text-center text-sm uppercase tracking-widest text-destructive">
            {t('home.errorLoading')}
          </div>
        )}

        {data && feed.length === 0 && (
          <div className="py-20 text-center">
            <Newspaper className="mx-auto mb-4 size-10 text-muted-foreground/50" />
            <p className="mx-auto max-w-sm text-xl italic text-muted-foreground">{t('home.noNews')}</p>
          </div>
        )}

        {data && feed.length > 0 && (
          <div className="flex flex-col gap-7">
            {feed.map(item => {
              if (item.type === 'News' && item.postId) {
                const post: NewsPost = {
                  id: item.postId,
                  title: item.postTitle ?? '',
                  content: item.postContent ?? '',
                  coverImageUrl: item.postCoverImageUrl,
                  authorId: '',
                  authorDisplayName: item.postAuthorDisplayName ?? '',
                  createdAt: item.timestamp,
                  updatedAt: item.timestamp,
                  translations: [],
                  distilleries: item.postDistilleries ?? [],
                }
                return (
                  <NewsPostCard
                    key={feedItemKey(item)}
                    post={post}
                    onEdit={isAdmin ? () => handleEditPost(item.postId!) : undefined}
                    onDelete={isAdmin ? () => askToDelete(item.postId!) : undefined}
                  />
                )
              }

              if (item.type === 'Reviewed') {
                return <ReviewActivityCard key={feedItemKey(item)} item={item} />
              }

              return <BottleActivityCard key={feedItemKey(item)} item={item} />
            })}
          </div>
        )}

        {isFetchNextPageError && (
          <p className="mt-7 text-center text-sm uppercase tracking-widest text-destructive">{t('home.errorLoading')}</p>
        )}

        {hasNextPage && (
          <div className="mt-8 flex justify-center">
            <Button variant="outline" onClick={() => fetchNextPage()} disabled={isFetchingNextPage}>
              {isFetchingNextPage ? t('home.loadingMore') : t('home.loadMore')}
            </Button>
          </div>
        )}
      </main>

      <Sheet
        open={editorOpen}
        onOpenChange={o => {
          if (!o) {
            setShowCreatePanel(false)
            setEditingPost(null)
          }
        }}
      >
        <SheetContent
          side="right"
          className="overflow-y-auto data-[side=right]:w-full data-[side=right]:sm:max-w-[480px]"
        >
          <SheetHeader>
            <SheetTitle>
              {editingPost ? t('home.editPostTitle') : t('home.createPostTitle')}
            </SheetTitle>
            <SheetDescription className="sr-only">
              {editingPost ? t('home.editPostTitle') : t('home.createPostTitle')}
            </SheetDescription>
          </SheetHeader>
          <PostFormSheetBody
            key={editingPost ? editingPost.id : 'create'}
            initial={editingPost ?? undefined}
            isEdit={editingPost !== null}
            pending={editingPost ? updateMutation.isPending : createMutation.isPending}
            isError={editingPost ? updateMutation.isError : createMutation.isError}
            onSubmit={payload => {
              if (editingPost) updateMutation.mutate({ id: editingPost.id, payload })
              else createMutation.mutate(payload)
            }}
          />
        </SheetContent>
      </Sheet>

      <AlertDialog
        open={confirmDelete !== null}
        onOpenChange={o => {
          if (!o) setConfirmDelete(null)
        }}
      >
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>{t('home.confirmDelete')}</AlertDialogTitle>
            <AlertDialogDescription className="sr-only">{t('home.confirmDelete')}</AlertDialogDescription>
          </AlertDialogHeader>
          {deleteMutation.isError && (
            <p role="alert" className="text-sm text-destructive">
              {t('home.deleteFailed')}
            </p>
          )}
          <AlertDialogFooter>
            <AlertDialogCancel disabled={deleteMutation.isPending}>
              {t('home.cancelBtn')}
            </AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              className="bg-destructive text-white hover:bg-destructive/90 dark:bg-destructive dark:hover:bg-destructive/90"
              disabled={deleteMutation.isPending}
              onClick={e => {
                e.preventDefault()
                if (confirmDelete) deleteMutation.mutate(confirmDelete)
              }}
            >
              {deleteMutation.isPending ? '...' : t('home.confirmDeleteBtn')}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  )
}
