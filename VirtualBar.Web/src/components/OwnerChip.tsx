import { Link } from 'react-router-dom'
import type { ProductOwner } from '../types'
import Avatar from './Avatar'

/** A collector who owns a product or a distillery's bottles, linked to their bar, with their bottle count past one. */
export default function OwnerChip({ owner }: { owner: ProductOwner }) {
  return (
    <Link
      to={`/bar/${owner.userId}`}
      className="flex items-center gap-2.5 rounded-md border border-border px-3 py-2 transition-colors hover:border-primary/40"
    >
      <Avatar displayName={owner.displayName} avatarUrl={owner.avatarUrl} size={32} />
      <span className="min-w-0 flex-1 truncate text-sm">{owner.displayName}</span>
      {owner.bottleCount > 1 && <span className="text-xs text-primary">×{owner.bottleCount}</span>}
    </Link>
  )
}
