"""Builds the caskly.bar logo files into VirtualBar.Web/public/brand (#251).

Run it from anywhere: `python build.py` (or `python build.py <folder>` to write elsewhere, e.g. to compare).
It draws every file from the emblem in emblem.svg.part and the two fonts in ../fonts:
- every text is outlines (Libre Caslon Text for the name, Cinzel for the tagline), so it looks the same everywhere;
- the lines beside the small barrel are filled shapes, so the gold gradient paints them (a gradient in bounding-box units
  paints nothing on a perfectly straight stroke);
- the favicon has its own colours on a dark tile (currentColor is black in a browser tab);
- the app icon is a full-bleed dark square with the emblem inside the safe zone;
- the monochrome keeps the glass visible (knocked out of the barrel) and has the small barrel.
The PNG and JPEG exports come from these files: export_png.cjs.
"""
import os, sys, re
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from textpath import text_path, text_bounds
import texts

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, '..', '..', '..', 'VirtualBar.Web', 'public', 'brand')
os.makedirs(OUT, exist_ok=True)
NAME_FONT = texts.font_path(texts.NAME_FONT)
TAG_FONT = texts.font_path(texts.TAG_FONT)
NAME, TAGLINE = texts.NAME, texts.TAGLINE

# --- the emblem, exactly as drawn in the pack (only its gradient ids renamed, so they cannot clash on a page) --------
EMBLEM = open(os.path.join(HERE, 'emblem.svg.part'), encoding='utf-8').read()
EMBLEM = EMBLEM.replace(' id="caskly-emblem"', '')
for old, new in (('gold', 'ckGold'), ('wood', 'ckWood'), ('amber', 'ckAmber')):
    EMBLEM = EMBLEM.replace(f'url(#{old})', f'url(#{new})')
EX, EY, EW, EH = 63.0, 38.6, 409.0, 478.0          # the emblem's box, strokes included (measured in Chromium)

DEFS_COLOUR = '''<linearGradient id="ckGold" x1="0" y1="0" x2="1" y2="1">
  <stop offset="0" stop-color="#FFF0B7"/><stop offset=".28" stop-color="#D9A94F"/>
  <stop offset=".58" stop-color="#8D5A1D"/><stop offset=".82" stop-color="#F2D18A"/>
  <stop offset="1" stop-color="#A86F27"/>
 </linearGradient>
 <linearGradient id="ckWood" x1="0" y1="0" x2="1" y2="0">
  <stop offset="0" stop-color="#3C2112"/><stop offset=".45" stop-color="#8A5429"/>
  <stop offset=".72" stop-color="#4B2B17"/><stop offset="1" stop-color="#24150E"/>
 </linearGradient>
 <linearGradient id="ckAmber" x1="0" y1="0" x2="0" y2="1">
  <stop offset="0" stop-color="#F6C45D"/><stop offset=".55" stop-color="#B96A16"/>
  <stop offset="1" stop-color="#4B2108"/>
 </linearGradient>'''

TAG_COLOUR = '#D9B66D'


def f(v):
    return f'{v:.2f}'.rstrip('0').rstrip('.')


def svg(view, body, label, defs='', root_extra=''):
    x, y, w, h = view
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="{f(x)} {f(y)} {f(w)} {f(h)}" width="{round(w)}" '
            f'height="{round(h)}" role="img" aria-label="{label}"{root_extra}>\n<title>{label}</title>\n'
            + (f'<defs>\n {defs}\n</defs>\n' if defs else '') + body + '\n</svg>\n')


def emblem_at(cx, top, height, art=EMBLEM):
    """The emblem scaled to `height`, its box centred on cx, its top at `top`. Returns (markup, scale, box)."""
    s = height / EH
    tx, ty = cx - (EX + EW / 2) * s, top - EY * s
    return f'<g transform="translate({f(tx)} {f(ty)}) scale({f(s)})">\n{art}\n</g>', s, (cx - EW * s / 2, top, EW * s, height)


# --- the name and the tagline as outlines ----------------------------------------------------------------------------
NAME_SIZE = 100
NAME_TRACK = 0.1 * NAME_SIZE


def name_path(x, y, size=NAME_SIZE, anchor='middle'):
    track = NAME_TRACK * size / NAME_SIZE
    d, w = text_path(NAME_FONT, NAME, size, x, y, track, anchor)
    return d, text_bounds(NAME_FONT, NAME, size, x, y, track, anchor)


def small_barrel(cx, cy, h, stroke):
    """The pack's small barrel (drawn in a 44 x 48 box), centred on cx, cy, `h` high."""
    s = h / 48
    tx, ty = cx - 22 * s, cy - 22 * s
    return (f'<g transform="translate({f(tx)} {f(ty)}) scale({f(s)})" fill="none" stroke="{stroke}" stroke-width="5" '
            f'stroke-linejoin="round">\n <path d="M8 3 Q22 -2 36 3 L39 39 Q22 46 5 39 Z"/>\n'
            f' <path d="M6 11 Q22 16 38 11 M5 31 Q22 26 39 31"/>\n'
            f' <path d="M13 4 L11 39 M22 2 L22 42 M31 4 L33 39" stroke-width="2"/>\n</g>')


def rule(x_inner, x_outer, y, thick, fill):
    """A line that tapers from `thick` at its inner end (a point) to nothing at its outer end."""
    sgn = 1 if x_outer > x_inner else -1
    tip = x_inner - sgn * thick * 1.5
    return (f'<path d="M{f(tip)} {f(y)} L{f(x_inner)} {f(y - thick / 2)} L{f(x_outer)} {f(y)} '
            f'L{f(x_inner)} {f(y + thick / 2)} Z" fill="{fill}"/>')


def lockup(fill_name, fill_rule, barrel_stroke, tag_fill, art, tagline=True):
    """The stacked lockup: emblem, name, and (when tagline) the lines, the small barrel and the tagline."""
    d, (nx0, ny0, nx1, ny1) = name_path(0, 0)
    W = nx1 - nx0
    mark_h = 0.58 * W
    gap = 0.07 * W
    mark, s, (mx, my, mw, mh) = emblem_at(0, ny0 - gap - mark_h, mark_h, art)
    parts = [mark, f'<path d="{d}" fill="{fill_name}"/>']
    top, bottom, left, right = my, ny1, min(nx0, mx), max(nx1, mx + mw)
    if tagline:
        bh = 0.42 * NAME_SIZE
        by = ny1 + 0.06 * NAME_SIZE + bh / 2
        bw = bh * 0.85
        parts.append(small_barrel(0, by, bh, barrel_stroke))
        thick = 0.035 * NAME_SIZE
        inner = bw / 2 + 0.08 * NAME_SIZE
        parts.append(rule(-inner, nx0 - 0.02 * W, by, thick, fill_rule))
        parts.append(rule(inner, nx1 + 0.02 * W, by, thick, fill_rule))
        tsize = 0.25 * NAME_SIZE
        _, nat = text_path(TAG_FONT, TAGLINE, tsize, 0, 0, 0, 'middle')
        n = len(TAGLINE)
        track = (0.82 * W - nat) / (n - 1)
        tb = by + bh / 2 + 0.2 * NAME_SIZE + 0.7 * tsize
        td, _ = text_path(TAG_FONT, TAGLINE, tsize, 0, tb, track, 'middle')
        tx0, ty0, tx1, ty1 = text_bounds(TAG_FONT, TAGLINE, tsize, 0, tb, track, 'middle')
        parts.append(f'<path d="{td}" fill="{tag_fill}"/>')
        bottom = ty1
        left, right = min(left, nx0 - 0.02 * W), max(right, nx1 + 0.02 * W)
    pad = 0.03 * W
    return '\n'.join(parts), (left - pad, top - pad, right - left + 2 * pad, bottom - top + 2 * pad)


def horizontal(fill_name, art):
    mark_h = 100.0
    mark, s, (mx, my, mw, mh) = emblem_at(0, 0, mark_h, art)
    size = 0.67 * mark_h
    # the name's ascenders-to-baseline block is centred on the emblem
    _, (bx0, by0, bx1, by1) = name_path(0, 0, size, 'start')
    asc = -by0
    baseline = mh / 2 + asc / 2
    x = mx + mw + 0.2 * mark_h
    d, (nx0, ny0, nx1, ny1) = name_path(x, baseline, size, 'start')
    pad = 0.04 * mark_h
    top, bottom = min(0, ny0), max(mh, ny1)
    return mark + f'\n<path d="{d}" fill="{fill_name}"/>', (mx - pad, top - pad, nx1 - mx + 2 * pad, bottom - top + 2 * pad)


# --- monochrome emblem: one colour, the glass knocked out of the barrel and the barrel out of the C ------------------
C_PATH = re.search(r'<path d="(M470 105.*?Z)"', EMBLEM, re.S).group(1)
BARREL_OUT = 'M40 22 Q105 -2 170 22 L182 290 Q108 318 28 290 Z'
GLASS_OUT = re.search(r'<g transform="translate\(305 190\)">\s*<path d="(M15 0.*?Z)"', EMBLEM, re.S).group(1)
LIQUID = re.search(r'<path d="(M29 112 Q80 126 132 112 L126 151.*?Z)"', EMBLEM, re.S).group(1)


def mono_emblem(mid):
    gap = 18
    return f'''<g stroke-linecap="round" stroke-linejoin="round">
  <mask id="{mid}C" maskUnits="userSpaceOnUse" x="0" y="0" width="600" height="600">
    <rect width="600" height="600" fill="#fff"/>
    <path transform="translate(205 142)" d="{BARREL_OUT}" fill="#000" stroke="#000" stroke-width="{gap}"/>
  </mask>
  <!-- the barrel path carries translate(205 142), and its mask's user space includes it: barrel-local coordinates -->
  <mask id="{mid}B" maskUnits="userSpaceOnUse" x="-50" y="-50" width="400" height="420">
    <rect x="-50" y="-50" width="400" height="420" fill="#fff"/>
    <g fill="none" stroke="#000">
      <path d="M40 22 Q108 47 170 22 M28 290 Q105 264 182 290" stroke-width="7"/>
      <path d="M34 65 Q105 88 176 65 M31 245 Q105 221 179 245" stroke-width="7"/>
      <path d="M53 30 L45 282 M78 37 L73 274 M105 41 L105 269 M132 37 L137 274 M158 30 L166 282" stroke-width="5"/>
    </g>
    <path transform="translate(100 48)" d="{GLASS_OUT}" fill="#000" stroke="#000" stroke-width="{gap + 6}"/>
  </mask>
  <path d="{C_PATH}" fill="currentColor" mask="url(#{mid}C)"/>
  <path transform="translate(205 142)" d="{BARREL_OUT}" fill="currentColor" mask="url(#{mid}B)"/>
  <g transform="translate(305 190)">
    <path d="{GLASS_OUT}" fill="none" stroke="currentColor" stroke-width="7"/>
    <path d="{LIQUID}" fill="currentColor"/>
    <path d="M42 246 L117 246" fill="none" stroke="currentColor" stroke-width="3"/>
  </g>
</g>'''


def write(name, text):
    with open(os.path.join(OUT, name), 'w', encoding='utf-8', newline='\n') as fh:
        fh.write(text)
    print(f'{name}: {len(text.encode())} bytes')


# the full logo: emblem, name, lines with the small barrel, tagline
body, view = lockup('url(#ckGold)', 'url(#ckGold)', 'url(#ckGold)', TAG_COLOUR, EMBLEM)
write('caskly-full.svg', svg(view, body, 'caskly.bar', DEFS_COLOUR))
# the wordmark: emblem over the name, no tagline
body, view = lockup('url(#ckGold)', None, None, None, EMBLEM, tagline=False)
write('caskly-wordmark.svg', svg(view, body, 'caskly.bar', DEFS_COLOUR))

# the favicon: the C and the glass, flat colours, on a dark rounded tile so it shows in light and dark tabs
fs = 50 / EH
ftx, fty = 32 - (EX + EW / 2) * fs, 32 - (EY + EH / 2) * fs
fav = f'''<rect width="64" height="64" rx="14" fill="#120D0A"/>
<g transform="translate({f(ftx)} {f(fty)}) scale({f(fs)})">
  <path d="{C_PATH}" fill="#E4B862"/>
  <path transform="translate(305 190)" d="{GLASS_OUT}" fill="#120D0A" stroke="#F3DFAE" stroke-width="16" stroke-linejoin="round"/>
  <path transform="translate(305 190)" d="{LIQUID}" fill="#F0A93A"/>
</g>'''
write('caskly-favicon.svg', svg((0, 0, 64, 64), fav, 'caskly.bar'))

# the app icon: full-bleed dark square (the system rounds the corners), warm glow, emblem inside the safe zone
mark, s, _ = emblem_at(512, 512 - 0.56 * 1024 / 2, 0.56 * 1024)
app_defs = DEFS_COLOUR + '''
 <radialGradient id="ckGlow" cx=".5" cy=".46" r=".62">
  <stop offset="0" stop-color="#3A2413"/><stop offset=".55" stop-color="#1A120C"/><stop offset="1" stop-color="#0E0B09"/>
 </radialGradient>'''
write('caskly-app-icon.svg', svg((0, 0, 1024, 1024), '<rect width="1024" height="1024" fill="url(#ckGlow)"/>\n' + mark,
                                    'caskly.bar', app_defs))

# the monochrome logos, black and white: currentColor, with the colour set on the root so an <img> shows it
for fname, colour, mid in (('caskly-monochrome.svg', '#000000', 'ckMonoK'), ('caskly-monochrome-white.svg', '#FFFFFF', 'ckMonoW')):
    body, view = lockup('currentColor', 'currentColor', 'currentColor', 'currentColor', mono_emblem(mid))
    write(fname, svg(view, body, 'caskly.bar', root_extra=f' color="{colour}"'))

# horizontal: emblem left, name right, no tagline (the menu)
body, view = horizontal('url(#ckGold)', EMBLEM)
write('caskly-horizontal.svg', svg(view, body, 'caskly.bar', DEFS_COLOUR))

# the mark: the emblem alone (the bar's plaque, small places)
pad = 4
write('caskly-mark.svg', svg((EX - pad, EY - pad, EW + 2 * pad, EH + 2 * pad), EMBLEM, 'caskly.bar', DEFS_COLOUR))
