"""Title screen for The Shack, from your own disc 4 (DRGN0.BIN). Writes app/Title.bin.

The game's title overlay (TTLE.OV_) loads DRGN0 5718 and 5719:
  5718: 11 TIMs
    0 + 1   the carved-dragon backdrop, 384x424 (two 8-bit halves stacked in VRAM at 384,0 and 384,256)
    2       the logo, 352x88
    3       the menu lettering: crisp words (Option ... New Game, Continue) and blurred glow words, 16 palettes
            (row 1 white, row 3 orange glow)
    4       the TM mark
    5 + 6   the copyright lines, two 184x32 halves
    7..10   four 64x64 smoke textures, each with its own grey palette (VRAM 960, rows 320..323)
  5719: a TMD whose polygons trace the logo (letters and swoosh), textured with the smoke and blended
        additively: the fire burning over the logo.
The menu here is "An Old Campaign", "Continue", "Settings" and "About", cut glyph by glyph from the game's own menu
words (all of Continue's letters are the game's):
A is Vibrate's V turned 180 degrees with a hairline crossbar, g is Option's p mirrored with the lower curve of
Sound's S as its tail, and s (which the lettering lacks) is Sound's S scaled to the x-height. Each word's glow is
made from it with the recipe fitted to the game's own glow for "New Game".

Format 'LODT' v2, little-endian:
  image x4 (backdrop, logo, tm, copyright): u16 w, u16 h, w*h u32 ARGB
  u8 menu items; each: crisp word image, glow image (same image format)
  smoke: u8 count; each: 64*64 u8 palette indices, 16 u32 ARGB palette (alpha 0 = transparent)
  flames: u16 verts, (f32 x, f32 y) in logo pixels; u16 prims, each:
          u8 n, u8 texture, u8 palette, u8 pad, u16 idx[4], u8 u[4], u8 v[4], u8 rgb[4][3]
Usage: python export_title.py OUT DRGN0.BIN
"""
import os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from PIL import Image
from scipy import ndimage
import lod
from lod import mrg_entries
from export_battle import parse_tmd

def c15(c):
    c = np.asarray(c, np.int64); r = (c & 31) << 3; g = ((c >> 5) & 31) << 3; b = ((c >> 10) & 31) << 3
    return (r | (r >> 5)), (g | (g >> 5)), (b | (b >> 5))

def tim(t):
    flags = struct.unpack_from('<I', t, 4)[0]; bpp = flags & 3; p = 8; clut = None
    if flags & 8:
        ln, cx, cy, cw, ch = struct.unpack_from('<IHHHH', t, p); clut = np.frombuffer(t, '<u2', cw * ch, p + 12).reshape(ch, cw); p += ln
    ln, x, y, w, h = struct.unpack_from('<IHHHH', t, p); raw = np.frombuffer(t, np.uint8, w * h * 2, p + 12).reshape(h, w * 2)
    idx = np.stack([raw & 15, raw >> 4], -1).reshape(h, w * 4) if bpp == 0 else raw
    return idx.astype(np.int32), clut

def argb(r, g, b, a):
    return ((np.asarray(a, np.uint32) << 24) | (np.asarray(r, np.uint32) << 16) | (np.asarray(g, np.uint32) << 8) | np.asarray(b, np.uint32)).astype('<u4')

def paletted(idx, pal, transparent=lambda i, c: c == 0):
    r, g, b = c15(pal); a = np.array([0 if transparent(i, int(c)) else 255 for i, c in enumerate(pal)])
    return argb(r[idx], g[idx], b[idx], a[idx])

# ---------------------------------------------------------------- the menu words, from the game's own glyphs
MENU = ('An Old Campaign', 'Continue', 'Settings', 'About')

def glyph_set(words):
    def cut(line, x0, x1, low=0):
        g = words[line + low:line + low + 16, x0:x1].copy()
        s = g.sum(0)                                   # drop neighbours' antialiasing at the cut edges
        while g.shape[1] and s[0] < 6: g = g[:, 1:]; s = s[1:]
        while g.shape[1] and s[-1] < 6: g = g[:, :-1]; s = s[:-1]
        return g
    # Sound and Monaural sit 1 px lower in their lines than the other words, so their glyphs are cut 1 px down
    G = {'O': cut(80, 1, 17), 'n': cut(80, 18, 28), 'l': cut(48, 79, 86, 1), 'd': cut(16, 46, 57, 1), 'C': cut(128, 0, 13),
         'a': cut(48, 41, 49, 1), 'm': cut(112, 69, 84), 'p': cut(0, 17, 27), 'i': cut(0, 35, 40),
         'S': cut(16, 2, 12, 1), 'e': cut(32, 21, 30), 't': cut(0, 27, 35), 'o': cut(0, 40, 51), 'u': cut(16, 23, 34, 1),
         'b': cut(64, 21, 32)}
    V = cut(64, 1, 16); A = np.zeros_like(V); A[1:14] = V[1:14][::-1, ::-1]          # V turned 180 degrees
    on = np.where(A[9] > 0)[0]; half = A.shape[1] // 2
    left, right = on[on < half], on[on >= half]
    A[9, left.max() + 1:right.min()] = 11                                             # hairline crossbar
    G['A'] = A
    q = G['p'][:, ::-1].copy(); stem = np.where(q[10] > 8)[0].max(); q[14:16] = 0     # p mirrored: a q, foot removed
    tail = words[17:33, 2:12][11:15]                                                  # Sound's S: lower curve
    g = np.zeros((19, q.shape[1]), np.int32); g[:16] = q; off = stem - tail.shape[1] + 2
    for r in range(4):
        for c in range(tail.shape[1]):
            if 0 <= off + c < g.shape[1]: g[13 + r, off + c] = max(g[13 + r, off + c], tail[r, c])
    G['g'] = g
    # s: the game's lettering has no lowercase s; the capital S (cap height, rows 0..13) is scaled to the x-height
    # (rows 5..13) and weighted up a little so its strokes match the other lowercase letters
    S = G['S'][0:14].astype(float) / 15
    im = Image.fromarray((S * 255).astype(np.uint8)).resize((8, 9), Image.LANCZOS)
    sm = np.clip(np.asarray(im, float) / 255 * 1.35, 0, 1)
    s = np.zeros((16, 8), np.int32); s[5:14] = np.round(sm * 15)
    G['s'] = s
    return G

def compose_menu(words, text):
    G = glyph_set(words); cells = []
    for ch in text:
        if ch == ' ': cells.append(np.zeros((19, 6), np.int32)); continue
        h = np.zeros((19, G[ch].shape[1]), np.int32); h[:G[ch].shape[0]] = G[ch]
        cols = np.where((h > 0).any(0))[0]; cells += [h[:, cols.min():cols.max() + 1], np.zeros((19, 1), np.int32)]
    return np.concatenate(cells[:-1], 1)

def glow_of(crisp):
    # fitted against the game's own glow for "New Game" (mean error 0.6 of 15 levels): pad 4 top / 3 left,
    # Gaussian sigma 2.0, gain 2.0, gamma 0.5
    h, w = crisp.shape; c = np.zeros((h + 8, w + 6)); c[4:4 + h, 3:3 + w] = crisp / 15.0
    b = np.clip(ndimage.gaussian_filter(c, 2.0) * 2.0, 0, 1) ** 0.5
    return np.clip(np.round(15 * b), 0, 15).astype(np.int32)

def write_image(f, img):
    h, w = img.shape; f.write(struct.pack('<HH', w, h)); f.write(img.astype('<u4').tobytes())

def main():
    out, drgn0 = sys.argv[1], sys.argv[2]
    ents = mrg_entries(open(drgn0, 'rb').read())
    T = [tim(t) for t in mrg_entries(ents[5718], 1)]
    # backdrop: two 8-bit halves, one palette
    bi = np.concatenate([T[0][0], T[1][0]], 0); r, g, b = c15(T[0][1][0]); backdrop = argb(r[bi], g[bi], b[bi], 255)
    logo = paletted(T[2][0], T[2][1][0])
    tm = paletted(T[4][0], T[4][1][0], lambda i, c: i == 15 or c == 0)
    copy = np.concatenate([paletted(T[5][0], T[5][1][0]), paletted(T[6][0], T[6][1][0])], 1)
    words, wpal = T[3]
    wr, wg, wb = c15(wpal[1]); gr, gg, gb = c15(wpal[3]); menus = []
    for text in MENU:
        crisp = compose_menu(words, text); glow = glow_of(crisp)
        menus.append((argb(wr[crisp], wg[crisp], wb[crisp], (crisp * 17).clip(0, 255)),                    # alpha = level
                      argb(gr[glow], gg[glow], gb[glow], np.where(glow > 0, 255, 0))))
    # flames: smoke textures by VRAM x (4-bit pages: texture page x*4 + u), palettes by CLUT row
    smoke = [(T[j][0], T[j][1][0]) for j in (7, 8, 9, 10)]
    vram_x = [960, 976, 992, 944]
    o = parse_tmd(ents[5719])[0]
    S, OX, OY = 0.065, 178.0, 50.0           # fitted: mesh units -> logo pixels (silhouette match 0.76)
    with open(out, 'wb') as f:
        f.write(b'LODT'); f.write(struct.pack('<I', 2))
        for img in (backdrop, logo, tm, copy): write_image(f, img)
        f.write(struct.pack('<B', len(menus)))
        for crisp_img, glow_img in menus: write_image(f, crisp_img); write_image(f, glow_img)
        f.write(struct.pack('<B', 4))
        for idx, pal in smoke:
            f.write(idx.astype(np.uint8).tobytes())
            r, g, b = c15(pal); a = [0 if int(c) == 0 else 255 for c in pal]
            f.write(argb(r, g, b, a).tobytes())
        V = o['verts']; f.write(struct.pack('<H', len(V)))
        for v in V: f.write(struct.pack('<ff', v[0] * S + OX, v[1] * S + OY))
        P = o['prims']; f.write(struct.pack('<H', len(P)))
        for p in P:
            page_x = (p['tsb'] & 15) * 64; u0 = min(u for u, _ in p['uv'])
            tex = vram_x.index(page_x + u0 // 4 // 16 * 16)
            pal = (p['cba'] >> 6) - 320
            ids = list(p['idx']) + [0] * (4 - p['n']); uv = list(p['uv']) + [(0, 0)] * (4 - p['n'])
            rgb = list(p['rgb']) + [(0, 0, 0)] * (4 - len(p['rgb']))
            f.write(struct.pack('<BBBB', p['n'], tex, pal, 0)); f.write(struct.pack('<4H', *ids))
            f.write(bytes([(u - (vram_x[tex] - page_x) * 4) & 63 for u, _ in uv])); f.write(bytes([v & 63 for _, v in uv]))
            for c in rgb: f.write(bytes([min(255, x) for x in c]))
    print('Title.bin:', 'menu', [m[0].shape for m in menus], 'flames', len(V), 'verts', len(P), 'polys')

if __name__ == '__main__':
    main()
