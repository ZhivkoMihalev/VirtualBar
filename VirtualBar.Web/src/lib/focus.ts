import type { KeyboardEvent } from 'react'

/**
 * `onCloseAutoFocus` of a menu or a list that can close because of what was chosen in it. Radix gives the focus back
 * to the button that opened it in a timer, after the closing animation. A person who has tapped a field by then would
 * go on typing into that button, so the focus stays where they moved it (#272).
 */
export function keepFocusElsewhere(event: Event): void {
  if (document.activeElement && document.activeElement !== document.body) event.preventDefault()
}

/**
 * `onKeyUp` of a sheet or a dialog. When Tab goes round from the last item to the first, or back, Radix moves the focus
 * without scrolling, so in a panel higher than the screen it could be on an item that is scrolled away (#279). Only
 * after Tab: on every focus, a click on a half-hidden button would move it away from under the pointer.
 */
export function showTabbedItem(event: KeyboardEvent<HTMLElement>): void {
  if (event.key === 'Tab') (event.target as HTMLElement).scrollIntoView({ block: 'nearest' })
}
