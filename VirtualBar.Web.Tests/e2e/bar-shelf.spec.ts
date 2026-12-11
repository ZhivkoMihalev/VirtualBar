import type { Locator } from '@playwright/test'
import { api, createBottle, expect, registerCollector, test, uniqueName, type Collector } from './support'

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

for (const viewport of [
  { name: 'desktop', width: 1280, height: 900 },
  { name: 'phone', width: 375, height: 812 },
]) {
  test(`a reviewed bottle's score badge stays on its own shelf, below the labels of the shelf above (#206, ${viewport.name})`, async ({
    openAs,
  }) => {
    const { owner, topShelf, reviewed } = await barWithReviewedBottleOnSecondShelf()
    const page = await openAs(null)
    await page.setViewportSize({ width: viewport.width, height: viewport.height })
    await page.goto(`/bar/${owner.id}`)

    const badge = page.getByText('★ 86', { exact: true })
    await expect(badge).toBeVisible()
    // The bottles rise in one after another; measure once the last one has stopped moving.
    await page.waitForFunction(() =>
      document
        .getAnimations()
        .every(a => !(a instanceof CSSAnimation && a.animationName === 'bottleIn') || a.playState === 'finished'),
    )
    const badgeBox = await boxOf(badge)

    // .first(): the in-flow plaque, not the hover card the shelf appends to the body.
    const ownPlaque = await boxOf(page.getByText(reviewed, { exact: true }).first())
    const labelsAbove = await Promise.all(topShelf.map(name => boxOf(page.getByText(name, { exact: true }).first())))
    const lowestLabelAbove = Math.max(...labelsAbove.map(box => box.y + box.height))

    expect(badgeBox.y, 'the badge starts below the name labels of the shelf above').toBeGreaterThan(lowestLabelAbove)
    expect(badgeBox.y + badgeBox.height, 'the badge ends above its own bottle\'s label').toBeLessThanOrEqual(ownPlaque.y)
  })
}
