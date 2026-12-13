import { useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { editAuction } from '../../api/auctionsApi'
import type { AuctionDetail } from '../../types'
import { formatNumber } from '@/lib/localeFormat'
import {
  MAX_AUCTION_DESCRIPTION,
  MAX_AUCTION_TITLE,
  auctionErrorText,
  editAuctionPayload,
  editAuctionProblem,
  editValuesOf,
} from '@/lib/auctions'
import type { EditAuctionValues, FormProblem } from '@/lib/auctions'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'

/**
 * The seller changes a running auction nobody has bid on yet (#215): the title, the description and the prices, with
 * the start form's checks. The bottles and the end stay. A bid placed meanwhile makes the API refuse with `HasBids`.
 */
export default function EditAuctionDialog({
  auction,
  open,
  onOpenChange,
  onSaved,
}: {
  auction: AuctionDetail
  open: boolean
  onOpenChange: (open: boolean) => void
  /** Takes the auction as the API saved it. */
  onSaved: (auction: AuctionDetail) => void
}) {
  const { t } = useTranslation()

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90vh] w-[calc(100%-2rem)] max-w-[520px] overflow-y-auto sm:max-w-[520px]">
        <DialogHeader>
          <DialogTitle className="font-heading text-xl text-primary">{t('auctions.editTitle')}</DialogTitle>
          <DialogDescription>{t('auctions.editDescription')}</DialogDescription>
        </DialogHeader>
        {/* Mounted only while open, so every opening starts from the auction as it stands. */}
        {open && (
          <EditAuctionForm
            auction={auction}
            onCancel={() => onOpenChange(false)}
            onSaved={saved => {
              onSaved(saved)
              onOpenChange(false)
            }}
          />
        )}
      </DialogContent>
    </Dialog>
  )
}

function EditAuctionForm({
  auction,
  onCancel,
  onSaved,
}: {
  auction: AuctionDetail
  onCancel: () => void
  onSaved: (auction: AuctionDetail) => void
}) {
  const { t, i18n } = useTranslation()
  const [values, setValues] = useState<EditAuctionValues>(() => editValuesOf(auction))
  const [problem, setProblem] = useState<FormProblem | null>(null)
  const titleRequired = auction.items.length > 1

  const mutation = useMutation({
    mutationFn: () => editAuction(auction.id, editAuctionPayload(values)),
    onSuccess: onSaved,
  })

  const set = (field: keyof EditAuctionValues) => (value: string) => setValues(current => ({ ...current, [field]: value }))

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const found = editAuctionProblem(values, titleRequired)
    setProblem(found)
    if (!found) mutation.mutate()
  }

  const problemText = problem
    ? t(problem.key, Object.fromEntries(Object.entries(problem.params ?? {}).map(([k, v]) => [k, formatNumber(v, i18n.language)])))
    : null

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-4">
      <div className="flex flex-col gap-1.5">
        <Label htmlFor="edit-auction-title">{t('auctions.titleLabel')}</Label>
        <Input
          id="edit-auction-title"
          value={values.title}
          onChange={event => set('title')(event.target.value)}
          maxLength={MAX_AUCTION_TITLE}
        />
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="edit-auction-description">
          {t('auctions.descriptionLabel')} <span className="text-muted-foreground">({t('auctions.optional')})</span>
        </Label>
        <Textarea
          id="edit-auction-description"
          value={values.description}
          onChange={event => set('description')(event.target.value)}
          maxLength={MAX_AUCTION_DESCRIPTION}
          rows={3}
        />
      </div>

      <div className="grid gap-4 sm:grid-cols-3">
        <AmountField
          id="edit-auction-starting-price"
          label={t('auctions.startingPriceLabel')}
          value={values.startingPrice}
          onChange={set('startingPrice')}
        />
        <AmountField
          id="edit-auction-increment"
          label={t('auctions.incrementLabel')}
          optional={t('auctions.optional')}
          value={values.minIncrement}
          onChange={set('minIncrement')}
          placeholder={t('auctions.incrementPlaceholder')}
        />
        <AmountField
          id="edit-auction-reserve"
          label={t('auctions.reserveLabel')}
          optional={t('auctions.optional')}
          value={values.reservePrice}
          onChange={set('reservePrice')}
        />
      </div>
      <p className="-mt-2 text-xs text-muted-foreground">{t('auctions.reserveHint')}</p>

      {(problemText || mutation.isError) && (
        <p role="alert" className="text-sm text-destructive">
          {problemText ?? auctionErrorText(mutation.error, t)}
        </p>
      )}

      <DialogFooter>
        <Button type="button" variant="outline" onClick={onCancel}>
          {t('auctions.cancel')}
        </Button>
        <Button type="submit" disabled={mutation.isPending}>
          {mutation.isPending ? t('auctions.saving') : t('auctions.save')}
        </Button>
      </DialogFooter>
    </form>
  )
}

function AmountField({
  id,
  label,
  optional,
  value,
  onChange,
  placeholder,
}: {
  id: string
  label: string
  optional?: string
  value: string
  onChange: (value: string) => void
  placeholder?: string
}) {
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id}>
        {label} {optional && <span className="text-muted-foreground">({optional})</span>}
      </Label>
      <Input
        id={id}
        type="number"
        min={0}
        step="0.01"
        inputMode="decimal"
        value={value}
        onChange={event => onChange(event.target.value)}
        placeholder={placeholder}
      />
    </div>
  )
}
