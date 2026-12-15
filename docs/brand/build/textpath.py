"""Text to SVG path data: harfbuzz shapes it (kerning), fontTools draws the glyph outlines."""
import uharfbuzz as hb
from fontTools.ttLib import TTFont
from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen

def text_path(font_file, text, size, x=0, y=0, tracking=0, anchor='start'):
    """Path data for `text` at `size` px, baseline at y. tracking: extra px after each glyph. anchor: start|middle|end.
    Returns (d, width)."""
    blob = hb.Blob.from_file_path(font_file)
    face = hb.Face(blob); font = hb.Font(face)
    buf = hb.Buffer(); buf.add_str(text); buf.guess_segment_properties()
    hb.shape(font, buf, {'kern': True, 'liga': True})
    tt = TTFont(font_file); upm = tt['head'].unitsPerEm; gs = tt.getGlyphSet(); order = tt.getGlyphOrder()
    s = size / upm
    pos, glyphs = [], []
    pen_x = 0.0
    for info, p in zip(buf.glyph_infos, buf.glyph_positions):
        glyphs.append(order[info.codepoint]); pos.append(pen_x + p.x_offset * s)
        pen_x += p.x_advance * s + tracking
    width = pen_x - tracking
    x0 = x - (width / 2 if anchor == 'middle' else width if anchor == 'end' else 0)
    sp = SVGPathPen(gs, ntos=lambda v: f'{v:.2f}'.rstrip('0').rstrip('.'))
    for g, gx in zip(glyphs, pos):
        gs[g].draw(TransformPen(sp, (s, 0, 0, -s, x0 + gx, y)))
    return sp.getCommands(), width

def has_chars(font_file, chars):
    cmap = TTFont(font_file).getBestCmap()
    return {c: ord(c) in cmap for c in chars}

def text_bounds(font_file, text, size, x=0, y=0, tracking=0, anchor='start'):
    """(xmin, ymin, xmax, ymax) of the drawn text, in the same coordinates as text_path."""
    from fontTools.pens.boundsPen import BoundsPen
    blob = hb.Blob.from_file_path(font_file)
    face = hb.Face(blob); font = hb.Font(face)
    buf = hb.Buffer(); buf.add_str(text); buf.guess_segment_properties()
    hb.shape(font, buf, {'kern': True, 'liga': True})
    tt = TTFont(font_file); upm = tt['head'].unitsPerEm; gs = tt.getGlyphSet(); order = tt.getGlyphOrder()
    s = size / upm
    pen_x, items = 0.0, []
    for info, p in zip(buf.glyph_infos, buf.glyph_positions):
        items.append((order[info.codepoint], pen_x + p.x_offset * s)); pen_x += p.x_advance * s + tracking
    width = pen_x - tracking
    x0 = x - (width / 2 if anchor == 'middle' else width if anchor == 'end' else 0)
    bp = BoundsPen(gs)
    for g, gx in items:
        gs[g].draw(TransformPen(bp, (s, 0, 0, -s, x0 + gx, y)))
    return bp.bounds
