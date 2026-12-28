import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { Dialog, DialogContent, DialogTitle } from '@/components/ui/dialog'
import { Sheet, SheetContent, SheetTitle } from '@/components/ui/sheet'

const ITEMS = (
  <>
    <button>first</button>
    <button>second</button>
  </>
)

/** The two panels every form, list and menu of the site opens in; both end with their own X. */
const PANELS = {
  sheet: (
    <Sheet open>
      <SheetContent aria-describedby={undefined}>
        <SheetTitle>Panel</SheetTitle>
        {ITEMS}
      </SheetContent>
    </Sheet>
  ),
  dialog: (
    <Dialog open>
      <DialogContent aria-describedby={undefined}>
        <DialogTitle>Panel</DialogTitle>
        {ITEMS}
      </DialogContent>
    </Dialog>
  ),
}

describe('Tab in a panel higher than the screen (#279)', () => {
  const original = Element.prototype.scrollIntoView
  const shown = vi.fn<(item: Element) => void>()

  beforeEach(() => {
    // jsdom has no layout, so it does not have this method either.
    Element.prototype.scrollIntoView = function () {
      shown(this)
    }
  })

  afterEach(() => {
    Element.prototype.scrollIntoView = original
  })

  /** At either end of the round Radix moves the focus with `preventScroll`: the item could be scrolled away. */
  it.each(['sheet', 'dialog'] as const)('scrolls to the item with the focus at both ends of a %s', async panel => {
    render(PANELS[panel])
    const first = screen.getByRole('button', { name: 'first' })
    const close = screen.getByRole('button', { name: 'Close' })
    close.focus()

    await userEvent.tab()
    expect(first).toHaveFocus()
    expect(shown).toHaveBeenLastCalledWith(first)

    await userEvent.tab({ shift: true })
    expect(close).toHaveFocus()
    expect(shown).toHaveBeenLastCalledWith(close)
  })

  /** Scrolling on every focus would move a half-hidden button away from under the pointer during the click. */
  it.each(['sheet', 'dialog'] as const)('does not scroll a %s when an item is clicked', async panel => {
    render(PANELS[panel])

    await userEvent.click(screen.getByRole('button', { name: 'second' }))

    expect(screen.getByRole('button', { name: 'second' })).toHaveFocus()
    expect(shown).not.toHaveBeenCalled()
  })
})
