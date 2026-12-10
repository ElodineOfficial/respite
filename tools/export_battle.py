"""Bake the Prairie battles (from the user's disc 4 files) into Battle.bin for the Shack battle scene.

Usage:  python export_battle.py OUT_Battle.bin DRGN0.BIN S_BTLD.OV_ SMAP.OV_ S_ITEM.OV_ [DRGN1.BIN]
        (DRGN1.BIN, the battle scripts, defaults to the one next to DRGN0.BIN)

What comes from where (all read from the player's own files):
  SMAP.OV_     per-field-map encounter data: battle stage, encounter rate, encounter scene (4 formations)
  S_BTLD.OV_   formations (which monsters, where they stand), monster stats, monster names
  S_ITEM.OV_   character level tables (HP, SPD, AT, MAT, DF, MDF for levels 1-60)
  DRGN1.BIN    the battle camera script (file 401): camera presets
  DRGN0.BIN    battle stage models + textures (2497 + stage), monster models (3137 + id),
               monster textures (2625 + formation: one page per monster type), extra monster animations (3593 + id)

Battle.bin layout (little endian):
  'LODB' u32 version=1
  u32 modelCount, models (same block as Cast.bin, see export_cast.py; texW may be 256; version 3 adds the party's
      battle models BZieg, BRose, BShirley with their battle animations, see PARTY below, and DZieg, Zieg's Dragoon form:
      the game's Zieg Feld (monster 387) moved by Dart's Dragoon clips, see zieg_dragoon;
      tri flags: bit0 textured, bit1 texture is modulated by the three colours (128 = unchanged), bit2 semi-transparent,
      bits 3-4 its PS1 blend mode)
  sky: u8 r,g,b (top)  u8 r,g,b (horizon)
  u16 monsterCount:   u16 id, u8 len, name, u16 hp, u16 at, u16 mat, u8 spd, u8 df, u8 mdf, u8 a_av, u8 m_av, u8 element
  u16 formationCount: u16 id, u8 n, n * (u16 monster, s16 x, s16 y, s16 z)
  u16 sceneCount:     u16 fieldMap, u8 rate, u8 stage, 4 * u16 formation  (chance by slot: 35, 35, 20, 10 %)
  u8  characterCount: u8 len, name, 61 * (u16 hp, u8 spd, u8 at, u8 mat, u8 df, u8 mdf)   (level 0..60)
  'HUD0' (version 2): the battle HUD texture page (DRGN0 4113, part 0; VRAM 768,0): u16 w, u16 h, w*h u8 colour
      indices, u8 clutCount, clutCount * 16 u16 colours. Command icons, HP/MP/SP labels, digits, 'Miss', etc.
      Palettes 16 and 17 are added here: palette 9 turned green for the Guard shield, and palette 10 turned blue
      for the target pointer (the game colours these from CLUTs outside this page).
  'PRT0': u8 count, count * (u8 len, name, 24*32 u16 direct colours): battle portraits from the same page.
  'ADD1': u8 count, count * (u8 len, name, u8 lead, u8 hits, hits * (u8 damage %, u8 SP, u8 frames, u8 the frame
      it lands, u8 press window)): the game's Addition table, with its timing (Battle.cs still reads the older
      'ADD0', without lead or timing)
      (S_BTLD 0x12ee0: 16-byte records, 8 per Addition, one block per character ending with their Dragoon
      Addition), for the Additions used here. See ADDITIONS below.
  'PRG0': u8 count, count * (u8 len, name, 61 u32 EXP for levels 0-60, 6 u16 Dragoon-level SP totals,
      6 * (u16 MP, u8 D-AT %, D-MAT %, D-DF %, D-MDF %) per Dragoon level 0-5) for Dart, Rose and Shana.
  'RWD0': u16 count, count * (u16 monster, u16 EXP, u16 gold, u8 drop %, u8 item): rewards for the monsters here.
  'ITM0': u8 count, count * (u8 item, u8 len, name): names of the items those monsters drop.
  'CAM0' (4.22): u8 count, count * (u8 stage, u8 opening camera A, u8 opening camera B, 4 * (s16 view x, y, z, s16
      look-at x, y, z)): each stage's camera presets (see stage_cameras); then u16 count, count * (u16 monster,
      s8 focus x, s8 focus y (x100), u8 attack-camera class, +0x80 if the second attack asks for camera 82)
      (see monster_cameras).
      Rose is the game's own; Shirley is Miranda's portrait with red hair and a white headband (as her field
      model); Zieg, who has no portrait in the game, has his own art from tools/art (4.23.2; before that, Dart's
      with the headband painted out).
"""
import sys, os, struct, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import lod
from lod import mrg_entries
from tmd import VRAM, rotmat
from export_cast import bake_frames
from export_ui import CHARS

# ---------------------------------------------------------------- TMD (battle flavour)
def decode_prim(mode, flag, d):
    code = mode & 0xe0; opt = mode & 0x1f
    tme = bool(opt & 4); quad = bool(opt & 8); gouraud = bool(opt & 0x10); lgt_off = bool(flag & 1)
    n = 4 if quad else 3
    r = dict(n=n, tex=tme, mode=mode)
    if code != 0x20: r['skip'] = True; return r
    p = 0
    if tme:
        uv = []; cba = tsb = 0
        for i in range(n):
            u, v, extra = d[p], d[p + 1], struct.unpack('<H', d[p + 2:p + 4])[0]; p += 4
            uv.append((u, v))
            if i == 0: cba = extra
            if i == 1: tsb = extra
        r.update(uv=uv, cba=cba, tsb=tsb)
    if lgt_off:
        nc = n if gouraud else 1
        r['rgb'] = [tuple(d[p + 4 * i:p + 4 * i + 3]) for i in range(nc)]; p += 4 * nc   # unlit: colours present, textured or not
        r['idx'] = [struct.unpack('<H', d[p + 2 * i:p + 2 * i + 2])[0] for i in range(n)]
    else:
        if not tme:
            nc = n if (flag & 4) else 1
            r['rgb'] = [tuple(d[p + 4 * i:p + 4 * i + 3]) for i in range(nc)]; p += 4 * nc
        hs = [struct.unpack('<H', d[p + 2 * i:p + 2 * i + 2])[0] for i in range((len(d) - p) // 2)]
        r['idx'] = [hs[1 + 2 * i] for i in range(n)] if gouraud else hs[1:1 + n]
    return r

def parse_tmd(b):
    assert struct.unpack('<I', b[0:4])[0] == 0x41
    nobj = struct.unpack('<I', b[8:12])[0]; base = 12; objs = []
    for o in range(nobj):
        vt, nv, nt, nn, pt, np_, sc = struct.unpack('<IIIIIIi', b[base + o * 28: base + o * 28 + 28])
        V = np.frombuffer(b[base + vt: base + vt + nv * 8], '<i2').reshape(nv, 4)[:, :3].astype(np.float64)
        prims = []; p = base + pt
        for _ in range(np_):
            olen, ilen, flag, mode = b[p], b[p + 1], b[p + 2], b[p + 3]
            prims.append(decode_prim(mode, flag, b[p + 4:p + 4 + ilen * 4])); p += 4 + ilen * 4
        objs.append(dict(verts=V, prims=prims))
    return objs

def read_anim(b):
    if lod.is_bpe(b): b = lod.bpe(b)
    nparts = struct.unpack('<H', b[12:14])[0]
    body = np.frombuffer(b[16:], '<i2'); keys = len(body) // (nparts * 6)
    return body[:keys * nparts * 6].reshape(keys, nparts, 6)

def tim_to_vram(vr, b):
    # image first, then CLUT: battle TIMs keep their CLUT rows inside the image rectangle
    flags = struct.unpack_from('<I', b, 4)[0]; p = 8; clut = None
    if flags & 8: clut = struct.unpack_from('<IHHHH', b, p) + (p,); p += clut[0]
    ln, x, y, w, h = struct.unpack_from('<IHHHH', b, p); vr.put(x, y, w, h, b[p + 12:p + ln])
    if clut:
        ln, x, y, w, h, q = clut; vr.put(x, y, w, h, b[q + 12:q + ln])

def page_tile(vr, tsb, cba):
    """256x256 direct-colour tile for one texture page + CLUT (what the GPU would sample)."""
    tpx = (tsb & 15) * 64; tpy = ((tsb >> 4) & 1) * 256; mode = (tsb >> 7) & 3
    cx = (cba & 63) * 16; cy = (cba >> 6) & 511
    u = np.arange(256)[None, :].repeat(256, 0); v = np.arange(256)[:, None].repeat(256, 1)
    if mode == 0:
        word = vr.m[(tpy + v) % 512, (tpx + u // 4) % 1024]; idx = (word >> ((u & 3) * 4).astype(np.uint16)) & 15
        return vr.m[cy, (cx + idx) % 1024]
    if mode == 1:
        word = vr.m[(tpy + v) % 512, (tpx + u // 2) % 1024]; idx = (word >> ((u & 1) * 8).astype(np.uint16)) & 255
        return vr.m[cy, (cx + idx) % 1024]
    return vr.m[(tpy + v) % 512, (tpx + u) % 1024]

def build(name, objs, vr, clips):
    """clips: list of (role, frames (F, V, 3) float, fps)."""
    offs = np.cumsum([0] + [len(o['verts']) for o in objs])
    keys = sorted({(p['tsb'] & 0x19f, p['cba']) for o in objs for p in o['prims'] if p.get('tex') and not p.get('skip')})
    tile_of = {k: i for i, k in enumerate(keys)}
    tex = np.zeros((256 * max(1, len(keys)), 256), np.uint16)
    for k, i in tile_of.items(): tex[i * 256:(i + 1) * 256] = page_tile(vr, *k)
    tris = []
    for pi, o in enumerate(objs):
        for pr in o['prims']:
            if pr.get('skip') or 'idx' not in pr: continue
            g = [int(offs[pi] + i) for i in pr['idx']]
            if max(pr['idx']) >= len(o['verts']): continue
            rgb = pr.get('rgb')
            for c in [(0, 1, 2)] + ([(1, 3, 2)] if pr['n'] == 4 else []):
                cols = [rgb[min(j, len(rgb) - 1)] for j in c] if rgb else [(128, 128, 128)] * 3
                c15 = tuple(int((r_ >> 3) | ((g_ >> 3) << 5) | ((b_ >> 3) << 10)) for r_, g_, b_ in cols)
                # semi-transparency (TMD mode bit 1): bit 2 set, PS1 blend mode (from the texture page) in bits 3-4:
                # 0 = half/half, 1 = add, 2 = subtract, 3 = add a quarter. Textured: only texels with the STP bit blend.
                semi = (4 | (((pr.get('tsb', 0) >> 5) & 3) << 3)) if pr['mode'] & 2 else 0
                if pr['tex']:
                    voff = tile_of[(pr['tsb'] & 0x19f, pr['cba'])] * 256
                    uv = [(pr['uv'][j][0], pr['uv'][j][1] + voff) for j in c]
                    tris.append((g[c[0]], g[c[1]], g[c[2]], 1 | (2 if rgb else 0) | semi, uv, c15))
                else:
                    tris.append((g[c[0]], g[c[1]], g[c[2]], semi, [(0, 0)] * 3, tuple(x | 0x8000 for x in c15)))
    return dict(name=name, nverts=int(offs[-1]), tex=tex, tris=tris, anims=clips)

def write_model(f, m):
    nm = m['name'].encode('ascii'); f.write(struct.pack('<B', len(nm)) + nm)
    f.write(struct.pack('<HHHH', m['nverts'], len(m['tris']), m['tex'].shape[1], m['tex'].shape[0]))
    f.write(m['tex'].astype('<u2').tobytes())
    for (a, b, c, fl, uv, cols) in m['tris']:
        f.write(struct.pack('<HHHH', a, b, c, fl)); f.write(struct.pack('<6H', *[x for p in uv for x in p])); f.write(struct.pack('<3H', *cols))
    f.write(struct.pack('<B', len(m['anims'])))
    for role, frames, fps in m['anims']:
        f.write(struct.pack('<BHf', role, frames.shape[0], fps)); f.write(frames.astype('<f4').tobytes())

# ---------------------------------------------------------------- tables
FIELD_CUT = {40: 39, 41: 40, 43: 42}       # field map (DRGN21 index) -> submap cut (cut = index - 1 on disc 1)
SMAP_CUTS, SMAP_SCENES = 0x2fe3c, 0x30e3c  # in the decompressed SMAP overlay: per cut (u16 scene, u8 stage, u8 rate); scene = 4 x u16 formation
BTLD_FORMATIONS, BTLD_STATS, BTLD_NAMES, BTLD_NAMEBASE = 0x68d8, 0x10320, 0x168f0, 0x800fb77c
LEVELS = 0x1567c                            # S_ITEM: 7 tables x 61 levels x 8 bytes (u16 hp, u8 addition, u8 spd, at, mat, df, mdf)
CHAR_TABLE = {'Dart': 1, 'Shana': 2, 'Rose': 5}   # identified by their fixed SPD (50, 60, 55)

def text(b, o):
    s = ''
    while True:
        v = struct.unpack_from('<H', b, o)[0]; o += 2
        if v == 0xa0ff: return s
        s += CHARS[v] if v < len(CHARS) else ''

# Monster animation slots -> roles used by the battle scene
M_IDLE, M_HURT, M_ATTACK, M_ATTACK2 = 0, 1, 3, 4
MON_SLOTS = [(M_IDLE, 0), (M_HURT, 1), (M_ATTACK, 16), (M_ATTACK2, 17)]

import colorsys
# The command icons on the HUD page are drawn with per-icon palettes that live outside the page. These colours were
# measured index by index from a native-resolution screenshot of the original's command bar (the sword, whose blade
# is too thin to measure, and the X, which isn't in that shot, were matched by eye).
ICON_COLOURS = [
    {1: (240, 240, 244), 2: (222, 222, 228), 3: (204, 204, 214), 4: (188, 188, 200), 5: (172, 172, 188), 6: (116, 132, 204),
     7: (192, 192, 204), 8: (150, 150, 168), 9: (44, 96, 236), 10: (30, 70, 204), 11: (70, 70, 88), 12: (14, 16, 30), 13: (100, 100, 118)},
    {1: (150, 118, 54), 2: (214, 192, 90), 3: (244, 244, 172), 4: (204, 200, 130), 5: (174, 160, 74), 6: (160, 138, 54), 7: (146, 228, 82),
     8: (140, 118, 50), 9: (160, 162, 70), 10: (46, 72, 20), 11: (96, 160, 64), 12: (166, 200, 100), 13: (84, 124, 44), 14: (28, 70, 16), 15: (24, 52, 24)},
    {1: (66, 34, 24), 2: (92, 42, 22), 3: (172, 76, 36), 4: (230, 160, 72), 5: (216, 162, 60), 6: (182, 106, 40), 7: (238, 186, 82), 8: (224, 162, 68),
     9: (208, 144, 70), 10: (126, 98, 50), 11: (152, 112, 74), 12: (158, 128, 62), 13: (136, 102, 42), 14: (162, 128, 70), 15: (60, 30, 14)},
    {1: (228, 168, 58), 2: (232, 166, 30), 3: (192, 126, 26), 4: (106, 40, 16), 5: (160, 104, 22), 6: (114, 52, 12), 7: (94, 50, 30), 8: (60, 30, 22), 9: (52, 16, 8)},
    {1: (214, 226, 255), 2: (194, 212, 255), 3: (162, 178, 255), 4: (120, 134, 220), 5: (128, 148, 240), 6: (104, 118, 194), 7: (82, 90, 162), 8: (76, 82, 152),
     9: (62, 72, 136), 10: (42, 48, 94), 11: (42, 48, 84), 12: (30, 30, 68), 13: (30, 42, 70), 14: (34, 40, 72), 15: None,
     0: (250, 250, 255)},   # the orb's square corners (15) are see-through; its highlight (0) is white
    {6: (255, 120, 96), 8: (236, 40, 32), 9: (176, 20, 20), 10: (52, 8, 8)},
    # 24: the Magic wand (Dragoon menu); its colours aren't in the screenshots, so: gold shaft, violet-white tip
    {1: (250, 248, 255), 2: (250, 226, 140), 3: (228, 186, 84), 4: (196, 146, 58), 5: (150, 96, 206), 6: (206, 160, 255), 7: (92, 52, 30)},
]
def icon_palette(colours):
    out = np.zeros(16, np.int64)
    for k, c in colours.items():
        if c is None: out[k] = 0
        else: r, g, b = c; out[k] = max(1, (r >> 3) | ((g >> 3) << 5) | ((b >> 3) << 10))
    return out
def _rgb(v): return ((v & 31) / 31, ((v >> 5) & 31) / 31, ((v >> 10) & 31) / 31)
def _c15(r, g, b): return int(round(r * 31)) | (int(round(g * 31)) << 5) | (int(round(b * 31)) << 10)
def shift_hue(v, hue):
    if v == 0: return 0
    h, s_, val = colorsys.rgb_to_hsv(*_rgb(v)); c = _c15(*colorsys.hsv_to_rgb(hue, s_, val))
    return c if c else 1 | (v & 0x8000)

def portrait_face(I, hair, centre, band):
    """The face of a 24x32 portrait: pixels 4-connected to `centre` through non-hair colours (the headband colour
    counts as hair above row band[1]), with enclosed holes (eyes, brows, lips) filled in."""
    h, w = I.shape
    open_ = np.array([[I[y, x] not in hair and not (I[y, x] == band[0] and y < band[1]) for x in range(w)] for y in range(h)])
    face = np.zeros((h, w), bool); stack = [centre]
    while stack:
        y, x = stack.pop()
        if 0 <= y < h and 0 <= x < w and open_[y, x] and not face[y, x]:
            face[y, x] = True; stack += [(y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)]
    outside = np.zeros((h, w), bool); stack = [(y, x) for y in range(h) for x in (0, w - 1)] + [(y, x) for x in range(w) for y in (0, h - 1)]
    while stack:   # everything not reachable from the border without crossing the face is a hole in it
        y, x = stack.pop()
        if 0 <= y < h and 0 <= x < w and not face[y, x] and not outside[y, x]:
            outside[y, x] = True; stack += [(y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)]
    return ~outside

ART = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'art')
def art(name):
    """A picture from tools/art as an RGB uint8 array, or None if it isn't there."""
    p = os.path.join(ART, name)
    if not os.path.exists(p): return None
    from PIL import Image
    return np.asarray(Image.open(p).convert('RGB'), np.uint8)

def portraits(ix, cl):
    """24x32 battle portraits: (x on the page, palette) for each of the game's nine; ours are derived, except Zieg's
    (4.23.2), which is his own art: tools/art/zieg_battle_portrait.png, on a white backdrop like Rose's."""
    def page(x, p): return cl[p].astype(np.int64)[ix[0:32, x:x + 24]]
    rose = page(72, 3)
    # Zieg: Dart's portrait (x 24, palette 0) with the red headband repainted as his blond hair
    I = ix[0:32, 24:48]; P = cl[0].astype(np.int64); zieg = P[I].copy()
    for y in range(32):
        for x in range(24):
            k = I[y, x]; h, s_, v = colorsys.rgb_to_hsv(*_rgb(int(P[k])))
            if k in (6, 11, 14, 9) and y < 14 and (h < 0.04 or h > 0.9):
                zieg[y, x] = _c15(*colorsys.hsv_to_rgb(0.11, 0.45, min(1, 0.35 + v * 0.9)))
    own = art('zieg_battle_portrait.png')
    if own is not None:
        assert own.shape == (32, 24, 3), own.shape
        q = np.round(own.astype(np.int64) * 31 / 255).astype(np.int64)
        zieg = q[..., 0] | (q[..., 1] << 5) | (q[..., 2] << 10)
    # Shirley: Miranda's portrait (x 192, palette 8): blonde hair to red, red headband to white.
    # Miranda's palette shares colours between hair and face (index 7 is both a hair tone and cheek shading; 1 and 8
    # also mark the eyelids), so the recolour stays outside her face: the 4-connected run of non-hair colours around
    # the face's centre, holes filled. Above the brows (row 9) the hair rule applies everywhere, for the fringe.
    # Index 4 is Miranda's near-white backdrop (and the gaps between strands at the top); it stays white. Until
    # 4.23.3 the edge rule below turned it pink down her left side.
    I = ix[0:32, 192:216]; P = cl[8].astype(np.int64); shirley = P[I].copy()
    face = portrait_face(I, hair=(1, 6, 7, 8), centre=(20, 12), band=(0xe, 10))
    for y in range(32):
        for x in range(24):
            k = I[y, x]; h, s_, v = colorsys.rgb_to_hsv(*_rgb(int(P[k])))
            on_face = face[y, x] and y >= 9
            if on_face and k in (1, 6, 7, 8) and y < 16:   # brows and eyelids: a muted auburn to suit red hair
                shirley[y, x] = _c15(*colorsys.hsv_to_rgb(0.02, min(1, s_ * 0.9 + 0.15), v * 0.72))
            if not on_face and (k in (1, 6, 7, 8) or ((x < 5 or x > 18 or y < 3) and k in (0xb, 2, 0xd, 5, 9, 3))):
                shirley[y, x] = _c15(*colorsys.hsv_to_rgb(0.99, min(1, s_ * 1.3 + 0.25), v * 0.92))
            if k == 0xe and y < 10:
                shirley[y, x] = _c15(*colorsys.hsv_to_rgb(0.6, 0.04, min(1, v * 1.6)))
    out = []
    for nm, img in (('Rose', rose), ('Zieg', zieg), ('Shirley', shirley)):
        img = img.copy(); img[img == 0] = 1   # portraits are opaque
        out.append((nm, img))
    return out

# ---------------------------------------------------------------- party battle models
# DRGN0 3993+2k / 3994+2k: battle texture / battle model package of the nine heroes (Dart, Lavitz, Shana, Rose,
# Haschel, Albert, Meru, Kongol, Miranda). Package slots 0,1,5,10,11,14,29 hold the base animations; DRGN0
# 4032-4102 hold each hero's Addition files (slot 16 onward: the Addition, 34-63: shared moves).
# Zieg has no battle model anywhere on the disc, so he uses Dart's (he already borrows Dart's stats and Additions),
# recoloured towards his field model; Shirley uses Miranda's, recoloured as her field model is.
def _hsv15(v):
    v=int(v); return colorsys.rgb_to_hsv((v&31)/31,((v>>5)&31)/31,((v>>10)&31)/31)
def _to15(h,s,v,stp):
    r,g,b=colorsys.hsv_to_rgb(h,max(0,min(1,s)),max(0,min(1,v)))
    c=int(round(r*31))|(int(round(g*31))<<5)|(int(round(b*31))<<10)|stp
    return c if c else 1
def remap_row(vr,row,fn,x0=512):
    for i in range(16):
        v=int(vr.m[row,x0+i])
        if v==0: continue
        h,s,val=_hsv15(v); r=fn(h*360,s,val)
        if r is not None: vr.m[row,x0+i]=_to15(r[0]/360,r[1],r[2],v&0x8000)
def remap_flat(objs,obj_ids,fn,keep=()):
    # keep: polygons to leave as they are, each named by its first three corners (the object's own vertex numbers,
    # sorted)
    for oi in obj_ids:
        for p in objs[oi]['prims']:
            if p.get('tex') or 'rgb' not in p: continue
            if tuple(sorted(p['idx'][:3])) in keep: continue
            out=[]
            for c in p['rgb']:
                h,s,v=colorsys.rgb_to_hsv(*(x/255 for x in c)); r=fn(h*360,s,v)
                if r is None: out.append(c)
                else:
                    rr,gg,bb=colorsys.hsv_to_rgb(r[0]/360,max(0,min(1,r[1])),max(0,min(1,r[2]))); out.append((int(rr*255),int(gg*255),int(bb*255)))
            p['rgb']=out
# Shirley from Miranda's battle model: red hair, light-blue armour, white headband (as her field model)
# Her head (object 11) holds the hair and the face. Both are untextured, Gouraud-shaded polygons, and the face's darker
# skin shades (nose, cheeks, under the jaw) are golden enough to pass the hair rule. Before 4.23.1 they turned red too,
# a red patch across her nose and cheeks. These are the face's polygons (triangles, by object 11's own vertex numbers;
# a quad is found by its first three corners), so the hair rule leaves them alone. They were read off 4.23's Battle.bin,
# where face and hair use separate colours: the hair's three reds appear on no face triangle, and the face's light skin
# and four former skin shades on no hair triangle.
SHIRLEY_FACE = {(0, 1, 16), (0, 1, 46), (0, 4, 16), (0, 46, 56), (1, 16, 22), (1, 22, 46), (4, 5, 16), (4, 5, 53),
                (4, 53, 55), (5, 16, 21), (5, 21, 53), (8, 22, 45), (8, 22, 46), (8, 29, 45), (9, 21, 53), (9, 21, 54),
                (9, 40, 54), (16, 21, 22), (17, 18, 21), (17, 18, 22), (17, 21, 22), (18, 21, 54), (18, 22, 45),
                (18, 28, 45), (18, 28, 54), (28, 31, 54), (28, 33, 45), (29, 33, 45), (31, 40, 54)}
def shirley(vr,objs):
    remap_flat(objs,[11],lambda h,s,v:(2,min(1,s*1.15+0.1),v*0.95) if 15<=h<=60 and s>0.3 else None,keep=SHIRLEY_FACE)
    for r in (497,499,504,506,508):
        remap_row(vr,r,lambda h,s,v:(205,0.45,min(1,v*1.15+0.08)) if h<33.5 and s>0.6 else None)
    remap_row(vr,502,lambda h,s,v:(210,0.05,min(1,0.55+v*0.5)) if h<33.5 and s>0.6 else None)
# Zieg from Dart's battle model: his blond hair, and the red headband painted out as hair
# (Zieg's field model: long light-blond hair, a gold circlet, red armour down to the legs)
def zieg(vr,objs):
    remap_flat(objs,[7],lambda h,s,v:(42,0.45,min(1,v*1.2+0.08)) if 15<=h<=70 and s>0.25 else
               (46,0.7,min(1,v*1.25+0.1)) if (h<12 or h>340) and s>0.55 else None)
    for r in (502,505):   # red headband -> gold circlet (the face shares 505; only strong reds change)
        remap_row(vr,r,lambda h,s,v:(46,0.7,min(1,v*1.25+0.1)) if (h<12 or h>340) and s>0.55 else None)
    for r in (497,498,503,504):                                                                             # grey trousers -> red armour
        remap_row(vr,r,lambda h,s,v:(2,0.78,min(1,v*0.95)) if s<0.35 else None)

# Arthur, the old knight at the end of the prairie: Master Tasman's battle model (monster 254, Dart's sword master,
# fought alone in formation 380 on disc 1: his "have a match with me before you go"), recoloured for Arthur:
# every red in his clothes (belt, sash, trim, the tie of his topknot) turned green; his black hair and moustache
# light brown; his brows and eyes (the eye strip's darkest colour, entry 9) a darker light brown.
ARTHUR, ARTHUR_FORMATION = 254, 380
ARTHUR_STATS = dict(name='Arthur', hp=3000, at=16, mat=16, spd=50, df=40, mdf=50, aav=0, mav=0, el=8)
ARTHUR_REWARD = (450, 150, 0, 0xff)      # EXP, gold, drop %, item
ARTHUR_CLUTS = range(496, 510)           # his palettes: VRAM rows 496-509 at x 512; 508 is his eye strip
ARTHUR_FIELD_HEIGHT = 93.0               # field units (Rose is about 90)
def arthur(vr, objs):
    green = lambda h, s, v: (128, s * 0.85, min(1, v * 1.05)) if (h < 18 or h > 335) and s > 0.35 and v > 0.08 else None
    for r in ARTHUR_CLUTS:
        if r != 508: remap_row(vr, r, green)
    vr.m[508, 512 + 9] = _to15(26 / 360, 0.5, 0.42, 0)                                  # brows and eyes
    remap_flat(objs, [7], lambda h, s, v: (30, 0.45, min(1, 0.48 + v * 0.9)) if s < 0.15 and v < 0.4 else green(h, s, v))
    for oi in range(len(objs)):
        if oi != 7: remap_flat(objs, [oi], green)
def arthur_model(ents, field=False):
    """Arthur for Battle.bin ('Mon254') or, scaled to the field cast's size, for Cast.bin ('Arthur')."""
    pk = mrg_entries(lod.bpe(ents[3137 + ARTHUR]), 1); ex = mrg_entries(lod.bpe(ents[3593 + ARTHUR]), 1)
    vr = VRAM()
    for t in mrg_entries(lod.bpe(ents[2625 + ARTHUR_FORMATION]), 1):
        if t and lod.kind(t) == 'TIM': tim_to_vram(vr, t)
    objs = parse_tmd(pk[32][12:]); arthur(vr, objs)
    def keys(slot):
        src = pk[slot] if slot < 32 and pk[slot] else ex[slot]
        if lod.is_bpe(src): src = lod.bpe(src)
        k = read_anim(src); assert k.shape[1] == len(objs); return k
    idle = bake_frames(objs, keys(0), 2)
    if field:
        scale = ARTHUR_FIELD_HEIGHT / float(-idle[0][:, 1].min())
        idle = idle * scale
        return build('Arthur', objs, vr, [(0, idle, 20.0), (1, idle, 20.0)])   # no talk gesture: he stands easy
    # roles: idle; no hurt clip of his own (idle stands in); attack a = his lunging cut (slot 1), b = the two-handed
    # thrust (slot 25)
    return build('Mon%d' % ARTHUR, objs, vr, [(M_IDLE, idle, 20.0), (M_ATTACK, bake_frames(objs, keys(1), 2), 20.0),
                                                (M_ATTACK2, bake_frames(objs, keys(25), 2), 20.0)])

def bake_once(objs, keys, sub=2, loop=False):
    """Like bake_frames, but a one-shot clip ends on its last key instead of blending back to the first."""
    K = keys.shape[0]; n = K * sub if loop else (K - 1) * sub + 1; frames = []
    for f in range(max(1, n)):
        k0 = f // sub; t = (f % sub) / sub
        k1 = (k0 + 1) % K if loop else min(k0 + 1, K - 1); k0 = min(k0, K - 1)
        A = keys[k0].astype(float); B = keys[k1].astype(float)
        dr = ((B[:, :3] - A[:, :3] + 2048) % 4096) - 2048
        R = (A[:, :3] + dr * t) * 2 * np.pi / 4096; T = A[:, 3:] + (B[:, 3:] - A[:, 3:]) * t
        frames.append(np.concatenate([o['verts'] @ rotmat_r(*R[i]).T + T[i] for i, o in enumerate(objs)]))
    return np.array(frames, np.float32)
def rotmat_r(a, b, c):
    X = np.array([[1, 0, 0], [0, np.cos(a), -np.sin(a)], [0, np.sin(a), np.cos(a)]])
    Y = np.array([[np.cos(b), 0, np.sin(b)], [0, 1, 0], [-np.sin(b), 0, np.cos(b)]])
    Z = np.array([[np.cos(c), -np.sin(c), 0], [np.sin(c), np.cos(c), 0], [0, 0, 1]])
    return Z @ Y @ X

# battle roles (Battle.cs): 0 idle, 1 hit, 2 run, 3 guard, 4 fall, 5 weak, 6 jump back, 7 victory, 8 dash,
# 10.. first Addition (or the bow shot), 20.. second Addition
# Playback rates are the game's (4.22). Battles run at 20 frames a second (BTTL sets VSync mode 3), and a battle model
# steps through its keyframes at one key every two frames, drawing a blended in-between frame on the other (SCUS
# 0x80020b98; model+162 clear). That is 10 keys a second, which baked at two frames a key (bake_once, sub 2) is 20 fps.
# The battle scripts set model+162 (script call 139, argument 0) only around an Addition's first clip (player script,
# S_BTLD's inner file 0xd83c: call 139 0 / play anim 16 / the Addition / call 139 1), so Additions run one key a frame:
# 20 keys a second, 40 fps here, which is also how the Addition table's frame counts line up with the swings.
KEYS_PER_SECOND, ADDITION_KEYS_PER_SECOND = 10.0, 20.0
COMMON_FPS, ADDITION_FPS = 2 * KEYS_PER_SECOND, 2 * ADDITION_KEYS_PER_SECOND
P_COMMON = [(0, 'p', 0, COMMON_FPS, True), (1, 'p', 1, COMMON_FPS, False), (2, 'a', 36, COMMON_FPS, True), (3, 'p', 5, COMMON_FPS, False),
            (4, 'p', 14, COMMON_FPS, False), (5, 'p', 11, COMMON_FPS, True), (6, 'a', 38, COMMON_FPS, False), (7, 'a', 47, COMMON_FPS, False),
            (8, 'a', 34, COMMON_FPS, False)]
PARTY = [
    # name, model package, recolour, common-move file, [(first role, Addition file, slots)]
    ('BZieg', 3994, zieg, 4033, [(10, 4033, (16, 17, 18)), (20, 4034, (16, 17, 18, 19, 20))]),   # Double Slash, Volcano
    ('BRose', 4000, None, 4055, [(10, 4055, (16, 17))]),                                           # Whip Smack
    ('BShirley', 4010, shirley, 4095, [(10, 4095, (16,))]),                                        # the bow shot
]
def party_models(ents):
    out = []
    unb = lambda x: lod.bpe(x) if lod.is_bpe(x) else x
    for name, pkg, recol, common, adds in PARTY:
        pk = mrg_entries(unb(ents[pkg]), 1); vr = VRAM()
        tx = unb(ents[pkg - 1])
        for t in (mrg_entries(tx, 1) if tx[:4] == b'MRG\x1a' else [tx]):
            if t and lod.kind(t) == 'TIM': tim_to_vram(vr, t)
        objs = parse_tmd(pk[32][12:])
        if recol: recol(vr, objs)
        files = {}
        def anim(src, slot):
            se = pk if src == 'p' else files.setdefault(src, mrg_entries(unb(ents[src]), 1))
            k = read_anim(se[slot]); assert k.shape[1] == len(objs), (name, src, slot); return k
        clips = []
        for role, src, slot, fps, loop in P_COMMON:
            se = pk if src == 'p' else files.setdefault(common, mrg_entries(unb(ents[common]), 1))
            if not se[slot] or len(se[slot]) < 16: continue   # archers have no dash / jump back
            clips.append((role, bake_once(objs, anim(common if src == 'a' else 'p', slot), 2, loop), fps))
        for first, f, slots in adds:
            for i, sl in enumerate(slots):
                clips.append((first + i, bake_once(objs, anim(f, sl), 2, False), ADDITION_FPS))   # the bow shot too: same script path
        out.append(build(name, objs, vr, clips))
    return out

# ---------------------------------------------------------------- Zieg's Dragoon form: the real Zieg Feld
# Zieg Feld is monster 387 in S_BTLD (12,000 HP; the disc 4 boss, fought in formation 442 with monster 386).
# His mesh is DRGN0 3137 + 387, his texture the formation's page for him (2625 + 442, in type order). His rig is the
# Red-Eye Dragoon's: part for part the same 29 parts as Dart's Dragoon form (DRGN0 4012), so Dart's Dragoon clips
# drive it as they are: 4012 holds hover / hurt / fall / weak, 4103 (Dart's Dragoon move file) the flight and strike.
ZIEG_FELD, ZIEG_FELD_FORMATION = 387, 442
DRAGOON_CLIPS = [   # role, file, slot, fps, loop  (roles as P_COMMON; 9 = the transformation's rise; 10..14 = strikes)
    (0, 4012, 0, COMMON_FPS, True), (1, 4012, 1, COMMON_FPS, False), (4, 4012, 14, COMMON_FPS, False), (5, 4012, 29, COMMON_FPS, True),
    (2, 4103, 36, COMMON_FPS, True), (6, 4103, 38, COMMON_FPS, False), (7, 4103, 47, COMMON_FPS, False), (9, 4103, 41, COMMON_FPS, False)]
def zieg_dragoon(ents, btld):
    unb = lambda x: lod.bpe(x) if lod.is_bpe(x) else x
    types = [t for t in struct.unpack_from('<4H', btld, BTLD_FORMATIONS + ZIEG_FELD_FORMATION * 0x38) if t != 0xffff]
    assert ZIEG_FELD in types, types
    pages = [t for t in mrg_entries(lod.bpe(ents[2625 + ZIEG_FELD_FORMATION]), 1) if t and lod.kind(t) == 'TIM']
    vr = VRAM(); tim_to_vram(vr, pages[types.index(ZIEG_FELD)])
    objs = parse_tmd(mrg_entries(lod.bpe(ents[3137 + ZIEG_FELD]), 1)[32][12:])
    files = {}
    def keys(f, slot):
        k = read_anim(files.setdefault(f, mrg_entries(unb(ents[f]), 1))[slot]); assert k.shape[1] == len(objs), (f, slot); return k
    clips = [(role, bake_once(objs, keys(f, sl), 2, loop), fps) for role, f, sl, fps, loop in DRAGOON_CLIPS]
    # the Dragoon Addition: 4103 slot 16 is one sword stroke; each of the five hits plays it out and back
    k = keys(4103, 16); stroke = np.concatenate([k, k[-2::-1]])
    for i in range(5): clips.append((10 + i, bake_once(objs, stroke, 2, False), ADDITION_FPS))
    return build('DZieg', objs, vr, clips)

# ---------------------------------------------------------------- progression and rewards
# S_ITEM: EXP to reach each level, 7 tables x 61 u32 (levels 0-60) from 0x17d78; Dragoon-level SP totals, 7 x 6 u16
# from 0x18424, in the same order (Dart 1, Rose 5, Shana 6; checked against the published tables: Dart 548/819/1166
# for levels 7-9, Rose 561/838/1193, Shana 559/835/1189; Dragoon level 2 at 1200, 1200, 1000 SP). Dragoon stats:
# 9 characters x 6 Dragoon levels x 8 bytes from 0x163d4 (u16 MP, spell, -, D-AT %, D-MAT %, D-DF %, D-MDF %) in the
# game's character order (Dart 0, Shana 2, Rose 3).
EXP_TABLES, DLV_TABLES, DRAGOON_TABLE = 0x17d78, 0x18424, 0x163d4
PROGRESSION = {'Dart': (1, 0), 'Rose': (5, 3), 'Shana': (6, 2)}   # (EXP / Dragoon-SP index, Dragoon-stat row)
# S_BTLD 0x170f0: monster rewards, 8 bytes per monster id (u16 EXP, u16 gold, u8 drop %, u8 item, u16 0).
# Matches the published Prairie yields: Mantis 12 EXP / 6 G / Pellet 8%, Vampire Kiwi 8 / 9 / Healing Potion 8%,
# Mole 11 / 9 / Angel's Prayer 8%, Crescent Bee 10 / 6 / Spinning Gale 8%.
REWARDS = 0x170f0
# S_ITEM 0x1dfb4: 256 item-name pointers (the overlay runs at 0x800fb77c; each name starts 4 bytes in).
ITEM_NAMES, ITEM_BASE = 0x1dfb4, 0x800fb77c
def progression(item):
    out = []
    for name, (k, row) in sorted(PROGRESSION.items()):
        exp = list(struct.unpack_from('<61I', item, EXP_TABLES + k * 244))
        dlv = list(struct.unpack_from('<6H', item, DLV_TABLES + k * 12))
        drg = [struct.unpack_from('<HBBBBBB', item, DRAGOON_TABLE + row * 48 + lv * 8) for lv in range(6)]
        out.append((name, exp, dlv, [(d[0], d[3], d[4], d[5], d[6]) for d in drg]))
    got = {n: (e[7], e[8], e[9], d[2]) for n, e, d, _ in out}
    assert got == {'Dart': (548, 819, 1166, 1200), 'Rose': (561, 838, 1193, 1200), 'Shana': (559, 835, 1189, 1000)}, got
    return out
def rewards(btld, mids):
    rows = []
    for monster in mids:
        exp, gold, chance, item = ARTHUR_REWARD if monster == ARTHUR else struct.unpack_from('<HHBB', btld, REWARDS + monster * 8)
        if monster == 27:  # Demo supply drop: one Healing Potion per successful Vampire Kiwi roll.
            chance, item = 50, 203
        rows.append((monster, exp, gold, chance, item))
    return rows
def item_name(item, i):
    return text(item, struct.unpack_from('<I', item, ITEM_NAMES + 4 * i)[0] - ITEM_BASE + 4)

# ---------------------------------------------------------------- the Addition table (S_BTLD)
# 16-byte records, 8 per Addition (a record whose first byte is 0 ends one early). Byte 1: the hit's length in frames,
# 2: the frame within it where the hit lands and its square closes, 3: the press window in frames (3, or 2 on the last
# hit; 0 on Dragoon Additions, which work differently), 4: damage %, 5: SP, 6: the Addition's number (first record),
# 7: 4 on the final hit, 15: frames before the first hit's span begins (11, first record).
# How the game uses them (read from its own code, S_EFFE, the Addition-square effect; frames are battle frames,
# 1/30 s, and the animation advances one key per frame):
#   - the effect starts as the attack does; hit i's span starts at 2 + byte15 + the lengths of the hits before it,
#     and the hit lands, and its square closes, byte 2 frames into its span
#   - there is a square for every hit but the last: pressing in its window carries the chain on to the next hit.
#     The window is byte 3 frames from the moment the square closes (frames T .. T+2, or T .. T+1)
#   - from frame 9 on, any press while a square is pending is judged at once: inside the window it succeeds, anywhere
#     else it fails (so an early press fails, even before the square shows); no press by the window's end fails
#   - each square spirals in over the 16 frames before it closes: 17 copies shrinking by 10 a frame, turning 180
#     degrees, each lasting 5 frames and fading
# The battle overlay (BTTL) copies each character's chosen Addition out of this table at the start of a battle and
# reads it back field by field; the effect is created and queried from the characters' battle scripts. Order: Dart 0-6 (+7 his Dragoon Addition), Lavitz 8-12
# (+13), Rose 14-17 (+18), Kongol 19-21 (+22), Meru 23-27 (+28), Haschel 29-34 (+35), Albert 36-40 (+41), Divine 42.
# Matches the published hit data (Double Slash 100+50, Volcano 4x50, Madness Hero 20,20,20,20,10,10 ...).
ADDITION_TABLE = 0x12ee0
# ---------------------------------------------------------------- the battle camera (4.22)
# S_BTLD keeps a 16-byte record per battle stage at 0xe320 (copied to the battle state by S_BTLD 0x80109050):
# bytes 4 and 5 are the stage's two opening cameras (camera = byte + 1; one is picked at random), and halfwords
# 6, 8, 10 and 12 are its four camera presets (one is picked at random for the whole battle). The battle camera
# script, DRGN1 file 401, holds every preset as a viewpoint (table at 0x3cd4) and a point to look at (0x4184),
# three s32 each; its camera 33 moves to the battle's preset at every party turn.
BTLD_STAGE_CAMERAS = 0xe320
CAM_SCRIPT, CAM_VIEW, CAM_REF = 401, 0x3cd4, 0x4184
def stage_cameras(btld, drgn1, stages):
    cam = mrg_entries(open(drgn1, 'rb').read())[CAM_SCRIPT]
    if lod.is_bpe(cam): cam = lod.bpe(cam)
    assert struct.unpack_from('<6i', cam, CAM_VIEW) == (8300, -2800, 0, 7700, -2000, -2000), 'DRGN1 401 is not the battle camera script'
    assert struct.unpack_from('<3i', cam, CAM_REF) == (0, 0, 0)
    out = []
    for st in stages:
        rec = btld[BTLD_STAGE_CAMERAS + 16 * st: BTLD_STAGE_CAMERAS + 16 * st + 16]
        ids = struct.unpack_from('<4h', rec, 6)
        presets = [struct.unpack_from('<3i', cam, CAM_VIEW + 12 * i) + struct.unpack_from('<3i', cam, CAM_REF + 12 * i) for i in ids]
        out.append((st, rec[4] + 1, rec[5] + 1, ids, presets))
    return out
CAM_82 = struct.pack('<III', 0x0208, 82, 0x0500002c)   # script: mov 82, G2c (G2c: the camera script's request)
def monster_cameras(btld, drgn1, mids):
    """Per monster: the point the camera frames (monster stat bytes 24 and 25, signed, x100: stats 64 and 65 in the
    battle scripts, used by camera 67), byte 23 (stat 63), which picks the player's attack camera, and whether the
    monster's own script (DRGN1 file id + 1) asks for camera 82 for its second attack (Mantis and Crescent Bee do;
    the first attack, a plain charge, leaves the camera where it is in every Prairie monster's script)."""
    ents = mrg_entries(open(drgn1, 'rb').read())
    out = []
    for m in mids:
        r = btld[BTLD_STATS + 28 * m: BTLD_STATS + 28 * m + 28]
        sc = ents[m + 1]
        if lod.is_bpe(sc): sc = lod.bpe(sc)
        cls = r[23] | (0x80 if CAM_82 in sc else 0)
        out.append((m, struct.unpack_from('<b', r, 24)[0], struct.unpack_from('<b', r, 25)[0], cls))
    return out

ADDITIONS = [('Double Slash', 0), ('Volcano', 1), ('Whip Smack', 14), ('Dragoon Addition', 7)]   # Zieg uses Dart's
def additions(btld):
    out = []
    for name, k in ADDITIONS:
        hits = []
        lead = btld[ADDITION_TABLE + k * 128 + 15]
        for h in range(8):
            r = btld[ADDITION_TABLE + k * 128 + h * 16: ADDITION_TABLE + k * 128 + h * 16 + 16]
            if r[0] == 0: break
            hits.append((r[4], r[5], r[1], r[2], r[3]))   # damage %, SP, frames, the frame it lands, press window
        while hits and hits[-1][0] == 0: hits.pop()   # the Dragoon Addition's closing record does no damage
        out.append((name, lead, hits))
    assert [h[:2] for h in out[0][2]] == [(100, 30), (50, 5)], out[0]   # Double Slash, as published
    assert out[0][1] == 11 and [h[2:] for h in out[0][2]] == [(15, 9, 3), (19, 11, 2)], out[0]
    return out

# ---------------------------------------------------------------- the models' joints (JNT0, 4.23.5)
# The camera script measures a combatant's height with script call 835 (BTTL 0x800cfdf8): the spread of the
# translations of its model's parts, as the current animation frame set them (the parts table at record +0x14c).
# Battle.bin carries each battle model's part translations in the first key of its idle animation: monsters'
# slot 0 (DRGN0 3137 + id), the party's slot 0 of their model package (3994 Dart for Zieg, 4000 Rose, 4010 Miranda
# for Shirley), Zieg Feld's the Red-Eye Dragoon's idle (4012 slot 0, the rig his clips come from).
JOINT_SOURCES = [('BZieg', 3994, 0), ('BRose', 4000, 0), ('BShirley', 4010, 0), ('DZieg', 4012, 0)]
def joints(ents, mids):
    unb = lambda x: lod.bpe(x) if lod.is_bpe(x) else x
    out = []
    for m in mids:
        pk = mrg_entries(unb(ents[3137 + m]), 1)
        src = pk[0] if pk[0] else mrg_entries(unb(ents[3593 + m]), 1)[0]
        out.append(('Mon%d' % m, read_anim(unb(src))[0][:, 3:]))
    for name, f, slot in JOINT_SOURCES:
        out.append((name, read_anim(unb(mrg_entries(unb(ents[f]), 1)[slot]))[0][:, 3:]))
    return out
def write_joints(f, js):
    f.write(b'JNT0' + struct.pack('<B', len(js)))
    for name, t in js:
        b = name.encode('ascii'); f.write(struct.pack('<B', len(b)) + b + struct.pack('<B', len(t)))
        f.write(np.asarray(t, '<i2').tobytes())

def main():
    out, drgn0, btld_ov, smap_ov, item_ov = sys.argv[1:6]
    drgn1 = sys.argv[6] if len(sys.argv) > 6 else os.path.join(os.path.dirname(drgn0), 'DRGN1.BIN')   # the camera script
    smap = lod.bpe(open(smap_ov, 'rb').read())
    btld = lod.bpe(open(btld_ov, 'rb').read())
    item = lod.bpe(open(item_ov, 'rb').read())
    ents = mrg_entries(open(drgn0, 'rb').read())

    scenes = []
    for fmap, cut in sorted(FIELD_CUT.items()):
        sc, stage, rate = struct.unpack_from('<HBB', smap, SMAP_CUTS + 4 * cut)
        forms = struct.unpack_from('<4H', smap, SMAP_SCENES + 8 * sc)
        scenes.append((fmap, rate, stage, forms))
    stages = sorted({s[2] for s in scenes})
    formations = {}
    for _, _, _, forms in scenes:
        for fid in forms:
            o = BTLD_FORMATIONS + fid * 0x38
            slots = [struct.unpack_from('<Hhhh', btld, o + 8 + 8 * k) for k in range(6)]
            formations[fid] = [s for s in slots if s[0] != 0x7fff]
    o = BTLD_FORMATIONS + ARTHUR_FORMATION * 0x38   # Arthur's own formation, met by talking to him
    formations[ARTHUR_FORMATION] = [s for s in (struct.unpack_from('<Hhhh', btld, o + 8 + 8 * k) for k in range(6)) if s[0] != 0x7fff]
    mids = sorted({s[0] for f in formations.values() for s in f})
    names = {}
    for m in mids:
        ptr = struct.unpack_from('<I', btld, BTLD_NAMES + 4 * m)[0] - BTLD_NAMEBASE
        names[m] = ARTHUR_STATS['name'] if m == ARTHUR else text(btld, ptr + 4)

    models = []
    sky = None
    for st in stages:
        se = mrg_entries(ents[2497 + st], 1)
        sub = mrg_entries(lod.bpe(se[0]), 1)
        objs = parse_tmd(sub[0][12:]); vr = VRAM(); tim_to_vram(vr, se[2])
        frame = np.concatenate([o['verts'] for o in objs])[None].astype(np.float32)
        models.append(build('Stage%d' % st, objs, vr, [(0, frame, 1.0)]))
        mcq = se[1]   # the stage's backdrop; its header carries the haze colours used for the sky here
        if sky is None: sky = (mcq[24], mcq[25], mcq[26], mcq[32], mcq[33], mcq[34])
    # Monster textures are stored per encounter, not per monster: DRGN0 2625 + formation holds one texture page
    # for each monster type in that formation, in the order of the formation's type list.
    tex_of = {}
    for fid in sorted(formations):
        types = [t for t in struct.unpack_from('<4H', btld, BTLD_FORMATIONS + fid * 0x38) if t != 0xffff]
        pages = [t for t in mrg_entries(lod.bpe(ents[2625 + fid]), 1) if t and lod.kind(t) == 'TIM']
        for k, mid_ in enumerate(types):
            if k < len(pages): tex_of.setdefault(mid_, pages[k])
    for m in mids:
        if m == ARTHUR: models.append(arthur_model(ents)); continue
        pk = mrg_entries(lod.bpe(ents[3137 + m]), 1)
        ex = mrg_entries(lod.bpe(ents[3593 + m]), 1)
        vr = VRAM()
        tim_to_vram(vr, tex_of[m])
        objs = parse_tmd(pk[32][12:])
        clips = []
        for role, slot in MON_SLOTS:
            src = pk[slot] if slot < 32 and pk[slot] else ex[slot]
            keys = read_anim(src)
            assert keys.shape[1] == len(objs), (m, slot)
            clips.append((role, bake_frames(objs, keys, 2), 20.0))
        models.append(build('Mon%d' % m, objs, vr, clips))

    models += party_models(ents)
    models.append(zieg_dragoon(ents, btld))
    with open(out, 'wb') as f:
        f.write(b'LODB' + struct.pack('<II', 3, len(models)))
        for m in models: write_model(f, m)
        f.write(bytes(sky))
        f.write(struct.pack('<H', len(mids)))
        for m in mids:
            r = btld[BTLD_STATS + 28 * m: BTLD_STATS + 28 * m + 28]
            hp, _, at, mat = struct.unpack_from('<HHHH', r, 0)
            nm = names[m].encode('ascii')
            f.write(struct.pack('<HB', m, len(nm)) + nm)
            if m == ARTHUR:
                a = ARTHUR_STATS
                f.write(struct.pack('<HHHBBBBBB', a['hp'], a['at'], a['mat'], a['spd'], a['df'], a['mdf'], a['aav'], a['mav'], a['el']))
            else: f.write(struct.pack('<HHHBBBBBB', hp, at, mat, r[8], r[9], r[10], r[11], r[12], r[15]))
        f.write(struct.pack('<H', len(formations)))
        for fid, slots in sorted(formations.items()):
            f.write(struct.pack('<HB', fid, len(slots)))
            for s in slots: f.write(struct.pack('<Hhhh', *s))
        f.write(struct.pack('<H', len(scenes)))
        for fmap, rate, stage, forms in scenes: f.write(struct.pack('<HBB4H', fmap, rate, stage, *forms))
        f.write(struct.pack('<B', len(CHAR_TABLE)))
        for nm, k in CHAR_TABLE.items():
            b = nm.encode('ascii'); f.write(struct.pack('<B', len(b)) + b)
            for lv in range(61):
                hp, _add, spd, at, mat, df, mdf = struct.unpack_from('<HBBBBBB', item, LEVELS + k * 0x1e8 + 8 * lv)
                f.write(struct.pack('<HBBBBB', hp, spd, at, mat, df, mdf))
        hud = lod.tim(mrg_entries(ents[4113], 1)[0])
        ix = hud['index'].astype(np.uint8); cl = hud['clut'].astype(np.int64)
        green = np.array([shift_hue(int(v), 0.30) for v in cl[9]], np.int64)
        blue = np.array([0 if v == 0 else _c15(*colorsys.hsv_to_rgb(0.6, 0.75, colorsys.rgb_to_hsv(*_rgb(int(v)))[2])) for v in cl[10]], np.int64)
        blue[3] = 0   # the pointer's square backing (index 3) is drawn see-through in the game; leave it out
        # The game's own CLUT numbering for this page (BTTL's loader for file 4113): CLUT n is row n % 16 of the file's
        # TIM n / 16 (TIMs 0-3 go to VRAM 704 + 16k, 496; 4-5 to 896 + 16k, 304). Its HUD sprite table and text code
        # name CLUTs this way, so all 96 go in as 25 + n, raw, with their semi-transparency bits.
        game = np.vstack([lod.tim(t)['clut'].astype(np.int64) for t in mrg_entries(ents[4113], 1)])
        cl = np.vstack([cl, green[None], blue[None]] + [icon_palette(t)[None] for t in ICON_COLOURS] + [game]).astype('<u2')
        # 16: green, 17: blue pointer, 18..23: command icons (sword, shield, chest, boot, Dragoon orb, no-escape X), 24: Magic wand,
        # 25..120: the game's CLUTs 0..95
        f.write(b'HUD0' + struct.pack('<HH', ix.shape[1], ix.shape[0])); f.write(ix.tobytes())
        f.write(struct.pack('<B', cl.shape[0])); f.write(cl.tobytes())
        ports = portraits(ix, cl)
        f.write(b'PRT0' + struct.pack('<B', len(ports)))
        for nm, img in ports:
            b = nm.encode('ascii'); f.write(struct.pack('<B', len(b)) + b); f.write(img.astype('<u2').tobytes())
        adds = additions(btld)
        f.write(b'ADD1' + struct.pack('<B', len(adds)))
        for nm, lead, hits in adds:
            b = nm.encode('ascii'); f.write(struct.pack('<B', len(b)) + b + struct.pack('<BB', lead, len(hits)))
            for d, sp, fr, land, win in hits: f.write(struct.pack('<BBBBB', d, sp, fr, land, win))
        prog = progression(item)
        f.write(b'PRG0' + struct.pack('<B', len(prog)))
        for nm, exp, dlv, drg in prog:
            b = nm.encode('ascii'); f.write(struct.pack('<B', len(b)) + b)
            f.write(struct.pack('<61I', *exp)); f.write(struct.pack('<6H', *dlv))
            for mp, dat, dmat, ddf, dmdf in drg: f.write(struct.pack('<HBBBB', mp, dat, dmat, ddf, dmdf))
        rw = rewards(btld, mids)
        f.write(b'RWD0' + struct.pack('<H', len(rw)))
        for r in rw: f.write(struct.pack('<HHHBB', *r))
        drops = sorted({r[4] for r in rw if r[3] > 0 and r[4] != 0xff})
        f.write(b'ITM0' + struct.pack('<B', len(drops)))
        for i in drops:
            b = item_name(item, i).encode('ascii', 'replace'); f.write(struct.pack('<BB', i, len(b)) + b)
        cams = stage_cameras(btld, drgn1, stages)
        f.write(b'CAM0' + struct.pack('<B', len(cams)))
        for st, ia, ib, ids, presets in cams:
            f.write(struct.pack('<BBB', st, ia, ib))
            for pr in presets: f.write(struct.pack('<6h', *pr))
        mc = monster_cameras(btld, drgn1, mids)
        f.write(struct.pack('<H', len(mc)))
        for m, fx, fy, cls in mc: f.write(struct.pack('<HbbB', m, fx, fy, cls))
        write_joints(f, joints(ents, mids))
    print('additions', additions(btld))
    print('rewards', [(names[r[0]],) + r[1:] for r in rewards(btld, mids)])
    print('drops', [(hex(r[4]), item_name(item, r[4])) for r in rewards(btld, mids) if r[3] > 0])
    print('cameras', stage_cameras(btld, drgn1, stages), monster_cameras(btld, drgn1, mids))
    print('stages', stages, 'monsters', {m: names[m] for m in mids}, 'formations', sorted(formations), 'sky', sky)
    for s in scenes: print('field map', s[0], 'rate', s[1], 'stage', s[2], 'formations', s[3])
    for m in models: print(m['name'], m['nverts'], 'verts', len(m['tris']), 'tris', m['tex'].shape, [(r, fr.shape[0]) for r, fr, _ in m['anims']])

if __name__ == '__main__':
    main()
