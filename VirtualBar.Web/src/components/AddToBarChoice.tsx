import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Check, X } from 'lucide-react'
import type { OfferBarChoice } from '../types'
import { Button } from '@/components/ui/button'

/**
 * The buyer's choice about what a completed deal brought them: "Добави в бара", and "Не, благодаря" while they have not
 * answered. After "No" only adding is left, so they can change their mind. It serves both kinds of deal: the bottle of
 * an offer (#218) and the lot of an auction (#215), each giving its own calls and texts. Shown on the Offers page, the
 * auction's page and in the notification that asks; renders nothing once the bottles are in the bar.
 */
export default function AddToBarChoice({
  barChoice,
  add,
  skip,
  question,
  skippedHint,
  onAnswered,
}: {
  barChoice: OfferBarChoice
  /** Puts the bottles in the buyer's bar. */
  add: () => Promise<unknown>
  /** Answers "No, thanks". */
  skip: () => Promise<unknown>
  /** The question while the buyer has not answered. */
  question: string
  /** What is left to say after "No". */
  skippedHint: string
  onAnswered?: () => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  // Adding puts bottles in the bar, with their value, their badges and the followers' feed; saying no changes the deal.
  const onSuccess = () => {
    queryClient.invalidateQueries({ queryKey: ['offers'] })
    queryClient.invalidateQueries({ queryKey: ['auctions'] })
    queryClient.invalidateQueries({ queryKey: ['bottles'] })
    queryClient.invalidateQueries({ queryKey: ['collectionValue'] })
    queryClient.invalidateQueries({ queryKey: ['badges'] })
    queryClient.invalidateQueries({ queryKey: ['notifications'] })
    onAnswered?.()
  }

  const addMutation = useMutation({ mutationFn: add, onSuccess })
  const skipMutation = useMutation({ mutationFn: skip, onSuccess })

  if (barChoice === 'Added') return null

  const pending = addMutation.isPending || skipMutation.isPending
  const failed = addMutation.isError || skipMutation.isError

  return (
    <div className="flex flex-col items-end gap-2">
      <p className="text-right text-xs text-muted-foreground">{barChoice === 'Skipped' ? skippedHint : question}</p>
      <div className="flex flex-wrap justify-end gap-2">
        <Button size="sm" onClick={() => addMutation.mutate()} disabled={pending}>
          <Check className="size-3.5" />
          {t('offers.addToBar')}
        </Button>
        {barChoice === 'Pending' && (
          <Button size="sm" variant="outline" onClick={() => skipMutation.mutate()} disabled={pending}>
            <X className="size-3.5" />
            {t('offers.skipAddToBar')}
          </Button>
        )}
      </div>
      {failed && (
        <p role="alert" className="text-right text-xs text-destructive">
          {t('offers.errorRespond')}
        </p>
      )}
    </div>
  )
}
