---
paths:
  - "VirtualBar.Web/src/components/**"
  - "VirtualBar.Web/src/pages/**"
---

# Actions that fail

Every action a collector starts can fail, and they must see it. #257 found five that failed without a word.

## The rule
- **A failure shows a translated text:** never the API's English `error`. Where the API sends a `reason`, the text says
  what went wrong (`.claude/rules/backend/result-pattern.md`; `auctionErrorText` in `src/lib/auctions.ts`,
  `src/lib/authErrors.ts`).
- **Where the collector looks:** next to the button, inside the open dialog, or on the form (`form.setError('root',
  …)`). A toast only when no dialog is open. The admin's news form and product request dialogs still use one.
- **What they typed stays** until the server accepts it. Clear a field in `onSuccess`, never before the answer
  (`ChatWidget`).
- **The button is disabled while the request runs** (`disabled={mutation.isPending}`), so a second click sends nothing.
- The next attempt clears the old error.
- An error that means the page is stale also reads it again, as `AuctionPage` does for a refused bid.

## Two requests in one action
When the first one succeeded and the second failed, the first is done: say what did not work, and never offer to repeat
the whole action.
- The add form saves the bottle and then its photo. When the photo fails, `AddBottlePanel` reports the bottle as added,
  the form closes, and the bar says that the photo is missing and where to add it (`addBottle.photoFailed`). It used to
  ask to try again, and a second try added the bottle twice (#299).
- What can be checked is checked before the first request: the form itself refuses a file the API would refuse.

## Silent on purpose
Only what the collector did not ask for and the next refresh corrects: marking a message as read (`ChatWidget`) and
marking notifications as read (`NotificationBell`).
- Reordering the shelf (`DashboardPage`) shows no text either: the bottles go back to their old places.

## Tests
A component test makes the request fail and expects the text and the kept input
(`.claude/rules/testing/frontend-unit.md`).
