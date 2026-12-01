import { useRef, useState } from 'react'
import type { ChangeEvent, FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { isAxiosError } from 'axios'
import { toast } from 'sonner'
import { Loader2, Trash2, Upload } from 'lucide-react'
import { getProductForEdit, removeProductImage, updateProduct, uploadProductImage } from '../api/productsApi'
import type { ProductEdit, SpiritCategory } from '../types'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { editProblem, payloadOf, valuesOf } from '../lib/productEdit'
import type { ProductEditProblem, ProductEditValues, YearKind } from '../lib/productEdit'
import DistillerySelect from './DistillerySelect'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Skeleton } from '@/components/ui/skeleton'
import { Textarea } from '@/components/ui/textarea'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'

const CATEGORIES = Object.keys(CATEGORY_COLORS) as SpiritCategory[]
const YEAR_KINDS: YearKind[] = ['none', 'vintage', 'release']

/** The reason the API sends with a 409 when another product already has the edited fields (#126). */
const DUPLICATE_PRODUCT = 'DuplicateProduct'

const editKey = (id: string) => ['products', 'edit', id]

const isDuplicate = (error: unknown) =>
  isAxiosError(error) && error.response?.status === 409 && error.response.data?.reason === DUPLICATE_PRODUCT

/** One text field of the form, labelled. */
function Field({
  id,
  label,
  value,
  onChange,
  inputMode,
}: {
  id: string
  label: string
  value: string
  onChange: (value: string) => void
  inputMode?: 'numeric' | 'decimal'
}) {
  return (
    <div className="space-y-1.5">
      <Label htmlFor={id}>{label}</Label>
      <Input id={id} className="h-9" inputMode={inputMode} value={value} onChange={e => onChange(e.target.value)} />
    </div>
  )
}

/** The product's fields, filled from what is stored. */
function EditForm({
  product,
  onSaved,
  onMerge,
}: {
  product: ProductEdit
  onSaved: () => void
  onMerge: () => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const [values, setValues] = useState<ProductEditValues>(() => valuesOf(product))
  const [problem, setProblem] = useState<ProductEditProblem | null>(null)

  const set = <K extends keyof ProductEditValues>(key: K) => (value: ProductEditValues[K]) =>
    setValues(current => ({ ...current, [key]: value }))

  const saveMutation = useMutation({
    mutationFn: () => updateProduct(product.id, payloadOf(values)),
    onSuccess: saved => {
      queryClient.setQueryData(editKey(product.id), saved)
      // The catalog, the search and this page all read products under this key.
      queryClient.invalidateQueries({ queryKey: ['products'] })
      toast.success(t('product.saved'))
      onSaved()
    },
  })

  const onSubmit = (event: FormEvent) => {
    event.preventDefault()
    const found = editProblem(values)
    setProblem(found)
    if (!found) saveMutation.mutate()
  }

  return (
    // noValidate: the checks below give the message in the page's language, not the browser's.
    <form onSubmit={onSubmit} noValidate className="space-y-4">
      <Field id="product-name" label={t('product.fieldName')} value={values.name} onChange={set('name')} />

      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="product-brand" label={t('product.fieldBrand')} value={values.brand} onChange={set('brand')} />
        <div className="space-y-1.5">
          <Label htmlFor="product-category">{t('product.fieldCategory')}</Label>
          <Select value={values.category} onValueChange={value => set('category')(value as SpiritCategory)}>
            <SelectTrigger id="product-category" className="h-9 w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {CATEGORIES.map(category => (
                <SelectItem key={category} value={category}>
                  {CATEGORY_COLORS[category].label}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      </div>

      <div className="space-y-1.5">
        <div className="text-sm font-medium">{t('product.fieldDistillery')}</div>
        <DistillerySelect value={values.distilleryId} onChange={id => set('distilleryId')(id)} />
      </div>

      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="product-country" label={t('product.fieldCountry')} value={values.country} onChange={set('country')} />
        <Field id="product-region" label={t('product.fieldRegion')} value={values.region} onChange={set('region')} />
      </div>

      <div className="grid gap-4 sm:grid-cols-3">
        <Field id="product-age" label={t('product.fieldAge')} value={values.age} onChange={set('age')} inputMode="numeric" />
        <Field id="product-abv" label={t('product.fieldAbv')} value={values.abv} onChange={set('abv')} inputMode="decimal" />
        <Field
          id="product-volume"
          label={t('product.fieldVolume')}
          value={values.volume}
          onChange={set('volume')}
          inputMode="numeric"
        />
      </div>

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="space-y-1.5">
          <Label htmlFor="product-year-kind">{t('product.fieldYearKind')}</Label>
          <Select value={values.yearKind} onValueChange={value => set('yearKind')(value as YearKind)}>
            <SelectTrigger id="product-year-kind" className="h-9 w-full">
              <SelectValue />
            </SelectTrigger>
            <SelectContent>
              {YEAR_KINDS.map(kind => (
                <SelectItem key={kind} value={kind}>
                  {t(`product.year_${kind}`)}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
        {values.yearKind !== 'none' && (
          <Field id="product-year" label={t('product.fieldYear')} value={values.year} onChange={set('year')} inputMode="numeric" />
        )}
      </div>

      <Field id="product-barcode" label={t('product.fieldBarcode')} value={values.barcode} onChange={set('barcode')} inputMode="numeric" />

      <div className="space-y-1.5">
        <Label htmlFor="product-description">{t('product.fieldDescription')}</Label>
        <Textarea
          id="product-description"
          rows={3}
          value={values.description}
          onChange={e => set('description')(e.target.value)}
        />
      </div>

      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {t(problem.key, problem.values ?? {})}
        </p>
      )}
      {saveMutation.isError &&
        (isDuplicate(saveMutation.error) ? (
          <div role="alert" className="space-y-2 rounded-md border border-destructive/40 p-3 text-sm text-destructive">
            <p>{t('product.editDuplicate')}</p>
            <Button type="button" variant="outline" size="sm" onClick={onMerge}>
              {t('product.mergeInstead')}
            </Button>
          </div>
        ) : (
          <p role="alert" className="text-sm text-destructive">
            {t('product.editError')}
          </p>
        ))}

      <Button type="submit" disabled={saveMutation.isPending}>
        {saveMutation.isPending ? t('product.saving') : t('product.save')}
      </Button>
    </form>
  )
}

/** The product's image: upload one in place of the current one, or take it off. */
function ImageManager({ product }: { product: ProductEdit }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const inputRef = useRef<HTMLInputElement>(null)
  // Shown in the dialog itself: a toast would sit behind its overlay.
  const [error, setError] = useState(false)

  const onChanged = (saved: ProductEdit) => {
    queryClient.setQueryData(editKey(product.id), saved)
    queryClient.invalidateQueries({ queryKey: ['products', product.id] })
  }

  const uploadMutation = useMutation({
    mutationFn: (file: File) => uploadProductImage(product.id, file),
    onMutate: () => setError(false),
    onSuccess: onChanged,
    onError: () => setError(true),
  })

  const removeMutation = useMutation({
    mutationFn: () => removeProductImage(product.id),
    onMutate: () => setError(false),
    onSuccess: onChanged,
    onError: () => setError(true),
  })

  const onFile = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (file) uploadMutation.mutate(file)
  }

  const busy = uploadMutation.isPending || removeMutation.isPending

  return (
    <div className="space-y-3">
      <div>
        <div className="text-sm font-medium">{t('product.imageLabel')}</div>
        <p className="text-xs text-muted-foreground">{t('product.imageHint')}</p>
      </div>
      <div className="flex flex-wrap items-center gap-4">
        <div className="flex h-28 w-24 items-center justify-center overflow-hidden rounded-md border border-border">
          {product.imageUrl ? (
            <img src={product.imageUrl} alt={product.name} className="size-full object-contain p-1" />
          ) : (
            <span className="px-2 text-center text-xs text-muted-foreground">{t('product.noImage')}</span>
          )}
        </div>
        <div className="flex flex-wrap gap-2">
          <Button type="button" variant="outline" size="sm" disabled={busy} onClick={() => inputRef.current?.click()}>
            {uploadMutation.isPending ? <Loader2 className="size-3.5 animate-spin" /> : <Upload className="size-3.5" />}
            {uploadMutation.isPending ? t('product.uploadingImage') : t('product.uploadImage')}
          </Button>
          {product.imageUrl && (
            <Button
              type="button"
              variant="ghost"
              size="sm"
              disabled={busy}
              onClick={() => removeMutation.mutate()}
              className="text-destructive hover:bg-destructive/10"
            >
              <Trash2 className="size-3.5" />
              {t('product.removeImage')}
            </Button>
          )}
        </div>
        <input
          ref={inputRef}
          type="file"
          accept="image/jpeg,image/png,image/webp"
          className="hidden"
          data-testid="product-image-input"
          onChange={onFile}
        />
      </div>
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {t('product.imageError')}
        </p>
      )}
    </div>
  )
}

/**
 * The admin's editor of a catalog product (#126): every field and the image. A save that would duplicate another
 * product offers the merge instead. Rendered only for an admin; the API refuses everyone else anyway.
 */
export default function ProductEditDialog({
  productId,
  productName,
  open,
  onOpenChange,
  onMerge,
}: {
  productId: string
  productName: string
  open: boolean
  onOpenChange: (open: boolean) => void
  onMerge: () => void
}) {
  const { t } = useTranslation()

  const editQuery = useQuery({
    queryKey: editKey(productId),
    queryFn: () => getProductForEdit(productId),
    enabled: open,
  })

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90vh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{t('product.editTitle', { name: productName })}</DialogTitle>
          <DialogDescription>{t('product.editDescription')}</DialogDescription>
        </DialogHeader>

        {editQuery.isPending && <Skeleton className="h-96 w-full" />}
        {editQuery.isError && <p className="text-sm text-destructive">{t('product.error')}</p>}
        {editQuery.data && (
          <>
            {/* Keyed by the product, so the form starts from what is stored. */}
            <EditForm key={productId} product={editQuery.data} onSaved={() => onOpenChange(false)} onMerge={onMerge} />
            <div className="border-t border-border pt-4">
              <ImageManager product={editQuery.data} />
            </div>
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}
