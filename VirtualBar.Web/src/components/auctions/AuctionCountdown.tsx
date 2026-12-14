import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { formatRemaining, remainingMs } from '@/lib/auctions'
import { cn } from '@/lib/utils'

/**
 * The time left until `endsAt`, ticking every second (#215). `offsetMs` is how far the server's clock is ahead of this
 * one (`clockOffset`), so the auction's page counts down by the server; a card, which has no server time, passes none.
 * Shows `auctions.ended` once nothing is left: the job closes the auction within a minute.
 * Its digits are tabular and it never breaks, so its width stays the same from one second to the next: with Inter's
 * own digits it changed every second, and the card's row wrapped and unwrapped with it (#239).
 */
export default function AuctionCountdown({
  endsAt,
  offsetMs = 0,
  className,
}: {
  endsAt: string
  offsetMs?: number
  className?: string
}) {
  const { t } = useTranslation()
  const [now, setNow] = useState(() => Date.now())

  useEffect(() => {
    const handle = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(handle)
  }, [])

  const left = remainingMs(endsAt, offsetMs, now)

  return (
    <span className={cn('whitespace-nowrap tabular-nums', className)} aria-live="off">
      {left > 0 ? t('auctions.endsIn', { time: formatRemaining(left, t) }) : t('auctions.ended')}
    </span>
  )
}
