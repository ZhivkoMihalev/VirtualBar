import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import PhotoLightbox from '../PhotoLightbox'
import type { AuctionItem, LightboxPhoto } from '../../types'
import { withBrand } from '@/lib/productName'
import { cn } from '@/lib/utils'

/**
 * Every photo of every bottle of a lot, in the lot's order (#237): one large, the others as thumbnails that bring it
 * up, and the large one opens full size. A lot started before photos were required may have none: then it renders
 * nothing.
 */
export default function LotPhotos({ items }: { items: AuctionItem[] }) {
  const { t } = useTranslation()
  const [shown, setShown] = useState(0)
  const [open, setOpen] = useState<number | null>(null)

  const photos: LightboxPhoto[] = items.flatMap(item =>
    item.imageUrls.map((url, index) => ({ url, alt: t('photos.alt', { name: withBrand(item.name, item.productBrand), number: index + 1 }) })),
  )
  if (photos.length === 0) return null
  const current = Math.min(shown, photos.length - 1)

  return (
    <section aria-label={t('auctions.lotPhotos')}>
      <button
        type="button"
        onClick={() => setOpen(current)}
        aria-label={t('photos.open', { number: current + 1 })}
        className="block w-full cursor-zoom-in overflow-hidden rounded-md border border-primary/15 bg-black/30 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        <img src={photos[current].url} alt={photos[current].alt} className="h-80 w-full object-contain" />
      </button>

      {photos.length > 1 && (
        <ul className="mt-3 flex gap-2 overflow-x-auto [scrollbar-width:none]">
          {photos.map((photo, index) => (
            <li key={`${index}-${photo.url}`} className="shrink-0">
              <button
                type="button"
                onClick={() => setShown(index)}
                aria-label={t('photos.show', { number: index + 1 })}
                aria-pressed={index === current}
                className={cn(
                  'block size-16 overflow-hidden rounded border transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
                  index === current ? 'border-primary' : 'border-primary/15 hover:border-primary/60',
                )}
              >
                <img src={photo.url} alt="" className="size-full object-cover" />
              </button>
            </li>
          ))}
        </ul>
      )}

      <PhotoLightbox photos={photos} index={open} onIndexChange={setOpen} />
    </section>
  )
}
