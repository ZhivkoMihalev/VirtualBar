import type { KeyboardEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { ChevronLeft, ChevronRight } from 'lucide-react'
import type { LightboxPhoto } from '../types'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogTitle } from '@/components/ui/dialog'

/**
 * A photo at full size in a dialog, with previous and next, the arrow keys and Escape (#142, #237). The caller owns
 * which photo is open: `index` null keeps the dialog closed, and every move or close goes through `onIndexChange`.
 * The distillery page, the auction page and the bottle panel share it.
 */
export default function PhotoLightbox({
  photos,
  index,
  onIndexChange,
}: {
  photos: LightboxPhoto[]
  index: number | null
  onIndexChange: (index: number | null) => void
}) {
  const { t } = useTranslation()
  const open = index !== null && index < photos.length ? index : null

  const step = (delta: number) => {
    if (open === null) return
    onIndexChange((open + delta + photos.length) % photos.length)
  }

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'ArrowLeft') step(-1)
    if (event.key === 'ArrowRight') step(1)
  }

  return (
    <Dialog open={open !== null} onOpenChange={o => !o && onIndexChange(null)}>
      <DialogContent className="sm:max-w-4xl" onKeyDown={onKeyDown}>
        {open !== null && (
          <>
            <DialogTitle className="sr-only">{photos[open].alt}</DialogTitle>
            <DialogDescription className="sr-only">
              {t('photos.counter', { number: open + 1, count: photos.length })}
            </DialogDescription>
            <img src={photos[open].url} alt={photos[open].alt} className="max-h-[75vh] w-full rounded-md object-contain" />
            {photos.length > 1 && (
              <div className="flex items-center justify-between">
                <Button variant="outline" size="sm" onClick={() => step(-1)}>
                  <ChevronLeft className="size-4" />
                  {t('photos.previous')}
                </Button>
                <span className="text-sm text-muted-foreground">
                  {t('photos.counter', { number: open + 1, count: photos.length })}
                </span>
                <Button variant="outline" size="sm" onClick={() => step(1)}>
                  {t('photos.next')}
                  <ChevronRight className="size-4" />
                </Button>
              </div>
            )}
          </>
        )}
      </DialogContent>
    </Dialog>
  )
}
