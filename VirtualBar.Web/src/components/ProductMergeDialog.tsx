import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { toast } from 'sonner'
import { mergeProduct } from '../api/productsApi'
import type { Product } from '../types'
import ProductSelect from './ProductSelect'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'

type MergeCount = 'bottlesMoved' | 'barcodesMoved' | 'wishesMoved' | 'requestsMoved' | 'wishesRemoved'

/** The counts a dry run reports, each with its label, in the order the dialog lists them. */
const COUNTS: { key: MergeCount; label: string }[] = [
  { key: 'bottlesMoved', label: 'product.mergeBottles' },
  { key: 'barcodesMoved', label: 'product.mergeBarcodes' },
  { key: 'wishesMoved', label: 'product.mergeWishes' },
  { key: 'requestsMoved', label: 'product.mergeRequests' },
  { key: 'wishesRemoved', label: 'product.mergeWishesRemoved' },
]

/**
 * The admin's merge of a duplicate into the product that stays (#126). Picking that product runs a dry run, which
 * lists what would move; only the confirm button merges, and then the page goes to the product that stays. Rendered
 * only for an admin; the API refuses everyone else anyway.
 */
export default function ProductMergeDialog({
  productId,
  productName,
  open,
  onOpenChange,
}: {
  productId: string
  productName: string
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [target, setTarget] = useState<Product | null>(null)

  const isSelf = target?.id === productId

  // A dry run changes nothing, so it is a query: picking another product asks again. Its key stays out of
  // ['products'], which the merge invalidates: a dry run of the deleted duplicate must not run again after it.
  const dryRunQuery = useQuery({
    queryKey: ['productMerge', productId, target?.id],
    queryFn: () => mergeProduct(productId, target!.id, true),
    enabled: open && target != null && !isSelf,
    retry: false,
    gcTime: 0,
  })

  // Closing forgets the pick: the page stays mounted when it moves to the product that stays.
  const close = (next: boolean) => {
    if (!next) setTarget(null)
    onOpenChange(next)
  }

  const mergeMutation = useMutation({
    mutationFn: (targetId: string) => mergeProduct(productId, targetId, false),
    onSuccess: (_, targetId) => {
      // Everything else about products may have changed; the duplicate itself is gone, so asking again would only 404.
      queryClient.invalidateQueries({
        queryKey: ['products'],
        predicate: query => !query.queryKey.includes(productId),
      })
      toast.success(t('product.mergeDone'))
      close(false)
      navigate(`/product/${targetId}`)
    },
  })

  return (
    <Dialog open={open} onOpenChange={close}>
      <DialogContent className="max-h-[90vh] overflow-y-auto sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>{t('product.mergeTitle', { name: productName })}</DialogTitle>
          <DialogDescription>{t('product.mergeDescription', { name: productName })}</DialogDescription>
        </DialogHeader>

        <ProductSelect onSelect={setTarget} />

        {target && (
          <p className="text-sm">
            {t('product.mergeTarget')} <span className="font-medium text-primary">{target.name}</span>
          </p>
        )}

        {isSelf && (
          <p role="alert" className="text-sm text-destructive">
            {t('product.mergeSelf')}
          </p>
        )}

        {dryRunQuery.isFetching && <Skeleton className="h-24 w-full" />}
        {dryRunQuery.isError && (
          <p role="alert" className="text-sm text-destructive">
            {t('product.mergeError')}
          </p>
        )}
        {dryRunQuery.data && !dryRunQuery.isFetching && (
          <div className="space-y-2 rounded-md border border-border p-3">
            <div className="text-sm font-medium">{t('product.mergeSummary')}</div>
            <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-sm">
              {COUNTS.map(({ key, label }) => (
                <div key={key} className="contents">
                  <dt className="text-muted-foreground">{t(label)}</dt>
                  <dd className="text-right tabular-nums">{dryRunQuery.data[key]}</dd>
                </div>
              ))}
            </dl>
            <p className="text-sm text-destructive">{t('product.mergeWarning', { name: productName })}</p>
          </div>
        )}

        {mergeMutation.isError && (
          <p role="alert" className="text-sm text-destructive">
            {t('product.mergeError')}
          </p>
        )}

        <DialogFooter>
          <Button type="button" variant="outline" onClick={() => close(false)} disabled={mergeMutation.isPending}>
            {t('product.cancel')}
          </Button>
          <Button
            type="button"
            variant="destructive"
            disabled={target == null || dryRunQuery.data == null || dryRunQuery.isFetching || mergeMutation.isPending}
            onClick={() => target && mergeMutation.mutate(target.id)}
          >
            {mergeMutation.isPending ? t('product.merging') : t('product.mergeConfirm')}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
