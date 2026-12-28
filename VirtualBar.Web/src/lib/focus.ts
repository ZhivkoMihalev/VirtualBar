/**
 * `onCloseAutoFocus` of a menu or a list that can close because of what was chosen in it. Radix gives the focus back
 * to the button that opened it in a timer, after the closing animation. A person who has tapped a field by then would
 * go on typing into that button, so the focus stays where they moved it (#272).
 */
export function keepFocusElsewhere(event: Event): void {
  if (document.activeElement && document.activeElement !== document.body) event.preventDefault()
}
