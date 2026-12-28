import type { Locator, Page } from '@playwright/test'
import en from '../../VirtualBar.Web/src/i18n/en.json' with { type: 'json' }
import {
  api,
  test,
  expect,
  FLOW_TIMEOUT,
  bg,
  chatMessage,
  chatToggle,
  registerCollector,
  type Collector,
} from './support'

const LONG_NAME = 'Constantine Alexander Montgomery III'

/** `who` with another name or as an administrator, only as this browser sees them: the menu reads the stored user. */
const seenAs = (who: Collector, user: { displayName?: string; isAdmin?: boolean }): Collector => ({
  ...who,
  user: { ...(who.user as object), ...user },
})

const menuButton = (page: Page) => page.getByRole('button', { name: 'Toggle menu' })

async function openMenu(page: Page): Promise<{ menu: Locator; items: Locator[] }> {
  await menuButton(page).click()
  const menu = page.getByRole('dialog', { name: bg.nav.brand })
  await expect(menu.getByRole('link', { name: bg.nav.home })).toBeVisible()
  // The links, "messages", the profile, the bell, the language, "logout" and the X.
  return { menu, items: await menu.locator('a, button').all() }
}

/**
 * The site's menu where it has little room: the row of links on a tablet and a small laptop, and the menu behind the
 * button on a phone held sideways and next to an open chat.
 */
test.describe('Menu', () => {
  test.describe.configure({ timeout: FLOW_TIMEOUT })

  /** The row was shown from 768 px although it needs more, so the bell and the account menu were off the screen (#268). */
  test('the top row is shown only where it fits, for a visitor, a collector and an administrator', async ({ openAs }) => {
    const someone = await registerCollector('menu')
    const readers = [
      { name: 'visitor', who: null, rowFrom: 1024 },
      { name: 'collector', who: seenAs(someone, { displayName: LONG_NAME }), rowFrom: 1280 },
      { name: 'administrator', who: seenAs(someone, { displayName: LONG_NAME, isAdmin: true }), rowFrom: 1366 },
    ]

    for (const { name, who, rowFrom } of readers) {
      for (const [language, t] of [['bg', bg], ['en', en]] as const) {
        const page = await openAs(who)
        await page.addInitScript(l => localStorage.setItem('vbar_lang', l), language)
        await page.goto('/catalog')
        const home = page.getByRole('navigation').getByRole('link', { name: t.nav.home, exact: true })
        for (const width of [768, 820, 1024, 1280, 1366, 1920]) {
          await test.step(`${name}, ${language}, ${width} px`, async () => {
            await page.setViewportSize({ width, height: 800 })
            if (width < rowFrom) {
              await expect(menuButton(page)).toBeInViewport({ ratio: 1 })
              await expect(home).toBeHidden()
            } else {
              await expect(menuButton(page)).toBeHidden()
              for (const item of await page.getByRole('navigation').locator('a:visible, button:visible').all()) {
                await expect(item).toBeInViewport({ ratio: 1 })
              }
            }
            expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width)
          })
        }
      }
    }
  })

  /** The menu did not scroll, so on a phone held sideways the bell, the language and "logout" were off it (#273). */
  test('on a phone held sideways every item of the menu can be reached', async ({ openAs }) => {
    // Each logs out at the end, which ends that collector's session.
    const [collector, admin] = await Promise.all([registerCollector('sideways'), registerCollector('sideways')])
    for (const who of [collector, seenAs(admin, { displayName: LONG_NAME, isAdmin: true })]) {
      const page = await openAs(who)
      for (const [width, height] of [[667, 375], [568, 320]]) {
        await page.setViewportSize({ width, height })
        await page.goto('/catalog')
        const { menu, items } = await openMenu(page)
        for (const item of items) {
          await item.scrollIntoViewIfNeeded()
          await expect(item).toBeInViewport({ ratio: 1 })
        }
        // The X stays in its corner however far the menu is scrolled.
        await menu.getByRole('button', { name: bg.nav.logout }).scrollIntoViewIfNeeded()
        await expect(menu.getByRole('button', { name: 'Close' })).toBeInViewport({ ratio: 1 })
      }

      await page.getByRole('button', { name: bg.nav.logout }).click()
      await expect(page).toHaveURL(/\/login$/)
    }
  })

  /** After the X the focus went back to the first item, but the menu stayed scrolled down to its end (#279). */
  test('on a low screen Tab never leaves the focus on an item of the menu that is scrolled away', async ({ openAs }) => {
    const page = await openAs(await registerCollector('keyboard'))
    for (const [width, height] of [[667, 375], [568, 320]]) {
      await page.setViewportSize({ width, height })
      await page.goto('/catalog')
      const { menu, items } = await openMenu(page)
      // Once around the menu and its X in each direction, and past the place it started from.
      for (const key of ['Tab', 'Shift+Tab']) {
        for (let press = 0; press < items.length + 3; press++) {
          await page.keyboard.press(key)
          await expect(menu.locator(':focus')).toBeInViewport({ ratio: 1 })
        }
      }
    }
  })

  /** The chat lies above the menu, so an open one took the taps on the menu's lower part (#277). */
  test('an open chat leaves the menu free, and is back as it was once the menu closes', async ({ openAs }) => {
    const [reader, writer] = await Promise.all([registerCollector('reader'), registerCollector('writer')])
    await api(writer, 'POST', '/messages', { receiverId: reader.id, content: 'Is it for sale?' })
    const page = await openAs(reader)

    for (const [width, height] of [[390, 844], [820, 1180], [1024, 768]]) {
      await test.step(`${width} × ${height}`, async () => {
        await page.setViewportSize({ width, height })
        await page.goto('/catalog')
        await chatToggle(page).click()
        await page.getByRole('button', { name: new RegExp(writer.displayName) }).click()
        const field = page.getByPlaceholder(bg.messages.inputPlaceholder)
        await field.fill('Not sent yet')

        const { menu, items } = await openMenu(page)
        // A trial click checks that the item itself would take it, not something above it.
        for (const item of items) await item.click({ trial: true, timeout: 3000 })

        await menu.getByRole('button', { name: 'Close' }).click()
        await expect(chatMessage(page, 'Is it for sale?')).toBeInViewport({ ratio: 1 })
        await expect(field).toHaveValue('Not sent yet')

        await openMenu(page)
        await menu.getByRole('button', { name: bg.nav.messages }).click()
        await expect(field).toBeInViewport({ ratio: 1 })
      })
    }
  })
})
