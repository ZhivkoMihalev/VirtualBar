---
paths:
  - "VirtualBar.Web/**"
  - "VirtualBar.Web.Tests/unit/**"
  - "package.json"
  - "VirtualBar.Web.Tests/package.json"
---

# Frontend conventions

## Auth
- JWT stored in `localStorage` (`vbar_token` + `vbar_user`). `useAuth()` exposes `user`, `login`, `logout`.
- The Axios `client` in `src/api/client.ts` attaches the token as a Bearer header on every request and redirects to
  `/login` on 401.
  - A request that sets its own `Authorization` keeps it, and a 401 to `LOGOUT_URL` changes nothing: the logout
    carries the token of the session it ends, and the session saved by then may be a newer login's (#246).
- **Logout** ("ИЗХОД" in the NavBar, both menus) ends the session at once, then on the server (#246):
  - `logout` in `AuthContext` removes the saved session, empties the React Query cache (`queryClient.clear()`: no query
    key names its collector, so the next one to log in on the tab would see the last one's lists), and only then sends
    `POST /api/auth/logout` with the session's token (`authApi.logout(token)`). It does not wait for the answer, and a
    failure changes nothing;
  - the server rotates the collector's security stamp, so every token of theirs stops working, on every device;
  - the NavBar then opens `/login` without reloading the page.
  - The request used to read the token from storage after it was removed: it went without one, got 401, revoked
    nothing, and the 401 reloaded `/login`. `e2e/auth.spec.ts` checks that the old token answers 401.
- **Login and registration** forget every query read so far (`queryClient.removeQueries()` in `startSession`), so a page
  seen as a visitor is read again and shows at once what a collector sees (#282). Only the queries: the login form's own
  mutation is still running then.
- The `user` object includes `isAdmin: boolean` — set from the JWT claim emitted by `AuthService`.

## API layer, data fetching and types
- **API layer (`src/api/`):** one file per domain (e.g., `bottlesApi.ts`, `usersApi.ts`, `notificationsApi.ts`).
  - All use named import `{ client }` from `./client`.
  - Return typed data directly (axios `.data` unwrapping).
- **Data fetching:** TanStack Query (`useQuery` / `useMutation`). `queryClient.invalidateQueries` after mutations.
  Global `staleTime: 30_000`. An action that fails says so (`.claude/rules/frontend/mutations.md`).
- **Types:** All shared TypeScript types in `src/types/index.ts`. No per-file type definitions.

## Contexts
- Each provider file exports only its component; the context object and hook live in a separate `.ts` file (Vite fast
  refresh needs component-only files — ESLint `react-refresh/only-export-components`).
- Value types (`AuthContextValue`, `ChatContextValue`) are in `src/types/index.ts`.
- `src/contexts/AuthContext.tsx` (`AuthProvider`) + `src/contexts/useAuth.ts` (`useAuth()`) — `user`, `token`,
  `isAuthenticated`, `login`, `register`, `logout`, `updateUser`.
  - The saved session is read from `localStorage` while the state is created, so the first render already knows who
    is logged in and there is no app-wide loading state.
  - `login`/`register` must not add one: swapping the routes for a spinner unmounts the form and loses the error a
    failed attempt sets on it (the E2E "Login Validation" tests pin this).
  - The forms show their own pending state through `useMutation`.
- `src/contexts/ChatContext.tsx` (`ChatProvider`) + `src/contexts/useChat.ts` (`useChat()`) — `inboxOpen`,
  `openInbox`, `closeInbox`, `toggleInbox`, `activeUserId`, `openChat(userId)`, `closeChat`.
  - Used by NavBar, NotificationBell, MarketplacePage, PublicBarPage, ChatWidget.
- The same rule applies to any component file: shared constants go to their own module (e.g. the bottle colors
  `CATEGORY_COLORS` / `LIQUID_LEVEL` / `CAP_COLOR` in `src/lib/bottlePalette.ts`).
- Generated shadcn files in `src/components/ui/` are exempt in `eslint.config.js`.

## Internationalisation
- `react-i18next` + `i18next-browser-languagedetector`. Bulgarian is the default language (`fallbackLng: 'bg'`).
  English is optional.
- The choice made in the `LanguageSwitcher` is saved in `localStorage` under `vbar_lang` and wins on every later load.
- Detection reads only that key (never the browser language), so a first visit is always Bulgarian, and
  `supportedLngs` sends an unknown saved value to Bulgarian too.
- Do not add `lng` to the init options: it overrides detection, which is how the choice used to be forgotten on reload
  (#34).
- Translation files: `src/i18n/bg.json` and `src/i18n/en.json`. i18next is initialised in `src/i18n/index.ts` and
  imported as the first line of `src/main.tsx`.
- Every page and component uses `const { t } = useTranslation()`.
- A text never has a full stop right after `{{date}}`: a Bulgarian date ends with one of its own ("15.12.2026 г."), so
  it would show two (#128).
- Dates follow the interface's language, never the browser's (#152): every date goes through `formatDate` /
  `formatTime` in `src/lib/localeFormat.ts`, with the `i18n.language` of the component's own `useTranslation()`, so it
  changes with the language switch.
  - `localeOf` reads the language as i18n does: `en-GB` for any English ("15 Dec 2026", "18:05"), `bg-BG` for anything
    else ("15.12.2026 г.").
  - The default style is `dateStyle: 'medium'`; a news post uses `LONG_DATE` ("15 декември 2026 г."). Never call
    `toLocaleDateString()` without a locale, nor with a fixed one.
- Numbers follow it too (#171): every price, score and alcohol content goes through `formatNumber` in the same file,
  with the same `i18n.language` and `localeOf` ("12 345,5" / "12,345.5", "46,3%" / "46.3%").
  - With no options it keeps up to three decimals and drops trailing zeros. `ONE_DECIMAL` gives exactly one (the
    average in `ReviewsAggregate`, `RatingSummaryBadge`'s "★ 4,8"); `TWO_DECIMALS` gives a price with its cents (the
    home feed's asking price).
  - Never write a number with `toLocaleString()` without a locale, with `toFixed`, or as is in a text: all three ignore
    the interface's language.
- A price goes through `formatMoney` in the same file (#241): the currency, a no-break space and the amount ("EUR 1 250"
  / "EUR 1,250"), so a line never breaks between them. Without a currency it writes only the amount; `options` as for
  `formatNumber` (`TWO_DECIMALS` on the home feed).
  - Never join a currency and an amount by hand. The price estimate's range (`collectionValue.range`) holds the same
    no-break space after `{{currency}}` in its text.
- The `LanguageSwitcher` component (`src/components/LanguageSwitcher.tsx`) renders a speakeasy-styled dropdown (БГ/EN)
  placed inside the NavBar of every page.

Current translation namespaces:
- `nav`, `lang`, `login`, `register`, `dashboard`, `addBottle`, `browse`, `marketplace`, `publicBar`, `bottle`,
  `messages`, `profile`, `footer`, `hero`, `home`, `barShelf`, `notifications`, `wishList`, `distillerySelect`,
  `offers`, `collectionValue`, `reviews`
- `ratings`: deal ratings (#128), the rating dialog, the summary and the list on a bar; `star`/`count` are
  `_one`/`_other` plurals
- `barcodeScanner`: the camera dialog (`BarcodeScannerDialog`) and why it cannot scan (`denied`, `noCamera`,
  `insecure`, `unavailable`)
- `flavors`: 28 keys = `FlavorTag` enum member names
- `badges`: `title`/`progressTitle`/`earnedOn` + 24 × `<EnumName>.{name,description}`, keys = `BadgeType` enum member
  names
- `authErrors`: 4 keys = `AuthErrorReasons` values; login/register show these instead of the API's English `error` text
- `confirmEmail`: the "check your email" screen, the `/confirm-email` page and the "send a new link" button
- `catalog`: the `/catalog` page; `owners`/`forSale`/`reviews` are `_one`/`_other` plurals
- `product`: the `/product/:id` page, and the admin's edit and merge dialogs (#126)
- `distillery`: the `/distillery/:id` page (#129), its profile and the admin's editor (#142); `listingsCount`/`andMore`
  are `_one`/`_other` plurals
- `products`: the product picker `ProductSelect` and product links
- `productRequests`: the admin queue at `/admin/product-requests` and a collector's own requests on the profile
- `productBarcodes`: the admin list at `/admin/barcodes`; `collectors` is a `_one`/`_other` plural
- `forgotPassword`, `resetPassword`: the password reset pages
- `auctions`: `/auctions`, `/auction/:id`, the start and edit dialogs and the deal's steps (#215); `bottles`,
  `bidsCount` and `durationDays` are `_one`/`_other` plurals
- `photos`: browsing photos, shared by `PhotoLightbox`, the auction's `LotPhotos` and the marketplace card (#237)

## App shell and visual theme
- **App shell (`src/App.tsx`):** fixed background image (`/public/bg-room.png`) + darkening overlay, both
  `position: fixed; z-index: -1/-2`; content wrapper wrapped in `ChatProvider`; `<ChatWidget />` and
  `<ReceiptReminder />` before `<Footer />`.
- **Visual theme:** Tailwind CSS 4 + inline styles for the speakeasy aesthetic.
  - Background: `#07030A` / `stone-950` / `stone-900`
  - Accent gold: `#C9A84C` / `#E8C870`
  - Text: `stone-100` / `stone-300`
  - Cards/surfaces: dark semi-transparent with amber borders
  - Fonts: Playfair Display (headings), Cormorant Garamond, Cinzel (labels/nav)
- **The brand (#251):** the site's public name is caskly.bar; the code, the repository and its internal names stay
  VirtualBar.
  - The logo is the owner's own image, photographic (a gold "C" with a barrel and a glass), never a redrawing of it.
    `docs/brand/build/cut_logo.py` cuts every file from it (`docs/brand/source/caskly-logo.png`); `docs/brand/README.md`
    says how and how to rerun it for a new image.
  - The files are in `VirtualBar.Web/public/brand/`: `caskly-full.webp` with the tagline, `caskly-horizontal.webp`,
    `caskly-mark.webp`, the tab icons `favicon-32.png` and `icon-192.png`, `apple-touch-icon.png`, `og-image.jpg` at
    1200×630 and `caskly-email-logo.png` for the emails (`.claude/rules/domain/users.md`).
  - They keep a soft plate of the image's dark under the logo, so they suit the site's dark surfaces and the photo of
    the room; they are not made for a light background.
  - `VirtualBar.Web.Tests/unit/lib/brand.test.ts` checks that every file `brand.ts` and `index.html` name exists.
  - Components take the paths from `src/lib/brand.ts`: the menu shows `BRAND_HORIZONTAL`; the footer, the login,
    register, password and email confirmation pages (`AuthLayout`) and the home page's hero for a visitor show
    `BRAND_FULL`; the bar's plaque shows `BRAND_MARK`.
  - The logo's `alt` is `nav.brand`, "caskly.bar" in both languages. The tagline "COLLECT • TRADE • ENJOY" is part of
    the image, in English in both languages (the owner's decision in #251).
  - `index.html` holds the title, the tab icons, `theme-color`, the description and the share tags (Open Graph and
    Twitter). Their `og:url` and `og:image` are absolute on `https://caskly.bar/`, so a shared link shows the picture
    once the site runs there.
  - No text says "VirtualBar" (`translations.test.ts` checks every value); the feature's name "Виртуален Бар" /
    "Virtual Bar" stays.
- **Two generations coexist:** newer files use the shadcn/ui components in `src/components/ui/` with the Tailwind theme
  tokens (`text-primary` is the gold accent, `cn()` for conditional classes); older ones use module-level
  `CSSProperties` constants. Match the file being edited.
  - `ui/scroll-area.tsx` has a change of ours: the content is a block, not Radix's `display: table`, which grew with its
    longest line and hid the end of it (#267). Keep it when the file is generated again. It scrolls down only.
  - `ui/sheet.tsx` and `ui/dialog.tsx` have one too: after Tab the item with the focus is scrolled into view
    (`showTabbedItem` in `src/lib/focus.ts`, #279), because Radix does not scroll when the focus goes round from the last
    item to the first or back. Keep it as well.
- **Static inline styles:** Module-level `CSSProperties` constants (never created inside render). Dynamic values (hover
  state, `item.isRead` background) stay inline.
- Design record of the move to shadcn/ui: `docs/features/shadcn-migration/`.

## npm workspaces
- The frontend is two **npm workspaces**, the JS counterpart of a solution with a test project. One `npm install` in
  the repo root installs both into the root `node_modules`, from the single root `package-lock.json`.
- `VirtualBar.Web.Tests` declares `virtualbar.web` as a dependency, the way `VirtualBar.Tests` references the backend
  projects.
- It deliberately does **not** list the app's runtime packages (`react`, `react-dom`, `@tanstack/react-query`,
  `react-router-dom`, `i18next`, …): it uses the app's own copies, so a component and its test share one React and
  one query-client context. Listing one of them separately could install a second copy, which breaks hooks.
