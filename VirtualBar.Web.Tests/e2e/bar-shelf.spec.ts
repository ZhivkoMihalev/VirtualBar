import type { Locator, Page } from '@playwright/test'
import {
  api,
  bg,
  createBottle,
  expect,
  registerCollector,
  test,
  uniqueName,
  uploadPhoto,
  type Collector,
} from './support'

/**
 * The bar's shelves in a real browser: what only a layout can show. jsdom has no boxes, so the unit tests of
 * `BarShelf` cannot see where a badge lands.
 */

type Box = { x: number; y: number; width: number; height: number }

/** A bar of nine bottles: eight fill the first shelf, the ninth stands alone on the second, reviewed (score 86). */
async function barWithReviewedBottleOnSecondShelf(): Promise<{ owner: Collector; topShelf: string[]; reviewed: string }> {
  const owner = await registerCollector('shelf')
  // A bar lists the newest bottle first, so the bottle added first stands last: alone on the second shelf.
  const reviewed = await createBottle(owner, { name: uniqueName('rated') })
  await api(owner, 'POST', `/bottles/${reviewed.id}/reviews`, { score: 86 })
  const topShelf: string[] = []
  for (let i = 0; i < 8; i++) {
    const bottle = await createBottle(owner, { name: uniqueName(`top${i}`) })
    topShelf.push(bottle.name)
  }
  return { owner, topShelf, reviewed: reviewed.name }
}

async function boxOf(locator: Locator): Promise<Box> {
  const box = await locator.boundingBox()
  if (!box) throw new Error('The element has no box: it is not rendered.')
  return box
}

/**
 * A bar of nine bottles whose newest, first on the top shelf, and oldest, alone on the second, carry every mark: each is
 * a limited edition for sale and in a running auction. A litre one, so the tallest bottle a shelf holds.
 */
async function barWithMarkedBottles(): Promise<{ owner: Collector; plates: string[]; auctionId: string }> {
  const owner = await registerCollector('marks')
  const marked = { quantity: 2, isLimited: true, volumeMl: 1000 }
  const low = await createBottle(owner, { name: uniqueName('low'), ...marked })
  const plates: string[] = []
  for (let i = 0; i < 7; i++) plates.push((await createBottle(owner, { name: uniqueName(`plain${i}`) })).name)
  const top = await createBottle(owner, { name: uniqueName('top'), ...marked })
  plates.push(top.name)
  await Promise.all([low, top].map(bottle => uploadPhoto(owner, bottle.id)))
  const auction = await api<{ id: string }>(owner, 'POST', '/auctions', {
    title: uniqueName('Marks'),
    currency: 'EUR',
    startingPrice: 50,
    durationDays: 1,
    items: [low, top].map(bottle => ({ bottleId: bottle.id, quantity: 1 })),
    acceptLegalNotice: true,
  })
  for (const bottle of [low, top]) {
    await api(owner, 'POST', `/bottles/${bottle.id}/list-for-sale`, { askingPrice: 90, currency: 'EUR', quantity: 1 })
  }
  return { owner, plates, auctionId: auction.id }
}

/** Waits until the last bottle has stopped moving: they rise in one after another. */
async function bottlesStandStill(page: Page): Promise<void> {
  await page.waitForFunction(() =>
    document
      .getAnimations()
      .every(a => !(a instanceof CSSAnimation && a.animationName === 'bottleIn') || a.playState === 'finished'),
  )
}

const VIEWPORTS = [
  { name: 'desktop', width: 1280, height: 900 },
  { name: 'phone', width: 375, height: 812 },
]

for (const viewport of VIEWPORTS) {
  test(`a reviewed bottle's score badge stays on its own shelf, below the labels of the shelf above (#206, ${viewport.name})`, async ({
    openAs,
  }) => {
    const { owner, topShelf, reviewed } = await barWithReviewedBottleOnSecondShelf()
    const page = await openAs(null)
    await page.setViewportSize({ width: viewport.width, height: viewport.height })
    await page.goto(`/bar/${owner.id}`)

    const badge = page.getByText('★ 86', { exact: true })
    await expect(badge).toBeVisible()
    await bottlesStandStill(page)
    const badgeBox = await boxOf(badge)

    // .first(): the in-flow plaque, not the hover card the shelf appends to the body.
    const ownPlaque = await boxOf(page.getByText(reviewed, { exact: true }).first())
    const labelsAbove = await Promise.all(topShelf.map(name => boxOf(page.getByText(name, { exact: true }).first())))
    const lowestLabelAbove = Math.max(...labelsAbove.map(box => box.y + box.height))

    expect(badgeBox.y, 'the badge starts below the name labels of the shelf above').toBeGreaterThan(lowestLabelAbove)
    expect(badgeBox.y + badgeBox.height, 'the badge ends above its own bottle\'s label').toBeLessThanOrEqual(ownPlaque.y)
  })
}

for (const viewport of VIEWPORTS) {
  /**
   * The marks stood at the top of the bottle's slot: the row of the shelf cut the top off the gavel, and on the second
   * shelf the marks stood among the plates of the first, as if they were of the bottles above (#303).
   */
  test(`the marks of a bottle stand whole beside it, not among the labels of the shelf above (#303, ${viewport.name})`, async ({
    openAs,
  }) => {
    const { owner, plates, auctionId } = await barWithMarkedBottles()
    try {
      const page = await openAs(null)
      await page.setViewportSize({ width: viewport.width, height: viewport.height })
      await page.goto(`/bar/${owner.id}`)
      const rows = page.locator('.vb-shelf-row')
      await expect(rows.getByRole('img', { name: bg.bottle.onAuction })).toHaveCount(2)
      await bottlesStandStill(page)
      const platesAbove = await Promise.all(plates.map(name => boxOf(page.getByText(name, { exact: true }).first())))
      const lowestPlateAbove = Math.max(...platesAbove.map(box => box.y + box.height))

      for (const shelf of [0, 1]) {
        const row = rows.nth(shelf)
        const rowBox = await boxOf(row)
        const gavel = row.getByRole('img', { name: bg.bottle.onAuction })
        const marks = {
          gavel: await boxOf(gavel),
          'pair of the for-sale dot and the gavel': await boxOf(gavel.locator('..')),
          diamond: await boxOf(row.getByText('◆', { exact: true })),
        }
        for (const [name, box] of Object.entries(marks)) {
          expect(box.y, `the ${name} is not cut off by the row of shelf ${shelf + 1}`).toBeGreaterThanOrEqual(rowBox.y)
          if (shelf === 1) {
            expect(box.y, `the ${name} starts below the name labels of the shelf above`).toBeGreaterThanOrEqual(lowestPlateAbove)
          }
        }
      }
    } finally {
      await api(owner, 'POST', `/e2e/auctions/${auctionId}/end`)
    }
  })
}

/** How far the page and the first shelf have scrolled. */
function scrolled(page: Page): Promise<{ page: number; shelfDown: number; shelfSideways: number }> {
  return page.evaluate(() => {
    const shelf = document.querySelector('.vb-shelf-row')!
    return { page: window.scrollY, shelfDown: shelf.scrollTop, shelfSideways: shelf.scrollLeft }
  })
}

/**
 * The reflections under the bottles gave a shelf room to scroll down, so the wheel moved the bottles off their shelf and
 * left the page where it was (#306). On a narrow screen the shelf still has to scroll sideways to reach every bottle.
 */
test('the mouse wheel over a shelf scrolls the page, and sideways the shelf (#306)', async ({ openAs }) => {
  const { owner, topShelf } = await barWithReviewedBottleOnSecondShelf()
  const page = await openAs(null)
  await page.setViewportSize({ width: 700, height: 600 })
  await page.goto(`/bar/${owner.id}`)
  // The newest bottle stands first, so the last one added is on the screen at any width.
  const first = page.getByText(topShelf[topShelf.length - 1], { exact: true }).first()
  await expect(first).toBeVisible()
  await bottlesStandStill(page)
  await first.hover()
  const before = await scrolled(page)

  await page.mouse.wheel(0, 100)
  await expect.poll(async () => (await scrolled(page)).page, { message: 'the page scrolls' }).toBeGreaterThan(before.page)
  expect((await scrolled(page)).shelfDown, 'the bottles stay on their shelf').toBe(0)

  await first.hover()
  await page.mouse.wheel(100, 0)
  await expect
    .poll(async () => (await scrolled(page)).shelfSideways, { message: 'the shelf scrolls sideways' })
    .toBeGreaterThan(before.shelfSideways)
})
