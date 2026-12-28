import { useEffect, useMemo, useState } from 'react'
import type { ChangeEvent, FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { useForm, useWatch } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { Search, Gem, Upload, Loader2, Lock, X, ChevronLeft, ChevronRight } from 'lucide-react'
import { useAuth } from '../contexts/useAuth'
import { useChat } from '../contexts/useChat'
import { getMarketplace } from '../api/bottlesApi'
import { sendMessage } from '../api/messagesApi'
import {
  getAllWishListItems,
  addWishListItem,
  removeWishListItem,
  uploadWishListImage,
} from '../api/wishListApi'
import type { AddWishListItemRequest } from '../api/wishListApi'
import type { Bottle, SpiritCategory, PublicWishListItem } from '../types'
import { BottleSvg } from '../components/BarShelf'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { orderedPhotos } from '../lib/bottlePhotos'
import { formatDate, formatMoney, formatNumber } from '@/lib/localeFormat'
import BottleDetailPanel from '../components/BottleDetailPanel'
import DistillerySelect from '../components/DistillerySelect'
import ProductSelect from '../components/ProductSelect'
import CategoryPill from '../components/CategoryPill'
import NavBar from '../components/NavBar'
import RatingSummaryBadge from '../components/ratings/RatingSummaryBadge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'
import { Switch } from '@/components/ui/switch'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  Dialog,
  DialogClose,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from '@/components/ui/dialog'
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
  AlertDialogTrigger,
} from '@/components/ui/alert-dialog'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { brandToShow, withBrand } from '@/lib/productName'
import type { TFn } from '@/lib/validation'

const CATEGORIES = Object.keys(CATEGORY_COLORS) as SpiritCategory[]
const ANY = 'any'

type SortOption = 'price_asc' | 'price_desc' | 'newest'
type MarketTab = 'sale' | 'search'

const conditionColor: Record<string, string> = {
  Sealed: '#4A9A6A',
  Opened: '#C8820A',
  Empty: '#7A6040',
}

function useDebounced<T>(value: T, delay: number): T {
  const [debounced, setDebounced] = useState(value)

  useEffect(() => {
    const handle = setTimeout(() => setDebounced(value), delay)
    return () => clearTimeout(handle)
  }, [value, delay])

  return debounced
}

/** One of the bottle's photos at a time, the cover first, with previous and next past one photo (#237). */
function CardPhotos({ bottle }: { bottle: Bottle }) {
  const { t } = useTranslation()
  const [shown, setShown] = useState(0)
  const photos = orderedPhotos(bottle.images)
  const current = Math.min(shown, photos.length - 1)
  const step = (delta: number) => setShown((current + delta + photos.length) % photos.length)
  const arrow =
    'absolute top-1/2 size-7 -translate-y-1/2 rounded-full bg-background/70 text-primary hover:bg-background/90 hover:text-primary'

  return (
    <>
      <img src={photos[current].url} alt={bottle.name} className="size-full object-cover" />
      {photos.length > 1 && (
        <>
          <Button variant="ghost" size="icon" className={`${arrow} left-2`} aria-label={t('photos.previous')} onClick={() => step(-1)}>
            <ChevronLeft className="size-4" />
          </Button>
          <Button variant="ghost" size="icon" className={`${arrow} right-2`} aria-label={t('photos.next')} onClick={() => step(1)}>
            <ChevronRight className="size-4" />
          </Button>
          <span className="absolute right-2 bottom-2 rounded bg-background/70 px-1.5 py-0.5 text-xs text-foreground">
            {t('photos.counter', { number: current + 1, count: photos.length })}
          </span>
        </>
      )}
    </>
  )
}

function MarketplaceCard({ bottle, onView }: { bottle: Bottle; onView: () => void }) {
  const { t, i18n } = useTranslation()
  const cat = CATEGORY_COLORS[bottle.category]

  return (
    <Card className="group flex flex-col gap-0 overflow-hidden p-0 transition-all hover:-translate-y-0.5 hover:ring-primary/30">
      <div
        className="relative flex h-40 items-center justify-center overflow-hidden"
        style={{ background: `radial-gradient(ellipse at 50% 40%, ${cat.glow}1A, var(--background))` }}
      >
        {bottle.images.length > 0 ? (
          <CardPhotos bottle={bottle} />
        ) : (
          <div className="w-[50px]">
            <BottleSvg category={bottle.category} condition={bottle.condition} />
          </div>
        )}
      </div>

      <div className="flex flex-1 flex-col p-4">
        <div className="mb-2.5 flex flex-wrap items-center gap-2">
          <Badge
            variant="outline"
            style={{ backgroundColor: `${cat.glass}22`, borderColor: `${cat.glass}55`, color: cat.glass }}
          >
            {cat.label}
          </Badge>
          <Badge
            variant="outline"
            style={{
              backgroundColor: `${conditionColor[bottle.condition]}1A`,
              borderColor: `${conditionColor[bottle.condition]}55`,
              color: conditionColor[bottle.condition],
            }}
          >
            {t(`addBottle.condition${bottle.condition}`)}
          </Badge>
          {bottle.isLimited && <Gem className="size-3 text-primary" />}
          {bottle.forSaleQuantity > 1 && (
            <Badge variant="outline" className="border-primary/40 text-primary">
              ×{bottle.forSaleQuantity}
            </Badge>
          )}
          {bottle.reviewsCount > 0 && bottle.averageScore != null && (
            <Badge variant="outline" className="border-primary/40 text-primary">
              ★ {Math.round(bottle.averageScore)}
            </Badge>
          )}
        </div>

        <div className="font-heading text-base font-semibold text-foreground">{withBrand(bottle.name, bottle.productBrand ?? null)}</div>
        {bottle.distilleryName && (
          <div className="text-sm italic text-muted-foreground">{bottle.distilleryName}</div>
        )}

        <div className="mt-1.5 flex flex-wrap gap-3 text-xs text-muted-foreground">
          {bottle.age != null && <span>{t('products.ageSuffix', { age: bottle.age })}</span>}
          {bottle.abvPercent != null && <span>{formatNumber(bottle.abvPercent, i18n.language)}% ABV</span>}
          {bottle.volumeMl != null && <span>{t('products.volumeSuffix', { volume: bottle.volumeMl })}</span>}
        </div>

        <div className="mt-auto pt-4">
          <div className="mb-2 font-heading text-lg font-semibold text-primary">
            {bottle.askingPrice != null
              ? formatMoney(bottle.askingPrice, bottle.currency, i18n.language)
              : t('marketplace.priceOnRequest')}
          </div>

          <div className="mb-3 flex flex-wrap items-center gap-x-2 gap-y-1">
            <Link
              to={`/bar/${bottle.userId}`}
              className="text-sm italic text-muted-foreground hover:text-foreground"
            >
              {t('marketplace.by', { name: bottle.userDisplayName })}
            </Link>
            {bottle.ownerRating && <RatingSummaryBadge summary={bottle.ownerRating} />}
          </div>

          <Button variant="outline" size="sm" className="w-full" onClick={onView}>
            {t('marketplace.viewBottle')}
          </Button>
        </div>
      </div>
    </Card>
  )
}

function ContactModal({ item }: { item: PublicWishListItem }) {
  const { t } = useTranslation()
  const { openChat } = useChat()
  const [open, setOpen] = useState(false)
  const [content, setContent] = useState(() => t('wishList.contactDefaultMessage'))

  const sendMutation = useMutation({
    mutationFn: () => sendMessage(item.userId, content.trim()),
    onSuccess: () => {
      openChat(item.userId)
      setOpen(false)
    },
  })

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!content.trim()) return
    sendMutation.mutate()
  }

  return (
    <Dialog
      open={open}
      onOpenChange={o => {
        setOpen(o)
        if (o) setContent(t('wishList.contactDefaultMessage'))
      }}
    >
      <DialogTrigger asChild>
        <Button size="sm" className="shrink-0">
          {t('wishList.contactBtn')}
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{t('wishList.contactTitle')}</DialogTitle>
          <DialogDescription className="sr-only">{t('wishList.contactTitle')}</DialogDescription>
        </DialogHeader>
        <form onSubmit={handleSubmit} className="space-y-4">
          <Textarea value={content} onChange={e => setContent(e.target.value)} rows={5} />
          {sendMutation.isError && (
            <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
              {t('wishList.contactError')}
            </div>
          )}
          <DialogFooter>
            <DialogClose asChild>
              <Button type="button" variant="outline">
                {t('wishList.contactCancel')}
              </Button>
            </DialogClose>
            <Button type="submit" disabled={sendMutation.isPending || !content.trim()}>
              {sendMutation.isPending ? t('wishList.contactSending') : t('wishList.contactSend')}
            </Button>
          </DialogFooter>
        </form>
      </DialogContent>
    </Dialog>
  )
}

function WishCard({
  item,
  isOwn,
  canContact,
}: {
  item: PublicWishListItem
  isOwn: boolean
  canContact: boolean
}) {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()

  const removeMutation = useMutation({
    mutationFn: () => removeWishListItem(item.id),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['wishlist'] }),
  })

  // A product wish without a label of its own is titled by the product. The name is null once the product
  // has left the catalog, and then there is no page to link to either.
  const productPath = item.productId && item.productName ? `/product/${item.productId}` : null
  const title = item.bottleName || item.productName
  const brand = brandToShow(item.productName, item.productBrand)

  return (
    <Card className="flex flex-row items-center justify-between gap-4 p-4">
      <div className="min-w-0 flex-1">
        <div className="mb-1.5 text-xs uppercase tracking-wide text-muted-foreground">
          {item.userDisplayName}
        </div>
        {title && (
          <div className="font-heading text-lg font-semibold text-foreground">
            {productPath && !item.bottleName ? (
              <Link to={productPath} className="transition-colors hover:text-primary">
                {title}
              </Link>
            ) : (
              title
            )}
          </div>
        )}
        {/* Under a title that is the product, its brand, as the catalog card shows it (#159), unless the name
            already starts with it (#181). */}
        {productPath && !item.bottleName && brand && (
          <div className="text-sm italic text-muted-foreground">{brand}</div>
        )}
        <div className="mt-1.5 flex flex-wrap items-center gap-2">
          {productPath && item.bottleName && (
            <Badge asChild variant="outline" className="border-primary/40 text-primary">
              <Link to={productPath}>{withBrand(item.productName, item.productBrand)}</Link>
            </Badge>
          )}
          {item.distilleryName && <Badge variant="outline">{item.distilleryName}</Badge>}
          {item.category && <Badge variant="secondary">{CATEGORY_COLORS[item.category].label}</Badge>}
        </div>
        <div className="mt-2 text-xs text-muted-foreground">{formatDate(item.createdAt, i18n.language)}</div>
      </div>

      {item.imageUrl && (
        <img
          src={item.imageUrl}
          alt={title ?? ''}
          className="size-16 shrink-0 rounded-md border border-border object-cover"
        />
      )}

      {isOwn && (
        <AlertDialog
          onOpenChange={open => {
            // A failure belongs to the attempt that made it: a reopened dialog starts clean.
            if (open) removeMutation.reset()
          }}
        >
          <AlertDialogTrigger asChild>
            <Button
              variant="outline"
              size="sm"
              className="shrink-0 border-destructive/40 text-destructive hover:bg-destructive/10"
            >
              {t('wishList.remove')}
            </Button>
          </AlertDialogTrigger>
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>{t('wishList.remove')}</AlertDialogTitle>
              <AlertDialogDescription className="sr-only">{t('wishList.remove')}</AlertDialogDescription>
            </AlertDialogHeader>
            {removeMutation.isError && (
              <p role="alert" className="text-sm text-destructive">
                {t('wishList.removeFailed')}
              </p>
            )}
            <AlertDialogFooter>
              <AlertDialogCancel disabled={removeMutation.isPending}>
                {t('wishList.contactCancel')}
              </AlertDialogCancel>
              <AlertDialogAction
                variant="destructive"
                className="bg-destructive text-white hover:bg-destructive/90 dark:bg-destructive dark:hover:bg-destructive/90"
                disabled={removeMutation.isPending}
                onClick={e => {
                  e.preventDefault()
                  removeMutation.mutate()
                }}
              >
                {t('wishList.removeConfirm')}
              </AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      )}

      {!isOwn && canContact && <ContactModal item={item} />}
    </Card>
  )
}

const makePublishSchema = (t: TFn) =>
  z
    .object({
      bottleName: z.string(),
      product: z.object({ id: z.string(), name: z.string(), brand: z.string().nullable() }).nullable(),
      distilleryId: z.string().nullable(),
      category: z.string(),
      imageUrl: z.string(),
    })
    .refine(v => Boolean(v.product) || Boolean(v.distilleryId) || v.category !== ANY, {
      path: ['category'],
      message: t('wishList.atLeastOne'),
    })

type PublishValues = z.infer<ReturnType<typeof makePublishSchema>>

function PublishDialogBody({ onPosted }: { onPosted: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const schema = useMemo(() => makePublishSchema(t), [t])

  const form = useForm<PublishValues>({
    resolver: zodResolver(schema),
    defaultValues: { bottleName: '', product: null, distilleryId: null, category: ANY, imageUrl: '' },
  })

  const [uploadMode, setUploadMode] = useState(false)
  const categoryValue = useWatch({ control: form.control, name: 'category' })
  const productValue = useWatch({ control: form.control, name: 'product' })

  const uploadMutation = useMutation({
    mutationFn: (file: File) => uploadWishListImage(file),
    onSuccess: result => form.setValue('imageUrl', result.url, { shouldDirty: true }),
  })

  const addMutation = useMutation({
    mutationFn: (payload: AddWishListItemRequest) => addWishListItem(payload),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['wishlist'] })
      onPosted()
    },
  })

  function handleFileChange(e: ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    if (file) uploadMutation.mutate(file)
    e.target.value = ''
  }

  const onSubmit = (v: PublishValues) => {
    addMutation.mutate({
      bottleName: v.bottleName.trim() || undefined,
      productId: v.product?.id,
      distilleryId: v.distilleryId,
      category: v.category === ANY ? undefined : v.category,
      imageUrl: v.imageUrl || undefined,
    })
  }

  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(onSubmit)} className="space-y-4">
        <FormField
          control={form.control}
          name="product"
          render={({ field }) => (
            <FormItem>
              {/* ProductSelect renders its own label — it owns the trigger id that htmlFor needs. */}
              <ProductSelect
                category={categoryValue === ANY ? undefined : (categoryValue as SpiritCategory)}
                onSelect={picked => {
                  field.onChange({ id: picked.id, name: picked.name, brand: picked.brand })
                  // The product is the whole criterion. A distillery or category next to it could only rule
                  // out listings of the very bottle that was asked for, so both are cleared and hidden.
                  form.setValue('distilleryId', null)
                  form.setValue('category', ANY)
                  form.clearErrors('category')
                }}
              />
              {field.value && (
                <div className="flex items-start gap-2 rounded-md border border-primary/50 bg-primary/5 px-3 py-2 text-sm text-primary">
                  <div className="min-w-0 flex-1">
                    <div className="truncate">
                      <span className="text-xs uppercase tracking-wide opacity-80">
                        {t('wishList.productChip')}
                      </span>{' '}
                      {withBrand(field.value.name, field.value.brand)}
                    </div>
                    <div className="mt-0.5 text-xs text-muted-foreground">{t('wishList.productHint')}</div>
                  </div>
                  <button
                    type="button"
                    aria-label={t('wishList.removeProduct')}
                    onClick={() => field.onChange(null)}
                    className="shrink-0 rounded-sm text-primary/70 transition-colors hover:text-primary"
                  >
                    <X className="size-3.5" />
                  </button>
                </div>
              )}
            </FormItem>
          )}
        />

        <div className={productValue ? 'grid gap-3.5' : 'grid gap-3.5 sm:grid-cols-3'}>
          <FormField
            control={form.control}
            name="bottleName"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('wishList.bottleName')}</FormLabel>
                <FormControl>
                  <Input className="h-9" placeholder={t('wishList.bottleNamePlaceholder')} {...field} />
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />
          {!productValue && (
            <>
              <FormField
                control={form.control}
                name="distilleryId"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('wishList.distillery')}</FormLabel>
                    <DistillerySelect
                      value={field.value}
                      onChange={field.onChange}
                      category={categoryValue === ANY ? undefined : categoryValue}
                      placeholder={t('wishList.distilleryPlaceholder')}
                    />
                    <FormMessage />
                  </FormItem>
                )}
              />
              <FormField
                control={form.control}
                name="category"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('wishList.category')}</FormLabel>
                    <Select
                      value={field.value}
                      onValueChange={v => {
                        field.onChange(v)
                        form.setValue('distilleryId', null)
                      }}
                    >
                      <FormControl>
                        <SelectTrigger className="h-9 w-full">
                          <SelectValue />
                        </SelectTrigger>
                      </FormControl>
                      <SelectContent>
                        <SelectItem value={ANY}>{t('wishList.categoryAny')}</SelectItem>
                        {CATEGORIES.map(cat => (
                          <SelectItem key={cat} value={cat}>
                            {CATEGORY_COLORS[cat].label}
                          </SelectItem>
                        ))}
                      </SelectContent>
                    </Select>
                    <FormMessage />
                  </FormItem>
                )}
              />
            </>
          )}
        </div>

        <FormField
          control={form.control}
          name="imageUrl"
          render={({ field }) => (
            <FormItem>
              <div className="flex items-center justify-between gap-2">
                <FormLabel>{uploadMode ? t('wishList.uploadImage') : t('wishList.imageUrl')}</FormLabel>
                <div className="flex items-center gap-2 text-xs text-muted-foreground">
                  <span>{t('wishList.imageTabUrl')}</span>
                  <Switch
                    checked={uploadMode}
                    onCheckedChange={setUploadMode}
                    aria-label={t('wishList.toggleImageSource')}
                  />
                  <span>{t('wishList.imageTabUpload')}</span>
                </div>
              </div>

              {uploadMode ? (
                <div className="space-y-2">
                  <Button type="button" variant="outline" size="sm" className="h-9" asChild>
                    <label className={uploadMutation.isPending ? 'pointer-events-none opacity-60' : undefined}>
                      {uploadMutation.isPending ? (
                        <Loader2 className="size-3.5 animate-spin" />
                      ) : (
                        <Upload className="size-3.5" />
                      )}
                      {t('wishList.chooseFile')}
                      <input
                        type="file"
                        accept="image/jpeg,image/png,image/webp"
                        className="hidden"
                        onChange={handleFileChange}
                        disabled={uploadMutation.isPending}
                      />
                    </label>
                  </Button>
                  {uploadMutation.isError && (
                    <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
                      {t('wishList.uploadError')}
                    </div>
                  )}
                </div>
              ) : (
                <FormControl>
                  <Input className="h-9" placeholder={t('wishList.imageUrlPlaceholder')} {...field} />
                </FormControl>
              )}

              {field.value && (
                <div className="relative inline-block">
                  <img
                    src={field.value}
                    alt=""
                    className="size-20 rounded-md border border-border object-cover"
                  />
                  <Button
                    type="button"
                    variant="secondary"
                    size="icon-xs"
                    onClick={() => field.onChange('')}
                    className="absolute -right-2 -top-2"
                    aria-label={t('wishList.removeImage')}
                  >
                    <X className="size-3.5" />
                  </Button>
                </div>
              )}
            </FormItem>
          )}
        />

        {addMutation.isError && (
          <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
            {t('wishList.addFailed')}
          </div>
        )}

        <Button type="submit" size="lg" className="h-10 w-full" disabled={addMutation.isPending}>
          {addMutation.isPending ? t('wishList.adding') : t('wishList.addBtn')}
        </Button>
      </form>
    </Form>
  )
}

function SearchTab() {
  const { t } = useTranslation()
  const { user, isAuthenticated } = useAuth()
  const [modalOpen, setModalOpen] = useState(false)

  const { data: items = [], isLoading } = useQuery({
    queryKey: ['wishlist', 'all'],
    queryFn: getAllWishListItems,
  })

  return (
    <div className="space-y-6">
      {isAuthenticated && (
        <Dialog open={modalOpen} onOpenChange={setModalOpen}>
          <DialogTrigger asChild>
            <Button>{t('wishList.publishSearch')}</Button>
          </DialogTrigger>
          <DialogContent className="sm:max-w-2xl">
            <DialogHeader>
              <DialogTitle>{t('wishList.publishSearchTitle')}</DialogTitle>
              <DialogDescription className="sr-only">{t('wishList.subtitle')}</DialogDescription>
            </DialogHeader>
            <PublishDialogBody onPosted={() => setModalOpen(false)} />
          </DialogContent>
        </Dialog>
      )}

      {isLoading && <div className="py-16 text-center text-sm tracking-widest text-muted-foreground">···</div>}

      {!isLoading && items.length === 0 && (
        <div className="py-16 text-center text-xl italic text-muted-foreground">
          {t('marketplace.searchEmpty')}
        </div>
      )}

      {!isLoading && items.length > 0 && (
        <div className="flex flex-col gap-3.5">
          {items.map(item => (
            <WishCard
              key={item.id}
              item={item}
              isOwn={item.userId === user?.id}
              canContact={isAuthenticated}
            />
          ))}
        </div>
      )}
    </div>
  )
}

function SaleTab({ onView }: { onView: (bottle: Bottle) => void }) {
  const { t } = useTranslation()
  const [search, setSearch] = useState('')
  const [category, setCategory] = useState<string>('')
  const [sort, setSort] = useState<SortOption>('newest')
  const debouncedSearch = useDebounced(search, 300)

  const { data: bottles = [], isLoading } = useQuery({
    queryKey: ['marketplace', debouncedSearch, category, sort],
    queryFn: () =>
      getMarketplace({
        search: debouncedSearch || undefined,
        category: category || undefined,
        sort,
      }),
  })

  return (
    <div className="space-y-8">
      <div className="flex flex-wrap items-center gap-4">
        <div className="relative w-full max-w-xs">
          <Search className="absolute left-2.5 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
          <Input
            value={search}
            onChange={e => setSearch(e.target.value)}
            placeholder={t('marketplace.searchPlaceholder')}
            className="h-9 pl-8"
          />
        </div>

        <div className="flex flex-1 flex-wrap gap-2">
          <CategoryPill
            label={t('marketplace.allCategories')}
            active={category === ''}
            onClick={() => setCategory('')}
          />
          {CATEGORIES.map(cat => (
            <CategoryPill
              key={cat}
              label={CATEGORY_COLORS[cat].label}
              active={category === cat}
              color={CATEGORY_COLORS[cat].glass}
              onClick={() => setCategory(category === cat ? '' : cat)}
            />
          ))}
        </div>

        <Select value={sort} onValueChange={v => setSort(v as SortOption)}>
          <SelectTrigger className="h-9 w-auto min-w-40">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            <SelectItem value="newest">{t('marketplace.sortNewest')}</SelectItem>
            <SelectItem value="price_asc">{t('marketplace.sortPriceAsc')}</SelectItem>
            <SelectItem value="price_desc">{t('marketplace.sortPriceDesc')}</SelectItem>
          </SelectContent>
        </Select>
      </div>

      {isLoading && (
        <div className="animate-[shimmer_1.6s_ease-in-out_infinite] py-20 text-center text-xs uppercase tracking-widest text-primary">
          {t('marketplace.loading')}
        </div>
      )}

      {!isLoading && bottles.length === 0 && (
        <div className="py-16 text-center text-xl italic text-muted-foreground">
          {t('marketplace.empty')}
        </div>
      )}

      {!isLoading && bottles.length > 0 && (
        <div className="grid grid-cols-[repeat(auto-fill,minmax(260px,1fr))] gap-5">
          {bottles.map(bottle => (
            <MarketplaceCard key={bottle.id} bottle={bottle} onView={() => onView(bottle)} />
          ))}
        </div>
      )}
    </div>
  )
}

/** What a visitor sees instead of the marketplace, whose listings and wishes are for logged-in collectors (#100). */
function LoginGate() {
  const { t } = useTranslation()

  return (
    <Card className="mx-auto mt-6 max-w-md items-center gap-4 px-6 py-10 text-center">
      <Lock className="size-8 text-primary" aria-hidden />
      <h1 className="font-heading text-2xl font-bold text-primary">{t('marketplace.loginGateTitle')}</h1>
      <p className="text-muted-foreground">{t('marketplace.loginGateText')}</p>
      <div className="mt-2 flex gap-3">
        <Button asChild>
          <Link to="/login">{t('marketplace.loginGateLogin')}</Link>
        </Button>
        <Button asChild variant="outline">
          <Link to="/register">{t('marketplace.loginGateRegister')}</Link>
        </Button>
      </div>
    </Card>
  )
}

export default function MarketplacePage() {
  const { t } = useTranslation()
  const { user, isAuthenticated } = useAuth()
  const [tab, setTab] = useState<MarketTab>('sale')
  const [selectedBottle, setSelectedBottle] = useState<Bottle | null>(null)

  if (!isAuthenticated) {
    return (
      <div className="min-h-screen text-foreground">
        <NavBar />
        <main className="mx-auto max-w-6xl px-6 py-10">
          <LoginGate />
        </main>
      </div>
    )
  }

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-6xl px-6 py-10">
        <div className="mb-6">
          <div className="mb-2 text-xs uppercase tracking-widest text-muted-foreground">
            {t('marketplace.label')}
          </div>
          <h1 className="font-heading text-3xl font-bold text-primary sm:text-4xl">
            {tab === 'sale' ? t('marketplace.title') : t('marketplace.titleSearch')}
          </h1>
        </div>

        <Tabs value={tab} onValueChange={v => setTab(v as MarketTab)} className="gap-8">
          <TabsList variant="line">
            <TabsTrigger value="sale">{t('marketplace.tabSale')}</TabsTrigger>
            <TabsTrigger value="search">{t('marketplace.tabSearch')}</TabsTrigger>
          </TabsList>
          <TabsContent value="sale">
            <SaleTab onView={setSelectedBottle} />
          </TabsContent>
          <TabsContent value="search">
            <SearchTab />
          </TabsContent>
        </Tabs>
      </main>

      {selectedBottle && (
        <BottleDetailPanel
          bottle={selectedBottle}
          userId={selectedBottle.userId}
          currentUserId={user?.id ?? ''}
          onClose={() => setSelectedBottle(null)}
        />
      )}
    </div>
  )
}
