import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { ChevronDown, Factory, Pencil, Trash2 } from 'lucide-react'
import type { NewsPost } from '../types'
import { cn } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'

const PREVIEW_LENGTH = 280

function formatDate(iso: string) {
  return new Date(iso).toLocaleDateString('en-US', { year: 'numeric', month: 'long', day: 'numeric' })
}

/**
 * A news post: the home feed's card and the distillery page's (#142). It names the distilleries the post is about, each
 * linked to its page. Edit and delete are offered only when the caller passes them (the home page, for an admin).
 */
export default function NewsPostCard({
  post,
  onEdit,
  onDelete,
}: {
  post: NewsPost
  onEdit?: () => void
  onDelete?: () => void
}) {
  const { t } = useTranslation()
  const [expanded, setExpanded] = useState(false)

  const isLong = post.content.length > PREVIEW_LENGTH
  const lastSpace = post.content.lastIndexOf(' ', PREVIEW_LENGTH)
  const displayContent =
    !expanded && isLong
      ? post.content.slice(0, lastSpace > 0 ? lastSpace : PREVIEW_LENGTH) + '…'
      : post.content
  const distilleries = post.distilleries ?? []

  return (
    <Card className="group gap-0 overflow-hidden border-l-[3px] border-l-primary p-0 transition-all hover:-translate-y-1 hover:shadow-xl">
      {post.coverImageUrl && (
        <div className="h-56 overflow-hidden">
          <img
            src={post.coverImageUrl}
            alt={post.title}
            className="size-full object-cover transition-transform duration-500 group-hover:scale-[1.04]"
          />
        </div>
      )}

      <div className="space-y-3 p-7">
        <div className="flex items-center gap-2.5 text-xs font-medium uppercase tracking-wide text-primary">
          <span className="h-px w-6 bg-primary" />
          {t('hero.title')}
        </div>

        <h2 className="font-heading text-2xl font-semibold text-foreground">{post.title}</h2>

        {distilleries.length > 0 && (
          <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
            <Factory className="size-3.5 text-muted-foreground" aria-hidden />
            {distilleries.map(distillery => (
              <Link
                key={distillery.id}
                to={`/distillery/${distillery.id}`}
                className="italic text-primary underline-offset-4 hover:underline"
              >
                {distillery.name}
              </Link>
            ))}
          </div>
        )}

        <p className="whitespace-pre-wrap text-sm leading-relaxed text-muted-foreground">
          {displayContent}
        </p>

        {isLong && (
          <Button
            variant="link"
            size="sm"
            className="h-auto gap-1.5 px-0"
            onClick={() => setExpanded(e => !e)}
          >
            {expanded ? t('home.readLess') : t('home.readMore')}
            <ChevronDown className={cn('size-3.5 transition-transform', expanded && 'rotate-180')} />
          </Button>
        )}
      </div>

      <div className="flex flex-wrap items-center justify-between gap-3 border-t border-border px-7 py-4">
        <div className="text-sm italic text-muted-foreground">
          {t('home.authorBy', { name: post.authorDisplayName })} · {formatDate(post.createdAt)}
        </div>

        {(onEdit || onDelete) && (
          <div className="flex gap-2">
            {onEdit && (
              <Button variant="outline" size="sm" onClick={onEdit} aria-label={t('home.editBtn')}>
                <Pencil className="size-3.5" />
                {t('home.editBtn')}
              </Button>
            )}
            {onDelete && (
              <Button
                variant="outline"
                size="sm"
                onClick={onDelete}
                aria-label={t('home.deleteBtn')}
                className="border-destructive/40 text-destructive hover:bg-destructive/10"
              >
                <Trash2 className="size-3.5" />
                {t('home.deleteBtn')}
              </Button>
            )}
          </div>
        )}
      </div>
    </Card>
  )
}
