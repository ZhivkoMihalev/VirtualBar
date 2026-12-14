import type { Page } from '@playwright/test'
import {
  api,
  test,
  expect,
  FLOW_TIMEOUT,
  bg,
  createBottle,
  fill,
  openBottlePanel,
  openNotifications,
  registerCollector,
  uniqueName,
  uploadPhoto,
  type Collector,
} from './support'

/**
 * Auctions (#215): a collector puts a lot of their bottles up for auction, other collectors bid, and the highest bidder
 * buys the lot through the steps of an accepted offer. An auction runs at least a day, so a spec ends it with the E2E
 * API's own endpoint (`POST /api/e2e/auctions/{id}/end`, mapped only with `E2E:Enabled`), which closes it as the job
 * would. Every auction a test starts is ended by the test, so none stays on the auctions page for other collectors.
 */

/** The price as the auction pages write it: the currency, then the amount. */
const eur = (amount: number) => `EUR ${amount}`

/** Ends the auction now and closes it, as the job would at its end. */
async function endAuction(who: Collector, auctionId: string): Promise<void> {
  await api(who, 'POST', `/e2e/auctions/${auctionId}/end`)
}

/** The bid history of the auction page, the highest bid first. */
function bidRows(page: Page) {
  return page
    .locator('section')
    .filter({ has: page.getByRole('heading', { name: bg.auctions.history, exact: true }) })
    .getByRole('listitem')
}

/** Fails when the page is wider than the screen, i.e. when a phone would have to scroll sideways. */
async function expectNoSidewaysScroll(page: Page): Promise<void> {
  const width = page.viewportSize()!.width
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth), { message: 'page width on a phone' })
    .toBeLessThanOrEqual(width)
}

test.describe('Auctions', () => {
  test.describe.configure({ timeout: FLOW_TIMEOUT * 2 })

  test('a seller auctions two bottles; two collectors bid; the winner confirms, adds the lot to the bar and rates', async ({
    openAs,
  }) => {
    const [seller, first, winner] = await Promise.all([
      registerCollector('auctioneer'),
      registerCollector('bidder'),
      registerCollector('winner'),
    ])
    const [bottleA, bottleB] = [uniqueName('Lot-A'), uniqueName('Lot-B')]
    const title = uniqueName('Auction')
    // Every bottle of a lot needs a photo (#237).
    for (const name of [bottleA, bottleB]) await uploadPhoto(seller, (await createBottle(seller, { name })).id)

    // 1. The seller starts it from a bottle of the bar, adds the other bottle, and accepts the legal notice.
    const sellerPage = await openAs(seller)
    await sellerPage.goto('/dashboard')
    const panel = await openBottlePanel(sellerPage, bottleA)
    await panel.getByRole('button', { name: bg.bottle.startAuction }).click()
    const form = sellerPage.getByRole('dialog', { name: bg.auctions.startTitle })
    await form.getByRole('button', { name: bg.auctions.addBottle }).click()
    await form.getByRole('combobox', { name: bg.auctions.pickBottle }).click()
    await sellerPage.getByRole('option', { name: bottleB }).click()
    await expect(form).toContainText(fill(bg.auctions.lotTotal, { count: 2, max: 50 }))
    await form.getByLabel(bg.auctions.titleLabel, { exact: true }).fill(title)
    await form.getByLabel(bg.auctions.startingPriceLabel).fill('100')
    await form.getByLabel(bg.auctions.incrementLabel).fill('10')
    await form.getByRole('combobox', { name: bg.auctions.durationLabel }).click()
    await sellerPage.getByRole('option', { name: fill(bg.auctions.durationDays_one, { count: 1 }) }).click()

    // Without the legal notice the form says so and sends nothing.
    await form.getByRole('button', { name: bg.auctions.submit }).click()
    await expect(form.getByRole('alert')).toHaveText(bg.auctions.legalRequired)
    await form.getByRole('checkbox', { name: bg.auctions.legalNotice }).check()
    await form.getByRole('button', { name: bg.auctions.submit }).click()

    await expect(sellerPage).toHaveURL(/\/auction\/[0-9a-f-]{36}$/)
    const auctionId = sellerPage.url().split('/').pop()!
    await expect(sellerPage.getByRole('heading', { level: 1, name: title })).toBeVisible()
    await expect(sellerPage.getByText(bg.auctions.noBids)).toBeVisible()
    // The seller cannot bid on their own lot.
    await expect(sellerPage.getByRole('button', { name: bg.auctions.bid, exact: true })).toHaveCount(0)

    // 2. Two collectors bid: the first with the button for the starting price, the winner with an amount of their own.
    const firstPage = await openAs(first)
    await firstPage.goto(`/auction/${auctionId}`)
    // The lot shows the photos of both bottles (#237).
    const lotPhotos = firstPage.getByRole('region', { name: bg.auctions.lotPhotos })
    await expect(lotPhotos.getByRole('img', { name: fill(bg.photos.alt, { name: bottleA, number: 1 }) })).toBeVisible()
    await expect(lotPhotos.getByRole('listitem')).toHaveCount(2)
    await firstPage.getByRole('button', { name: fill(bg.auctions.bidFirst, { amount: eur(100) }) }).click()
    await expect(firstPage.getByRole('status')).toHaveText(bg.auctions.bidPlaced)
    await expect(firstPage.getByText(bg.auctions.youLead, { exact: true })).toBeVisible()

    const winnerPage = await openAs(winner)
    await winnerPage.goto(`/auction/${auctionId}`)
    await expect(winnerPage.getByRole('button', { name: fill(bg.auctions.bidStep, { amount: 10 }) })).toBeVisible()
    await winnerPage.getByLabel(bg.auctions.amountLabel).fill('120')
    await winnerPage.getByRole('button', { name: bg.auctions.bid, exact: true }).click()
    await expect(winnerPage.getByRole('status')).toHaveText(bg.auctions.bidPlaced)

    // The first bidder is outbid: the page and the bell say so, and the history names no one, "Наддаващ N" instead.
    await firstPage.reload()
    await expect(firstPage.getByText(bg.auctions.youAreOutbid, { exact: true })).toBeVisible()
    const firstRows = bidRows(firstPage)
    await expect(firstRows).toHaveCount(2)
    await expect(firstRows.nth(0)).toContainText(fill(bg.auctions.bidder, { number: 2 }))
    await expect(firstRows.nth(0)).toContainText(bg.auctions.leading)
    await expect(firstRows.nth(0)).toContainText(eur(120))
    await expect(firstRows.nth(1)).toContainText(fill(bg.auctions.bidder, { number: 1 }))
    await expect(firstRows.nth(1)).toContainText(`(${bg.auctions.you})`)
    await expect(firstPage.getByText(winner.displayName)).toHaveCount(0)
    await openNotifications(firstPage)
    await expect(firstPage.getByRole('button', { name: fill(bg.notifications.auctionOutbid, { title }) })).toBeVisible()
    await firstPage.keyboard.press('Escape')

    // The seller sees who bid.
    await sellerPage.reload()
    const sellerRows = bidRows(sellerPage)
    await expect(sellerRows.nth(0)).toContainText(winner.displayName)
    await expect(sellerRows.nth(1)).toContainText(first.displayName)
    await test.info().attach('auction-page-seller-1280', {
      body: await sellerPage.screenshot({ fullPage: true }),
      contentType: 'image/png',
    })

    // 3. A visitor sees the auction on the list and its page, the bottles tagged in the seller's bar, and no bid form.
    const visitor = await openAs(null)
    await visitor.goto('/auctions')
    await expect(visitor.getByRole('link', { name: new RegExp(title) })).toBeVisible()
    await visitor.goto(`/bar/${seller.id}`)
    await expect(visitor.getByRole('img', { name: bg.bottle.onAuction })).toHaveCount(2)
    await visitor.goto(`/auction/${auctionId}`)
    await expect(visitor.getByRole('heading', { level: 1, name: title })).toBeVisible()
    await expect(visitor.getByRole('link', { name: bg.auctions.loginToBid })).toBeVisible()
    await expect(visitor.getByRole('button', { name: bg.auctions.bid, exact: true })).toHaveCount(0)
    await expect(bidRows(visitor).nth(0)).toContainText(fill(bg.auctions.bidder, { number: 2 }))
    await expect(visitor.getByText(winner.displayName)).toHaveCount(0)

    // 4. The auction ends: sold to the highest bidder, who is asked on the next page whether the lot arrived.
    await endAuction(seller, auctionId)

    await winnerPage.reload()
    const reminder = winnerPage.getByRole('dialog', { name: bg.offers.reminderTitle })
    await expect(reminder).toContainText(title)
    await reminder.getByRole('button', { name: bg.offers.reminderLater }).click()
    await expect(reminder).toHaveCount(0)
    await expect(winnerPage.getByText(fill(bg.auctions.bannerSold, { price: eur(120) }))).toBeVisible()
    await expect(winnerPage.getByText(fill(bg.auctions.buyerAwaiting, { price: eur(120) }))).toBeVisible()

    await sellerPage.goto('/auctions?tab=selling')
    await expect(sellerPage.getByRole('link', { name: new RegExp(title) })).toBeVisible()
    await expect(sellerPage.getByText(bg.auctions.stepAwaitingBuyer)).toBeVisible()

    // 5. The winner confirms receipt: the lot leaves the seller's bar, but enters the winner's only when they add it.
    await winnerPage.getByRole('button', { name: bg.offers.confirmAuctionReceipt }).click()
    await expect(winnerPage.getByText(bg.auctions.buyerCompleted)).toBeVisible()
    await expect(winnerPage.getByText(bg.auctions.addLotQuestion)).toBeVisible()

    await visitor.goto(`/bar/${seller.id}`)
    await expect(visitor.getByText(bg.publicBar.empty)).toBeVisible()
    await visitor.goto(`/bar/${winner.id}`)
    await expect(visitor.getByText(bg.publicBar.empty)).toBeVisible()

    await winnerPage.getByRole('button', { name: bg.offers.addToBar }).click()
    await expect(winnerPage.getByText(bg.auctions.lotInBar)).toBeVisible()
    await visitor.reload()
    await expect(visitor.getByText(bottleA, { exact: true }).first()).toBeVisible()
    await expect(visitor.getByText(bottleB, { exact: true }).first()).toBeVisible()

    // 6. The winner rates the seller; the rating stays hidden until the seller rates too.
    await winnerPage.getByRole('button', { name: bg.ratings.rate, exact: true }).click()
    const rating = winnerPage.getByRole('dialog', { name: fill(bg.ratings.rateTitle, { name: seller.displayName }) })
    await rating.getByRole('radio', { name: fill(bg.ratings.star_other, { count: 5 }) }).click()
    await rating.getByRole('button', { name: bg.ratings.save }).click()
    await expect(rating).toHaveCount(0)
    await expect(winnerPage.getByText(bg.ratings.yourRating)).toBeVisible()

    await sellerPage.goto(`/auction/${auctionId}`)
    await expect(sellerPage.getByText(fill(bg.auctions.sellerCompleted, { name: winner.displayName }))).toBeVisible()
    await test.info().attach('auction-page-winner-1280', {
      body: await winnerPage.screenshot({ fullPage: true }),
      contentType: 'image/png',
    })
  })

  test('on a phone a collector bids and a visitor reads the auction without scrolling sideways', async ({ openAs }) => {
    const [seller, bidder] = await Promise.all([registerCollector('phone-seller'), registerCollector('phone-bidder')])
    const name = uniqueName('Phone-Lot')
    const title = uniqueName('Phone-Auction')
    const bottle = await createBottle(seller, { name })
    await uploadPhoto(seller, bottle.id)
    const auction = await api<{ id: string }>(seller, 'POST', '/auctions', {
      title,
      currency: 'EUR',
      startingPrice: 50,
      durationDays: 1,
      items: [{ bottleId: bottle.id, quantity: 1 }],
      acceptLegalNotice: true,
    })

    const bidderPage = await openAs(bidder)
    await bidderPage.setViewportSize({ width: 375, height: 812 })
    await bidderPage.goto(`/auction/${auction.id}`)
    await expect(bidderPage.getByRole('heading', { level: 1, name: title })).toBeVisible()
    await expectNoSidewaysScroll(bidderPage)
    // The bid button comes before the lot, so a phone shows it without scrolling past the bottles.
    const bidButton = bidderPage.getByRole('button', { name: fill(bg.auctions.bidFirst, { amount: eur(50) }) })
    const lotHeading = bidderPage.getByRole('heading', { name: bg.auctions.lot, exact: true })
    expect((await bidButton.boundingBox())!.y).toBeLessThan((await lotHeading.boundingBox())!.y)
    await bidButton.click()
    await expect(bidderPage.getByRole('status')).toHaveText(bg.auctions.bidPlaced)
    await expect(bidRows(bidderPage)).toHaveCount(1)
    await expectNoSidewaysScroll(bidderPage)
    await test.info().attach('auction-page-bidder-375', {
      body: await bidderPage.screenshot({ fullPage: true }),
      contentType: 'image/png',
    })

    const visitor = await openAs(null)
    await visitor.setViewportSize({ width: 375, height: 812 })
    await visitor.goto(`/auction/${auction.id}`)
    await expect(visitor.getByRole('link', { name: bg.auctions.loginToBid })).toBeVisible()
    await expectNoSidewaysScroll(visitor)
    await visitor.goto('/auctions')
    await expect(visitor.getByRole('link', { name: new RegExp(title) })).toBeVisible()
    await expectNoSidewaysScroll(visitor)
    await test.info().attach('auctions-page-visitor-375', {
      body: await visitor.screenshot({ fullPage: true }),
      contentType: 'image/png',
    })

    await endAuction(seller, auction.id)
  })

  test("an auction card keeps its layout while its countdown ticks, on a desktop, a tablet and a phone (#239)", async ({
    openAs,
  }) => {
    const seller = await registerCollector('card-seller')
    const bottle = await createBottle(seller, { name: uniqueName('Card-Lot') })
    await uploadPhoto(seller, bottle.id)
    const title = uniqueName('Card-Auction')
    // The longest auction, so the countdown shows two digits of days: its widest text.
    const auction = await api<{ id: string; endsAt: string }>(seller, 'POST', '/auctions', {
      title,
      currency: 'EUR',
      startingPrice: 50,
      durationDays: 14,
      items: [{ bottleId: bottle.id, quantity: 1 }],
      acceptLegalNotice: true,
    })
    /** The browser's time when 13 days and `seconds` are left: the countdown shows "13 д" and then the time. */
    const endsAt = new Date(auction.endsAt).getTime()
    const withLeft = (seconds: number) => endsAt - (13 * 86_400 + seconds) * 1000

    // A card counts down by the browser's clock, so the test holds it and moves it a second at a time.
    const page = await openAs(null)
    await page.clock.install({ time: withLeft(86_399) })
    await page.goto('/auctions')
    const card = page.locator('[data-slot="card"]').filter({ hasText: title })
    const countdown = card.getByText(bg.auctions.endsIn.replace('{{time}}', ''))
    // The row of the bids count and the countdown, which wrapped and unwrapped as the countdown's width changed.
    const row = countdown.locator('..')
    await expect(countdown).toBeVisible()
    // Half a second past a whole second, so every tick below shows the next second.
    await page.clock.pauseAt(withLeft(86_370) + 500)

    for (const viewport of [
      { name: 'desktop', width: 1280, height: 900 },
      { name: 'tablet', width: 1024, height: 768 },
      { name: 'phone', width: 375, height: 812 },
    ]) {
      await page.setViewportSize({ width: viewport.width, height: viewport.height })
      const widths = new Set<number>()
      const heights = new Set<number>()
      // Eleven seconds: the last digit takes every value, and Inter's digits differ in width unless set tabular.
      for (let tick = 0; tick < 11; tick++) {
        const shown = await countdown.textContent()
        await page.clock.runFor(1000)
        await expect(countdown).not.toHaveText(shown!)
        widths.add(Math.round((await countdown.boundingBox())!.width * 10) / 10)
        heights.add(Math.round((await row.boundingBox())!.height))
      }
      expect([...heights], `the row's height on a ${viewport.name}`).toHaveLength(1)
      expect([...widths], `the countdown's width on a ${viewport.name}`).toHaveLength(1)
    }

    await page.setViewportSize({ width: 1280, height: 900 })
    await test.info().attach('auction-card-1280', { body: await card.screenshot(), contentType: 'image/png' })
    await endAuction(seller, auction.id)
  })
})
