import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useTranslation } from 'react-i18next'
import { Check, X } from 'lucide-react'
import { addToBar, skipAddToBar } from '../api/offersApi'
import type { OfferBarChoice } from '../types'
import { Button } from '@/components/ui/button'

/**
 * The buyer's choice about the bottle of a completed deal (#218): "Добави в бара", and "Не, благодаря" while they have
 * not answered. After "No" only adding is left, so they can change their mind. Shown on the Offers page and in the
 * notification that asks; renders nothing once the bottle is in the bar.
 */
export default function AddToBarChoice({
  offerId,
  barChoice,
  onAnswered,
}: {
  offerId: string
  barChoice: OfferBarChoice
  onAnswered?: () => void
}) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  // Adding puts a bottle in the bar, with its value, its badge and the followers' feed; saying no changes the offer only.
  const onSuccess = () => {
    queryClient.invalidateQueries({ queryKey: ['offers'] })
    queryClient.invalidateQueries({ queryKey: ['bottles'] })
    queryClient.invalidateQueries({ queryKey: ['collectionValue'] })
    queryClient.invalidateQueries({ queryKey: ['badges'] })
    queryClient.invalidateQueries({ queryKey: ['notifications'] })
    onAnswered?.()
  }

  const addMutation = useMutation({ mutationFn: () => addToBar(offerId), onSuccess })
  const skipMutation = useMutation({ mutationFn: () => skipAddToBar(offerId), onSuccess })

  if (barChoice === 'Added') return null

  const pending = addMutation.isPending || skipMutation.isPending
  const failed = addMutation.isError || skipMutation.isError

  return (
    <div className="flex flex-col items-end gap-2">
      <p className="text-right text-xs text-muted-foreground">
        {barChoice === 'Skipped' ? t('offers.skippedHint') : t('offers.addToBarQuestion')}
      </p>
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
