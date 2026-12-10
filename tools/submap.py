"""Rebuild a Legend of Dragoon field (submap) from the disc: background, foreground cut-outs with depth,
camera, walkmesh. Environment bundle = DRGN2x entry 3*t+1."""
import sys, struct, math, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from lod import mrg_entries, tim, kind
from tmd import parse_tmd

W, H = 384, 256

def vram_from(env):
    vr = np.zeros((512, 1024), np.uint16)
    for x in env[3:]:
        if kind(x) != 'TIM': continue
        t = tim(x); b = x
        flags = struct.unpack('<I', b[4:8])[0]; p = 8
        if flags & 8:
            ln, cx, cy, cw, ch = struct.unpack('<IHHHH', b[p:p + 12])
            vr[cy:cy + ch, cx:cx + cw] = np.frombuffer(b[p + 12:p + 12 + cw * ch * 2], '<u2').reshape(ch, cw); p += ln
        ln, ix, iy, iw, ih = struct.unpack('<IHHHH', b[p:p + 12])
        vr[iy:iy + ih, ix:ix + iw] = np.frombuffer(b[p + 12:p + 12 + iw * ih * 2], '<u2').reshape(ih, iw)
    return vr

def sample8(vr, tpage, clut_y, u, v):
    tx = (tpage & 15) * 64; ty = ((tpage >> 4) & 1) * 256
    word = vr[ty + v, tx + u // 2]; idx = (word >> ((u & 1) * 8)) & 255
    return vr[clut_y, 768 + idx]

class Camera:
    def __init__(s, eye, ref, f, cx=192.0, cy=128.0):
        s.eye = np.array(eye, float); s.ref = np.array(ref, float); s.f = float(f); s.cx = cx; s.cy = cy
        d = s.ref - s.eye; d /= np.linalg.norm(d)
        s.fwd = d
        s.right = np.cross([0, 1, 0], d); s.right /= np.linalg.norm(s.right)   # y-down world
        s.down = np.cross(d, s.right)
    def view(s, p):
        q = np.asarray(p, float) - s.eye
        return q @ s.right, q @ s.down, q @ s.fwd
    def project(s, p):
        x, y, z = s.view(p)
        return x * s.f / z + s.cx, y * s.f / z + s.cy, z

def parse_env(env0):
    w = struct.unpack_from('<8h', env0, 0)
    eye, ref = w[0:3], w[4:7]
    f = struct.unpack_from('<I', env0, 16)[0]
    tiles, sprites = [], []; p = 24
    while p < 24 + 36 * env0[20]:
        r = struct.unpack_from('<18h', env0, p)
        rec = dict(world=(r[0], r[1], r[2]), flag=r[3], u=r[4], v=r[5], w=r[6], h=r[7], x=r[8], y=r[9],
                   a=(r[10], r[11], r[12], r[13]), d32=(r[14] & 0xffff) | (r[15] << 16), tpage=r[16] & 0xffff, clut=r[17] & 0xffff)
        (tiles if len(tiles) < env0[21] else sprites).append(rec)
        p += 36
    return dict(eye=eye, ref=ref, f=f, tiles=tiles, sprites=sprites, raw=w)

def background(env):
    """384x256 15-bit background, plus a list of foreground cut-outs as (mask, colours, rect, depth-anchor)."""
    e = parse_env(env[0]); vr = vram_from(env)
    width = max(t['x'] + t['w'] for t in e['tiles'])
    height = max(t['y'] + t['h'] for t in e['tiles'])
    img = np.zeros((height, width), np.uint16)
    for t in e['tiles']:
        yy, xx = np.indices((t['h'], t['w']))
        img[t['y']:t['y']+t['h'], t['x']:t['x']+t['w']] = sample8(
            vr, t['tpage'], t['clut'], (xx+t['u']) & 255, (yy+t['v']) & 255)
    return e, vr, img

def to_rgb(img15):
    c = img15.astype(np.int64)
    return np.stack([(c & 31) * 255 // 31, ((c >> 5) & 31) * 255 // 31, ((c >> 10) & 31) * 255 // 31], -1).astype(np.uint8)

def full_picture(env, cam=None):
    """Background tiles with every foreground cut-out drawn over it (what the player sees with no actors),
    and a depth buffer: cut-out pixels get their anchor's camera depth, open background 32000."""
    e, vr, img = background(env)
    height, width = img.shape
    depth = np.full(img.shape, 32000.0, np.float32)
    for sp in e['sprites']:
        yy, xx = np.indices((sp['h'], sp['w']))
        colour = sample8(vr, sp['tpage'], sp['clut'], (xx+sp['u']) & 255, (yy+sp['v']) & 255)
        xx += sp['x']; yy += sp['y']
        mask = (colour != 0) & (xx >= 0) & (xx < width) & (yy >= 0) & (yy < height)
        xx, yy, colour = xx[mask], yy[mask], colour[mask]
        if cam is None:
            img[yy, xx] = colour
            continue
        normal = np.array(sp['a'][:3], float)
        rays = (cam.fwd + (xx[:,None]+0.5-cam.cx)*cam.right/cam.f
                + (yy[:,None]+0.5-cam.cy)*cam.down/cam.f)
        denominator = rays @ normal
        anchor = np.full(len(xx), cam.project(sp['world'])[2])
        z = np.divide(-sp['d32'] - normal @ cam.eye, denominator,
                      out=anchor, where=np.abs(denominator)>1e-7)
        visible = (z > 0) & (z <= depth[yy,xx])
        img[yy[visible],xx[visible]] = colour[visible]
        depth[yy[visible],xx[visible]] = z[visible]
    return e, img, depth


def walkmesh(env):
    """Floor polygons from the environment TMD: list of vertex-index lists, and the vertex array (x, y, z)."""
    o = parse_tmd(env[2])[0]
    polys = [p['idx'] if p['n'] == 3 else [p['idx'][0], p['idx'][1], p['idx'][3], p['idx'][2]] for p in o['prims'] if 'idx' in p]
    return o['verts'].astype(float), polys

def ground_score(env, cy, q=50):
    """How well cut-out bottoms sit on the floor (y = 0) for a candidate vertical screen centre."""
    e = parse_env(env[0]); vr = vram_from(env); cam = Camera(e['eye'], e['ref'], e['f'], 192, cy)
    V, _ = walkmesh(env); floor = np.median(V[:, 1])
    errs = []
    for sp in e['sprites']:
        n = np.array(sp['a'][:3], float) / 4096.0; k = -sp['d32'] / 4096.0
        for x in range(sp['w']):
            bottom = None
            for y in range(sp['h'] - 1, -1, -1):
                if sample8(vr, sp['tpage'], sp['clut'], (sp['u'] + x) & 255, (sp['v'] + y) & 255) != 0: bottom = y; break
            if bottom is None or sp['y'] + bottom >= 254: continue      # cut by the screen edge: not a ground contact
            xx, yy = sp['x'] + x, sp['y'] + bottom
            d = cam.right * (xx + 0.5 - cam.cx) / cam.f + cam.down * (yy + 0.5 - cam.cy) / cam.f + cam.fwd
            nd = n @ d
            if abs(nd) < 1e-6: continue
            P = cam.eye + (k - n @ cam.eye) / nd * d
            errs.append(abs(P[1] - floor))
    return float(np.percentile(errs, q)) if errs else 1e9, len(errs)
