import { existsSync, readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { describe, expect, it } from 'vitest'
import { BRAND_FULL, BRAND_HORIZONTAL, BRAND_MARK } from '@/lib/brand'

// A path string, not a URL object: in jsdom `URL` is jsdom's own, which `fileURLToPath` refuses.
const web = resolve(dirname(fileURLToPath(import.meta.url)), '../../../VirtualBar.Web')
const publicDir = resolve(web, 'public')
const indexHtml = readFileSync(resolve(web, 'index.html'), 'utf8')

/** The site's logo files (#251): a component or a tag that names a missing file shows a broken image. */
describe('brand files', () => {
  it.each([BRAND_HORIZONTAL, BRAND_FULL, BRAND_MARK])('%s is in public/brand', (path) => {
    expect(path).toMatch(/^\/brand\//)
    expect(existsSync(publicDir + path)).toBe(true)
  })

  it('every file index.html names under /brand/ is in public/brand: the tab icons and the share image', () => {
    const paths = [...indexHtml.matchAll(/\/brand\/[\w.-]+/g)].map((match) => match[0])

    expect(paths).toEqual(expect.arrayContaining(['/brand/favicon-32.png', '/brand/og-image.jpg']))
    for (const path of paths) expect(existsSync(publicDir + path), path).toBe(true)
  })
})
