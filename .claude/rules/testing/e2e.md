---
paths:
  - "VirtualBar.Web.Tests/e2e/**"
  - "VirtualBar.Web.Tests/playwright.config.ts"
  - ".github/workflows/e2e.yml"
  - ".claude/launch.json"
---

# E2E tests

**E2E tests (`e2e/`)** — Playwright against the real stack (see `.claude/rules/ci/e2e.md`): one spec per feature flow, role/text selectors first, no fixed waits.
- The newer specs (`marketplace`, `offers`, `messages`, `catalog-browse`, `product-page`) build on `e2e/support.ts`:
  - `registerCollector` registers fresh users through the API;
  - the `openAs(who)` fixture (use the `test` exported by `support.ts`) gives each collector a browser context of its own, `null` an anonymous visitor, and closes them all after the test, failed or not. A context left open keeps polling the API every 30 s for the rest of the worker's run;
  - `api` / `createBottle` set up data through the API; `uploadPhoto` gives a bottle the photo it needs before it is
    listed or auctioned, through the API or the panel (#237);
  - `untouchedProduct` picks a catalog product no bottle is linked to yet, so a product page or card shows only what the test created;
  - `card`, `openBottlePanel`, `notification`, `chatToggle`, `chatMessage` and `searchMarketplace` locate the UI, and `switchToEnglish` uses the NavBar's language switcher.
- **The camera** (`barcode-scan.spec.ts`, Chromium only): `e2e/barcodeVideo.ts` draws a real EAN-13 into a `.y4m`
  video (`writeBarcodeVideo`, `testBarcode` in the GS1 shop range 200–299, random per run), and the test launches a
  Chromium of its own with `--use-file-for-fake-video-capture`, since a launch option cannot change per test. It signs
  in with `signInContext`, which `openAs` uses too.
- **Set up through the API, assert through the UI**: a spec drives only the flow it is about, and creates everything else directly.
- **What no user can do in a test's time** goes through the E2E API's own endpoints, mapped only with `E2E:Enabled`
  (`.claude/rules/ci/e2e.md`): `auctions.spec.ts` ends an auction with `POST /api/e2e/auctions/{id}/end`, then drives the
  winner's receipt, the bar choice and the rating, on a desktop and at 375 px (#215). Every auction it starts, it ends.
- **A countdown** is tested on a held clock: `page.clock.install` before the page loads, then `pauseAt` and `runFor`
  a second at a time. `auctions.spec.ts` measures an auction card over eleven seconds at 1280, 1024 and 375 px: the
  countdown's width and its row's height must not change (#239).
- Expected text comes from the app's `bg.json` / `en.json` (exported by `support.ts` as `bg` and `en`), never copied into the spec. The older specs predate this and keep their own string constants.
- A multi-user flow uses `FLOW_TIMEOUT` and the `expect` exported by `support.ts`, which waits up to 15 s. Each step crosses browser contexts and page loads.
- Names come from `uniqueName`, so a run never collides with data from an earlier run, and a spec that leaves something other collectors would see removes it: a wish matches every later listing of its category.
- A spec writes files only where nothing ends up in the repository (#132):
  - a screenshot worth keeping goes into the report with `test.info().attach`, never to a `path` of its own;
  - any other file goes to `test.info().outputPath` or the system temp folder;
  - the E2E workflow fails a run that leaves a file git does not ignore (`.claude/rules/ci/e2e.md`).
