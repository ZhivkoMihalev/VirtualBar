import { useMemo, useRef, useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { isAxiosError } from 'axios'
import { useTranslation } from 'react-i18next'
import { useForm, useWatch } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { Camera, ImagePlus, Loader2, Check, X, Minus, Plus } from 'lucide-react'
import { useAuth } from '../contexts/useAuth'
import NavBar from '../components/NavBar'
import {
  getBottlesByUser,
  addBottle,
  uploadBottleImage,
  linkBottleImage,
  lookupBarcode,
  reorderBottles,
} from '../api/bottlesApi'
import { getCollectionValue } from '../api/pricesApi'
import type { Bottle, SpiritCategory, AddBottlePayload, BarcodeLookup, BarcodeSuggestion, Product } from '../types'
import { BottleSvg, VirtualBarScene } from '../components/BarShelf'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { PHOTO_TYPES, arePhotos } from '../lib/bottlePhotos'
import BarcodeScannerDialog from '../components/BarcodeScannerDialog'
import BottleDetailPanel from '../components/BottleDetailPanel'
import DistillerySelect from '../components/DistillerySelect'
import ProductSelect from '../components/ProductSelect'
import VintageMismatch from '../components/VintageMismatch'
import { isYear, latestYear } from '../lib/productYears'
import { toBarcode } from '@/lib/barcode'
import { formatDate, formatMoney } from '@/lib/localeFormat'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Label } from '@/components/ui/label'
import { Card, CardContent } from '@/components/ui/card'
import { Separator } from '@/components/ui/separator'
import { Switch } from '@/components/ui/switch'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle } from '@/components/ui/sheet'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import type { TFn } from '@/lib/validation'

const CATEGORIES = Object.keys(CATEGORY_COLORS) as SpiritCategory[]
const CONDITIONS = ['Sealed', 'Opened', 'Empty'] as const

const TOGGLE_ON = 'data-[state=on]:border-primary data-[state=on]:bg-primary/10 data-[state=on]:text-primary'

const makeSchema = (t: TFn) =>
  z.object({
    name: z.string().trim().min(1, t('addBottle.nameRequired')),
    category: z.enum(['Whisky', 'Rum', 'Cognac', 'Vodka', 'Gin', 'Tequila', 'Brandy', 'Other']),
    condition: z.enum(['Sealed', 'Opened', 'Empty']),
    quantity: z.number().int().min(1, t('addBottle.quantityRange')).max(99, t('addBottle.quantityRange')),
    distilleryId: z.string().nullable(),
    age: z.string(),
    abv: z.string(),
    volume: z.string(),
    vintage: z.string().refine(v => v.trim() === '' || isYear(v.trim()), t('addBottle.vintageRange', { max: latestYear() })),
    isLimited: z.boolean(),
    description: z.string(),
  })

type Values = z.infer<ReturnType<typeof makeSchema>>

// Every headline stat counts physical bottles, so one entry contributes its whole stack.
const countBottles = (bottles: Bottle[], match?: (b: Bottle) => boolean) =>
  bottles.reduce((sum, b) => (match && !match(b) ? sum : sum + b.quantity), 0)

// A listed entry may offer only part of its stack, so this counts bottles actually on sale.
const countForSale = (bottles: Bottle[]) =>
  bottles.reduce((sum, b) => (b.isForSale ? sum + b.forSaleQuantity : sum), 0)

// The stepper buttons can only produce a valid value; typing can not either, so the form never
// holds a quantity the API would reject. Clearing the box falls back to a single bottle.
const clampQuantity = (raw: string) => {
  const n = Math.trunc(Number(raw))
  return Number.isFinite(n) ? Math.min(99, Math.max(1, n)) : 1
}

const identityKey = (name: string, category: string, age: string, volume: string) =>
  JSON.stringify([name.trim(), category, age.trim(), volume.trim()])

function StatItem({ value, label }: { value: number; label: string }) {
  return (
    <div>
      <div className="text-2xl font-semibold text-primary">{value}</div>
      <div className="text-xs uppercase tracking-wider text-muted-foreground">{label}</div>
    </div>
  )
}

/** `onAdded` hears of every bottle that was added, and whether its photo failed after that (#299). */
function AddBottlePanel({ onAdded }: { onAdded: (photoFailed: boolean) => void }) {
  const { t } = useTranslation()
  const schema = useMemo(() => makeSchema(t), [t])

  const form = useForm<Values>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: '',
      category: 'Whisky',
      condition: 'Sealed',
      quantity: 1,
      distilleryId: null,
      age: '',
      abv: '',
      volume: '',
      vintage: '',
      isLimited: false,
      description: '',
    },
  })

  const name = useWatch({ control: form.control, name: 'name' })
  const category = useWatch({ control: form.control, name: 'category' })
  const condition = useWatch({ control: form.control, name: 'condition' })
  const age = useWatch({ control: form.control, name: 'age' })
  const volume = useWatch({ control: form.control, name: 'volume' })
  const vintage = useWatch({ control: form.control, name: 'vintage' })
  // The name a "request vintage" gave the bottle (#59): saving it unlinked files the request.
  const [requestedName, setRequestedName] = useState<string | null>(null)
  // The vintage the form itself put in the field, from a product or a barcode's suggestion: unlike a typed one, the next
  // product clears it (#59).
  const filledVintage = useRef<string | null>(null)

  const [imageFile, setImageFile] = useState<File | null>(null)
  const [imagePreview, setImagePreview] = useState<string | null>(null)
  const [imageRefused, setImageRefused] = useState(false)
  const [productImageUrl, setProductImageUrl] = useState<string | null>(null)
  const [linkedProduct, setLinkedProduct] = useState<Product | null>(null)
  const [linkedIdentity, setLinkedIdentity] = useState<string | null>(null)
  const [linkSource, setLinkSource] = useState<'pick' | 'barcode' | null>(null)
  const [dropHover, setDropHover] = useState(false)
  const [barcode, setBarcode] = useState('')
  const [barcodeLoading, setBarcodeLoading] = useState(false)
  const [barcodeStatus, setBarcodeStatus] = useState<'idle' | 'found' | 'notFound' | 'invalid' | 'error'>('idle')
  // What the last barcode lookup answered: where from, how many collectors back it, and a suggestion's own fields.
  const [barcodeAnswer, setBarcodeAnswer] = useState<BarcodeLookup | null>(null)
  const [scannerOpen, setScannerOpen] = useState(false)

  // A picked link survives only while the identity fields still match the picked product —
  // editing name / category / age / volume drops it (derived, so programmatic edits count too).
  // A barcode link is an exact match on the code itself: it has no identity snapshot to drift
  // from, so only the chip X, a new pick, a new lookup or a change of the barcode clears it.
  const linkIsStale =
    linkSource === 'pick' &&
    linkedIdentity !== null &&
    identityKey(name, category, age, volume) !== linkedIdentity
  const activeProduct = linkIsStale ? null : linkedProduct
  const activeProductImageUrl = activeProduct ? productImageUrl : null
  const previewUrl =
    !activeProduct && productImageUrl !== null && imagePreview === productImageUrl
      ? null
      : imagePreview

  const clearProductLink = () => {
    setLinkedProduct(null)
    setLinkedIdentity(null)
    setLinkSource(null)
    setProductImageUrl(null)
    if (productImageUrl && imagePreview === productImageUrl) setImagePreview(null)
  }

  const handleImageChange = (file: File | null) => {
    if (!file) return
    // A photo the API would refuse is refused here: by then the bottle would already be in the bar (#299).
    const refused = !arePhotos([file])
    setImageRefused(refused)
    if (refused) return
    setImageFile(file)
    setProductImageUrl(null)
    // The browser's own `blob:` address has nothing to escape, so this changes nothing in it. CodeQL cannot tell, and
    // reports an address that comes from a chosen file as `js/xss-through-dom` unless it is escaped.
    setImagePreview(encodeURI(URL.createObjectURL(file)))
  }

  /**
   * Fills the form from a catalog product and links the bottle to it: a pick from the catalog, or the product a barcode
   * belongs to, which fills every field exactly like a pick (#120).
   */
  const applyProduct = (product: Product, source: 'pick' | 'barcode') => {
    const pickedAge = product.age != null ? String(product.age) : ''
    const pickedVolume = product.volumeMl != null ? String(product.volumeMl) : ''
    const pickImageUrl = product.imageUrl ?? null

    form.setValue('name', product.name)
    form.setValue('category', product.category)
    form.setValue('distilleryId', product.distilleryId ?? null)
    form.setValue('age', pickedAge)
    form.setValue('abv', product.abvPercent != null ? String(product.abvPercent) : '')
    form.setValue('volume', pickedVolume)
    // A vintage product is one year of distillation (#59). One without it clears the year the form filled before,
    // as every other field is replaced, and keeps a year the collector typed.
    const currentVintage = form.getValues('vintage').trim()
    if (product.vintageYear != null) {
      const productVintage = String(product.vintageYear)
      if (productVintage !== currentVintage) filledVintage.current = productVintage
      form.setValue('vintage', productVintage, { shouldValidate: true })
    } else if (filledVintage.current !== null && currentVintage === filledVintage.current) {
      filledVintage.current = null
      form.setValue('vintage', '', { shouldValidate: true })
    }

    setLinkedProduct(product)
    setLinkedIdentity(source === 'pick' ? identityKey(product.name, product.category, pickedAge, pickedVolume) : null)
    setLinkSource(source)

    // Every identification replaces the previous one wholesale — no image of an earlier
    // pick or barcode hit may survive. Only the collector's own upload outranks it.
    setProductImageUrl(pickImageUrl)
    if (!imageFile) setImagePreview(pickImageUrl)
  }

  const handleProductPick = (product: Product) => applyProduct(product, 'pick')

  // The barcode in the field is saved with the bottle, so a link that came from another barcode must not survive it.
  /**
   * Fills the form from other collectors' bottles of a barcode no catalog product has (#49). Nothing is linked: saving
   * files a product request, as for any bottle the catalog lacks.
   */
  const applySuggestion = (suggestion: BarcodeSuggestion) => {
    if (linkSource === 'barcode') clearProductLink()
    form.setValue('name', suggestion.name, { shouldValidate: true })
    form.setValue('category', suggestion.category)
    form.setValue('distilleryId', suggestion.distilleryId)
    form.setValue('age', suggestion.age != null ? String(suggestion.age) : '')
    form.setValue('abv', suggestion.abvPercent != null ? String(suggestion.abvPercent) : '')
    form.setValue('volume', suggestion.volumeMl != null ? String(suggestion.volumeMl) : '')
    filledVintage.current = suggestion.vintageYear != null ? String(suggestion.vintageYear) : null
    form.setValue('vintage', filledVintage.current ?? '', { shouldValidate: true })
  }

  const handleBarcodeChange = (value: string) => {
    setBarcode(value)
    setBarcodeStatus('idle')
    setBarcodeAnswer(null)
    if (linkSource === 'barcode') clearProductLink()
  }

  const handleBarcodeSearch = async (code = barcode.trim()) => {
    if (!code) return
    setBarcodeLoading(true)
    setBarcodeStatus('idle')
    setBarcodeAnswer(null)
    try {
      const answer = await lookupBarcode(code)
      if (answer.product) applyProduct(answer.product, 'barcode')
      else if (answer.suggestion) applySuggestion(answer.suggestion)
      setBarcodeAnswer(answer)
      setBarcodeStatus('found')
    } catch (error) {
      // A miss drops a link an earlier barcode made: saving would give this barcode to that product.
      if (linkSource === 'barcode') clearProductLink()
      const status = isAxiosError(error) ? error.response?.status : undefined
      setBarcodeStatus(status === 404 ? 'notFound' : status === 400 ? 'invalid' : 'error')
    } finally {
      setBarcodeLoading(false)
    }
  }

  const handleScanned = (code: string) => {
    setScannerOpen(false)
    setBarcode(code)
    handleBarcodeSearch(code)
  }

  const mutation = useMutation({
    mutationFn: async (payload: AddBottlePayload) => {
      const bottle = await addBottle(payload)
      // The bottle is in the bar from here on: a failed photo must not read as a failed adding, or a second try adds
      // the bottle twice (#299).
      try {
        if (imageFile) {
          await uploadBottleImage(bottle.id, imageFile)
        } else if (activeProduct && activeProductImageUrl) {
          await linkBottleImage(bottle.id, activeProduct.id)
        }
        return { photoFailed: false }
      } catch {
        return { photoFailed: true }
      }
    },
    onSuccess: ({ photoFailed }) => onAdded(photoFailed),
    onError: () => form.setError('root', { message: t('addBottle.error') }),
  })

  const onSubmit = (v: Values) => {
    const payload: AddBottlePayload = {
      name: v.name.trim(),
      distilleryId: v.distilleryId,
      productId: activeProduct?.id ?? null,
      // The form has no origin fields: a linked product gives them, or else a barcode's suggestion.
      country: activeProduct?.country ?? barcodeAnswer?.suggestion?.country ?? undefined,
      region: activeProduct?.region ?? barcodeAnswer?.suggestion?.region ?? undefined,
      category: v.category,
      condition: v.condition,
      quantity: v.quantity,
      isLimited: v.isLimited,
      age: v.age ? Number(v.age) : undefined,
      vintageYear: v.vintage.trim() ? Number(v.vintage.trim()) : undefined,
      abvPercent: v.abv ? Number(v.abv) : undefined,
      volumeMl: v.volume ? Number(v.volume) : undefined,
      // The bottle keeps the barcode in the field, found or not: picking the product after a miss teaches the
      // platform that barcode (#49).
      barcode: toBarcode(barcode),
      description: v.description.trim() || undefined,
    }
    mutation.mutate(payload)
  }

  return (
    <div className="space-y-5 px-6 pb-8">
      <div>
        <div
          onDragOver={e => { e.preventDefault(); setDropHover(true) }}
          onDragLeave={() => setDropHover(false)}
          onDrop={e => {
            e.preventDefault()
            setDropHover(false)
            const file = e.dataTransfer.files[0]
            if (file) handleImageChange(file)
          }}
          onClick={() => document.getElementById('bottle-image-input')?.click()}
          className={cn(
            'group relative flex h-44 cursor-pointer items-center justify-center overflow-hidden rounded-md border-2 border-dashed transition-colors',
            dropHover ? 'border-primary/70 bg-primary/5' : 'border-primary/25 bg-primary/[0.02]',
          )}
        >
          {previewUrl ? (
            <>
              <img src={previewUrl} alt="preview" className="size-full object-cover" />
              <div className="absolute inset-0 flex items-center justify-center bg-black/45 opacity-0 transition-opacity group-hover:opacity-100">
                <span className="text-xs font-medium uppercase tracking-wide text-primary">
                  {t('addBottle.changePhoto')}
                </span>
              </div>
            </>
          ) : (
            <div className="pointer-events-none text-center">
              <ImagePlus className="mx-auto mb-2 size-8 text-primary/50" />
              <div className="text-xs font-medium uppercase tracking-wide text-primary/70">
                {t('addBottle.uploadPhoto')}
              </div>
              <div className="text-xs text-muted-foreground">{t('addBottle.clickOrDrag')}</div>
            </div>
          )}
        </div>

        <input
          id="bottle-image-input"
          type="file"
          accept={PHOTO_TYPES.join(',')}
          className="hidden"
          onChange={e => {
            handleImageChange(e.target.files?.[0] ?? null)
            e.target.value = ''
          }}
        />
        {imageRefused && (
          <p role="alert" className="mt-2 text-sm text-destructive">
            {t('bottle.photoInvalid')}
          </p>
        )}

        <div className="mt-4 flex justify-center">
          <div className="w-[50px]">
            <BottleSvg category={category} condition={condition} />
          </div>
        </div>
      </div>

      <div className="space-y-2">
        {/* ProductSelect renders its own label — it owns the trigger id that htmlFor needs. */}
        <ProductSelect onSelect={handleProductPick} category={category} />
        {activeProduct && (
          <div className="flex items-center gap-2 rounded-md border border-primary/50 bg-primary/5 px-3 py-2 text-sm text-primary">
            <span className="min-w-0 flex-1 truncate">
              <span className="text-xs uppercase tracking-wide opacity-80">
                {t('products.linkedChip')}
              </span>{' '}
              {activeProduct.name}
            </span>
            <button
              type="button"
              aria-label={t('products.unlink')}
              onClick={clearProductLink}
              className="shrink-0 rounded-sm text-primary/70 transition-colors hover:text-primary"
            >
              <X className="size-3.5" />
            </button>
          </div>
        )}
      </div>

      <div className="space-y-2">
        <Label htmlFor="barcode-input">{t('addBottle.barcodeLookup')}</Label>
        <div className="flex gap-2">
          <Input
            id="barcode-input"
            value={barcode}
            onChange={e => handleBarcodeChange(e.target.value)}
            onKeyDown={e => {
              if (e.key === 'Enter') {
                e.preventDefault()
                handleBarcodeSearch()
              }
            }}
            placeholder={t('addBottle.barcodePlaceholder')}
            className="h-9 flex-1"
          />
          <Button
            type="button"
            variant="secondary"
            onClick={() => handleBarcodeSearch()}
            disabled={!barcode.trim() || barcodeLoading}
            className="h-9 shrink-0"
          >
            {barcodeLoading ? <Loader2 className="size-3.5 animate-spin" /> : t('addBottle.barcodeFind')}
          </Button>
          <Button
            type="button"
            variant="outline"
            onClick={() => setScannerOpen(true)}
            disabled={barcodeLoading}
            className="h-9 shrink-0"
          >
            <Camera className="size-3.5" />
            {t('addBottle.scanBarcode')}
          </Button>
        </div>
        <BarcodeScannerDialog open={scannerOpen} onOpenChange={setScannerOpen} onDetected={handleScanned} />
        {barcodeStatus === 'found' && barcodeAnswer && (
          <div
            role="status"
            className={cn(
              'flex items-start gap-1.5 rounded-md border px-3 py-2 text-sm',
              barcodeAnswer.source === 'Bottles'
                ? 'border-primary/30 bg-primary/5 text-primary'
                : 'border-success/40 bg-success/10 text-success',
            )}
          >
            {barcodeAnswer.source !== 'Bottles' && <Check className="mt-0.5 size-3.5 shrink-0" />}
            {barcodeAnswer.source === 'Catalog'
              ? t('addBottle.barcodeSuccess')
              : barcodeAnswer.source === 'Collectors'
                ? t('addBottle.barcodeFromCollectors', { count: barcodeAnswer.collectors })
                : t('addBottle.barcodeSuggested', { count: barcodeAnswer.collectors })}
          </div>
        )}
        {barcodeStatus === 'notFound' && (
          <p role="status" className="rounded-md border border-primary/30 bg-primary/5 px-3 py-2 text-sm text-primary">
            {t('addBottle.barcodeNotFound')}
          </p>
        )}
        {(barcodeStatus === 'invalid' || barcodeStatus === 'error') && (
          <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
            {t(barcodeStatus === 'invalid' ? 'addBottle.barcodeInvalid' : 'addBottle.barcodeError')}
          </div>
        )}
      </div>

      <Form {...form}>
        <form onSubmit={form.handleSubmit(onSubmit)} className="space-y-4">
          <FormField
            control={form.control}
            name="category"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('addBottle.category')}</FormLabel>
                <FormControl>
                  <ToggleGroup
                    type="single"
                    variant="outline"
                    value={field.value}
                    onValueChange={v => {
                      if (v) {
                        field.onChange(v)
                        form.setValue('distilleryId', null)
                      }
                    }}
                    className="grid w-full grid-cols-4 gap-2"
                  >
                    {CATEGORIES.map(cat => (
                      <ToggleGroupItem
                        key={cat}
                        value={cat}
                        className={cn('h-auto flex-col gap-1 py-2', TOGGLE_ON)}
                      >
                        <span className="size-2.5 rounded-full" style={{ background: CATEGORY_COLORS[cat].glass }} />
                        <span className="text-[11px]">{CATEGORY_COLORS[cat].label}</span>
                      </ToggleGroupItem>
                    ))}
                  </ToggleGroup>
                </FormControl>
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name="name"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('addBottle.name')}</FormLabel>
                <FormControl>
                  <Input className="h-9" placeholder={t('addBottle.namePlaceholder')} {...field} />
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name="distilleryId"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('addBottle.distillery')}</FormLabel>
                <DistillerySelect
                  value={field.value}
                  onChange={field.onChange}
                  category={category || undefined}
                  placeholder={t('addBottle.distilleryPlaceholder')}
                />
              </FormItem>
            )}
          />

          <div className="grid grid-cols-2 gap-3">
            <FormField
              control={form.control}
              name="age"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('addBottle.age')}</FormLabel>
                  <FormControl>
                    <Input type="number" min={0} max={100} className="h-9" {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="abv"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('addBottle.abv')}</FormLabel>
                  <FormControl>
                    <Input type="number" min={0} max={100} step="0.1" className="h-9" {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="volume"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('addBottle.volume')}</FormLabel>
                  <FormControl>
                    <Input type="number" min={0} className="h-9" {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
            <FormField
              control={form.control}
              name="vintage"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>{t('addBottle.vintage')}</FormLabel>
                  <FormControl>
                    <Input inputMode="numeric" maxLength={4} placeholder="1988" className="h-9" {...field} />
                  </FormControl>
                  <FormMessage />
                </FormItem>
              )}
            />
          </div>

          {activeProduct?.vintageYear != null && isYear(vintage.trim()) && Number(vintage.trim()) !== activeProduct.vintageYear && (
            <VintageMismatch
              product={{ id: activeProduct.id, name: activeProduct.name, vintageYear: activeProduct.vintageYear }}
              year={Number(vintage.trim())}
              onLink={handleProductPick}
              onRequest={newName => {
                clearProductLink()
                form.setValue('name', newName, { shouldValidate: true })
                setRequestedName(newName)
              }}
            />
          )}
          {requestedName !== null && !activeProduct && name.trim() === requestedName && (
            <p role="status" className="rounded-md border border-border bg-muted/40 px-3 py-2 text-sm text-muted-foreground">
              {t('addBottle.vintageRequested', { name: requestedName })}
            </p>
          )}

          <FormField
            control={form.control}
            name="condition"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('addBottle.condition')}</FormLabel>
                <FormControl>
                  <ToggleGroup
                    type="single"
                    variant="outline"
                    value={field.value}
                    onValueChange={v => { if (v) field.onChange(v) }}
                    className="grid w-full grid-cols-3 gap-2"
                  >
                    {CONDITIONS.map(cond => (
                      <ToggleGroupItem key={cond} value={cond} className={TOGGLE_ON}>
                        {t(`addBottle.condition${cond}`)}
                      </ToggleGroupItem>
                    ))}
                  </ToggleGroup>
                </FormControl>
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name="quantity"
            render={({ field }) => (
              <FormItem className="rounded-md border border-input p-3">
                <div className="flex flex-row items-center justify-between">
                  <div className="space-y-0.5">
                    <FormLabel>{t('addBottle.quantity')}</FormLabel>
                    <p className="text-xs text-muted-foreground">{t('addBottle.quantityHint')}</p>
                  </div>
                  <FormControl>
                    <div className="flex items-center gap-1">
                      <Button
                        type="button"
                        variant="outline"
                        size="icon"
                        className="size-8"
                        disabled={field.value <= 1}
                        aria-label={t('addBottle.quantityDecrease')}
                        onClick={() => field.onChange(Math.max(1, field.value - 1))}
                      >
                        <Minus className="size-3.5" />
                      </Button>
                      <Input
                        type="number"
                        min={1}
                        max={99}
                        className="h-8 w-14 text-center"
                        aria-label={t('addBottle.quantity')}
                        value={field.value}
                        onChange={e => field.onChange(clampQuantity(e.target.value))}
                      />
                      <Button
                        type="button"
                        variant="outline"
                        size="icon"
                        className="size-8"
                        disabled={field.value >= 99}
                        aria-label={t('addBottle.quantityIncrease')}
                        onClick={() => field.onChange(Math.min(99, field.value + 1))}
                      >
                        <Plus className="size-3.5" />
                      </Button>
                    </div>
                  </FormControl>
                </div>
                <FormMessage />
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name="isLimited"
            render={({ field }) => (
              <FormItem className="flex flex-row items-center justify-between rounded-md border border-input p-3">
                <FormLabel className="cursor-pointer">{t('addBottle.limited')}</FormLabel>
                <FormControl>
                  <Switch checked={field.value} onCheckedChange={field.onChange} />
                </FormControl>
              </FormItem>
            )}
          />

          <FormField
            control={form.control}
            name="description"
            render={({ field }) => (
              <FormItem>
                <FormLabel>{t('addBottle.description')}</FormLabel>
                <FormControl>
                  <Textarea rows={3} placeholder={t('addBottle.descriptionPlaceholder')} {...field} />
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />

          {form.formState.errors.root && (
            <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
              {form.formState.errors.root.message}
            </div>
          )}

          <Button type="submit" size="lg" className="h-10 w-full" disabled={mutation.isPending || mutation.isSuccess}>
            {mutation.isPending ? t('addBottle.submitting') : t('addBottle.submit')}
          </Button>
        </form>
      </Form>
    </div>
  )
}

export default function DashboardPage() {
  const { t, i18n } = useTranslation()
  const { user } = useAuth()
  const queryClient = useQueryClient()
  const [addOpen, setAddOpen] = useState(false)
  const [photoFailed, setPhotoFailed] = useState(false)
  const [selectedBottle, setSelectedBottle] = useState<Bottle | null>(null)
  const [activeCategory, setActiveCategory] = useState<SpiritCategory | null>(null)

  const { data: bottles = [], isLoading } = useQuery({
    queryKey: ['bottles', user?.id],
    queryFn: () => getBottlesByUser(user!.id),
    enabled: !!user?.id,
  })

  const { data: collectionValue } = useQuery({
    queryKey: ['collectionValue', user?.id],
    queryFn: getCollectionValue,
    enabled: !!user?.id,
  })

  const reorderMutation = useMutation({
    mutationFn: reorderBottles,
    onMutate: async (orderedIds: string[]) => {
      await queryClient.cancelQueries({ queryKey: ['bottles', user?.id] })
      const previous = queryClient.getQueryData<Bottle[]>(['bottles', user?.id])
      if (previous) {
        const byId = new Map(previous.map(b => [b.id, b]))
        queryClient.setQueryData(
          ['bottles', user?.id],
          orderedIds.map(id => byId.get(id)).filter((b): b is Bottle => b !== undefined),
        )
      }
      return { previous }
    },
    onError: (_error, _ids, context) => {
      if (context?.previous) queryClient.setQueryData(['bottles', user?.id], context.previous)
    },
    onSettled: () => {
      queryClient.invalidateQueries({ queryKey: ['bottles', user?.id] })
    },
  })

  // The message about the last bottle's photo ends with the next step: a new bottle, or opening one to add the photo.
  const openAddForm = () => {
    setPhotoFailed(false)
    setAddOpen(true)
  }

  const openBottle = (bottle: Bottle) => {
    setPhotoFailed(false)
    setSelectedBottle(bottle)
  }

  const asOfDate = useMemo(() => formatDate(new Date(), i18n.language), [i18n.language])

  const displayedBottles = useMemo(
    () => (activeCategory ? bottles.filter(b => b.category === activeCategory) : bottles),
    [bottles, activeCategory],
  )

  const categoryCounts = useMemo(
    () =>
      CATEGORIES.reduce((acc, cat) => {
        acc[cat] = countBottles(bottles, b => b.category === cat)
        return acc
      }, {} as Record<SpiritCategory, number>),
    [bottles],
  )

  return (
    <div className="min-h-screen text-foreground">
      <NavBar />

      <main className="mx-auto max-w-[1200px] px-6 py-10 sm:px-10">
        <div className="mb-8 flex flex-wrap items-end justify-between gap-4">
          <div>
            <div className="mb-2 text-xs uppercase tracking-widest text-muted-foreground">
              {t('dashboard.yourCollection')}
            </div>
            <h1 className="font-heading text-3xl font-bold text-primary sm:text-4xl">
              {t('dashboard.virtualBar')}
            </h1>
            <div className="mt-1.5 text-lg italic text-primary/90">
              {bottles.length === 0
                ? t('dashboard.collectionAwaits')
                : t('dashboard.bottlesInCollection', { count: countBottles(bottles) })}
            </div>
          </div>

          <Button onClick={openAddForm}>{t('dashboard.addBottle')}</Button>
        </div>

        {photoFailed && (
          <div
            role="alert"
            className="mb-8 rounded-md border border-destructive/40 bg-card px-4 py-3 text-sm text-destructive"
          >
            {t('addBottle.photoFailed')}
          </div>
        )}

        {bottles.length > 0 && (
          <Card className="mb-8">
            <CardContent className="flex flex-wrap items-center gap-6 px-6 py-4">
              <StatItem value={countBottles(bottles)} label={t('dashboard.totalBottles')} />
              <Separator orientation="vertical" className="h-10" />
              <StatItem
                value={countBottles(bottles, b => b.condition === 'Sealed')}
                label={t('dashboard.sealed')}
              />
              <Separator orientation="vertical" className="h-10" />
              <StatItem value={countForSale(bottles)} label={t('dashboard.forSale')} />
              <Separator orientation="vertical" className="h-10" />
              <StatItem value={countBottles(bottles, b => b.isLimited)} label={t('dashboard.limited')} />
            </CardContent>
          </Card>
        )}

        {bottles.length > 0 && collectionValue && (
          <Card className="mb-8">
            <CardContent className="flex flex-wrap items-end justify-between gap-4 px-6 py-5">
              <div>
                <div className="mb-1 text-xs uppercase tracking-wider text-muted-foreground">
                  {t('collectionValue.title')}
                </div>
                <div className="font-heading text-3xl font-bold text-primary">
                  {collectionValue.totalValue > 0
                    ? formatMoney(collectionValue.totalValue, collectionValue.currency, i18n.language)
                    : t('collectionValue.empty')}
                </div>
                <div className="mt-1 text-xs italic text-muted-foreground">
                  {t('collectionValue.sealedOnly')} · {t('collectionValue.indicative')}
                </div>
              </div>
              <div className="text-right text-xs text-muted-foreground">
                <div>
                  {t('collectionValue.priced', {
                    priced: collectionValue.pricedCount,
                    total: collectionValue.totalCount,
                  })}
                </div>
                <div className="mt-1">{t('collectionValue.asOf', { date: asOfDate })}</div>
              </div>
            </CardContent>
          </Card>
        )}

        {isLoading && (
          <div className="animate-[shimmer_1.6s_ease-in-out_infinite] py-20 text-center text-xs uppercase tracking-widest text-primary">
            {t('dashboard.loading')}
          </div>
        )}

        {!isLoading && bottles.length > 0 && (
          <VirtualBarScene
            bottles={displayedBottles}
            onSelect={openBottle}
            onReorder={activeCategory ? undefined : ids => reorderMutation.mutate(ids)}
          />
        )}

        {bottles.length > 0 && (
          <ToggleGroup
            type="single"
            variant="outline"
            value={activeCategory ?? 'all'}
            onValueChange={v => setActiveCategory(!v || v === 'all' ? null : (v as SpiritCategory))}
            className="mt-7 flex w-full flex-wrap justify-start gap-2"
          >
            <ToggleGroupItem value="all" className={TOGGLE_ON}>
              {t('marketplace.allCategories')}
              <span className="ml-1.5 opacity-70">{countBottles(bottles)}</span>
            </ToggleGroupItem>
            {CATEGORIES.filter(c => categoryCounts[c] > 0).map(cat => (
              <ToggleGroupItem key={cat} value={cat} className={TOGGLE_ON}>
                {CATEGORY_COLORS[cat].label}
                <span className="ml-1.5 opacity-70">{categoryCounts[cat]}</span>
              </ToggleGroupItem>
            ))}
          </ToggleGroup>
        )}

        {bottles.length === 0 && !isLoading && (
          <div className="animate-[fadeInUp_0.6s_ease-out] py-16 text-center">
            <div className="mb-4 text-xs uppercase tracking-widest text-primary">
              {t('dashboard.emptyTitle')}
            </div>
            <p className="mx-auto mb-7 max-w-sm text-xl italic text-primary/90">
              {t('dashboard.emptySubtitle')}
            </p>
            <Button variant="outline" onClick={openAddForm}>
              {t('dashboard.emptyButton')}
            </Button>
          </div>
        )}
      </main>

      <Sheet open={addOpen} onOpenChange={setAddOpen}>
        <SheetContent
          side="right"
          className="overflow-y-auto data-[side=right]:w-full data-[side=right]:sm:max-w-[480px]"
        >
          <SheetHeader>
            <SheetTitle>{t('addBottle.title')}</SheetTitle>
            <SheetDescription className="sr-only">{t('addBottle.title')}</SheetDescription>
          </SheetHeader>
          <AddBottlePanel
            onAdded={photoFailed => {
              queryClient.invalidateQueries({ queryKey: ['bottles', user?.id] })
              // The value card's counts are physical bottles, so a new stack moves them too.
              queryClient.invalidateQueries({ queryKey: ['collectionValue', user?.id] })
              // An unmatched bottle files a catalog request server-side — refresh "My requests".
              queryClient.invalidateQueries({ queryKey: ['productRequests', 'mine'] })
              setPhotoFailed(photoFailed)
              setAddOpen(false)
            }}
          />
        </SheetContent>
      </Sheet>

      {selectedBottle && user && (
        <BottleDetailPanel
          bottle={bottles.find(b => b.id === selectedBottle.id) ?? selectedBottle}
          userId={user.id}
          currentUserId={user.id}
          onClose={() => setSelectedBottle(null)}
          onDelete={() => {
            queryClient.invalidateQueries({ queryKey: ['bottles', user.id] })
            queryClient.invalidateQueries({ queryKey: ['collectionValue', user.id] })
            setSelectedBottle(null)
          }}
        />
      )}
    </div>
  )
}
