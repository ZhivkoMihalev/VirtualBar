# caskly.bar logo: the source (#251)

The site's public name is caskly.bar. Its logo files, the ones the site serves, are in `VirtualBar.Web/public/brand/`.
They are all cut from one image, the owner's logo, kept here: a change to the logo is a new image and a rerun of the
script, never a redrawing. `.dockerignore` keeps `docs` out of the image.

## What is here
- `source/caskly-logo.png`: the logo as the owner gave it, 1200×630, on a flat background of `#0e0b09` (the site's
  own dark): a gold "C" with a barrel and a Glencairn glass, the name "caskly.bar", two lines with a small barrel and
  the tagline "COLLECT • TRADE • ENJOY".
- `build/cut_logo.py`: cuts the site's files out of it; `build/requirements.txt`: its Python packages.

## The site's files
| File | What | Where the site uses it |
|---|---|---|
| `caskly-full.webp` | the whole image without its background | footer, login and the other account pages, the home page's hero for a visitor |
| `caskly-horizontal.webp` | the emblem on the left, the name on its right | the menu |
| `caskly-mark.webp` | the emblem alone | the bar's plaque |
| `favicon-32.png`, `icon-192.png` | the emblem on a dark rounded tile | the browser tab |
| `apple-touch-icon.png` | 180×180, the emblem on a full dark square | a phone's home screen |
| `og-image.jpg` | the image itself, 1200×630 | the picture of a shared link |
| `caskly-email-logo.png` | the full logo, 400 px wide, shown at 200 px | the emails (mail clients show neither SVG nor WebP) |

The components take the paths from `VirtualBar.Web/src/lib/brand.ts`; `.claude/rules/frontend/conventions.md` (The
brand) and `.claude/rules/domain/users.md` (The emails) describe the rest.

## How the background goes
The logo is photographic: metal, wood, glass and light, with dark wood nearly the colour of its background. So the
script does not cut along an outline:
- every pixel of the glow and the reflection gets the least opacity that still gives its colour over the background
  (the "colour to alpha" of image editors), so they stay soft;
- under the logo's shapes it keeps a soft plate of the background's own colour, the gaps between them closed (the dark
  wood between the barrel's staves), fading out a few pixels around them.
- the name in the menu keeps its letters alone: cut on its own, it would keep the bottom of the reflection above it,
  cut off straight.

On the site's dark the result looks exactly like the image (checked: within 1 of every pixel before compression). Over
the photo of the room, on the home page and the account pages, the photo does not show through the barrel, and the logo
sits on a soft dark shadow of its own.

## Decisions
- The logo is the owner's image itself. The first version of #251 redrew it as SVG from a vector pack that did not
  match the chosen image; the owner rejected it, and it was replaced by these cut-outs.
- The tagline "COLLECT • TRADE • ENJOY" stays in English in both languages, TRADE included (the owner, #251). It is
  part of the image.
- WebP at quality 90 for the site: about a third of a lossless file, and no difference to see at the sizes the site
  shows.

## Rebuilding
From the repo root, with Python 3:

```bash
pip install -r docs/brand/build/requirements.txt
```

```bash
python docs/brand/build/cut_logo.py
```

It writes into `VirtualBar.Web/public/brand/`; a folder as argument writes there instead. On the current image it gives
exactly the committed files.

**A new image:** put it in `source/caskly-logo.png`. Then:
- check that its background is one flat colour and set `BACKGROUND` to it;
- measure where its parts sit and update the boxes `FULL`, `EMBLEM` and `WORDMARK`, and `NAME_TOP` and
  `NAME_BASELINE`, the line under the tops of "k", "l" and "b" and the line the letters sit on;
- run the script, look at the result in the site and the emails, and run `npm test`: the unit tests check that every
  file the site names exists.

The best source is the largest version of the image there is: the site shows the full logo up to 320 px wide, which
the current 1200×630 image gives at about twice that.
