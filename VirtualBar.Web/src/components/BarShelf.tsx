import { useId, useRef, useState } from 'react'
import type { CSSProperties } from 'react'
import { createPortal } from 'react-dom'
import { useTranslation } from 'react-i18next'
import { Gavel } from 'lucide-react'
import type { Bottle, SpiritCategory, BottleCondition } from '../types'
import { CAP_COLOR, CATEGORY_COLORS, LIQUID_LEVEL } from '../lib/bottlePalette'
import { BRAND_MARK } from '../lib/brand'
import { withBrand } from '../lib/productName'

type BottleShapeKey = 'shoulder' | 'decanter' | 'tall' | 'round' | 'crystal'

interface BottleShapeDef {
  viewW: number
  viewH: number
  path: string
  bodyTop: number
  bodyBottom: number
  cap: { x: number; y: number; w: number; h: number }
  label?: { x: number; y: number; w: number; h: number }
  baseW: number
}

const SHAPES: Record<BottleShapeKey, BottleShapeDef> = {
  // Square shoulders — classic single malt (Whisky, Tequila)
  shoulder: {
    viewW: 56,
    viewH: 150,
    path: 'M 23 6 L 33 6 L 33 28 L 44 38 L 44 136 C 44 145 39 148 28 148 C 17 148 12 145 12 136 L 12 38 L 23 28 Z',
    bodyTop: 40,
    bodyBottom: 148,
    cap: { x: 21, y: 0, w: 14, h: 8 },
    label: { x: 17, y: 76, w: 22, h: 40 },
    baseW: 54,
  },
  // Wide-bellied carafe (Cognac, Brandy)
  decanter: {
    viewW: 64,
    viewH: 132,
    path: 'M 28 6 L 36 6 L 36 30 C 51 38 58 51 58 66 L 58 112 C 58 123 48 128 32 128 C 16 128 6 123 6 112 L 6 66 C 6 51 13 38 28 30 Z',
    bodyTop: 58,
    bodyBottom: 128,
    cap: { x: 26, y: 0, w: 12, h: 8 },
    label: { x: 20, y: 78, w: 24, h: 30 },
    baseW: 62,
  },
  // Tall and slim (Gin, Vodka)
  tall: {
    viewW: 44,
    viewH: 170,
    path: 'M 17 6 L 27 6 L 27 24 L 33 36 L 33 156 C 33 163 29 166 22 166 C 15 166 11 163 11 156 L 11 36 L 17 24 Z',
    bodyTop: 38,
    bodyBottom: 166,
    cap: { x: 15, y: 0, w: 14, h: 8 },
    label: { x: 14, y: 72, w: 16, h: 50 },
    baseW: 42,
  },
  // Rounded shoulders (Rum, Other)
  round: {
    viewW: 50,
    viewH: 155,
    path: 'M 20 7 L 30 7 C 33 8 35 18 34 24 C 42 32 44 42 44 52 L 44 128 C 44 142 37 150 25 150 C 13 150 6 142 6 128 L 6 52 C 6 42 8 32 16 24 C 15 18 17 8 20 7 Z',
    bodyTop: 30,
    bodyBottom: 150,
    cap: { x: 16, y: 0, w: 18, h: 8 },
    label: { x: 13, y: 72, w: 24, h: 38 },
    baseW: 50,
  },
  // Faceted crystal decanter — limited editions, no paper label
  crystal: {
    viewW: 52,
    viewH: 178,
    path: 'M 21 4 L 31 4 L 34 20 L 30 32 C 40 40 44 52 44 66 L 44 158 C 44 169 36 174 26 174 C 16 174 8 169 8 158 L 8 66 C 8 52 12 40 22 32 L 18 20 Z',
    bodyTop: 68,
    bodyBottom: 174,
    cap: { x: 19, y: 0, w: 14, h: 10 },
    baseW: 48,
  },
}

const CATEGORY_SHAPE: Record<SpiritCategory, BottleShapeKey> = {
  Whisky: 'shoulder',
  Tequila: 'shoulder',
  Cognac: 'decanter',
  Brandy: 'decanter',
  Gin: 'tall',
  Vodka: 'tall',
  Rum: 'round',
  Other: 'round',
}

function bottleShape(category: SpiritCategory, isLimited?: boolean): BottleShapeDef {
  return isLimited ? SHAPES.crystal : SHAPES[CATEGORY_SHAPE[category]]
}

function volumeScale(volumeMl?: number | null): number {
  if (!volumeMl) return 1
  return Math.min(1.12, Math.max(0.82, 0.55 + 0.45 * (volumeMl / 700)))
}

export function BottleSvg({
  category,
  condition,
  isLimited,
  plain,
}: {
  category: SpiritCategory
  condition: BottleCondition
  isLimited?: boolean
  plain?: boolean
}) {
  const uid = useId().replace(/:/g, '')
  const col = CATEGORY_COLORS[category]
  const shape = bottleShape(category, isLimited)
  const level = LIQUID_LEVEL[condition]

  const liquidHeight = (shape.bodyBottom - shape.bodyTop) * level
  const liquidY = shape.bodyBottom - liquidHeight

  const bodyId = `grad-body-${uid}`
  const glassId = `grad-glass-${uid}`
  const highlightId = `grad-highlight-${uid}`
  const clipId = `clip-${uid}`

  return (
    <svg
      viewBox={`0 0 ${shape.viewW} ${shape.viewH}`}
      style={{
        display: 'block',
        width: '100%',
        height: 'auto',
        filter: plain ? undefined : `drop-shadow(0 4px 12px ${col.glow}50)`,
      }}
    >
      <defs>
        <linearGradient id={bodyId} x1="0" y1="0" x2="1" y2="0">
          <stop offset="0%" stopColor={col.body} stopOpacity="0.95" />
          <stop offset="45%" stopColor={col.glass} stopOpacity="0.85" />
          <stop offset="100%" stopColor={col.body} stopOpacity="0.95" />
        </linearGradient>
        <linearGradient id={glassId} x1="0" y1="0" x2="1" y2="0">
          <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.2" />
          <stop offset="50%" stopColor="#FFFFFF" stopOpacity="0" />
          <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0.1" />
        </linearGradient>
        <linearGradient id={highlightId} x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stopColor="#FFFFFF" stopOpacity="0.35" />
          <stop offset="100%" stopColor="#FFFFFF" stopOpacity="0.04" />
        </linearGradient>
        <clipPath id={clipId}>
          <path d={shape.path} />
        </clipPath>
      </defs>

      <path
        d={shape.path}
        fill={`url(#${bodyId})`}
        stroke={shape === SHAPES.crystal ? 'rgba(201,168,76,0.4)' : 'rgba(0,0,0,0.4)'}
        strokeWidth="0.6"
      />

      {level > 0 && (
        <rect
          x="0"
          y={liquidY}
          width={shape.viewW}
          height={liquidHeight + 2}
          fill={col.glass}
          opacity="0.9"
          clipPath={`url(#${clipId})`}
        />
      )}

      <path d={shape.path} fill={`url(#${glassId})`} />

      <rect
        x={Math.round(shape.viewW * 0.2)}
        y={shape.bodyTop - 8}
        width="3"
        height={shape.bodyBottom - shape.bodyTop}
        rx="1.5"
        fill={`url(#${highlightId})`}
        clipPath={`url(#${clipId})`}
      />

      {shape === SHAPES.crystal && (
        <rect
          x={Math.round(shape.viewW * 0.48)}
          y={shape.bodyTop - 14}
          width="3"
          height={shape.bodyBottom - shape.bodyTop}
          rx="1.5"
          fill="#FFFFFF"
          opacity="0.12"
          clipPath={`url(#${clipId})`}
        />
      )}

      {shape.label && (
        <rect
          x={shape.label.x}
          y={shape.label.y}
          width={shape.label.w}
          height={shape.label.h}
          rx="2"
          fill="#EAE0C8"
          opacity="0.92"
        />
      )}

      <rect
        x={shape.cap.x}
        y={shape.cap.y}
        width={shape.cap.w}
        height={shape.cap.h}
        rx="2"
        fill={CAP_COLOR[condition]}
        stroke="rgba(0,0,0,0.4)"
        strokeWidth="0.5"
      />
    </svg>
  )
}

const plaqueStyle: CSSProperties = {
  position: 'relative',
  zIndex: 2,
  marginTop: 6,
  maxWidth: 90,
  padding: '2px 8px',
  fontSize: 11,
  letterSpacing: '0.04em',
  whiteSpace: 'nowrap',
  overflow: 'hidden',
  textOverflow: 'ellipsis',
  color: '#F0DCA8',
  background: 'linear-gradient(180deg, #8A6A28, #5C431A)',
  border: '0.5px solid rgba(232,200,112,0.5)',
  borderRadius: 3,
}

/** The emblem on the floor's brass plaque, next to "EST. MMXXVI" (#251). */
const plaqueMarkStyle: CSSProperties = {
  height: 26,
  width: 'auto',
  marginRight: 10,
  opacity: 0.75,
}

const hoverCardStyle: CSSProperties = {
  position: 'fixed',
  transform: 'translateX(-50%)',
  width: 150,
  padding: 8,
  background: 'rgba(16,8,4,0.97)',
  border: '1px solid rgba(201,168,76,0.45)',
  borderRadius: 6,
  zIndex: 900,
  pointerEvents: 'none',
}

/**
 * How far a bottle rises when pointed at, or when another is dragged onto it. The tallest one leaves 7 px free in its
 * slot, and the row cuts off what goes above it; the bounce of `bottleLiftStyle` goes a little higher than this.
 */
const LIFT = 6

/**
 * What rises: the bottle with its marks and label. The card around it stays, so the pointer at the label's lower edge
 * does not lose the bottle that rose from under it (#307).
 */
const bottleLiftStyle: CSSProperties = {
  position: 'relative',
  display: 'flex',
  flexDirection: 'column',
  alignItems: 'center',
  transition: 'transform 0.25s cubic-bezier(0.34, 1.56, 0.64, 1)',
}

const reflectionStyle: CSSProperties = {
  position: 'absolute',
  top: '100%',
  left: 0,
  right: 0,
  marginTop: 1,
  transform: 'scaleY(-1)',
  opacity: 0.35,
  maskImage: 'linear-gradient(to top, rgba(0,0,0,0.5) 0%, transparent 40%)',
  WebkitMaskImage: 'linear-gradient(to top, rgba(0,0,0,0.5) 0%, transparent 40%)',
  pointerEvents: 'none',
}

const hoverFactsStyle: CSSProperties = {
  marginTop: 2,
  fontSize: 11,
  color: 'rgba(232,200,112,0.6)',
}

// The score sits on the bottle itself, low on its glass, so it stays on the bottle's own shelf. At the top of the
// slot it stood among the name labels of the shelf above and covered one of them (#206).
const scoreBadgeStyle: CSSProperties = {
  position: 'absolute',
  bottom: 6,
  left: '50%',
  transform: 'translateX(-50%)',
  zIndex: 6,
  padding: '1px 7px',
  fontSize: 10,
  fontWeight: 600,
  lineHeight: 1.5,
  whiteSpace: 'nowrap',
  color: '#E8C870',
  background: 'rgba(16,8,4,0.92)',
  border: '1px solid rgba(201,168,76,0.5)',
  borderRadius: 999,
  boxShadow: '0 0 8px rgba(201,168,76,0.25)',
}

// A stack of identical bottles is one card, so the count has to be on it. Sits bottom-right of
// the bottle column, clear of the limited diamond, the for-sale dot and the score badge.
const quantityBadgeStyle: CSSProperties = {
  position: 'absolute',
  bottom: 30,
  right: 0,
  zIndex: 6,
  padding: '0 6px',
  fontSize: 10,
  fontWeight: 700,
  lineHeight: 1.7,
  whiteSpace: 'nowrap',
  color: '#1C0904',
  background: 'linear-gradient(180deg, #E8C870, #C9A84C)',
  border: '0.5px solid rgba(232,200,112,0.7)',
  borderRadius: 999,
  boxShadow: '0 0 8px rgba(201,168,76,0.35)',
}

// The small marks of a bottle stand beside its neck, below the cap, where every shape and size leaves room. At the top of
// the slot the row of the shelf cut them off, and from the second shelf on they stood among the name labels of the shelf
// above, like the score badge once did (#206, #303).
const markStyle: CSSProperties = {
  position: 'absolute',
  top: 10,
  height: 11,
  zIndex: 5,
}

/** Left of the neck: the for-sale dot, then the gavel. */
const leftMarksStyle: CSSProperties = {
  ...markStyle,
  right: 'calc(50% + 12px)',
  display: 'flex',
  alignItems: 'center',
  gap: 4,
}

const forSaleDotStyle: CSSProperties = {
  width: 7,
  height: 7,
  borderRadius: '50%',
  background: '#4A9A6A',
  boxShadow: '0 0 6px rgba(74,154,106,0.9)',
}

/** The gavel of a bottle on a running auction (#215). */
const auctionMarkStyle: CSSProperties = {
  display: 'flex',
  color: '#E8C870',
  filter: 'drop-shadow(0 0 4px rgba(201,168,76,0.8))',
}

/** Right of the neck: the diamond of a limited edition. */
const limitedMarkStyle: CSSProperties = {
  ...markStyle,
  left: 'calc(50% + 12px)',
  fontSize: 10,
  lineHeight: '11px',
  color: '#E8C870',
  textShadow: '0 0 6px rgba(201,168,76,0.8)',
}

const hoverPhotoStyle: CSSProperties = {
  display: 'block',
  width: '100%',
  height: 72,
  objectFit: 'cover',
  borderRadius: 4,
  background: '#1C0E06',
}

// A bar has as many shelves of eight as its bottles need, never fewer than two (#155). The scene's
// height is that of two shelves, and each shelf past two adds one shelf pitch, so a bar of up to 16
// bottles looks as it always did.
const SHELF_SIZE = 8
const MIN_SHELVES = 2
const SHELF_PITCH = 205
const FLOOR_HEIGHT = 60
const TWO_SHELF_SCENE_HEIGHT = 560

// Bottles appear one after another, but past the first two shelves at once: otherwise the last
// bottle of a large bar would take seconds to show.
const MAX_STAGGERED_BOTTLES = 16

export interface ShelfDnd {
  dragIndex: number | null
  overIndex: number | null
  start: (index: number) => void
  over: (index: number) => void
  end: () => void
  drop: (index: number) => void
  dropAtEnd: () => void
}

export function BottleCard({
  bottle,
  index,
  layer,
  onSelect,
  dnd,
}: {
  bottle: Bottle
  index: number
  /** Its shelf's place from the bottom, from 1: see `zIndex` below. */
  layer: number
  onSelect: (b: Bottle) => void
  dnd?: ShelfDnd
}) {
  const { t } = useTranslation()
  const rootRef = useRef<HTMLDivElement>(null)
  const [hoverPos, setHoverPos] = useState<{ x: number; y: number } | null>(null)
  const hover = hoverPos !== null
  const col = CATEGORY_COLORS[bottle.category]
  const primaryImage = bottle.images.find(i => i.isPrimary) ?? bottle.images[0]

  const isDragging = dnd?.dragIndex === index
  const isDropTarget = dnd != null && dnd.dragIndex !== null && dnd.dragIndex !== index && dnd.overIndex === index
  const lifted = hover || isDropTarget

  const handleEnter = () => {
    const rect = rootRef.current?.getBoundingClientRect()
    if (!rect) return
    // Clamp the card centre so a 150px-wide card never leaves the viewport.
    const halfCard = 83
    const x = Math.min(Math.max(rect.left + rect.width / 2, halfCard), window.innerWidth - halfCard)
    setHoverPos({ x, y: rect.top + 28 })
  }

  const shape = bottleShape(bottle.category, bottle.isLimited)
  const width = Math.round(shape.baseW * volumeScale(bottle.volumeMl))

  const fullName = withBrand(bottle.name, bottle.productBrand ?? null)
  const facts = [
    col.label,
    bottle.volumeMl ? t('products.volumeSuffix', { volume: bottle.volumeMl }) : null,
    t(`addBottle.condition${bottle.condition}`),
    bottle.quantity > 1 ? `×${bottle.quantity}` : null,
  ]
    .filter(Boolean)
    .join(' · ')

  return (
    <div
      ref={rootRef}
      onClick={() => onSelect(bottle)}
      onMouseEnter={handleEnter}
      onMouseLeave={() => setHoverPos(null)}
      draggable={dnd != null}
      onDragStart={dnd ? e => {
        e.dataTransfer.effectAllowed = 'move'
        e.dataTransfer.setData('text/plain', bottle.id)
        setHoverPos(null)
        dnd.start(index)
      } : undefined}
      onDragEnd={dnd ? () => dnd.end() : undefined}
      onDragOver={dnd ? e => {
        e.preventDefault()
        e.dataTransfer.dropEffect = 'move'
        dnd.over(index)
      } : undefined}
      onDrop={dnd ? e => {
        e.preventDefault()
        e.stopPropagation()
        dnd.drop(index)
      } : undefined}
      style={{
        position: 'relative',
        width: 94,
        flexShrink: 0,
        cursor: dnd ? 'grab' : 'pointer',
        opacity: isDragging ? 0.35 : 1,
        // `backwards`, not `both`: a kept last frame would win over the opacity of a dragged bottle (#307).
        animation: 'bottleIn 0.4s ease-out backwards',
        animationDelay: `${Math.min(index, MAX_STAGGERED_BOTTLES - 1) * 0.06}s`,
        transition: 'opacity 0.2s ease',
        // The slot of a bottle reaches up over the labels of the shelf above. So a higher shelf's bottles lie in front,
        // also while a lower one is pointed at: a label then belongs to its own bottle, and no cap covers it (#310).
        zIndex: layer,
      }}
    >
      <div style={{ ...bottleLiftStyle, transform: lifted ? `translateY(-${LIFT}px)` : 'translateY(0)' }}>
        {bottle.quantity > 1 && (
          <span style={quantityBadgeStyle} title={t('bottle.quantityOwned', { count: bottle.quantity })}>
            ×{bottle.quantity}
          </span>
        )}

        <div style={{
          position: 'absolute',
          bottom: 26,
          left: '50%',
          transform: 'translateX(-50%)',
          width: 84,
          height: 130,
          background: `radial-gradient(ellipse at 50% 100%, ${col.glow}${lifted ? '45' : '22'} 0%, transparent 70%)`,
          transition: 'all 0.3s ease',
          pointerEvents: 'none',
          zIndex: 0,
        }} />

        <div style={{
          position: 'relative',
          width: '100%',
          height: 192,
          display: 'flex',
          alignItems: 'flex-end',
          justifyContent: 'center',
          filter: `drop-shadow(0 8px 18px ${col.glow}${lifted ? '55' : '22'})`,
          transition: 'filter 0.3s ease',
          zIndex: 1,
        }}>
          {hoverPos && createPortal(
            <div style={{ ...hoverCardStyle, left: hoverPos.x, top: hoverPos.y }}>
              {primaryImage && <img src={primaryImage.url} alt={fullName} style={hoverPhotoStyle} />}
              <div style={{ marginTop: primaryImage ? 6 : 0, fontSize: 12, color: '#E8C870', lineHeight: 1.3, overflow: 'hidden', display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical' }}>
                {fullName}
              </div>
              <div style={hoverFactsStyle}>{facts}</div>
            </div>,
            document.body,
          )}

          <div style={{ position: 'relative', width }}>
            <BottleSvg category={bottle.category} condition={bottle.condition} isLimited={bottle.isLimited} />
            <div style={leftMarksStyle}>
              {bottle.isForSale && <span style={forSaleDotStyle} />}
              {/* On a running auction (#215): the bottle's panel links the auction. */}
              {bottle.auctionId && (
                <span role="img" aria-label={t('bottle.onAuction')} title={t('bottle.onAuction')} style={auctionMarkStyle}>
                  <Gavel aria-hidden size={11} />
                </span>
              )}
            </div>
            {bottle.isLimited && <span style={limitedMarkStyle}>◆</span>}
            {bottle.reviewsCount > 0 && bottle.averageScore != null && (
              <span style={scoreBadgeStyle}>★ {Math.round(bottle.averageScore)}</span>
            )}
            <div aria-hidden="true" style={reflectionStyle}>
              <BottleSvg category={bottle.category} condition={bottle.condition} isLimited={bottle.isLimited} plain />
            </div>
          </div>
        </div>

        {/* The plate is small, so it keeps the name alone; the hover card says the brand (the owner's choice, #298). */}
        <div style={plaqueStyle}>{bottle.name}</div>
      </div>
    </div>
  )
}

export function Shelf({
  bottles,
  startIndex,
  layer,
  onSelect,
  dnd,
}: {
  bottles: Bottle[]
  startIndex: number
  layer: number
  onSelect: (b: Bottle) => void
  dnd?: ShelfDnd
}) {
  return (
    <div>
      <div
        style={{
          position: 'absolute',
          left: 0,
          right: 0,
          bottom: 18,
          height: 100,
          background:
            'radial-gradient(ellipse at 50% 100%, rgba(212,120,32,0.18) 0%, rgba(212,120,32,0.05) 45%, transparent 75%)',
          pointerEvents: 'none',
        }}
      />

      <div
        className="vb-shelf-row"
        onDragOver={dnd ? e => e.preventDefault() : undefined}
        onDrop={dnd ? e => {
          e.preventDefault()
          dnd.dropAtEnd()
        } : undefined}
        style={{
          position: 'relative',
          display: 'flex',
          alignItems: 'flex-end',
          justifyContent: 'safe center',
          gap: 22,
          padding: '0 40px',
          overflowX: 'auto',
          // Without this the reflections below the row give it room to scroll down too, and the wheel moved the bottles
          // instead of the page (#306).
          overflowY: 'hidden',
          scrollbarWidth: 'none',
          msOverflowStyle: 'none',
        }}
      >
        {bottles.map((bottle, i) => (
          <BottleCard
            key={bottle.id}
            bottle={bottle}
            index={startIndex + i}
            layer={layer}
            onSelect={onSelect}
            dnd={dnd}
          />
        ))}
      </div>

      <div
        style={{
          height: 18,
          background: 'linear-gradient(180deg, #3D1A08, #2A1008, #1C0904)',
          boxShadow:
            '0 6px 16px rgba(0,0,0,0.6), inset 0 1px 0 rgba(201,168,76,0.25), inset 0 -1px 0 rgba(0,0,0,0.5)',
        }}
      />
    </div>
  )
}

export function VirtualBarScene({
  bottles,
  onSelect,
  onReorder,
}: {
  bottles: Bottle[]
  onSelect: (b: Bottle) => void
  onReorder?: (orderedIds: string[]) => void
}) {
  const { t } = useTranslation()
  const [dragIndex, setDragIndex] = useState<number | null>(null)
  const [overIndex, setOverIndex] = useState<number | null>(null)
  const shelfCount = Math.max(MIN_SHELVES, Math.ceil(bottles.length / SHELF_SIZE))
  const shelves = Array.from({ length: shelfCount }, (_, i) =>
    bottles.slice(i * SHELF_SIZE, (i + 1) * SHELF_SIZE),
  )

  const resetDrag = () => {
    setDragIndex(null)
    setOverIndex(null)
  }

  // "Take the target's position": remove the dragged id, then insert so it ends up
  // exactly at the target index ('end' appends to the back of the whole collection).
  const moveTo = (target: number | 'end') => {
    if (!onReorder || dragIndex === null) {
      resetDrag()
      return
    }

    const ids = bottles.map(b => b.id)
    const [moved] = ids.splice(dragIndex, 1)
    if (target === 'end') ids.push(moved)
    else ids.splice(target, 0, moved)

    const changed = target === 'end' ? dragIndex !== bottles.length - 1 : target !== dragIndex
    resetDrag()
    if (changed) onReorder(ids)
  }

  const dnd: ShelfDnd | undefined = onReorder
    ? {
        dragIndex,
        overIndex,
        start: setDragIndex,
        over: setOverIndex,
        end: resetDrag,
        drop: moveTo,
        dropAtEnd: () => moveTo('end'),
      }
    : undefined

  return (
    <div
      style={{
        position: 'relative',
        // The layers of the shelves count only inside the bar, so a bar of many shelves still passes under the menu.
        isolation: 'isolate',
        height: TWO_SHELF_SCENE_HEIGHT + (shelfCount - MIN_SHELVES) * SHELF_PITCH,
        overflow: 'hidden',
        background: 'linear-gradient(180deg, #0A0503 0%, #100704 50%, #080402 100%)',
        border: '1px solid rgba(201,168,76,0.12)',
        borderRadius: 4,
      }}
    >
      <div
        style={{
          position: 'absolute',
          inset: 0,
          backgroundImage:
            'repeating-linear-gradient(90deg, transparent, transparent 119px, rgba(25,10,4,0.5) 120px), repeating-linear-gradient(90deg, transparent, transparent 59px, rgba(15,6,2,0.2) 60px)',
          pointerEvents: 'none',
        }}
      />

      <div
        style={{
          position: 'absolute',
          top: 0,
          left: 0,
          right: 0,
          height: 4,
          background: 'linear-gradient(90deg, transparent, rgba(201,168,76,0.3), transparent)',
        }}
      />

      <div
        style={{
          position: 'absolute',
          top: 24,
          left: 0,
          right: 0,
          textAlign: 'center',
          fontSize: 11,
          letterSpacing: '0.4em',
          color: 'rgba(201,168,76,0.25)',
          textTransform: 'uppercase',
        }}
      >
        — {t('barShelf.virtualBar')} —
      </div>

      {shelves.map((shelfBottles, i) => (
        <div
          key={i}
          style={{
            position: 'absolute',
            bottom: FLOOR_HEIGHT + (shelfCount - 1 - i) * SHELF_PITCH,
            left: 0,
            right: 0,
          }}
        >
          <Shelf
            bottles={shelfBottles}
            startIndex={i * SHELF_SIZE}
            layer={shelfCount - i}
            onSelect={onSelect}
            dnd={dnd}
          />
        </div>
      ))}

      <div
        style={{
          position: 'absolute',
          bottom: 0,
          left: 0,
          right: 0,
          height: FLOOR_HEIGHT,
          background: 'linear-gradient(180deg, #160806, #0E0502)',
          borderTop: '2px solid rgba(201,168,76,0.3)',
          boxShadow: 'inset 0 3px 12px rgba(0,0,0,0.6)',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'center',
        }}
      >
        {/* The site's emblem on the bar's brass plaque, dimmed, decoration only (#251) */}
        <img src={BRAND_MARK} alt="" style={plaqueMarkStyle} />
        <span
          style={{
            fontSize: 9,
            color: 'rgba(201,168,76,0.7)',
            letterSpacing: '0.3em',
          }}
        >
          EST. MMXXVI
        </span>
      </div>

      <div
        style={{
          position: 'absolute',
          inset: 0,
          background: 'radial-gradient(ellipse at 50% 50%, transparent 35%, rgba(0,0,0,0.55) 100%)',
          pointerEvents: 'none',
        }}
      />
    </div>
  )
}
