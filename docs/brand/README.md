# caskly.bar logo: the sources (#251)

The site's public name is caskly.bar. Its logo files, the ones the site serves, are in `VirtualBar.Web/public/brand/`.
This folder holds what they are made from, so a change (another tagline, a new size, a colour) is a rebuild, not a
redrawing. `.dockerignore` keeps `docs` out of the image.

## What is here
- `build/`: the scripts.
  - `texts.py`: the name and the tagline, and which font draws each;
  - `build.py`: draws the eight SVGs;
  - `export_png.cjs` and `optimize_images.py`: the PNG and JPEG exports;
  - `fetch_fonts.py`: downloads the fonts again;
  - `emblem.svg.part`: the emblem drawing (the "C", the barrel and the glass);
  - `requirements.txt`: the Python packages.
- `fonts/`: Libre Caslon Text Regular (the name) and Cinzel Medium (the tagline), with their licences.
- `original/`: the logo pack as the owner gave it, before the fixes, kept for the record.

## The site's files
| File | What | Where the site uses it |
|---|---|---|
| `caskly-full.svg` | emblem, name, lines with the small barrel, tagline | footer, login and the other account pages, the home page's hero for a visitor |
| `caskly-horizontal.svg` | emblem left, name right | the menu |
| `caskly-mark.svg` | the emblem alone | the bar's plaque |
| `caskly-wordmark.svg` | emblem over the name, no tagline | not yet |
| `caskly-favicon.svg` | the "C" and the glass on a dark tile | the browser tab |
| `caskly-app-icon.svg` | a full-bleed dark square, the emblem inside the safe zone | source of `apple-touch-icon.png` |
| `caskly-monochrome.svg`, `caskly-monochrome-white.svg` | one colour (`currentColor`, black or white on the root) | not yet: print, dark photos |
| `favicon-32.png` | 32×32 | the browser tab, for browsers without SVG icons |
| `apple-touch-icon.png` | 180×180 | a phone's home screen |
| `og-image.jpg` | 1200×630 | the picture of a shared link |
| `caskly-email-logo.png` | 400 px wide, shown at 200 px | the emails (mail clients do not show SVG) |

The components take the paths from `VirtualBar.Web/src/lib/brand.ts`; `.claude/rules/frontend/conventions.md` (The
brand) and `.claude/rules/domain/users.md` (The emails) describe the rest.

## Decisions
- The tagline "COLLECT • TRADE • ENJOY" stays in English in both languages, TRADE included (the owner, #251).
- Every text is drawn as outlines, so the logo looks the same on every device and needs no font on the page.
- Colours: the gold gradient `#FFF0B7` → `#D9A94F` → `#8D5A1D` → `#F2D18A` → `#A86F27`, the tagline `#D9B66D`, the
  dark tiles `#120D0A` (favicon) and `#0E0B09` (app icon, `theme-color`).
- What the fixes changed against `original/`:
  - the texts were live text in Georgia, which each device replaced with another font;
  - the lines beside the small barrel were straight strokes, which a gradient in bounding-box units does not paint;
  - the favicon and the monochrome used `currentColor`, which is black in a browser tab and in an `<img>`;
  - the monochrome lost the glass and had a stray cream stroke;
  - the app icon was not full-bleed;
  - the horizontal logo and the mark alone did not exist.

## Rebuilding
From the repo root, with Python 3 and the frontend installed (`npm install`):

```bash
pip install -r docs/brand/build/requirements.txt
```

1. **Another name or tagline:** change `texts.py`, then download the fonts for its letters. The files in `fonts/` hold
   only the 22 characters the logo draws, so another letter needs this step.

   ```bash
   python docs/brand/build/fetch_fonts.py
   ```

2. **The SVGs** (into `VirtualBar.Web/public/brand/`; a folder as argument writes elsewhere):

   ```bash
   python docs/brand/build/build.py
   ```

3. **The exports**, in Playwright's Chromium (`npx playwright install chromium` once):

   ```bash
   node docs/brand/build/export_png.cjs
   ```

   ```bash
   python docs/brand/build/optimize_images.py
   ```

4. Look at the result in the site and the emails, and run `npm test`: the unit tests check where the site shows each
   logo.

- On the current sources these steps give exactly the files in `VirtualBar.Web/public/brand/` (checked byte for byte
  on 2026-12-15). Another Chromium version can change the exports by a few pixels.
- **Another emblem:** change `emblem.svg.part`, which is the emblem of `original/01-caskly-full-logo.svg`. If its extent
  changes, measure its box again and update `EX, EY, EW, EH` in `build.py`. The monochrome version picks the paths of
  the "C", the barrel and the glass out of it by their path data.

## The fonts
- Libre Caslon Text and Cinzel are under the SIL Open Font License 1.1 (`fonts/OFL-LibreCaslonText.txt`,
  `fonts/OFL-Cinzel.txt`), which allows them in a logo; neither reserves a font name.
- They come from Google Fonts, cut to the logo's letters (`fetch_fonts.py` asks for exactly those).
