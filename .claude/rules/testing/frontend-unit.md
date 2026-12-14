---
paths:
  - "VirtualBar.Web.Tests/**"
---

# Frontend tests (`VirtualBar.Web.Tests`)

**Unit and component tests (`unit/`)** — Vitest + React Testing Library in jsdom, run by `npm test` on every PR.
- One file per module under test, in the folder that mirrors `VirtualBar.Web/src`: `src/lib/authErrors.ts` → `unit/lib/authErrors.test.ts`, `src/pages/ConfirmEmailPage.tsx` → `unit/pages/ConfirmEmailPage.test.tsx`.
- Import the code under test through the app's `@/` alias (`vitest.config.ts` and `tsconfig.json` point it at `../VirtualBar.Web/src`), exactly as the app imports it.
- Mock only the **API layer** (`vi.mock('@/api/authApi')`), never React Query, the router or i18n: components render with the real providers through `renderWithProviders` in `unit/testUtils.tsx`:
  - the same providers as `App.tsx` (`AuthProvider`, `MemoryRouter` at `route`, `ChatProvider`, `TooltipProvider`) and real i18n in Bulgarian;
  - a fresh `QueryClient` that does not retry, and retries at once when a query asks to (so `ProductPage`'s "retry anything but a 404" rule is checked by counting calls);
  - its lists are stale at once; `staleTime` keeps them as `App.tsx` does (30 s), for a test about a list read a moment
    ago (`ReceiptReminder.test.tsx` reads them afresh at a new login, #235);
  - `path` (e.g. `/product/:id`) for a page that reads route parameters, and `location()` for the path and query string the page wrote;
  - `signIn()` before rendering saves a session, so the page renders logged in. A logged-in NavBar polls `@/api/notificationsApi`, so mock that too.
  - `apiError(status, body)` / `networkError()` build real `AxiosError`s, so `isAxiosError` and the `reason` handling run as in production; `deferred()` holds a request pending to check loading states.
  - `fill(field, text)` clicks a field and pastes the text in one go (see Time limits below).
  - `setBrowserLocale(locale)` sets the browser's own language, which a date or a number written with no locale would
    use, so a test shows that the page's language wins whatever the machine runs in (#152, #171). Give dates at midday
    UTC, so the day is the same in every time zone.
  - `NBSP` is the no-break space (U+00A0): Bulgarian groups thousands with it, and `formatMoney` joins a currency and
    its amount with it (#241). Testing Library's text queries and `toHaveTextContent` read every space in the page as a
    plain one ("EUR 12 345,5"), so a test that checks the no-break space reads `textContent`
    (`EUR${NBSP}12${NBSP}345,5`). A role query's `name` keeps it: a button named with a price is found with `NBSP` in
    the name.
  - Test data comes from builders in `unit/fixtures/` (`productCard`, `productDetail`, `review`, …): a valid default, and the test overrides only what it is about.
- A test of the API layer itself (`unit/api/`) keeps the real `client` with its interceptors and replaces only the
  network under it (`client.defaults.adapter`), restoring it after each test: `authApi.test.ts` checks the header the
  logout sends and what a 401 to it does (#246).
- The one other mock is the camera, which jsdom lacks: `unit/fakeCamera.ts` stands in for `@zxing/browser`
  (`vi.mock('@zxing/browser', async () => (await import('../fakeCamera')).zxingBrowserMock())`), and a test decides what
  it does with `cameraReads`, `cameraSeesNothing`, `cameraFails` and `setCameraSupported`.
  - `cameraReads` hands the barcode over in a timer, outside React's `act()`: what the caller does with it (closing the
    dialog, filling a field) shows on React's next render, a moment after a mock saw the barcode. Wait for it
    (`vi.waitFor`, `findBy*`), never check it once right after; checked once, the closed dialog was sometimes still
    open under load (#243).
  - A test file that opens the scanner also mocks `@zxing/library` the same way (`zxingLibraryMock()`, only the enums
    the scanner names). The real package took over a second to load in the first scan of a file (#140).
- Assert translated text from the translation files (`bg.confirmEmail.invalidLink`, or `i18n.t(...)` for interpolated text), never a hard-coded string.
- Query by role and accessible name first (`getByRole('button', { name: … })`), then text.
- `unit/setup.ts` unmounts after every test and clears `localStorage`; mocks are reset between tests (`mockReset`, `restoreMocks`).
- `unit/i18n/translations.test.ts` pins that `bg.json` and `en.json` have the same keys, the same `{{placeholders}}` per key, no empty value, and no full stop right after a `{{date}}`. A new i18n key therefore goes into **both** files in the same change.
- Code under test is never changed to make a test pass. A test exists to fail on the bug it names, so check that it does once: break the code, watch it go red, restore.

## Time limits (#140)
- A test gets 5 s locally and 3 s in CI (`testTimeout` in `vitest.config.ts`, by `CI`). CI is about three times faster
  than a busy development machine, so a test that grows slow fails there, by name, before it fails at random locally.
- `vi.waitFor` and `findBy*` give up after 1 s by default, so one slow step inside them fails the test too.
- Under a full `npm test` every file runs in parallel, and a test takes two to three times as long as alone. Keep each
  one well under 2 s alone:
  - put text in a field with `fill`, not `userEvent.type`: each typed key re-renders the page that holds the field's
    state. Type only where the typing itself is under test (a search that waits for the term to settle, one more key
    that drops a link);
  - on a page with many cards, a role query with a name takes about 0.4 s in jsdom, mostly the check that each element
    is visible. Inside `vi.waitFor`, which repeats it, pass `hidden: true` where nothing in the list can be hidden
    (`shownBottles` in `HomePage.test.tsx`);
  - do not load a heavy package the test does not need: mock it, as the camera's `@zxing/library` above.
