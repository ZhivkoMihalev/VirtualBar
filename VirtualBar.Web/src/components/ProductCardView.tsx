import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { Factory } from 'lucide-react'
import type { ProductCard } from '../types'
import { CATEGORY_COLORS } from '../lib/bottlePalette'
import { formatNumber } from '@/lib/localeFormat'
import { brandToShow } from '@/lib/productName'
import { BottleSvg } from './BarShelf'
import { Badge } from '@/components/ui/badge'
import { Card } from '@/components/ui/card'

/**
 * A catalog product card, linked to its product page: on `/catalog` and on a distillery's page (#129). The distillery
 * gets a link of its own under the card, outside the product link, since a link cannot hold another one; the distillery
 * page leaves it out (`showDistillery={false}`), where every card is of that distillery.
 */
export default function ProductCardView({
  product,
  showDistillery = true,
}: {
  product: ProductCard
  showDistillery?: boolean
}) {
  const { t, i18n } = useTranslation()
  const cat = CATEGORY_COLORS[product.category]
  // The brand is worth a mention only when the label says something other than the distillery, and the name does not
  // already start with it ("Aperol", "Jameson 18 Year Old", #183).
  const brand = brandToShow(product.name, product.brand !== product.distilleryName ? product.brand : null)
  const distilleryLink = showDistillery && product.distilleryId != null && product.distilleryName != null
  const hasActivity = product.reviewsCount > 0 || product.ownersCount > 0 || product.listingsCount > 0

  return (
    <Card className="h-full gap-0 overflow-hidden p-0 transition-all hover:-translate-y-0.5 hover:ring-primary/30">
      <Link
        to={`/product/${product.id}`}
        className="flex flex-1 flex-col rounded-t-lg focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
      >
        <div
          className="flex h-40 items-center justify-center overflow-hidden"
          style={{ background: `radial-gradient(ellipse at 50% 40%, ${cat.glow}1A, var(--background))` }}
        >
          {product.imageUrl ? (
            <img src={product.imageUrl} alt={product.name} loading="lazy" className="size-full object-contain p-3" />
          ) : (
            <div className="w-[50px]">
              <BottleSvg category={product.category} condition="Sealed" />
            </div>
          )}
        </div>

        <div className="flex flex-1 flex-col p-4">
          <div className="mb-2.5 flex flex-wrap items-center gap-2">
            <Badge
              variant="outline"
              style={{ backgroundColor: `${cat.glass}22`, borderColor: `${cat.glass}55`, color: cat.glass }}
            >
              {cat.label}
            </Badge>
            {product.age != null && (
              <Badge variant="outline" className="text-muted-foreground">
                {t('products.ageSuffix', { age: product.age })}
              </Badge>
            )}
            {product.volumeMl != null && (
              <Badge variant="outline" className="text-muted-foreground">
                {t('products.volumeSuffix', { volume: product.volumeMl })}
              </Badge>
            )}
          </div>

          <div className="font-heading text-base font-semibold text-foreground">{product.name}</div>
          {brand && <div className="text-sm italic text-muted-foreground">{brand}</div>}

          {/* Most catalog products have no community activity yet; they get no footer at all rather than an empty rule. */}
          {hasActivity && (
            <div className="mt-auto flex flex-wrap items-center gap-x-3 gap-y-1 border-t border-border pt-3 text-xs text-muted-foreground">
              {product.reviewsCount > 0 && product.averageScore != null && (
                <span className="font-medium text-primary">
                  ★ {formatNumber(product.averageScore, i18n.language)}{' '}
                  <span className="font-normal text-muted-foreground">
                    ({t('catalog.reviews', { count: product.reviewsCount })})
                  </span>
                </span>
              )}
              {product.ownersCount > 0 && <span>{t('catalog.owners', { count: product.ownersCount })}</span>}
              {product.listingsCount > 0 && (
                <span className="text-primary">{t('catalog.forSale', { count: product.listingsCount })}</span>
              )}
            </div>
          )}
        </div>
      </Link>

      {distilleryLink && (
        <Link
          to={`/distillery/${product.distilleryId}`}
          className="flex items-center gap-1.5 border-t border-border/60 px-4 py-2.5 text-xs italic text-muted-foreground transition-colors hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-primary"
        >
          <Factory className="size-3.5 shrink-0" aria-hidden />
          <span className="truncate">{product.distilleryName}</span>
        </Link>
      )}
    </Card>
  )
}
