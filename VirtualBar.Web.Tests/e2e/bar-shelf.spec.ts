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

/**
 * The animation a bottle appears with kept its last frame, which won over the styles of the bottle: it never rose when
 * pointed at or when another was dragged onto it, and the dragged one never faded (#307).
 */
test.describe('a bottle on the shelf answers the pointer (#307)', () => {
  /** The place of a bottle in the shelf's row: the drawing, its first `svg`. */
  const bottleBox = (page: Page, index: number) =>
    boxOf(page.locator('.vb-shelf-row').first().locator('> div').nth(index).locator('svg').first())

  test('it rises, whole, while the pointer is over it, its label included', async ({ openAs }) => {
    const owner = await registerCollector('rise')
    // A limited litre is the tallest bottle a shelf holds, so the first to be cut off by its row.
    const bottle = await createBottle(owner, { name: uniqueName('tall'), isLimited: true, volumeMl: 1000 })
    const page = await openAs(null)
    await page.goto(`/bar/${owner.id}`)
    const label = page.getByText(bottle.name, { exact: true }).first()
    await expect(label).toBeVisible()
    await label.scrollIntoViewIfNeeded()
    await bottlesStandStill(page)
    const atRest = await bottleBox(page, 0)
    const labelBox = await boxOf(label)

    await label.hover()
    await expect.poll(async () => (await bottleBox(page, 0)).y, { message: 'the bottle rises' }).toBeLessThan(atRest.y - 4)
    const row = await boxOf(page.locator('.vb-shelf-row').first())
    expect((await bottleBox(page, 0)).y, 'the row does not cut its cap').toBeGreaterThanOrEqual(row.y)

    // The label's lower edge, where the bottle rising from under the pointer would drop again, and rise, without end.
    await page.mouse.move(labelBox.x + labelBox.width / 2, labelBox.y + labelBox.height - 1)
    for (let i = 0; i < 6; i++) {
      await page.waitForTimeout(80)
      expect((await bottleBox(page, 0)).y, 'the bottle stays up').toBeLessThan(atRest.y - 4)
    }

    await page.mouse.move(5, 5)
    await expect.poll(async () => (await bottleBox(page, 0)).y, { message: 'the bottle stands again' }).toBeCloseTo(atRest.y, 0)
  })

  test('the one another is dragged onto rises, and the dragged one fades', async ({ openAs }) => {
    const owner = await registerCollector('drag')
    for (const name of ['second', 'first']) await createBottle(owner, { name: uniqueName(name) })
    const page = await openAs(owner)
    await page.goto('/dashboard')
    const cards = page.locator('.vb-shelf-row').first().locator('> div')
    await expect(cards).toHaveCount(2)
    await bottlesStandStill(page)
    const atRest = await bottleBox(page, 1)

    const dataTransfer = await page.evaluateHandle(() => new DataTransfer())
    await cards.nth(0).dispatchEvent('dragstart', { dataTransfer })
    await cards.nth(1).dispatchEvent('dragover', { dataTransfer })

    await expect.poll(async () => (await bottleBox(page, 1)).y, { message: 'the target rises' }).toBeLessThan(atRest.y - 4)
    await expect(cards.nth(0)).toHaveCSS('opacity', '0.35')

    await cards.nth(0).dispatchEvent('dragend', { dataTransfer })
    await expect(cards.nth(0)).toHaveCSS('opacity', '1')
  })
})

/**
 * Every label of the shelves that is on the screen and has something over it: what the pointer meets there, in place of
 * the label's own bottle. Nine points of each label are asked, so a cap that covers only a corner of it counts too.
 */
function coveredLabels(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const covered: string[] = []
    for (const row of document.querySelectorAll('.vb-shelf-row')) {
      row.scrollIntoView({ block: 'center' })
      const rowBox = row.getBoundingClientRect()
      for (const card of row.children) {
        const label = card.firstElementChild!.lastElementChild!
        const box = label.getBoundingClientRect()
        if (box.left < rowBox.left || box.right > rowBox.right) continue
        for (const y of [box.top + 2, box.top + box.height / 2, box.bottom - 2]) {
          for (const x of [box.left + 3, box.left + box.width / 2, box.right - 3]) {
            const met = document.elementFromPoint(x, y)
            if (met !== label) {
              const over = met?.closest('.vb-shelf-row > div')?.firstElementChild?.lastElementChild?.textContent
              covered.push(`${label.textContent} at ${Math.round(y - box.top)} px: ${over ?? 'no bottle'}`)
            }
          }
        }
      }
    }
    return covered
  })
}

for (const viewport of VIEWPORTS) {
  /**
   * A bottle's slot reaches up over the labels of the shelf above, and the lower shelf lay in front: a click on a label
   * opened the bottle under it, and a tall bottle covered the label with its cap (#310).
   */
  test(`a click on a label opens its own bottle, not the one on the shelf below (#310, ${viewport.name})`, async ({
    openAs,
  }) => {
    const owner = await registerCollector('labels')
    const names = Array.from({ length: 24 }, (_, i) => uniqueName(`${i}`))
    // The newest bottle stands first. The two lower shelves hold the tallest bottles there are, limited litres.
    for (let i = names.length - 1; i >= 0; i--) {
      await createBottle(owner, { name: names[i], ...(i < 8 ? {} : { isLimited: true, volumeMl: 1000 }) })
    }
    const page = await openAs(null)
    await page.setViewportSize({ width: viewport.width, height: viewport.height })
    await page.goto(`/bar/${owner.id}`)
    await expect(page.locator('.vb-shelf-row > div')).toHaveCount(24)
    await bottlesStandStill(page)

    expect(await coveredLabels(page), 'nothing lies over a label').toEqual([])

    for (const index of [1, 9, 17]) {
      const label = page.getByText(names[index], { exact: true }).first()
      await label.scrollIntoViewIfNeeded()
      const box = await boxOf(label)
      // From the bottle below up to the label, so that the one under the pointer does not hold on to it.
      await page.mouse.move(box.x + box.width / 2, box.y + box.height + 30)
      await page.mouse.move(box.x + box.width / 2, box.y + box.height - 2, { steps: 8 })
      await page.mouse.down()
      await page.mouse.up()
      await expect(page.getByRole('dialog', { name: names[index] }), `shelf ${Math.ceil(index / 8)}`).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(page.getByRole('dialog')).toHaveCount(0)
    }
  })
}
