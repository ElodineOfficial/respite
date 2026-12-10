"""Bake Legend of Dragoon field maps from the player's disc into Maps.bin.

Each map (DRGN2x triplet t; environment bundle = entry 3t+1):
  background = all authored background tiles plus visible foreground cut-outs,
  depth      = per pixel, where the camera ray meets the cut-out's plane (n.P = -d32/4096); open background = 32000,
  camera     = eye / look-at from the environment header, focal length, screen centre (cx, cy),
  floor      = the environment TMD (polygons with heights).
Verified against FieldScene.dll for maps 41/42: colours 100% identical, depth within 1 unit, same floor mesh.

Maps.bin (little endian):
  'LODM' u32 version=2, u32 count
  per map: u16 id, f32 cx, cy, f, f32 eye[3], right[3], down[3], fwd[3],
           u16 width, height, u16 bg[width*height] (PS1 15-bit), u16 depth2[width*height] (depth * 2, 64000 = open),
           u16 nverts, f32 verts[n*3], u16 npolys, per poly: u8 count, u16 idx[count]
"""
import sys, os, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from lod import mrg_entries
from submap import parse_env, Camera, full_picture, walkmesh, W, H
from maps import MAPS

def bake(drgn, ids):
    top = mrg_entries(open(drgn, 'rb').read())
    out = []
    for t in ids:
        env = mrg_entries(top[3 * t + 1], 1)
        e = parse_env(env[0]); cam = Camera(e['eye'], e['ref'], e['f'], max(tile['x']+tile['w'] for tile in e['tiles'])/2.0, float(MAPS[t]))
        _, img, depth = full_picture(env, cam)
        V, P = walkmesh(env)
        out.append(dict(id=t, cam=cam, img=img, depth=depth, V=V, P=P))
        print('map', t, 'floor polys', len(P), 'cut-out pixels', int((depth < 32000).sum()))
    return out

def write(path, maps):
    with open(path, 'wb') as f:
        f.write(b'LODM' + struct.pack('<II', 2, len(maps)))
        for m in maps:
            c = m['cam']
            f.write(struct.pack('<H3f', m['id'], c.cx, c.cy, c.f))
            for v in (c.eye, c.right, c.down, c.fwd): f.write(struct.pack('<3f', *[float(x) for x in v]))
            f.write(struct.pack('<HH', m['img'].shape[1], m['img'].shape[0]))
            f.write(m['img'].astype('<u2').tobytes())
            f.write(np.clip(np.round(m['depth'] * 2), 0, 64000).astype('<u2').tobytes())
            f.write(struct.pack('<H', len(m['V']))); f.write(m['V'].astype('<f4').tobytes())
            f.write(struct.pack('<H', len(m['P'])))
            for p in m['P']: f.write(struct.pack('<B%dH' % len(p), len(p), *p))

if __name__ == '__main__':
    # usage: export_maps.py OUT.bin DRGN21.BIN
    write(sys.argv[1], bake(sys.argv[2] if len(sys.argv) > 2 else 'DRGN21.BIN', sorted(MAPS)))
