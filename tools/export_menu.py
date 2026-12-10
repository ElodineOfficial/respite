"""The field menu's art and data, from your own discs, into app/Menu.bin.

Art (DRGN0, the files the menu overlay S_ITEM.OV_ loads):
  6665  holds five TIMs, not one: [0] the menu page (below), [1] a second 256x64 page, [2] the menu's face page,
        256x256 4 bpp at VRAM (640,256), [3] and [4] CLUT-only blocks (8 and 9 rows at x 688, rows 496 and 500).
        The faces are 48x48 and full colour, made the way the game draws them: three 4-bit layers, one per colour
        channel, each drawn with its own ramp palette (the face page's three CLUT rows, VRAM rows 509-511: pure red,
        green and blue, 0-246 in 16 steps) and added together. The 27 layers (Dart, Lavitz, Shana, Rose, Haschel,
        Albert, Meru, Kongol, Miranda: red, then green, then blue) run as one 48-pixel-tall strip, wrapped into
        the page every 256 pixels (rows at y 0, 48, ... 192); the last layer (Miranda's blue) has 32 columns at
        the strip's end and its other 16 in the page's last 16 rows, as three 16x16 tiles side by side (top,
        middle, bottom).
  6665  the menu page: 256x192, 4 bpp, 15 palettes. Parchment, panel frames with their printed labels (GOLD, D'LV,
        Star Dust, AT / DF / MAT ..., Body / Weapon / Total), the orange selection bars, Dragoon spirit orbs,
        digits, the cursor and "Don't Select".
  6666  (BPE-packed) the menu's sprite table: 219 entries, each a list of parts cut from the page. A part is 20 bytes:
        u8 u, u8 v, u8 x, u8 y (its place in the entry), u16 CLUT (rows 1008+ are the page's palettes 0-14; rows
        496+ the same palettes at the page's own CLUT position), u16 flags (0x20: its colours with the top bit set are
        drawn additively, as the panels' dark interiors are), u16 w, u16 h, two u16 we don't need, then the part's
        x and y scale (signed 4.12 fixed point: 0x1000 is 1.0; -1.0 mirrors the part in its own box; a few parts
        are stretched, such as the bars).
        Entries used here: 69 / 70 the parchment halves, 71 location, 72 Menu, 73 gold, 74 character panel,
        86 the status table, 92 item list, 93 Addition table, 115-131 selection bars and plates, 0-12 digits,
        13-20 spirit orbs, 23 cursor, 113 "Don't Select".
Data (S_ITEM.OV_, unpacked; it runs at 0x800fb77c):
  0x1dfb4  256 item-name pointers (the name starts 4 bytes in)
  0x1c298  256 item-description pointers (two layout codes, then text; 0xa1ff is a line break)
  0x16879  192 equipment records of 28 bytes. Offsets: 0 slot (0x80 weapon, 0x40 helmet, 0x20 body, 0x10 boots,
           0x08 accessory), 2 who may equip (0x80 Dart, 0x40 Lavitz / Albert, 0x20 Kongol, 0x10 Haschel, 0x04 Rose,
           0x02 Shana / Miranda, 0x01 Meru), 3 element, 9 AT, 14 SPEED, 15 AT bonus, 16 MAT, 17 DF, 18 MDF,
           19 A-HIT, 20 M-HIT, 21 A-AV, 22 M-AV. Checked against a Status screen: Heat Blade, Armet, Chain Mail,
           Iron Kneepiece and Power Wrist add AT 28, DF 25, MAT 23, MDF 29 and A-HIT / M-HIT 100%.
  TTLE.OV_ 0x8074  a new game's equipment, 5 u16 per character in the game's order (Dart, Lavitz, Shana, Rose,
           Haschel, Albert, Meru, Kongol, Miranda), then the starting items at 0x80e4 (Burn Out, 2 Healing Potions).

Menu.bin 'LODN' v2:
  page: u16 w, u16 h, w*h u8 indices, u8 palettes, palettes*16 u16 colours (PlayStation 15-bit, top bit = STP)
  sprites: u16 count; each: u8 parts; each part: u8 u, v, x, y, palette, flags (1 additive STP), u16 w, h,
           i16 x scale, i16 y scale (4.12)
  items: 256 x (u8 name length, name, u16 description length, description) as UTF-8, '\\n' for line breaks
  equipment: u16 count, count * 28 bytes as above
  start gear: u8 characters, characters * 5 u8 item ids; u8 count, start items
  faces (v2): u8 count; each: u8 name length, name, 48*48*3 bytes RGB (black = clear). Rose's is hers; Zieg's is
  his own art (tools/art/zieg_menu_face.png, 4.23.2; before that, Dart's with the red headband painted as blond
  hair), Shirley's Miranda's with red hair and a white headband
  (as their battle faces and field models), her own face kept as it is.
Usage: python export_menu.py OUT DRGN0.BIN S_ITEM.OV_ TTLE.OV_
"""
import colorsys, struct, sys, os
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from lod import mrg_entries, unpack, tim
import export_battle as eb

BASE = 0x800fb77c
NAMES, DESCS, EQUIP, EQUIP_COUNT = 0x1dfb4, 0x1c298, 0x16879, 0xc0
START_GEAR, START_ITEMS = 0x8074, 0x80e4

FACE_NAMES = ['Dart', 'Lavitz', 'Shana', 'Rose', 'Haschel', 'Albert', 'Meru', 'Kongol', 'Miranda']

def menu_faces(b6665):
    """The nine 48x48 menu faces as RGB arrays, from DRGN0 6665 (unpacked)."""
    o = 0; tims = []
    while o < len(b6665):
        if struct.unpack_from('<I', b6665, o)[0] != 0x10: break
        flags = struct.unpack_from('<I', b6665, o + 4)[0]; p = o + 8
        if flags & 8: p += struct.unpack_from('<I', b6665, p)[0]
        p += struct.unpack_from('<I', b6665, p)[0]
        tims.append((o, p)); o = p
    assert len(tims) == 5, tims
    page = tim(b6665[tims[2][0]:])
    assert page['index'].shape == (256, 256) and page['clut'].shape == (3, 16), page['clut'].shape
    idx = page['index']
    strip = np.concatenate([idx[r * 48:(r + 1) * 48, :] for r in range(5)], 1)          # 48 x 1280
    tail = idx[240:256, 0:48]
    layers = [strip[:, k * 48:(k + 1) * 48] for k in range(26)]
    layers.append(np.concatenate([strip[:, 1248:1280], np.vstack([tail[:, 0:16], tail[:, 16:32], tail[:, 32:48]])], 1))
    ramp = lambda row, ch: np.array([((int(c) >> (5 * ch)) & 31) * 255 // 31 for c in page['clut'][row]])
    R, G, B = ramp(0, 0), ramp(1, 1), ramp(2, 2)
    assert R[15] > 240 and G[15] > 240 and B[15] > 240 and R[0] == 0
    faces = {}
    for i, nm in enumerate(FACE_NAMES):
        faces[nm] = np.stack([R[layers[i]], G[layers[i + 9]], B[layers[i + 18]]], -1).astype(np.uint8)
    # Miranda's split layer must line up with her other two (it does at 0.93; any other arrangement is under 0.65)
    ref = (layers[8].astype(float) + layers[17])[:, 32:]
    assert np.corrcoef(layers[26][:, 32:].ravel().astype(float), ref.ravel())[0, 1] > 0.85
    return faces

def _inside(poly, x, y):
    c = False
    for i in range(len(poly)):
        x1, y1 = poly[i]; x2, y2 = poly[(i + 1) % len(poly)]
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1) + x1: c = not c
    return c
MIRANDA_FACE = [(12, 17), (33, 17), (35, 24), (33, 32), (28, 38), (22, 41), (15, 40), (11, 33), (9, 24)]
def _put(o, y, x, h, s, v):
    o[y, x] = np.array(colorsys.hsv_to_rgb(h, max(0, min(1, s)), max(0, min(1, v)))) * 255
def zieg_face(f):
    o = f.copy()
    for y in range(26):                     # Dart's red headband (the red collar below stays) -> blond hair
        for x in range(48):
            h, s, v = colorsys.rgb_to_hsv(*(f[y, x] / 255.0))
            if (h < 0.04 or h > 0.93) and s > 0.5 and v > 0.2: _put(o, y, x, 0.11, 0.45, 0.35 + v * 0.9)
    return o
def shirley_face(f):
    o = f.copy()
    for y in range(48):
        for x in range(48):
            h, s, v = colorsys.rgb_to_hsv(*(f[y, x] / 255.0))
            if v < 0.05: continue
            face = _inside(MIRANDA_FACE, x + 0.5, y + 0.5)
            if y < 17 and (h < 0.04 or h > 0.93) and s > 0.45: _put(o, y, x, 0.6, 0.04, 0.35 + v * 1.1)        # headband: white
            elif face and y < 21 and 0.05 <= h <= 0.2 and v < 0.62: _put(o, y, x, 0.02, s * 0.9 + 0.15, v * 0.72)  # brows: auburn
            elif not face and y < 44 and 0.05 <= h <= 0.2 and (s > 0.18 or v > 0.75): _put(o, y, x, 0.99, s * 1.3 + 0.25, v * 0.92)  # hair: red
    return o

def game_text(b, o, skip=0):
    s = ''; n = 0
    while True:
        v = struct.unpack_from('<H', b, o)[0]; o += 2
        if v == 0xa0ff: return s
        n += 1
        if n <= skip: continue
        if v == 0xa1ff: s += '\n'
        elif v < len(eb.CHARS): s += eb.CHARS[v]

def main():
    out, drgn0, item_ov, ttle_ov = sys.argv[1:5]
    E = mrg_entries(open(drgn0, 'rb').read())
    b6665 = unpack(E[6665])
    page = tim(b6665)
    faces = menu_faces(b6665)
    # Zieg's own face (4.23.2): tools/art/zieg_menu_face.png, 48x48 on its tan backdrop; without it, Dart's repainted
    zieg = eb.art('zieg_menu_face.png')
    if zieg is None:
        zieg = zieg_face(faces['Dart'])
    else:
        assert zieg.shape == (48, 48, 3), zieg.shape
        zieg = zieg.copy(); zieg[zieg.astype(int).sum(2) == 0] = 1   # black is clear in Menu.bin
    ours = [('Rose', faces['Rose']), ('Zieg', zieg), ('Shirley', shirley_face(faces['Miranda']))]
    tab = unpack(E[6666])
    item = unpack(open(item_ov, 'rb').read())
    ttle = unpack(open(ttle_ov, 'rb').read())
    idx = page['index']; h, w = idx.shape; cl = page['clut']
    n = struct.unpack_from('<H', tab, 4)[0]
    offs = [struct.unpack_from('<I', tab, 8 + n * 8 + 4 * i)[0] for i in range(n)]
    sprites = []
    for o in offs:
        c = struct.unpack_from('<I', tab, o)[0]; parts = []
        for k in range(c):
            u, v, x, y, clut, fl, pw, ph, _, _, sx, sy = struct.unpack_from('<BBBBHHHHHHHH', tab, o + 4 + 20 * k)
            cy = clut >> 6
            row = cy - 1008 if cy >= 1008 else cy - 496
            assert 0 <= row < cl.shape[0], (o, k, cy)
            sx = sx - 0x10000 if sx & 0x8000 else sx; sy = sy - 0x10000 if sy & 0x8000 else sy
            parts.append((u, v, x, y, row, 1 if fl & 0x20 else 0, pw, ph, sx, sy))
        sprites.append(parts)
    # data
    names, descs = [], []
    for i in range(256):
        names.append(eb.item_name(item, i))
        p = struct.unpack_from('<I', item, DESCS + 4 * i)[0] - BASE
        d = game_text(item, p, skip=2).strip()
        descs.append('\n'.join(line.strip() for line in d.split('\n') if line.strip()))
    assert names[2] == 'Heat Blade' and names[0xcb] == 'Healing Potion', names[:3]
    assert descs[0xcb] == 'Recovers half of\nmaximum value\nof HP.', repr(descs[0xcb])
    equip = item[EQUIP:EQUIP + EQUIP_COUNT * 28]
    rec = lambda i: equip[i * 28:i * 28 + 28]
    sums = [sum(rec(i)[f] for i in (0x02, 0x4e, 0x30, 0x5e, 0x6f)) for f in (9, 15, 16, 17, 18, 19, 20)]
    assert sums == [18, 10, 23, 25, 29, 100, 100], sums          # the Status screen: AT 18+10, MAT 23, DF 25, MDF 29
    assert rec(0)[0] == 0x80 and rec(0)[2] == 0x80 and rec(0x0d)[2] == 0x04 and rec(0x1b)[2] == 0x02
    gear = [list(struct.unpack_from('<5H', ttle, START_GEAR + 10 * c)) for c in range(9)]
    assert gear[0] == [0x00, 0x4c, 0x2e, 0x5d, 0x98] and gear[3][0] == 0x0d and gear[8][0] == 0x1b, gear
    starts = []
    o = START_ITEMS
    while True:
        v = struct.unpack_from('<H', ttle, o)[0]; o += 2
        if v == 0xff or v == 0xffff: break
        starts.append(v)
    assert starts == [0xc3, 0xcb, 0xcb], starts
    with open(out, 'wb') as f:
        f.write(b'LODN' + struct.pack('<I', 2))
        f.write(struct.pack('<HH', w, h)); f.write(idx.astype('u1').tobytes())
        f.write(struct.pack('<B', cl.shape[0])); f.write(cl.astype('<u2').tobytes())
        f.write(struct.pack('<H', len(sprites)))
        for parts in sprites:
            f.write(struct.pack('<B', len(parts)))
            for u, v, x, y, row, add, pw, ph, sx, sy in parts: f.write(struct.pack('<6BHHhh', u, v, x, y, row, add, pw, ph, sx, sy))
        for nm, d in zip(names, descs):
            a = nm.encode('utf-8'); b = d.encode('utf-8')
            f.write(struct.pack('<B', len(a)) + a + struct.pack('<H', len(b)) + b)
        f.write(struct.pack('<H', EQUIP_COUNT)); f.write(equip)
        f.write(struct.pack('<B', 9))
        for g in gear: f.write(bytes(g))
        f.write(struct.pack('<B', len(starts)) + bytes(starts))
        f.write(struct.pack('<B', len(ours)))
        for nm, img in ours:
            f.write(struct.pack('<B', len(nm)) + nm.encode() + img.astype(np.uint8).tobytes())
    print('Menu.bin: page %dx%d, %d palettes; %d sprites; %d items; %d equipment records; start items %s; faces %s'
          % (w, h, cl.shape[0], len(sprites), len(names), EQUIP_COUNT, [names[s] for s in starts], [n for n, _ in ours]))
    if '--faces' in sys.argv:   # all nine of the game's menu faces, and ours, as a picture for checking
        row = np.concatenate([faces[n] for n in FACE_NAMES] + [img for _, img in ours], 1)
        from PIL import Image
        Image.fromarray(row).resize((row.shape[1] * 3, 144), Image.NEAREST).save(sys.argv[sys.argv.index('--faces') + 1])

if __name__ == '__main__':
    main()
