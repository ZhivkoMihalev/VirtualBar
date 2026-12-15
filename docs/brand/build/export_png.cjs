// Renders the logo's raster exports from its SVGs in Chromium, after build.py (#251):
// favicon-32.png, apple-touch-icon.png (180), og-image.png (1200x630, the share picture) and caskly-email-logo.png
// (400 px wide, shown at 200 px in the emails, so it is sharp on high-density screens).
// optimize_images.py then turns og-image.png into og-image.jpg and shrinks the PNGs.
//
// Run from the repo root after `npm install`: node docs/brand/build/export_png.cjs [svg folder] [out folder]
// Both folders default to VirtualBar.Web/public/brand. Needs Chromium for Playwright (`npx playwright install chromium`).
const { chromium } = require('@playwright/test')
const fs = require('fs')
const os = require('os')
const path = require('path')

const BRAND = path.resolve(process.argv[2] ?? path.join(__dirname, '..', '..', '..', 'VirtualBar.Web', 'public', 'brand'))
const OUT = path.resolve(process.argv[3] ?? BRAND)
const TMP = fs.mkdtempSync(path.join(os.tmpdir(), 'caskly-export-'))

// A page from about:blank cannot load file:// images, so each page is a file of its own.
let pages = 0
async function load(page, body) {
  const file = path.join(TMP, `page-${pages++}.html`)
  fs.writeFileSync(file, `<!doctype html><html><body style="margin:0;background:transparent">${body}</body></html>`)
  await page.goto('file://' + file)
  await page.waitForFunction(() => [...document.images].every(i => i.complete && i.naturalWidth > 0))
}

const img = (file, style) => `<img src="file://${path.join(BRAND, file)}" style="display:block;${style}">`

;(async () => {
  fs.mkdirSync(OUT, { recursive: true })
  const browser = await chromium.launch()
  async function shot(body, width, height, file, transparent) {
    const page = await browser.newPage({ viewport: { width, height }, deviceScaleFactor: 1 })
    await load(page, body)
    await page.screenshot({ path: path.join(OUT, file), clip: { x: 0, y: 0, width, height }, omitBackground: transparent })
    await page.close()
    console.log(`${file}: ${width}x${height}`)
  }

  await shot(img('caskly-favicon.svg', 'width:32px;height:32px'), 32, 32, 'favicon-32.png', true)
  await shot(img('caskly-app-icon.svg', 'width:180px;height:180px'), 180, 180, 'apple-touch-icon.png', false)
  await shot(`<div style="width:1200px;height:630px;display:flex;align-items:center;justify-content:center;
      background:radial-gradient(ellipse at 50% 42%, #2c1c10 0%, #150f0b 55%, #0e0b09 100%)">${img('caskly-full.svg', 'height:540px')}</div>`,
    1200, 630, 'og-image.png', false)

  // the email logo: as high as the full logo is at 400 px wide
  const page = await browser.newPage({ viewport: { width: 400, height: 800 } })
  await load(page, img('caskly-full.svg', 'width:400px'))
  const height = await page.evaluate(() => Math.ceil(document.querySelector('img').getBoundingClientRect().height))
  await page.close()
  await shot(img('caskly-full.svg', 'width:400px'), 400, height, 'caskly-email-logo.png', true)

  await browser.close()
  fs.rmSync(TMP, { recursive: true, force: true })
})().catch(error => {
  console.error(error)
  process.exit(1)
})
