import { useState } from 'react'
import type { FormEvent } from 'react'
import { useNavigate } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Minus, Plus, X } from 'lucide-react'
import { getBottlesByUser } from '../../api/bottlesApi'
import { startAuction } from '../../api/auctionsApi'
import type { Bottle } from '../../types'
import { CURRENCIES, formCurrency } from '@/lib/currencies'
import { formatNumber } from '@/lib/localeFormat'
import { withBrand } from '@/lib/productName'
import {
  AUCTION_DURATIONS,
  DEFAULT_AUCTION_DURATION,
  MAX_AUCTION_DESCRIPTION,
  MAX_AUCTION_TITLE,
  MAX_BOTTLES_PER_LOT,
  auctionErrorText,
  lotSize,
  startAuctionPayload,
  startAuctionProblem,
} from '@/lib/auctions'
import type { FormProblem } from '@/lib/auctions'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'

/** The bottles of an entry that are neither reserved for a buyer nor in another auction. */
const freeOf = (bottle: Bottle) => bottle.quantity - bottle.reservedQuantity

/** The name of a bottle with its product's brand (#298). */
const nameOf = (bottle: Bottle) => withBrand(bottle.name, bottle.productBrand ?? null)

interface LotRow {
  bottle: Bottle
  quantity: number
}

/**
 * Starts an auction (#215), opened by "Пусни на аукцион" in the owner's bottle panel. The lot starts with that bottle;
 * "+ Добави бутилка" adds more of the owner's free bottles, up to 50 bottles in all. A lot of one entry may go without
 * a title (the API names it after the bottle, with the brand of a catalog one, which the field shows as its placeholder,
 * #259); a larger one needs one.
 * Starting requires the legal notice. On success the auction's page opens.
 */
export default function StartAuctionDialog({
  bottle,
  open,
  onOpenChange,
}: {
  bottle: Bottle
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const { t } = useTranslation()

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[90vh] w-[calc(100%-2rem)] max-w-[560px] overflow-y-auto sm:max-w-[560px]">
        <DialogHeader>
          <DialogTitle className="font-heading text-xl text-primary">{t('auctions.startTitle')}</DialogTitle>
          <DialogDescription>{t('auctions.startDescription')}</DialogDescription>
        </DialogHeader>
        {/* Mounted only while open, so every opening starts from the panel's bottle alone. */}
        {open && <StartAuctionForm bottle={bottle} onCancel={() => onOpenChange(false)} />}
      </DialogContent>
    </Dialog>
  )
}

function StartAuctionForm({ bottle, onCancel }: { bottle: Bottle; onCancel: () => void }) {
  const { t, i18n } = useTranslation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()

  const [rows, setRows] = useState<LotRow[]>([{ bottle, quantity: 1 }])
  const [picking, setPicking] = useState(false)
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [currency, setCurrency] = useState(formCurrency(bottle.currency))
  const [startingPrice, setStartingPrice] = useState('')
  const [minIncrement, setMinIncrement] = useState('')
  const [reservePrice, setReservePrice] = useState('')
  const [durationDays, setDurationDays] = useState(DEFAULT_AUCTION_DURATION)
  const [acceptLegalNotice, setAcceptLegalNotice] = useState(false)
  const [problem, setProblem] = useState<FormProblem | null>(null)

  // The owner's bar, shared with "МОЯТ БАР", for the bottles the lot can take.
  const { data: ownBottles = [] } = useQuery({
    queryKey: ['bottles', bottle.userId],
    queryFn: () => getBottlesByUser(bottle.userId),
  })
  // Every bottle of a lot needs a photo (#237), so one without is not offered.
  const candidates = ownBottles.filter(
    b => freeOf(b) > 0 && b.images.length > 0 && !rows.some(row => row.bottle.id === b.id),
  )

  const total = lotSize(rows)
  const full = total >= MAX_BOTTLES_PER_LOT

  const values = () => ({
    items: rows.map(row => ({ bottleId: row.bottle.id, quantity: row.quantity })),
    title,
    description,
    currency,
    startingPrice,
    minIncrement,
    reservePrice,
    durationDays,
    acceptLegalNotice,
  })

  const mutation = useMutation({
    mutationFn: () => startAuction(startAuctionPayload(values())),
    onSuccess: auction => {
      // The lot's bottles are reserved now: off sale, tagged in the bar.
      queryClient.invalidateQueries({ queryKey: ['auctions'] })
      queryClient.invalidateQueries({ queryKey: ['bottles'] })
      queryClient.invalidateQueries({ queryKey: ['marketplace'] })
      navigate(`/auction/${auction.id}`)
    },
  })

  const setQuantity = (bottleId: string, quantity: number) =>
    setRows(current => current.map(row => (row.bottle.id === bottleId ? { ...row, quantity } : row)))

  const addRow = (bottleId: string) => {
    const picked = candidates.find(b => b.id === bottleId)
    if (!picked) return
    setRows(current => [...current, { bottle: picked, quantity: 1 }])
    setPicking(false)
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    const found = startAuctionProblem(values())
    setProblem(found)
    if (!found) mutation.mutate()
  }

  const problemText = problem
    ? t(problem.key, Object.fromEntries(Object.entries(problem.params ?? {}).map(([k, v]) => [k, formatNumber(v, i18n.language)])))
    : null

  return (
    <form onSubmit={submit} noValidate className="flex flex-col gap-5">
      <section aria-labelledby="auction-lot" className="flex flex-col gap-2">
        <div id="auction-lot" className="text-xs font-medium uppercase tracking-wide text-muted-foreground">
          {t('auctions.lot')}
        </div>
        <ul className="flex flex-col gap-2">
          {rows.map(row => (
            <li
              key={row.bottle.id}
              className="flex flex-wrap items-center justify-between gap-3 rounded-md border border-primary/15 bg-primary/[0.04] p-3"
            >
              <div className="min-w-0">
                <div className="font-heading font-semibold text-foreground">{nameOf(row.bottle)}</div>
                <div className="text-xs text-muted-foreground">{t('auctions.freeOf', { count: freeOf(row.bottle) })}</div>
              </div>
              <div className="flex items-center gap-1">
                <Button
                  type="button"
                  variant="outline"
                  size="icon"
                  className="size-8"
                  disabled={row.quantity <= 1}
                  aria-label={t('auctions.decrease', { name: nameOf(row.bottle) })}
                  onClick={() => setQuantity(row.bottle.id, row.quantity - 1)}
                >
                  <Minus className="size-3.5" />
                </Button>
                <span className="w-9 text-center font-heading text-base text-foreground">{row.quantity}</span>
                <Button
                  type="button"
                  variant="outline"
                  size="icon"
                  className="size-8"
                  disabled={row.quantity >= freeOf(row.bottle) || full}
                  aria-label={t('auctions.increase', { name: nameOf(row.bottle) })}
                  onClick={() => setQuantity(row.bottle.id, row.quantity + 1)}
                >
                  <Plus className="size-3.5" />
                </Button>
                {rows.length > 1 && (
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon"
                    className="size-8 text-destructive"
                    aria-label={t('auctions.removeBottle', { name: nameOf(row.bottle) })}
                    onClick={() => setRows(current => current.filter(r => r.bottle.id !== row.bottle.id))}
                  >
                    <X className="size-3.5" />
                  </Button>
                )}
              </div>
            </li>
          ))}
        </ul>

        {picking ? (
          candidates.length > 0 ? (
            <Select onValueChange={addRow}>
              <SelectTrigger aria-label={t('auctions.pickBottle')} className="h-9">
                <SelectValue placeholder={t('auctions.pickBottle')} />
              </SelectTrigger>
              <SelectContent>
                {candidates.map(candidate => (
                  <SelectItem key={candidate.id} value={candidate.id}>
                    {nameOf(candidate)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          ) : (
            <p className="text-sm text-muted-foreground">{t('auctions.noMoreBottles')}</p>
          )
        ) : (
          <Button type="button" variant="outline" size="sm" className="self-start" disabled={full} onClick={() => setPicking(true)}>
            {t('auctions.addBottle')}
          </Button>
        )}

        <p className="text-xs text-muted-foreground">
          {t('auctions.lotTotal', { count: total, max: MAX_BOTTLES_PER_LOT })}
        </p>
      </section>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="auction-title">{t('auctions.titleLabel')}</Label>
        <Input
          id="auction-title"
          value={title}
          onChange={event => setTitle(event.target.value)}
          maxLength={MAX_AUCTION_TITLE}
          placeholder={rows.length === 1 ? nameOf(rows[0].bottle) : undefined}
        />
        {rows.length > 1 && <span className="text-xs text-muted-foreground">{t('auctions.titleHint')}</span>}
      </div>

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="auction-description">
          {t('auctions.descriptionLabel')} <span className="text-muted-foreground">({t('auctions.optional')})</span>
        </Label>
        <Textarea
          id="auction-description"
          value={description}
          onChange={event => setDescription(event.target.value)}
          maxLength={MAX_AUCTION_DESCRIPTION}
          rows={3}
        />
      </div>

      <div className="grid gap-4 sm:grid-cols-2">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="auction-starting-price">{t('auctions.startingPriceLabel')}</Label>
          <Input
            id="auction-starting-price"
            type="number"
            min={0}
            step="0.01"
            inputMode="decimal"
            value={startingPrice}
            onChange={event => setStartingPrice(event.target.value)}
          />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label id="auction-currency-label">{t('auctions.currencyLabel')}</Label>
          <Select value={currency} onValueChange={setCurrency}>
            <SelectTrigger aria-labelledby="auction-currency-label" className="h-9">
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
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="auction-increment">
            {t('auctions.incrementLabel')} <span className="text-muted-foreground">({t('auctions.optional')})</span>
          </Label>
          <Input
            id="auction-increment"
            type="number"
            min={0}
            step="0.01"
            inputMode="decimal"
            value={minIncrement}
            onChange={event => setMinIncrement(event.target.value)}
            placeholder={t('auctions.incrementPlaceholder')}
          />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="auction-reserve">
            {t('auctions.reserveLabel')} <span className="text-muted-foreground">({t('auctions.optional')})</span>
          </Label>
          <Input
            id="auction-reserve"
            type="number"
            min={0}
            step="0.01"
            inputMode="decimal"
            value={reservePrice}
            onChange={event => setReservePrice(event.target.value)}
            aria-describedby="auction-reserve-hint"
          />
        </div>
      </div>
      <p id="auction-reserve-hint" className="-mt-3 text-xs text-muted-foreground">
        {t('auctions.reserveHint')}
      </p>

      <div className="flex flex-col gap-1.5">
        <Label id="auction-duration-label">{t('auctions.durationLabel')}</Label>
        <Select value={String(durationDays)} onValueChange={value => setDurationDays(Number(value))}>
          <SelectTrigger aria-labelledby="auction-duration-label" className="h-9 w-40">
            <SelectValue />
          </SelectTrigger>
          <SelectContent>
            {AUCTION_DURATIONS.map(days => (
              <SelectItem key={days} value={String(days)}>
                {t('auctions.durationDays', { count: days })}
              </SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>

      <label className="flex cursor-pointer items-start gap-3 rounded-md border border-primary/15 bg-primary/[0.04] p-3 text-sm leading-relaxed text-foreground">
        <input
          type="checkbox"
          checked={acceptLegalNotice}
          onChange={event => setAcceptLegalNotice(event.target.checked)}
          className="mt-1 size-4 shrink-0 accent-primary"
        />
        <span>{t('auctions.legalNotice')}</span>
      </label>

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
          {mutation.isPending ? t('auctions.submitting') : t('auctions.submit')}
        </Button>
      </DialogFooter>
    </form>
  )
}
