"""Bake Legend of Dragoon field characters (from the user's disc) into Cast.bin for the Shack renderer.

Cast.bin layout (little endian):
  'LODC' u32 version=1, u32 modelCount
  per model:
    u8 nameLen, name ascii
    u16 vertexCount, u16 triCount, u16 texW(=64), u16 texH(=128*tiles)
    texW*texH u16 texels (PS1 15-bit, 0 = transparent)
    triCount * { u16 i0,i1,i2, u16 flags(bit0 textured), u16 u0,v0,u1,v1,u2,v2, u16 c0,c1,c2 (15-bit colours) }
    u8 animCount
    per anim: u8 role (0 idle, 1 talk, 2 walk, 3 action, 4 the forearm clasp: tools/clasp_anim.py), u16 frameCount, float fps, frameCount*vertexCount*3 float32 (x,y,z; y down, feet at 0)
"""
import sys, os, struct, json
sys.path.insert(0, '/home/claude/tools')
import numpy as np
from lod import mrg_entries
from tmd import parse_tmd, read_anim
from objrender import load_vram
from subrender import assign
from texslot import BLOCKS
from slotmatch import count_objs

def rot(rx, ry, rz):
    a, b, c = rx, ry, rz
    X = np.array([[1, 0, 0], [0, np.cos(a), -np.sin(a)], [0, np.sin(a), np.cos(a)]])
    Y = np.array([[np.cos(b), 0, np.sin(b)], [0, 1, 0], [-np.sin(b), 0, np.cos(b)]])
    Z = np.array([[np.cos(c), -np.sin(c), 0], [np.sin(c), np.cos(c), 0], [0, 0, 1]])
    return Z @ Y @ X

def bake_frames(objs, keys, sub=2):
    """Interpolate between keyframes (angle-aware) to sub*keys frames, return (F, V, 3) float32."""
    K = keys.shape[0]; frames = []
    for f in range(K * sub):
        k0 = f // sub; k1 = (k0 + 1) % K; t = (f % sub) / sub
        A = keys[k0].astype(float); B = keys[k1].astype(float)
        dr = ((B[:, :3] - A[:, :3] + 2048) % 4096) - 2048
        R = (A[:, :3] + dr * t) * 2 * np.pi / 4096
        T = A[:, 3:] + (B[:, 3:] - A[:, 3:]) * t
        parts = [o['verts'] @ rot(*R[i]).T + T[i] for i, o in enumerate(objs)]
        frames.append(np.concatenate(parts))
    return np.array(frames, np.float32)

import colorsys

def _hsv15(c):
    r, g, b = (c & 31) / 31.0, ((c >> 5) & 31) / 31.0, ((c >> 10) & 31) / 31.0
    return colorsys.rgb_to_hsv(r, g, b)

def _to15(h, s, v, stp):
    r, g, b = colorsys.hsv_to_rgb(h % 1.0, max(0, min(1, s)), max(0, min(1, v)))
    c = int(round(r * 31)) | (int(round(g * 31)) << 5) | (int(round(b * 31)) << 10) | stp
    return c if c != 0 else 0x0421   # never turn a visible colour into the transparent key

def recolour(clut, rule):
    """Palette edits. Rules work on hue/saturation so whites, greys and shading survive."""
    out = clut.copy()
    for i, c in enumerate(clut):
        c = int(c)
        if c == 0: continue
        h, sat, v = _hsv15(c); stp = c & 0x8000
        if rule == 'hair_red':        # golden/blonde -> red, keep the light/dark ramp
            if sat > 0.12 or v < 0.9:
                out[i] = _to15(0.995, max(sat, 0.55) * 1.05, v * 0.92, stp)
        elif rule == 'hair_red_band_white':   # Miranda's head palette: indices 0-4,6 draw the headband
            if i in (0, 1, 2, 3, 4, 6):
                lum = (0.30 * ((c & 31) / 31.0) + 0.59 * (((c >> 5) & 31) / 31.0) + 0.11 * (((c >> 10) & 31) / 31.0))
                t = min(1.0, max(0.0, (lum - 0.12) / 0.30))          # darkest band shade -> soft grey, lightest -> white
                out[i] = _to15(220 / 360.0, 0.06, 0.70 + 0.30 * t, stp)
            elif sat > 0.12 or v < 0.9:
                out[i] = _to15(0.995, max(sat, 0.55) * 1.05, v * 0.92, stp)
        elif rule == 'armor_lightblue':  # copper/gold/red trim -> pale steel blue; neutrals untouched
            hue = h * 360
            if sat >= 0.25 and (hue <= 65 or hue >= 330):
                out[i] = _to15(205 / 360.0, sat * 0.5, min(1.0, v * 1.12 + 0.10), stp)
    return out

def _unwrap(keys):
    """Keys (K, parts, 6) -> float array with rotations made continuous (relative to key 0, no 4096 wrap)."""
    k = keys.astype(float).copy()
    d = ((k[:, :, :3] - k[0:1, :, :3] + 2048) % 4096) - 2048
    k[:, :, :3] = k[0:1, :, :3] + d
    return k

def smooth_loop(keys, frames, harmonics=3):
    """Treat a looping clip as a periodic signal: keep the lowest harmonics and resample it to 'frames' samples.
    Removes the 1/4096 stair-steps and the sharp turnarounds of linear blending, and stays seamless."""
    k = _unwrap(keys); K = k.shape[0]
    spec = np.fft.rfft(k, axis=0)
    spec[harmonics + 1:] = 0
    out = np.fft.irfft(spec * (frames / K), n=frames, axis=0)
    return out

def catmull(keys, sub):
    """Catmull-Rom between keys (looping), sub frames per key."""
    k = _unwrap(keys); K = k.shape[0]; res = []
    for f in range(K * sub):
        i = f // sub; t = (f % sub) / sub
        p0, p1, p2, p3 = k[(i - 1) % K], k[i], k[(i + 1) % K], k[(i + 2) % K]
        res.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
    return np.array(res)

def pose_frames(objs, frames):
    """frames (F, parts, 6) float: rotations in 1/4096 turns, translations in model units."""
    out = []
    for fr in frames:
        R = fr[:, :3] * 2 * np.pi / 4096; T = fr[:, 3:]
        out.append(np.concatenate([o['verts'] @ rot(*R[i]).T + T[i] for i, o in enumerate(objs)]))
    return np.array(out, np.float32)

def build_model(name, src, ti, k, anims, recolours=()):
    top = mrg_entries(open(src, 'rb').read()); se = mrg_entries(top[ti], 1)
    vr = load_vram(se[-3:]); n = count_objs(se)
    ol = [parse_tmd(se[q * 33][12:]) for q in range(n)]
    slot = assign(vr, ol)[k]; bx, by = BLOCKS[slot]
    objs = ol[k]
    offs = np.cumsum([0] + [len(o['verts']) for o in objs])
    # texture tiles: one 64x128 direct-colour tile per CLUT row used
    def rule_for(part, row):
        for parts, rows_, rule in recolours:
            if part in parts and (rows_ is None or row in rows_): return rule
        return None
    keys = sorted({((p['cba'] >> 6) - 368, rule_for(pi, (p['cba'] >> 6) - 368) or '')
                   for pi, o in enumerate(objs) for p in o['prims'] if p.get('tex')})
    tile_of = {key: i for i, key in enumerate(keys)}
    tex = np.zeros((128 * max(1, len(keys)), 64), np.uint16)
    block = vr.m[by:by + 128, bx:bx + 16]
    idx = np.zeros((128, 64), np.int64)
    for i in range(4): idx[:, i::4] = (block >> (4 * i)) & 15
    for (r, rule), ti_ in tile_of.items():
        clut = vr.m[by + 112 + r, bx:bx + 16]
        if rule: clut = recolour(clut, rule)
        tile = clut[idx]
        if rule == 'hair_red_band_white':
            # A hair strand (gold palette entries) crosses Miranda's headband at the front of the forehead.
            # Repaint every non-band texel inside the band's texture area as band white so the band reads solid.
            band = np.isin(idx, (0, 1, 2, 3, 4, 6))
            area = np.zeros_like(band); area[68:76, 32:48] = True
            tile = tile.copy(); tile[area & ~band] = clut[4]
        tex[ti_ * 128:(ti_ + 1) * 128] = tile
    tris = []
    for pi, o in enumerate(objs):
        for pr in o['prims']:
            if pr.get('skip') or 'idx' not in pr: continue
            g = [int(offs[pi] + i) for i in pr['idx']]
            corners = [(0, 1, 2)] + ([(1, 3, 2)] if pr['n'] == 4 else [])
            for c in corners:
                if pr['tex']:
                    row = (pr['cba'] >> 6) - 368
                    voff = tile_of[(row, rule_for(pi, row) or '')] * 128
                    uv = [(pr['uv'][j][0], pr['uv'][j][1] + voff) for j in c]
                    tris.append((g[c[0]], g[c[1]], g[c[2]], 1, uv, (0, 0, 0)))
                else:
                    rgb = pr.get('rgb') or [(128, 128, 128)]
                    cols = []
                    for j in c:
                        r_, g_, b_ = rgb[min(j, len(rgb) - 1)]
                        cols.append((r_ >> 3) | ((g_ >> 3) << 5) | ((b_ >> 3) << 10) | 0x8000)
                    rule = rule_for(pi, 'flat')   # untextured (gouraud) polygons, e.g. the back of Miranda's hair
                    if rule: cols = [int(x) for x in recolour(np.array(cols, np.uint16), rule)]
                    tris.append((g[c[0]], g[c[1]], g[c[2]], 0, [(0, 0)] * 3, tuple(cols)))
    baked = []
    for a in anims:
        role, slot_i, fps = a[:3]
        keys, _ = read_anim(se[k * 33 + slot_i])
        assert keys.shape[1] == len(objs), (name, slot_i)
        if role == 0 and len(a) > 3:
            # Idle: smooth periodic breathing, stretched to a resting breath of a[3] seconds.
            frames = smooth_loop(keys, int(round(a[3] * fps)))
        else:
            frames = catmull(keys, 2)          # talk / walk: curved blending, same timing as before
        baked.append((role, pose_frames(objs, frames), fps))
    idle_keys = read_anim(se[k * 33 + anims[0][1]])[0] if anims and anims[0][0] == 0 else None
    return dict(name=name, nverts=int(offs[-1]), tex=tex, tris=tris, anims=baked, objs=objs, idle_keys=idle_keys,
                breath=anims[0][3] if anims and len(anims[0]) > 3 else None)

def write(models, path):
    with open(path, 'wb') as f:
        f.write(b'LODC' + struct.pack('<II', 1, len(models)))
        for m in models:
            nm = m['name'].encode('ascii'); f.write(struct.pack('<B', len(nm)) + nm)
            f.write(struct.pack('<HHHH', m['nverts'], len(m['tris']), m['tex'].shape[1], m['tex'].shape[0]))
            f.write(m['tex'].astype('<u2').tobytes())
            for (a, b, c, fl, uv, cols) in m['tris']:
                f.write(struct.pack('<HHHH', a, b, c, fl))
                f.write(struct.pack('<6H', *[x for p in uv for x in p]))
                f.write(struct.pack('<3H', *cols))
            f.write(struct.pack('<B', len(m['anims'])))
            for role, frames, fps in m['anims']:
                f.write(struct.pack('<BHf', role, frames.shape[0], fps))
                f.write(frames.astype('<f4').tobytes())

if __name__ == '__main__':
    D4 = sys.argv[2] if len(sys.argv) > 2 else 'DRGN24.BIN'
    D1 = sys.argv[3] if len(sys.argv) > 3 else 'DRGN21.BIN'
    D0 = sys.argv[4] if len(sys.argv) > 4 else os.path.join(os.path.dirname(D4) or '.', 'DRGN0.BIN')   # Arthur (disc 4)
    IDLE, TALK, WALK, ACTION = 0, 1, 2, 3
    # Idle is always anim slot 1: the game's base stand (under 2 degrees of breathing), smoothed into a seamless
    # periodic curve and stretched to the 4th value: seconds per breath (staggered so nobody breathes in sync).
    # Other slots are cutscene gestures; TALK plays once per spoken line. Frames run at 20 fps (two interpolated frames per key, matching the
    # files' own frame count, which is always 2x the key count).
    spec = [
        # name, disc file, submap, object, [(role, anim slot, fps)]
        ('Rose', D4, 758, 1, [(IDLE, 1, 20.0, 4.0), (TALK, 6, 20.0), (WALK, 2, 20.0)]),
        ('Zieg', D4, 758, 2, [(IDLE, 1, 20.0, 4.4), (TALK, 6, 20.0), (WALK, 2, 20.0)]),
        ('Lookout', D4, 593, 2, [(IDLE, 1, 20.0, 3.8), (TALK, 3, 20.0)]),
        # Shirley: Miranda's disc 4 field model (submap 986, object 1), hair -> red, copper armour -> light blue.
        # Recolour entries: (body parts, palette rows or None for all, rule). Parts: 0/1 shoulder plates, 2 chest,
        # 7 head (row 8 = forehead hair + headband, row 10 = face, 'flat' = untextured hair polygons), 8 belt/skirt.
        ('Shirley', D4, 986, 1, [(IDLE, 1, 20.0, 4.2), (TALK, 4, 20.0), (WALK, 2, 20.0)],
         [((7,), (8,), 'hair_red_band_white'), ((7,), ('flat',), 'hair_red'), ((0, 1, 2, 8), None, 'armor_lightblue')]),
        ('Recruit', D4, 593, 4, [(IDLE, 1, 20.0, 3.4), (TALK, 3, 20.0)]),
        # The tree across the ravine in map 43 (disc 1, object bundle 131, object 4): stand, shake when struck, fall.
        ('Tree', D1, 131, 4, [(IDLE, 1, 20.0), (TALK, 2, 20.0), (ACTION, 3, 20.0)]),
    ]
    models = []
    for entry in spec:
        name, src, ti, k, anims = entry[:5]
        m = build_model(name, src, ti, k, anims, entry[5] if len(entry) > 5 else ()); models.append(m)
        print(name, 'verts', m['nverts'], 'tris', len(m['tris']), 'tex rows', m['tex'].shape[0] // 128,
              'anims', [(r, f.shape[0]) for r, f, _ in m['anims']])
    # Rose and Shirley's forearm clasp (a new animation, made from their own parts: tools/clasp_anim.py)
    import clasp_anim
    by = {m['name']: m for m in models}
    clips = clasp_anim.build({k: by[k]['objs'] for k in ('Rose', 'Shirley')},
                             {k: by[k]['idle_keys'] for k in ('Rose', 'Shirley')},
                             {k: by[k]['breath'] for k in ('Rose', 'Shirley')})
    for k, (frames, fps) in clips.items():
        assert frames.shape[1] == by[k]['nverts']
        by[k]['anims'].append((clasp_anim.ROLE, frames, fps))
        print(k, 'clasp', frames.shape[0], 'frames')
    # The opening: Rose seated on the stump while Zieg kneels and bandages her shin, from the disc 1 hut scene's
    # own animations (Shana tending Lavitz, Dart sitting down), retargeted: tools/bandage_anim.py
    import bandage_anim
    clips = bandage_anim.build(D1, by['Zieg']['objs'], by['Zieg']['idle_keys'][0],
                               by['Rose']['objs'], by['Rose']['idle_keys'][0])
    for k, lst in clips.items():
        for role, frames, fps in lst:
            assert frames.shape[1] == by[k]['nverts']
            by[k]['anims'].append((role, frames, fps)); print(k, 'role', role, frames.shape[0], 'frames')
    # The end of the opening: Rose's hand on Zieg's cheek (a new animation, tools/cheek_anim.py)
    import cheek_anim
    clips = cheek_anim.build({k: by[k]['objs'] for k in ('Rose', 'Zieg')},
                             {k: by[k]['idle_keys'] for k in ('Rose', 'Zieg')},
                             {k: by[k]['breath'] for k in ('Rose', 'Zieg')})
    for k, lst in clips.items():
        for role, frames, fps in lst:
            assert frames.shape[1] == by[k]['nverts']
            by[k]['anims'].append((role, frames, fps)); print(k, 'role', role, frames.shape[0], 'frames')
    # Idle variations for everyone who stands about (clips 10-13, tools/idle_anim.py): looking around, glancing
    # down, a sway of the weight, a tilt of the head. Each is one breath long; Shack.cs picks one now and then.
    import idle_anim
    for m in models:
        if m['name'] not in idle_anim.PARTS: continue
        for role, frames, fps in idle_anim.build(m['name'], m['objs'], m['idle_keys'], m['breath']):
            assert frames.shape[1] == m['nverts'] and np.abs(frames[0] - m['anims'][0][1][0]).max() < 1e-3
            m['anims'].append((role, frames, fps))
        print(m['name'], 'idle variations', [r for r in idle_anim.ROLES])
    # Arthur, the old knight at the end of the prairie: Master Tasman's battle model, recoloured and scaled to the
    # field (tools/export_battle.py: arthur_model). There is no field model of Tasman on the discs.
    import export_battle
    a = export_battle.arthur_model(mrg_entries(open(D0, 'rb').read()), field=True); a['objs'] = None
    models.append(a); print('Arthur verts', a['nverts'], 'tris', len(a['tris']), 'tex', a['tex'].shape)
    write(models, sys.argv[1])
