import { useId, useMemo, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import type { AxiosError } from 'axios'
import { Camera, Heart, X, ChevronDown, ChevronUp, Minus, Plus, Gavel, ImagePlus } from 'lucide-react'
import {
  toggleBottleLike,
  getBottleComments,
  addBottleComment,
  deleteBottleComment,
  listBottleForSale,
  unlistBottleFromSale,
  removeBottle,
  updateBottle,
  uploadBottleImage,
  deleteBottleImage,
} from '../api/bottlesApi'
import { createOffer } from '../api/offersApi'
import { getBottleEstimate } from '../api/pricesApi'
import { getReviews, addReview, updateReview, deleteReview } from '../api/reviewsApi'
import { useAuth } from '../contexts/useAuth'
import type { Bottle, BottleReview, FlavorTag, ReviewPayload, UpdateBottlePayload } from '../types'
import BarcodeScannerDialog from './BarcodeScannerDialog'
import StartAuctionDialog from './auctions/StartAuctionDialog'
import PhotoLightbox from './PhotoLightbox'
import PriceEstimateView from './PriceEstimateView'
import ReviewsAggregate from './reviews/ReviewsAggregate'
import ReviewCard from './reviews/ReviewCard'
import RatingSummaryBadge from './ratings/RatingSummaryBadge'
import { useUserRatings } from './ratings/useUserRatings'
import { BottleSvg } from './BarShelf'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { PHOTO_TYPES, arePhotos, isOnSale, isPhotoRequired, orderedPhotos } from '../lib/bottlePhotos'
import { CURRENCIES, DEFAULT_CURRENCY, formCurrency } from '../lib/currencies'
import { NOTE_FIELDS, formatRelativeTime, hasAnyNote } from '../lib/reviewFormat'
import type { NoteField } from '../lib/reviewFormat'
import { toBarcode } from '@/lib/barcode'
import { formatMoney, formatNumber } from '@/lib/localeFormat'
import { withBrand } from '@/lib/productName'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import { Badge } from '@/components/ui/badge'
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
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/ui/select'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'

const QUICK_SCORES = [70, 80, 85, 90, 95]

const FLAVOR_TAGS: FlavorTag[] = [
  'Smoky', 'Peaty', 'Medicinal', 'Maritime', 'Vanilla', 'Caramel', 'Toffee',
  'Honey', 'Chocolate', 'Coffee', 'Nutty', 'Malty', 'Creamy', 'Fruity',
  'Citrus', 'TropicalFruit', 'DriedFruit', 'Berry', 'Floral', 'Herbal',
  'Grassy', 'Spicy', 'Pepper', 'Cinnamon', 'Oak', 'Sherry', 'Leather', 'Tobacco',
]

function LikesSection({ bottle, userId }: { bottle: Bottle; userId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const mutation = useMutation({
    mutationFn: () => toggleBottleLike(bottle.id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['bottles', userId] })
    },
  })

  const liked = bottle.likedByMe

  return (
    <div className="mt-1 flex items-center gap-3 border-t border-primary/10 pt-6">
      <Button
        variant="ghost"
        onClick={() => mutation.mutate()}
        disabled={mutation.isPending}
        aria-label={liked ? 'Unlike' : 'Like'}
        className="gap-2 px-2"
      >
        <Heart className={cn('size-5', liked ? 'fill-primary text-primary' : 'text-primary')} />
        <span className="text-sm">{t('bottle.likes', { count: bottle.likesCount })}</span>
      </Button>
    </div>
  )
}

function CommentsSection({ bottle, currentUserId }: { bottle: Bottle; currentUserId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [draft, setDraft] = useState('')

  const { data: comments = [], isLoading, isError } = useQuery({
    queryKey: ['comments', bottle.id],
    queryFn: () => getBottleComments(bottle.id),
  })

  const addMutation = useMutation({
    mutationFn: (content: string) => addBottleComment(bottle.id, content),
    onSuccess: () => {
      setDraft('')
      queryClient.invalidateQueries({ queryKey: ['comments', bottle.id] })
      queryClient.invalidateQueries({ queryKey: ['bottles', bottle.userId] })
    },
  })

  const deleteMutation = useMutation({
    mutationFn: (commentId: string) => deleteBottleComment(bottle.id, commentId),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['comments', bottle.id] })
      queryClient.invalidateQueries({ queryKey: ['bottles', bottle.userId] })
    },
  })

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    const content = draft.trim()
    if (!content) return
    addMutation.mutate(content)
  }

  return (
    <div className="mt-6 border-t border-primary/10 pt-6">
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('bottle.comments')}
      </div>

      <div className="flex max-h-80 flex-col gap-3.5 overflow-y-auto">
        {isLoading && <div className="text-sm text-muted-foreground">{t('bottle.loadingComments')}</div>}

        {isError && <div className="text-sm text-destructive">{t('bottle.errorComments')}</div>}

        {!isLoading && !isError && comments.length === 0 && (
          <div className="text-sm italic text-muted-foreground">{t('bottle.noComments')}</div>
        )}

        {!isLoading && !isError &&
          comments.map(comment => (
            <div key={comment.id} className="flex flex-col gap-1">
              <div className="flex items-baseline justify-between gap-2">
                <div className="flex items-baseline gap-2">
                  <span className="text-sm font-medium text-primary">{comment.userDisplayName}</span>
                  <span className="text-xs text-muted-foreground">
                    {formatRelativeTime(comment.createdAt, t)}
                  </span>
                </div>
                {comment.userId === currentUserId && (
                  <Button
                    variant="ghost"
                    size="icon-xs"
                    onClick={() => deleteMutation.mutate(comment.id)}
                    disabled={deleteMutation.isPending}
                    aria-label="Delete comment"
                  >
                    <X className="size-3.5" />
                  </Button>
                )}
              </div>
              <p className="text-sm leading-relaxed text-foreground">{comment.content}</p>
            </div>
          ))}
      </div>

      <form onSubmit={handleSubmit} className="mt-4">
        <Textarea
          value={draft}
          onChange={e => setDraft(e.target.value)}
          rows={2}
          placeholder={t('bottle.commentPlaceholder')}
          className="mb-2.5"
        />
        {addMutation.isError && (
          <div className="mb-2.5 text-sm text-destructive">{t('bottle.errorComment')}</div>
        )}
        <Button type="submit" size="sm" disabled={addMutation.isPending || !draft.trim()}>
          {addMutation.isPending ? t('bottle.posting') : t('bottle.post')}
        </Button>
      </form>
    </div>
  )
}

function ReviewForm({ bottle, existing }: { bottle: Bottle; existing: BottleReview | null }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const [score, setScore] = useState(existing ? String(existing.score) : '')
  const [notes, setNotes] = useState<Record<NoteField, string>>({
    nose: existing?.nose ?? '',
    palate: existing?.palate ?? '',
    finish: existing?.finish ?? '',
    summary: existing?.summary ?? '',
  })
  const [flavors, setFlavors] = useState<FlavorTag[]>(existing?.flavors ?? [])
  const [notesOpen, setNotesOpen] = useState(existing != null && hasAnyNote(existing))
  const [error, setError] = useState<string | null>(null)

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['reviews', bottle.id] })
    queryClient.invalidateQueries({ queryKey: ['bottles', bottle.userId] })
    queryClient.invalidateQueries({ queryKey: ['marketplace'] })
  }

  const buildPayload = (): ReviewPayload => ({
    score: Number(score),
    nose: notes.nose.trim() || null,
    palate: notes.palate.trim() || null,
    finish: notes.finish.trim() || null,
    summary: notes.summary.trim() || null,
    flavors: flavors.length > 0 ? flavors : null,
  })

  const saveMutation = useMutation({
    mutationFn: () =>
      existing
        ? updateReview(bottle.id, existing.id, buildPayload())
        : addReview(bottle.id, buildPayload()),
    onSuccess: () => {
      setError(null)
      invalidate()
    },
    onError: (err: unknown) => {
      const status = (err as AxiosError).response?.status
      if (status === 409) {
        setError(t('reviews.alreadyReviewed'))
        queryClient.invalidateQueries({ queryKey: ['reviews', bottle.id] })
      } else {
        setError(t('reviews.saveError'))
      }
    },
  })

  const deleteMutation = useMutation({
    mutationFn: () => (existing ? deleteReview(bottle.id, existing.id) : Promise.resolve()),
    onSuccess: invalidate,
    onError: () => setError(t('reviews.saveError')),
  })

  const scoreNum = Number(score)
  const scoreValid = score !== '' && Number.isInteger(scoreNum) && scoreNum >= 0 && scoreNum <= 100
  const atMax = flavors.length >= 5

  const toggleFlavor = (flavor: FlavorTag) => {
    setFlavors(prev =>
      prev.includes(flavor) ? prev.filter(f => f !== flavor) : prev.length >= 5 ? prev : [...prev, flavor],
    )
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!scoreValid || saveMutation.isPending) return
    saveMutation.mutate()
  }

  return (
    <form onSubmit={handleSubmit} className="mb-5 rounded-md border border-primary/15 bg-primary/[0.04] p-4">
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {existing ? t('reviews.edit') : t('reviews.write')}
      </div>

      <div className="mb-4">
        <div className="mb-1.5 text-xs uppercase tracking-wide text-muted-foreground">
          {t('reviews.scoreLabel')}
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Input
            type="number"
            min={0}
            max={100}
            step={1}
            value={score}
            onChange={e => setScore(e.target.value)}
            aria-label={t('reviews.scoreLabel')}
            className="h-9 w-24"
          />
          <div className="flex flex-wrap gap-1.5">
            {QUICK_SCORES.map(quick => (
              <button
                key={quick}
                type="button"
                aria-pressed={scoreNum === quick}
                onClick={() => setScore(String(quick))}
                className={cn(
                  'rounded-md border px-2.5 py-1 text-xs transition-colors',
                  scoreNum === quick
                    ? 'border-primary bg-primary/15 text-primary'
                    : 'border-border text-muted-foreground hover:border-primary/40',
                )}
              >
                {quick}
              </button>
            ))}
          </div>
        </div>
      </div>

      <div className="mb-4">
        <button
          type="button"
          aria-expanded={notesOpen}
          onClick={() => setNotesOpen(open => !open)}
          className="mb-2 flex items-center gap-1.5 text-xs font-medium uppercase tracking-wide text-primary"
        >
          {notesOpen ? <ChevronUp className="size-3.5" /> : <ChevronDown className="size-3.5" />}
          {t('reviews.tastingNoteToggle')}
        </button>
        {notesOpen && (
          <div className="flex flex-col gap-3">
            {NOTE_FIELDS.map(field => (
              <div key={field}>
                <div className="mb-1 text-xs uppercase tracking-wide text-muted-foreground">
                  {t(`reviews.${field}`)}
                </div>
                <Textarea
                  rows={2}
                  maxLength={2000}
                  value={notes[field]}
                  onChange={e => setNotes(prev => ({ ...prev, [field]: e.target.value }))}
                />
              </div>
            ))}
          </div>
        )}
      </div>

      <div className="mb-4">
        <div className="mb-2 flex items-center gap-2 text-xs uppercase tracking-wide text-muted-foreground">
          <span>{t('reviews.flavorsLabel')}</span>
          <span className="text-primary/70">{t('reviews.flavorsMax')}</span>
        </div>
        <div className="flex flex-wrap gap-1.5">
          {FLAVOR_TAGS.map(flavor => {
            const selected = flavors.includes(flavor)
            return (
              <button
                key={flavor}
                type="button"
                onClick={() => toggleFlavor(flavor)}
                disabled={!selected && atMax}
                aria-pressed={selected}
                className={cn(
                  'rounded-full border px-2.5 py-1 text-xs transition-colors',
                  selected
                    ? 'border-primary bg-primary/15 text-primary'
                    : 'border-border text-muted-foreground hover:border-primary/40 disabled:cursor-not-allowed disabled:opacity-40 disabled:hover:border-border',
                )}
              >
                {t(`flavors.${flavor}`)}
              </button>
            )
          })}
        </div>
      </div>

      {error && <div className="mb-3 text-sm text-destructive">{error}</div>}

      <div className="flex flex-wrap items-center gap-2">
        <Button type="submit" size="sm" disabled={!scoreValid || saveMutation.isPending}>
          {saveMutation.isPending ? '···' : t('reviews.save')}
        </Button>

        {existing && (
          <AlertDialog>
            <AlertDialogTrigger asChild>
              <Button
                type="button"
                variant="outline"
                size="sm"
                className="border-destructive/40 text-destructive hover:bg-destructive/10"
              >
                {t('reviews.delete')}
              </Button>
            </AlertDialogTrigger>
            <AlertDialogContent>
              <AlertDialogHeader>
                <AlertDialogTitle>{t('reviews.delete')}</AlertDialogTitle>
                <AlertDialogDescription>{t('reviews.deleteConfirm')}</AlertDialogDescription>
              </AlertDialogHeader>
              <AlertDialogFooter>
                <AlertDialogCancel disabled={deleteMutation.isPending}>
                  {t('reviews.cancel')}
                </AlertDialogCancel>
                <AlertDialogAction
                  variant="destructive"
                  className="bg-destructive text-white hover:bg-destructive/90 dark:bg-destructive dark:hover:bg-destructive/90"
                  disabled={deleteMutation.isPending}
                  onClick={e => {
                    e.preventDefault()
                    deleteMutation.mutate()
                  }}
                >
                  {t('reviews.delete')}
                </AlertDialogAction>
              </AlertDialogFooter>
            </AlertDialogContent>
          </AlertDialog>
        )}
      </div>
    </form>
  )
}

function ReviewsSection({ bottle }: { bottle: Bottle }) {
  const { t } = useTranslation()
  const { isAuthenticated } = useAuth()

  const { data: summary, isLoading, isError } = useQuery({
    queryKey: ['reviews', bottle.id],
    queryFn: () => getReviews(bottle.id),
  })

  const otherReviews = summary
    ? summary.reviews.filter(review => review.id !== summary.myReview?.id)
    : []

  return (
    <div className="mt-6 border-t border-primary/10 pt-6">
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('reviews.title')}
      </div>

      {isLoading && <div className="text-sm text-muted-foreground">{t('reviews.loading')}</div>}

      {isError && <div className="text-sm text-destructive">{t('reviews.error')}</div>}

      {summary && (
        <>
          <ReviewsAggregate
            averageScore={summary.averageScore}
            reviewsCount={summary.reviewsCount}
            topFlavors={summary.topFlavors}
          />

          {isAuthenticated && (
            <ReviewForm key={summary.myReview?.id ?? 'new'} bottle={bottle} existing={summary.myReview} />
          )}

          {otherReviews.length > 0 && (
            <div className="flex flex-col gap-3">
              {otherReviews.map(review => (
                <ReviewCard key={review.id} review={review} />
              ))}
            </div>
          )}
        </>
      )}
    </div>
  )
}

/**
 * The bottle as an update must send it. UpdateBottleAsync assigns every field from the request, so a change of one
 * field still has to echo the bottle back in full: anything omitted would be wiped, a null productId would silently
 * unlink it from the catalog, and a null barcode would clear it.
 */
function echoBottle(bottle: Bottle): UpdateBottlePayload {
  return {
    name: bottle.name,
    distilleryId: bottle.distilleryId,
    productId: bottle.productId ?? null,
    region: bottle.region,
    country: bottle.country,
    category: bottle.category,
    age: bottle.age,
    vintageYear: bottle.vintageYear,
    abvPercent: bottle.abvPercent,
    volumeMl: bottle.volumeMl,
    barcode: bottle.barcode ?? null,
    condition: bottle.condition,
    quantity: bottle.quantity,
    description: bottle.description,
    isLimited: bottle.isLimited,
  }
}

function QuantitySection({ bottle, userId }: { bottle: Bottle; userId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const mutation = useMutation({
    mutationFn: (quantity: number) => updateBottle(bottle.id, { ...echoBottle(bottle), quantity }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['bottles', userId] })
      queryClient.invalidateQueries({ queryKey: ['collectionValue', userId] })
    },
  })

  return (
    <div className="mb-5 rounded-md border border-primary/15 bg-primary/[0.04] p-4">
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('bottle.quantityLabel')}
      </div>

      <div className="flex flex-wrap items-center justify-between gap-3">
        <span className="font-heading text-xl font-semibold text-primary">
          {t('bottle.quantityOwned', { count: bottle.quantity })}
        </span>
        <div className="flex items-center gap-1">
          <Button
            variant="outline"
            size="icon"
            className="size-8"
            disabled={mutation.isPending || bottle.quantity <= Math.max(1, bottle.forSaleQuantity + bottle.reservedQuantity)}
            aria-label={t('addBottle.quantityDecrease')}
            onClick={() => mutation.mutate(bottle.quantity - 1)}
          >
            <Minus className="size-3.5" />
          </Button>
          <span className="w-9 text-center font-heading text-base text-foreground">
            {mutation.isPending ? '···' : bottle.quantity}
          </span>
          <Button
            variant="outline"
            size="icon"
            className="size-8"
            disabled={mutation.isPending || bottle.quantity >= 99}
            aria-label={t('addBottle.quantityIncrease')}
            onClick={() => mutation.mutate(bottle.quantity + 1)}
          >
            <Plus className="size-3.5" />
          </Button>
        </div>
      </div>

      {bottle.forSaleQuantity > 0 && (
        <div className="mt-2.5 text-xs text-muted-foreground">
          {t('bottle.quantityLockedByListing', { forSale: bottle.forSaleQuantity })}
        </div>
      )}

      {bottle.reservedQuantity > 0 && (
        <div className="mt-2.5 text-xs text-muted-foreground">
          {t('bottle.quantityReserved', { count: bottle.reservedQuantity })}
        </div>
      )}

      {mutation.isError && (
        <div className="mt-2.5 text-sm text-destructive">{t('bottle.errorQuantity')}</div>
      )}
    </div>
  )
}

/**
 * The owner's barcode of the bottle (#49): typed or scanned. A bottle added before barcodes were kept gets one only
 * this way, from the bottle itself; saving it on a bottle linked to the catalog also teaches the platform the
 * barcode of that product.
 */
function BarcodeSection({ bottle, userId }: { bottle: Bottle; userId: string }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const inputId = useId()
  const [value, setValue] = useState(bottle.barcode ?? '')
  const [invalid, setInvalid] = useState(false)
  const [scannerOpen, setScannerOpen] = useState(false)

  const mutation = useMutation({
    mutationFn: (barcode: string | null) => updateBottle(bottle.id, { ...echoBottle(bottle), barcode }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['bottles', userId] })
      queryClient.invalidateQueries({ queryKey: ['collectionValue', userId] })
    },
  })

  // An empty field clears the barcode; anything else must be 8 to 14 digits, or the API refuses it.
  const save = (raw: string) => {
    const trimmed = raw.trim()
    const barcode = toBarcode(trimmed)
    if (trimmed && !barcode) {
      setInvalid(true)
      return
    }
    setInvalid(false)
    mutation.mutate(barcode ?? null)
  }

  const unchanged = value.trim() === (bottle.barcode ?? '')

  return (
    <div className="mb-5 rounded-md border border-primary/15 bg-primary/[0.04] p-4">
      <label htmlFor={inputId} className="mb-3 block text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('bottle.barcode')}
      </label>
      {!bottle.barcode && <p className="mb-2.5 text-sm text-muted-foreground">{t('bottle.noBarcode')}</p>}

      <form
        className="flex flex-wrap gap-2"
        onSubmit={e => {
          e.preventDefault()
          save(value)
        }}
      >
        <Input
          id={inputId}
          value={value}
          inputMode="numeric"
          placeholder={t('addBottle.barcodePlaceholder')}
          className="h-9 min-w-0 flex-1"
          onChange={e => {
            setValue(e.target.value)
            setInvalid(false)
            mutation.reset()
          }}
        />
        <Button type="submit" variant="secondary" className="h-9" disabled={mutation.isPending || unchanged}>
          {t('bottle.saveBarcode')}
        </Button>
        <Button
          type="button"
          variant="outline"
          className="h-9"
          disabled={mutation.isPending}
          onClick={() => setScannerOpen(true)}
        >
          <Camera className="size-3.5" />
          {t('addBottle.scanBarcode')}
        </Button>
      </form>
      <BarcodeScannerDialog
        open={scannerOpen}
        onOpenChange={setScannerOpen}
        onDetected={barcode => {
          setScannerOpen(false)
          setValue(barcode)
          save(barcode)
        }}
      />

      {invalid && (
        <p role="alert" className="mt-2.5 text-sm text-destructive">
          {t('addBottle.barcodeInvalid')}
        </p>
      )}
      {mutation.isSuccess && (
        <p role="status" className="mt-2.5 text-sm text-success">
          {t('bottle.barcodeSaved')}
        </p>
      )}
      {mutation.isError && (
        <p role="alert" className="mt-2.5 text-sm text-destructive">
          {t('bottle.errorBarcode')}
        </p>
      )}
    </div>
  )
}

/**
 * The owner's photos of the bottle (#237): each opens full size and can be removed, after a question, and "Добави
 * снимки" uploads several at once, one request each. A sale needs a photo, so the last photo of a bottle for sale or
 * on auction stays: the section says so instead of offering its removal.
 */
function PhotosSection({ bottle, userId, onOpen }: { bottle: Bottle; userId: string; onOpen: (index: number) => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const inputRef = useRef<HTMLInputElement>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const photos = orderedPhotos(bottle.images)
  const keepsLast = isOnSale(bottle) && photos.length === 1

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['bottles', userId] })
    queryClient.invalidateQueries({ queryKey: ['marketplace'] })
    queryClient.invalidateQueries({ queryKey: ['auctions'] })
  }

  const uploadMutation = useMutation({
    mutationFn: async (files: File[]) => {
      for (const file of files) await uploadBottleImage(bottle.id, file)
    },
    onError: () => setProblem(t('bottle.photoUploadFailed')),
    onSettled: invalidate,
  })

  const removeMutation = useMutation({
    mutationFn: (imageId: string) => deleteBottleImage(bottle.id, imageId),
    onError: error => setProblem(t(isPhotoRequired(error) ? 'bottle.keepLastPhoto' : 'bottle.photoRemoveFailed')),
    onSuccess: invalidate,
  })

  const pick = (files: File[]) => {
    setProblem(null)
    if (files.length === 0) return
    if (!arePhotos(files)) {
      setProblem(t('bottle.photoInvalid'))
      return
    }
    uploadMutation.mutate(files)
  }

  return (
    <div className="mb-5 rounded-md border border-primary/15 bg-primary/[0.04] p-4">
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('bottle.photosLabel')}
      </div>

      {photos.length === 0 ? (
        <p className="mb-3 text-sm text-muted-foreground">{t('bottle.noPhotos')}</p>
      ) : (
        <ul className="mb-3 flex flex-wrap gap-2">
          {photos.map((photo, index) => (
            <li key={photo.id} className="relative">
              <button
                type="button"
                onClick={() => onOpen(index)}
                aria-label={t('photos.open', { number: index + 1 })}
                className="block size-20 overflow-hidden rounded border border-primary/15 transition-colors hover:border-primary/60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
              >
                <img src={photo.url} alt="" className="size-full object-cover" />
              </button>
              {index === 0 && (
                <span className="pointer-events-none absolute inset-x-0 bottom-0 bg-background/80 py-0.5 text-center text-[10px] uppercase tracking-wide text-primary">
                  {t('bottle.coverPhoto')}
                </span>
              )}
              {!keepsLast && (
                <AlertDialog>
                  <AlertDialogTrigger asChild>
                    <Button
                      variant="ghost"
                      size="icon"
                      disabled={removeMutation.isPending}
                      aria-label={t('bottle.removePhoto', { number: index + 1 })}
                      className="absolute -top-2 -right-2 size-6 rounded-full bg-background/90 text-destructive hover:bg-background hover:text-destructive"
                    >
                      <X className="size-3.5" />
                    </Button>
                  </AlertDialogTrigger>
                  <AlertDialogContent>
                    <AlertDialogHeader>
                      <AlertDialogTitle>{t('bottle.removePhotoConfirm')}</AlertDialogTitle>
                      <AlertDialogDescription>{t('bottle.removePhotoText')}</AlertDialogDescription>
                    </AlertDialogHeader>
                    <AlertDialogFooter>
                      <AlertDialogCancel>{t('bottle.keepPhoto')}</AlertDialogCancel>
                      <AlertDialogAction
                        variant="destructive"
                        className="bg-destructive text-white hover:bg-destructive/90 dark:bg-destructive dark:hover:bg-destructive/90"
                        onClick={() => {
                          setProblem(null)
                          removeMutation.mutate(photo.id)
                        }}
                      >
                        {t('bottle.removePhotoAction')}
                      </AlertDialogAction>
                    </AlertDialogFooter>
                  </AlertDialogContent>
                </AlertDialog>
              )}
            </li>
          ))}
        </ul>
      )}

      <input
        ref={inputRef}
        type="file"
        multiple
        accept={PHOTO_TYPES.join(',')}
        className="hidden"
        data-testid="bottle-photo-input"
        onChange={event => {
          pick(Array.from(event.target.files ?? []))
          event.target.value = ''
        }}
      />
      <Button variant="outline" size="sm" onClick={() => inputRef.current?.click()} disabled={uploadMutation.isPending}>
        <ImagePlus className="size-4" />
        {uploadMutation.isPending ? t('bottle.uploadingPhotos') : t('bottle.addPhotos')}
      </Button>

      {keepsLast && <p className="mt-2 text-xs text-muted-foreground">{t('bottle.keepLastPhoto')}</p>}
      {problem && (
        <p role="alert" className="mt-2 text-sm text-destructive">
          {problem}
        </p>
      )}
    </div>
  )
}

function SaleSection({ bottle, userId }: { bottle: Bottle; userId: string }) {
  const { t, i18n } = useTranslation()
  const queryClient = useQueryClient()
  const [price, setPrice] = useState(bottle.askingPrice?.toString() ?? '')
  const [currency, setCurrency] = useState(formCurrency(bottle.currency))
  // Default to one bottle even on a stack: offering more than intended is the costlier mistake.
  const [saleQuantity, setSaleQuantity] = useState(1)
  const isStack = bottle.quantity > 1
  // Bottles reserved for buyers (#130) cannot go on sale again.
  const freeQuantity = bottle.quantity - bottle.reservedQuantity

  const invalidate = () => {
    queryClient.invalidateQueries({ queryKey: ['bottles', userId] })
    queryClient.invalidateQueries({ queryKey: ['marketplace'] })
  }

  const listMutation = useMutation({
    mutationFn: () => listBottleForSale(bottle.id, Number(price), currency, saleQuantity),
    onSuccess: invalidate,
  })
  // A sale needs a photo of the bottle (#237): the API refuses the listing without one.
  const needsPhoto = bottle.images.length === 0

  const unlistMutation = useMutation({
    mutationFn: () => unlistBottleFromSale(bottle.id),
    onSuccess: invalidate,
  })

  return (
    <div
      className={cn(
        'mb-5 rounded-md border p-4',
        bottle.isForSale ? 'border-success/30 bg-success/10' : 'border-primary/15 bg-primary/[0.04]',
      )}
    >
      <div className="mb-3 text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {t('bottle.saleLabel')}
      </div>

      {bottle.isForSale ? (
        <div>
          <div className="flex flex-wrap items-center justify-between gap-3">
            <span className="font-heading text-xl font-semibold text-success">
              {bottle.askingPrice != null
                ? formatMoney(bottle.askingPrice, bottle.currency ?? DEFAULT_CURRENCY, i18n.language)
                : '—'}
              {isStack && (
                <span className="ml-1.5 text-sm font-normal text-muted-foreground">
                  {t('bottle.perBottle')}
                </span>
              )}
            </span>
            <Button
              variant="outline"
              size="sm"
              onClick={() => unlistMutation.mutate()}
              disabled={unlistMutation.isPending}
              className="border-destructive/40 text-destructive hover:bg-destructive/10"
            >
              {unlistMutation.isPending ? '···' : t('bottle.removeFromSale')}
            </Button>
          </div>
          {isStack && (
            <div className="mt-2 text-sm text-success/90">
              {t('bottle.forSaleOfOwned', { forSale: bottle.forSaleQuantity, owned: bottle.quantity })}
            </div>
          )}
        </div>
      ) : freeQuantity < 1 ? (
        <p className="text-sm text-muted-foreground">{t('bottle.allReserved')}</p>
      ) : needsPhoto ? (
        <p className="text-sm text-muted-foreground">{t('bottle.photoRequiredToSell')}</p>
      ) : (
        <div className="flex flex-wrap items-center gap-2">
          <Input
            type="number"
            min={0}
            step="0.01"
            value={price}
            onChange={e => setPrice(e.target.value)}
            placeholder={t('bottle.askingPrice')}
            className="h-9 w-36"
          />
          <Select value={currency} onValueChange={setCurrency}>
            <SelectTrigger className="h-9 w-24">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {CURRENCIES.map(c => (
                <SelectItem key={c} value={c}>
                  {c}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          <Button
            size="sm"
            onClick={() => listMutation.mutate()}
            disabled={listMutation.isPending || !price || Number(price) <= 0}
            className="h-9"
          >
            {listMutation.isPending ? '···' : t('bottle.listForSale')}
          </Button>

          {freeQuantity > 1 && (
            <div className="mt-1 flex w-full flex-wrap items-center justify-between gap-3 border-t border-primary/10 pt-3">
              <div className="space-y-0.5">
                <div className="text-sm text-foreground">{t('bottle.howManyForSale')}</div>
                <div className="text-xs text-muted-foreground">
                  {t('bottle.howManyForSaleHint', { owned: bottle.quantity })}
                </div>
              </div>
              <div className="flex items-center gap-1">
                <Button
                  variant="outline"
                  size="icon"
                  className="size-8"
                  disabled={saleQuantity <= 1}
                  aria-label={t('bottle.forSaleDecrease')}
                  onClick={() => setSaleQuantity(q => Math.max(1, q - 1))}
                >
                  <Minus className="size-3.5" />
                </Button>
                <span className="w-9 text-center font-heading text-base text-foreground">
                  {saleQuantity}
                </span>
                <Button
                  variant="outline"
                  size="icon"
                  className="size-8"
                  disabled={saleQuantity >= freeQuantity}
                  aria-label={t('bottle.forSaleIncrease')}
                  onClick={() => setSaleQuantity(q => Math.min(freeQuantity, q + 1))}
                >
                  <Plus className="size-3.5" />
                </Button>
              </div>
            </div>
          )}
        </div>
      )}

      {(listMutation.isError || unlistMutation.isError) && (
        <div className="mt-2.5 text-sm text-destructive">
          {t(isPhotoRequired(listMutation.error) ? 'bottle.photoRequiredToSell' : 'bottle.errorSale')}
        </div>
      )}
    </div>
  )
}

/**
 * The owner puts free bottles of this entry, and of others, up for auction (#215); hidden when none is free. Every
 * bottle of a lot needs a photo (#237), so without one the button waits and says why.
 */
function AuctionSection({ bottle }: { bottle: Bottle }) {
  const { t } = useTranslation()
  const [open, setOpen] = useState(false)
  const hintId = useId()

  if (bottle.quantity - bottle.reservedQuantity < 1) return null
  const hasPhoto = bottle.images.length > 0

  return (
    <div className="mb-5">
      <Button
        variant="outline"
        onClick={() => setOpen(true)}
        disabled={!hasPhoto}
        aria-describedby={hasPhoto ? undefined : hintId}
      >
        <Gavel className="size-4" />
        {t('bottle.startAuction')}
      </Button>
      {hasPhoto ? (
        <StartAuctionDialog bottle={bottle} open={open} onOpenChange={setOpen} />
      ) : (
        <p id={hintId} className="mt-2 text-xs text-muted-foreground">
          {t('bottle.photoRequiredToAuction')}
        </p>
      )}
    </div>
  )
}

function DeleteSection({ bottle, onDelete }: { bottle: Bottle; onDelete?: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const deleteMutation = useMutation({
    mutationFn: () => removeBottle(bottle.id),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['bottles', bottle.userId] })
      onDelete?.()
    },
  })

  // A bottle reserved for a buyer leaves the bar when they confirm receipt (#130); the deal ends before it is removed.
  if (bottle.reservedQuantity > 0) {
    return <p className="mb-5 text-sm text-muted-foreground">{t('bottle.removeReserved')}</p>
  }

  return (
    <div className="mb-5">
      <AlertDialog>
        <AlertDialogTrigger asChild>
          <Button
            variant="outline"
            className="w-full border-destructive/45 text-destructive hover:bg-destructive/10"
          >
            {t('bottle.remove')}
          </Button>
        </AlertDialogTrigger>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>{t('bottle.remove')}</AlertDialogTitle>
            <AlertDialogDescription>{t('bottle.removeConfirmText')}</AlertDialogDescription>
          </AlertDialogHeader>
          {deleteMutation.isError && (
            <div className="rounded-md border border-destructive/40 bg-destructive/10 px-3 py-2 text-sm text-destructive">
              {t('bottle.removeError')}
            </div>
          )}
          <AlertDialogFooter>
            <AlertDialogCancel disabled={deleteMutation.isPending}>
              {t('bottle.removeCancel')}
            </AlertDialogCancel>
            <AlertDialogAction
              variant="destructive"
              className="bg-destructive text-white hover:bg-destructive/90 dark:bg-destructive dark:hover:bg-destructive/90"
              disabled={deleteMutation.isPending}
              onClick={e => {
                e.preventDefault()
                deleteMutation.mutate()
              }}
            >
              {deleteMutation.isPending ? t('bottle.removing') : t('bottle.removeConfirm')}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  )
}

const makeOfferSchema = (t: TFunction) =>
  z.object({
    offeredPrice: z
      .string()
      .min(1, t('offers.priceInvalid'))
      .refine(v => Number(v) > 0, t('offers.priceInvalid')),
    currency: z.string().min(1),
    message: z.string().optional(),
  })

type OfferValues = z.infer<ReturnType<typeof makeOfferSchema>>

function MakeOfferSection({ bottle }: { bottle: Bottle }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const schema = useMemo(() => makeOfferSchema(t), [t])

  const form = useForm<OfferValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      offeredPrice: bottle.askingPrice?.toString() ?? '',
      currency: formCurrency(bottle.currency),
      message: '',
    },
  })

  const mutation = useMutation({
    mutationFn: (v: OfferValues) =>
      createOffer({
        bottleId: bottle.id,
        offeredPrice: Number(v.offeredPrice),
        currency: v.currency,
        message: v.message?.trim() || undefined,
      }),
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['offers'] })
      setOpen(false)
      form.reset()
    },
    onError: () => form.setError('root', { message: t('offers.errorCreate') }),
  })

  return (
    <div className="mb-5">
      <Dialog open={open} onOpenChange={setOpen}>
        <DialogTrigger asChild>
          <Button size="lg" className="h-10 w-full">
            {t('offers.makeOffer')}
          </Button>
        </DialogTrigger>
        <DialogContent className="w-[calc(100%-2rem)] max-w-[440px] sm:max-w-[440px]">
          <DialogHeader>
            <DialogTitle>{t('offers.offerModalTitle')}</DialogTitle>
            <DialogDescription>{withBrand(bottle.name, bottle.productBrand ?? null)}</DialogDescription>
          </DialogHeader>
          <Form {...form}>
            <form onSubmit={form.handleSubmit(v => mutation.mutate(v))} className="space-y-4">
              <div className="grid grid-cols-[1fr_110px] gap-3">
                <FormField
                  control={form.control}
                  name="offeredPrice"
                  render={({ field }) => (
                    <FormItem>
                      <FormLabel>{t('offers.price')}</FormLabel>
                      <FormControl>
                        <Input type="number" min={0} step="0.01" className="h-9" {...field} />
                      </FormControl>
                      <FormMessage />
                    </FormItem>
                  )}
                />
                <FormField
                  control={form.control}
                  name="currency"
                  render={({ field }) => (
                    <FormItem>
                      <FormLabel>{t('offers.currency')}</FormLabel>
                      <Select value={field.value} onValueChange={field.onChange}>
                        <FormControl>
                          <SelectTrigger className="h-9 w-full">
                            <SelectValue />
                          </SelectTrigger>
                        </FormControl>
                        <SelectContent>
                          {CURRENCIES.map(c => (
                            <SelectItem key={c} value={c}>
                              {c}
                            </SelectItem>
                          ))}
                        </SelectContent>
                      </Select>
                      <FormMessage />
                    </FormItem>
                  )}
                />
              </div>
              <FormField
                control={form.control}
                name="message"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('offers.message')}</FormLabel>
                    <FormControl>
                      <Textarea rows={3} placeholder={t('offers.messagePlaceholder')} {...field} />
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
              <DialogFooter>
                <DialogClose asChild>
                  <Button type="button" variant="outline">
                    {t('offers.cancel')}
                  </Button>
                </DialogClose>
                <Button type="submit" disabled={mutation.isPending}>
                  {mutation.isPending ? t('offers.submitting') : t('offers.submit')}
                </Button>
              </DialogFooter>
            </form>
          </Form>
        </DialogContent>
      </Dialog>
    </div>
  )
}

function EstimateSection({ bottleId }: { bottleId: string }) {
  const { data: estimate, isLoading } = useQuery({
    queryKey: ['priceEstimate', bottleId],
    queryFn: () => getBottleEstimate(bottleId),
  })

  return <PriceEstimateView estimate={estimate} isLoading={isLoading} />
}

function DetailRow({ label, value }: { label: string; value: string | number }) {
  return (
    <div className="flex flex-col gap-0.5">
      <span className="text-xs uppercase tracking-wide text-muted-foreground">{label}</span>
      <span className="text-base text-foreground">{value}</span>
    </div>
  )
}

/**
 * A listed bottle as another collector sees it. The asking price is for logged-in collectors only, like the
 * marketplace: the API sends a visitor no price, so a visitor sees a login link in its place (#103).
 */
function ListingSection({ bottle }: { bottle: Bottle }) {
  const { t, i18n } = useTranslation()
  const { isAuthenticated } = useAuth()
  // The seller's deal ratings are for logged-in collectors only, like the price (#128).
  const { data: sellerRatings } = useUserRatings(bottle.userId, isAuthenticated)

  if (isAuthenticated && bottle.askingPrice == null) return null

  return (
    <div className="mb-5 rounded-md border border-success/30 bg-success/10 px-5 py-3.5">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="text-xs uppercase tracking-wide text-success">{t('bottle.askingPrice')}</span>
        {isAuthenticated && bottle.askingPrice != null ? (
          <span className="font-heading text-xl font-semibold text-success">
            {formatMoney(bottle.askingPrice, bottle.currency ?? DEFAULT_CURRENCY, i18n.language)}
            {bottle.forSaleQuantity > 1 && (
              <span className="ml-1.5 text-sm font-normal text-success/70">{t('bottle.perBottle')}</span>
            )}
          </span>
        ) : (
          <Button asChild size="sm" variant="outline">
            <Link to="/login">{t('bottle.loginToSeePrice')}</Link>
          </Button>
        )}
      </div>
      {bottle.forSaleQuantity > 1 && (
        <div className="mt-1.5 text-sm text-success/90">
          {t('bottle.availableForSale', { count: bottle.forSaleQuantity })}
        </div>
      )}
      {sellerRatings?.average != null && (
        <div className="mt-1.5 flex flex-wrap items-center gap-x-2 text-sm text-muted-foreground">
          {t('marketplace.by', { name: bottle.userDisplayName })}
          <RatingSummaryBadge summary={{ average: sellerRatings.average, count: sellerRatings.count }} />
        </div>
      )}
    </div>
  )
}

export default function BottleDetailPanel({
  bottle,
  userId,
  currentUserId,
  onClose,
  onDelete,
}: {
  bottle: Bottle
  userId: string
  currentUserId: string
  onClose: () => void
  onDelete?: () => void
}) {
  const { t, i18n } = useTranslation()
  const col = CATEGORY_COLORS[bottle.category]
  const photos = orderedPhotos(bottle.images)
  const primaryImage = photos[0]
  const fullName = withBrand(bottle.name, bottle.productBrand ?? null)
  const galleryImages = photos.slice(1)
  const isOwner = bottle.userId === currentUserId
  // The photo open at full size (#237), null while none is.
  const [openPhoto, setOpenPhoto] = useState<number | null>(null)

  return (
    <Dialog open onOpenChange={o => { if (!o) onClose() }}>
      <DialogContent
        showCloseButton={false}
        className="w-[calc(100%-2rem)] max-w-[680px] gap-0 overflow-y-auto p-0 sm:max-w-[680px] max-h-[90vh]"
      >
        <div className="relative h-[280px] w-full overflow-hidden bg-background">
          {primaryImage ? (
            <button
              type="button"
              onClick={() => setOpenPhoto(0)}
              aria-label={t('photos.open', { number: 1 })}
              className="block size-full cursor-zoom-in focus-visible:outline-none"
            >
              <img src={primaryImage.url} alt={fullName} className="size-full object-cover object-[center_top]" />
            </button>
          ) : (
            <div
              className="flex size-full items-center justify-center"
              style={{ background: `radial-gradient(ellipse at 50% 80%, ${col.glow}18 0%, transparent 65%)` }}
            >
              <div className="w-[90px]">
                <BottleSvg category={bottle.category} condition={bottle.condition} />
              </div>
            </div>
          )}

          <div className="pointer-events-none absolute inset-0 bg-gradient-to-b from-transparent from-40% to-popover" />

          <DialogClose asChild>
            <Button
              variant="ghost"
              size="icon"
              aria-label={t('bottle.close')}
              className="absolute top-4 right-4 size-8 rounded-full bg-background/70 text-primary hover:bg-background/90 hover:text-primary"
            >
              <X className="size-4" />
            </Button>
          </DialogClose>

          <div className="absolute inset-x-0 bottom-0 px-7 pb-5">
            <div className="mb-1.5 flex flex-wrap items-center gap-2">
              <Badge
                variant="outline"
                style={{ backgroundColor: `${col.glass}22`, borderColor: `${col.glass}66`, color: col.glass }}
              >
                {col.label}
              </Badge>
              <Badge variant="outline">{t(`addBottle.condition${bottle.condition}`)}</Badge>
              {bottle.quantity > 1 && <Badge variant="outline">×{bottle.quantity}</Badge>}
              {bottle.isLimited && <Badge variant="secondary">{t('bottle.limited')}</Badge>}
              {bottle.isForSale && <Badge variant="success">{t('bottle.forSale')}</Badge>}
              {/* Bottles of a running auction (#215) are reserved for it; the tag opens the auction. */}
              {bottle.auctionId && (
                <Badge asChild variant="warning">
                  <Link to={`/auction/${bottle.auctionId}`} onClick={onClose}>
                    <Gavel className="size-3" />
                    {t('bottle.onAuction')}
                  </Link>
                </Badge>
              )}
            </div>
            <DialogTitle className="font-heading text-2xl font-bold leading-tight text-primary">
              {withBrand(bottle.name, bottle.productBrand ?? null, bottle.distilleryName)}
            </DialogTitle>
            {bottle.distilleryName ? (
              <DialogDescription className="mt-1 text-base italic text-primary/85">
                {/* The distillery leads to its own page (#129); the panel closes on the way. */}
                {bottle.distilleryId ? (
                  <Link
                    to={`/distillery/${bottle.distilleryId}`}
                    onClick={onClose}
                    className="underline-offset-4 hover:text-primary hover:underline"
                  >
                    {bottle.distilleryName}
                  </Link>
                ) : (
                  bottle.distilleryName
                )}
              </DialogDescription>
            ) : (
              <DialogDescription className="sr-only">{fullName}</DialogDescription>
            )}
          </div>
        </div>

        <div className="px-7 pb-10 pt-6">
          {bottle.acquiredFromUserId && bottle.acquiredFromDisplayName && (
            <p className="mb-3 text-sm text-muted-foreground">
              {t('bottle.acquiredFrom')}{' '}
              <Link
                to={`/bar/${bottle.acquiredFromUserId}`}
                onClick={onClose}
                className="font-medium text-primary underline-offset-4 hover:underline"
              >
                {bottle.acquiredFromDisplayName}
              </Link>
            </p>
          )}

          {bottle.productId && (
            <Link
              to={`/product/${bottle.productId}`}
              onClick={onClose}
              className="mb-5 inline-block text-sm font-medium uppercase tracking-wide text-primary underline-offset-4 hover:underline"
            >
              {t('bottle.viewProduct')}
            </Link>
          )}

          {(bottle.age != null || bottle.abvPercent != null || bottle.volumeMl != null || bottle.vintageYear != null) && (
            <div className="mb-5 grid grid-cols-[repeat(auto-fit,minmax(90px,1fr))] gap-x-6 gap-y-4 rounded-md border border-primary/10 bg-primary/[0.04] p-5">
              {bottle.age != null && <DetailRow label={t('bottle.age')} value={t('products.ageSuffix', { age: bottle.age })} />}
              {bottle.abvPercent != null && <DetailRow label={t('bottle.abv')} value={`${formatNumber(bottle.abvPercent, i18n.language)}%`} />}
              {bottle.volumeMl != null && <DetailRow label={t('bottle.volume')} value={t('products.volumeSuffix', { volume: bottle.volumeMl })} />}
              {bottle.vintageYear != null && <DetailRow label={t('bottle.vintage')} value={bottle.vintageYear} />}
            </div>
          )}

          {(bottle.region || bottle.country) && (
            <div className="mb-5">
              <div className="mb-1.5 text-xs uppercase tracking-wide text-muted-foreground">
                {t('bottle.origin')}
              </div>
              <div className="text-base text-foreground">
                {[bottle.region, bottle.country].filter(Boolean).join(', ')}
              </div>
            </div>
          )}

          {currentUserId && <EstimateSection bottleId={bottle.id} />}

          {isOwner ? (
            <>
              <QuantitySection bottle={bottle} userId={userId} />
              <BarcodeSection bottle={bottle} userId={userId} />
              <PhotosSection bottle={bottle} userId={userId} onOpen={setOpenPhoto} />
              <SaleSection bottle={bottle} userId={userId} />
              <AuctionSection bottle={bottle} />
              <DeleteSection bottle={bottle} onDelete={onDelete ?? onClose} />
            </>
          ) : (
            <>
              {bottle.isForSale && <ListingSection bottle={bottle} />}
              {currentUserId && <MakeOfferSection bottle={bottle} />}
            </>
          )}

          {bottle.description && (
            <div className="mb-5">
              <div className="mb-2 text-xs uppercase tracking-wide text-muted-foreground">
                {t('bottle.notes')}
              </div>
              <p className="text-base italic leading-relaxed text-primary">{bottle.description}</p>
            </div>
          )}

          {!isOwner && galleryImages.length > 0 && (
            <div>
              <div className="mb-2 text-xs uppercase tracking-wide text-muted-foreground">
                {t('bottle.gallery')}
              </div>
              <div className="flex gap-2 overflow-x-auto [scrollbar-width:none]">
                {galleryImages.map((img, index) => (
                  <button
                    key={img.id}
                    type="button"
                    onClick={() => setOpenPhoto(index + 1)}
                    aria-label={t('photos.open', { number: index + 2 })}
                    className="size-20 shrink-0 cursor-zoom-in overflow-hidden rounded border border-primary/15 transition-colors hover:border-primary/60 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                  >
                    <img src={img.url} alt="" className="size-full object-cover" />
                  </button>
                ))}
              </div>
            </div>
          )}

          <LikesSection bottle={bottle} userId={userId} />

          <ReviewsSection bottle={bottle} />

          <CommentsSection bottle={bottle} currentUserId={currentUserId} />
        </div>
        <PhotoLightbox
          photos={photos.map(photo => ({ url: photo.url, alt: fullName }))}
          index={openPhoto}
          onIndexChange={setOpenPhoto}
        />
      </DialogContent>
    </Dialog>
  )
}
