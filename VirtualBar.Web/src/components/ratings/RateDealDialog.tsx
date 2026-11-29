import { useState } from 'react'
import type { FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { rateDeal, updateDealRating } from '../../api/offersApi'
import type { Offer } from '../../types'
import { StarInput } from './Stars'
import { Button } from '@/components/ui/button'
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

/** The API's limit on a comment (#128). */
const MAX_COMMENT_LENGTH = 500

/**
 * Rates the other side of a deal that ended, or changes one's own rating while it is hidden (#128). The rating stays
 * hidden until the other side rates too or the deal's rating window closes on `closesOn`, which the dialog says before
 * anything is sent.
 */
export default function RateDealDialog({
  offer,
  counterpartyName,
  closesOn,
  open,
  onOpenChange,
}: {
  offer: Offer
  counterpartyName: string
  /** The last day of the rating window, formatted for the page. */
  closesOn: string
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const { t } = useTranslation()

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="sm:max-w-md">
        <DialogHeader>
          <DialogTitle>{t('ratings.rateTitle', { name: counterpartyName })}</DialogTitle>
          <DialogDescription>{t('ratings.rateExplanation', { name: counterpartyName, date: closesOn })}</DialogDescription>
        </DialogHeader>
        {/* Mounted only while open, so every opening starts from the rating as it is saved. */}
        {open && <RateDealForm offer={offer} onDone={() => onOpenChange(false)} />}
      </DialogContent>
    </Dialog>
  )
}

function RateDealForm({ offer, onDone }: { offer: Offer; onDone: () => void }) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const rating = offer.myRating
  const [stars, setStars] = useState(rating?.stars ?? 0)
  const [comment, setComment] = useState(rating?.comment ?? '')

  // A refusal means the deal moved on (the other side rated, the window closed), so the page reloads what is true now.
  const refresh = () => {
    queryClient.invalidateQueries({ queryKey: ['offers'] })
    queryClient.invalidateQueries({ queryKey: ['ratings'] })
  }

  const mutation = useMutation({
    mutationFn: () => {
      const payload = { stars, comment: comment.trim() || undefined }
      return rating ? updateDealRating(offer.id, payload) : rateDeal(offer.id, payload)
    },
    onSuccess: () => {
      refresh()
      onDone()
    },
    onError: refresh,
  })

  const submit = (event: FormEvent) => {
    event.preventDefault()
    mutation.mutate()
  }

  return (
    <form onSubmit={submit} className="flex flex-col gap-4">
      <StarInput value={stars} onChange={setStars} />

      <div className="flex flex-col gap-1.5">
        <Label htmlFor="deal-rating-comment">{t('ratings.commentLabel')}</Label>
        <Textarea
          id="deal-rating-comment"
          value={comment}
          onChange={event => setComment(event.target.value)}
          maxLength={MAX_COMMENT_LENGTH}
          placeholder={t('ratings.commentPlaceholder')}
          rows={4}
        />
        <span className="self-end text-xs text-muted-foreground">
          {t('ratings.commentLength', { length: comment.length, max: MAX_COMMENT_LENGTH })}
        </span>
      </div>

      {mutation.isError && (
        <p role="alert" className="text-sm text-destructive">
          {t('ratings.errorSave')}
        </p>
      )}

      <DialogFooter>
        <Button type="button" variant="outline" onClick={onDone}>
          {t('ratings.cancel')}
        </Button>
        <Button type="submit" disabled={stars === 0 || mutation.isPending}>
          {mutation.isPending ? t('ratings.saving') : t('ratings.save')}
        </Button>
      </DialogFooter>
    </form>
  )
}
