"""Cuts the site's logo files out of the owner's logo image (#251).

The logo is the owner's own image, source/caskly-logo.png: a gold "C" with a barrel and a Glencairn glass, the name
and the tagline, on a flat background of #0e0b09, the site's own dark. This script removes that background and cuts
the pieces the site shows, so each one looks on the site exactly as it does in the image:

    python docs/brand/build/cut_logo.py            writes into VirtualBar.Web/public/brand/
    python docs/brand/build/cut_logo.py <folder>   writes into <folder>
"""

import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[3]
SOURCE = ROOT / 'docs' / 'brand' / 'source' / 'caskly-logo.png'
OUT = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / 'VirtualBar.Web' / 'public' / 'brand'

# The image's background: every pixel of it is this colour.
BACKGROUND = (14, 11, 9)

# Where the parts sit in the image, as (left, top, right, bottom).
FULL = (296, 40, 904, 592)       # everything: the emblem, the name, the lines with the small barrel, the tagline
EMBLEM = (410, 44, 758, 366)     # the "C" with the barrel and the glass, down to the line it stands on
WORDMARK = (325, 398, 880, 500)  # "caskly.bar", the descender of the "y" included
NAME_TOP, NAME_BASELINE = 400, 478  # the tops of "k", "l" and "b", and the line the letters sit on

# A pixel this far from the background is part of the logo, not of its glow.
CONTENT = 40
# Gaps narrower than twice this, such as the dark wood between the barrel's staves, are closed into one solid shape.
CLOSE = 20
# How far the soft dark plate under the logo reaches past its shapes.
PLATE = 10
# A pixel this far from the background is a letter of the name, not the reflection above it.
LETTER = 120

WEBP = {'quality': 90, 'method': 6}


def cut(box, padding, letters_only=False):
    """The part of the image in the box, without its background, with room around it for its plate.

    The logo is photographic: its dark wood and shadows are nearly the colour of the background. So each part keeps a
    soft plate of the background's own colour under its shapes, fading out around them, and the glow and the reflection
    beyond it get the least opacity that still gives their colour (the "colour to alpha" of image editors). On the
    site's dark background it looks exactly like the image; over the photo of the room the photo does not show through
    the barrel.

    With letters_only it keeps the letters alone, without a plate: the name cut on its own would otherwise keep the
    bottom of the reflection above it, cut off straight by the box.
    """
    left, top, right, bottom = box
    canvas = Image.new('RGB', (right - left + 2 * padding, bottom - top + 2 * padding), BACKGROUND)
    canvas.paste(Image.open(SOURCE).convert('RGB').crop(box), (padding, padding))

    pixels = np.asarray(canvas, dtype=np.float64)
    background = np.array(BACKGROUND, dtype=np.float64)
    reach = np.where(pixels >= background, (pixels - background) / (255 - background), (background - pixels) / background)
    alpha = reach.max(axis=2)

    distance = np.abs(pixels - background).max(axis=2)
    if letters_only:
        letters = grow(mask_image(distance > LETTER), 2, ImageFilter.MaxFilter).filter(ImageFilter.GaussianBlur(1))
        alpha = alpha * np.asarray(letters, dtype=np.float64) / 255
    else:
        shapes = mask_image(distance > CONTENT)
        solid = grow(grow(shapes, CLOSE, ImageFilter.MaxFilter), CLOSE, ImageFilter.MinFilter)
        plate = grow(solid, PLATE, ImageFilter.MaxFilter).filter(ImageFilter.GaussianBlur(PLATE))
        alpha = np.maximum(alpha, np.asarray(plate, dtype=np.float64) / 255)

    # The colour that gives the original pixel over the background at this opacity.
    opacity = np.where(alpha > 0, alpha, 1)[..., None]
    colour = np.clip(np.round(background + (pixels - background) / opacity), 0, 255)
    return Image.fromarray(np.uint8(np.dstack([colour, np.round(alpha * 255)])), 'RGBA')


def mask_image(mask):
    return Image.fromarray(np.uint8(mask) * 255, 'L')


def grow(mask, radius, kind):
    """Widens (MaxFilter) or narrows (MinFilter) the mask's shapes by the radius."""
    for _ in range(radius // 2):
        mask = mask.filter(kind(5))
    return mask


def trim(image, threshold, margin):
    """Crops the image to what is more opaque than the threshold, plus the margin; returns it and its new origin."""
    left, top, right, bottom = image.getchannel('A').point(lambda a: 255 if a > threshold else 0).getbbox()
    box = (max(left - margin, 0), max(top - margin, 0), min(right + margin, image.width), min(bottom + margin, image.height))
    return image.crop(box), box[:2]


def scaled(image, height):
    return image.resize((round(image.width * height / image.height), height), Image.LANCZOS)


def emblem():
    """The emblem alone, cut close: the menu and the plaque sit on the site's dark, so its plate needs no room."""
    return trim(cut(EMBLEM, PLATE * 4), 160, 2)[0]


def horizontal():
    """The emblem on the left and the name on its right, for the menu."""
    mark = scaled(emblem(), 176)
    padding = PLATE * 4
    name, (_, name_top) = trim(cut(WORDMARK, padding, letters_only=True), 160, 2)
    gap = 22
    canvas = Image.new('RGBA', (mark.width + gap + name.width, mark.height), (0, 0, 0, 0))
    canvas.alpha_composite(mark, (0, 0))
    # The name's middle, between the tops of its letters and its baseline, on the emblem's middle.
    middle = (NAME_TOP + NAME_BASELINE) / 2 - WORDMARK[1] + padding - name_top
    canvas.alpha_composite(name, (mark.width + gap, round(mark.height / 2 - middle)))
    return canvas


def icon(mark, size, inset, rounded):
    """The emblem on a tile of the background colour: the browser tab and the phone's home screen."""
    tile = Image.new('RGBA', (size, size), BACKGROUND + (255,))
    room = size - 2 * inset
    factor = min(room / mark.width, room / mark.height)
    mark = mark.resize((round(mark.width * factor), round(mark.height * factor)), Image.LANCZOS)
    tile.alpha_composite(mark, ((size - mark.width) // 2, (size - mark.height) // 2))
    if rounded:
        corners = Image.new('L', (size, size), 0)
        ImageDraw.Draw(corners).rounded_rectangle((0, 0, size - 1, size - 1), radius=round(size * 0.18), fill=255)
        tile.putalpha(corners)
    return tile


def main():
    OUT.mkdir(parents=True, exist_ok=True)

    # The full logo stands over the photo of the room too, so it keeps its whole plate.
    full = trim(cut(FULL, PLATE * 4), 2, 2)[0]
    full.save(OUT / 'caskly-full.webp', **WEBP)
    horizontal().save(OUT / 'caskly-horizontal.webp', **WEBP)
    mark = emblem()
    mark.save(OUT / 'caskly-mark.webp', **WEBP)

    # Mail clients show neither SVG nor WebP: the emails get a PNG, twice the width they show it at.
    email = full.resize((400, round(full.height * 400 / full.width)), Image.LANCZOS)
    email.save(OUT / 'caskly-email-logo.png', optimize=True)

    icon(mark, 32, 1, True).save(OUT / 'favicon-32.png', optimize=True)
    icon(mark, 192, 12, True).save(OUT / 'icon-192.png', optimize=True)
    # iOS rounds the corners itself and wants a full square.
    icon(mark, 180, 18, False).convert('RGB').save(OUT / 'apple-touch-icon.png', optimize=True)

    # The share image is the image itself, at the size the share cards use.
    Image.open(SOURCE).convert('RGB').save(OUT / 'og-image.jpg', quality=90, optimize=True, progressive=True)

    for name in sorted(path.name for path in OUT.iterdir()):
        print(name)


if __name__ == '__main__':
    main()
