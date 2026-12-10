"""Render LoD submap objects (TMD + anim + VRAM textures) to images; build contact sheets."""
import sys, struct, hashlib, numpy as np
sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
from lod import *
from tmd import *

def load_vram(texents):
    vr = VRAM()
    for t in texents:
        if len(t) < 20: continue
        flags, _, ln, x, y, w, h = struct.unpack('<IIIHHHH', t[:20])
        vr.put(x, y, w, h, t[20:20 + w * h * 2])
    return vr

def parse_prims_fixed(objs_raw):
    return objs_raw

def pose(objs, anim_keys, key):
    """Return list of transformed vertex arrays per part (model space, y down)."""
    out = []
    for pi, o in enumerate(objs):
        if anim_keys is not None and pi < anim_keys.shape[1]:
            rx, ry, rz, tx, ty, tz = anim_keys[key % anim_keys.shape[0], pi]
            R = rotmat(rx, ry, rz); T = np.array([tx, ty, tz], float)
        else:
            R = np.eye(3); T = np.zeros(3)
        out.append(o['verts'] @ R.T + T)
    return out

def rasterize(img, zb, P, Zd, tri_list):
    """P: (n,2) screen coords, Zd depth; tri_list: (ia,ib,ic, colourfn) ; colourfn(w0,w1,w2)->(rgba mask)"""
    H, W = zb.shape
    for (a, b, c, shade) in tri_list:
        x0, y0 = P[a]; x1, y1 = P[b]; x2, y2 = P[c]
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if abs(area) < 1e-6: continue
        minx = max(0, int(min(x0, x1, x2))); maxx = min(W - 1, int(max(x0, x1, x2)) + 1)
        miny = max(0, int(min(y0, y1, y2))); maxy = min(H - 1, int(max(y0, y1, y2)) + 1)
        if minx > maxx or miny > maxy: continue
        gx, gy = np.meshgrid(np.arange(minx, maxx + 1) + .5, np.arange(miny, maxy + 1) + .5)
        w1 = ((gx - x0) * (y2 - y0) - (x2 - x0) * (gy - y0)) / area
        w2 = ((x1 - x0) * (gy - y0) - (gx - x0) * (y1 - y0)) / area
        w0 = 1 - w1 - w2
        ins = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not ins.any(): continue
        zz = w0 * Zd[a] + w1 * Zd[b] + w2 * Zd[c]
        sub = zb[miny:maxy + 1, minx:maxx + 1]
        ok = ins & (zz < sub)
        if not ok.any(): continue
        col, alpha = shade(w0, w1, w2)
        ok &= alpha
        img[miny:maxy + 1, minx:maxx + 1][ok] = col[ok]; sub[ok] = zz[ok]

def triangles(objs, posed, vram):
    """Yield (global_a, global_b, global_c, shadefn) with global vertex indices into concatenated array."""
    offs = np.cumsum([0] + [len(p) for p in posed])
    tris = []
    for pi, o in enumerate(objs):
        for pr in o['prims']:
            if pr.get('skip') or 'idx' not in pr: continue
            idx = [offs[pi] + i for i in pr['idx']]
            corners = [(0, 1, 2)] + ([(1, 3, 2)] if pr['n'] == 4 else [])
            for (i, j, k) in corners:
                if pr['tex']:
                    uv = pr['uv']; tsb = pr['tsb']; cba = pr['cba']
                    def shade(w0, w1, w2, uv=uv, i=i, j=j, k=k, tsb=tsb, cba=cba):
                        u = (w0 * uv[i][0] + w1 * uv[j][0] + w2 * uv[k][0]).astype(int).clip(0, 255)
                        v = (w0 * uv[i][1] + w1 * uv[j][1] + w2 * uv[k][1]).astype(int).clip(0, 255)
                        c = vram_sample_vec(vram, tsb, cba, u, v)
                        return c, c != 0
                else:
                    rgb = pr.get('rgb') or [(128, 128, 128)]
                    cols = [rgb[min(t, len(rgb) - 1)] for t in (i, j, k)]
                    def shade(w0, w1, w2, cols=cols):
                        r = w0 * cols[0][0] + w1 * cols[1][0] + w2 * cols[2][0]
                        g = w0 * cols[0][1] + w1 * cols[1][1] + w2 * cols[2][1]
                        b = w0 * cols[0][2] + w1 * cols[1][2] + w2 * cols[2][2]
                        c = ((r.astype(int) >> 3) | ((g.astype(int) >> 3) << 5) | ((b.astype(int) >> 3) << 10) | 0x8000)
                        return c, np.ones_like(c, bool)
                tris.append((idx[i], idx[j], idx[k], shade))
    return tris

def vram_sample_vec(vr, tsb, cba, u, v):
    tpx = (tsb & 15) * 64; tpy = ((tsb >> 4) & 1) * 256; mode = (tsb >> 7) & 3
    cx = (cba & 63) * 16; cy = (cba >> 6) & 511
    if mode == 0:
        word = vr.m[(tpy + v) % 512, (tpx + u // 4) % 1024]; idx = (word >> ((u & 3) * 4).astype(np.uint16)) & 15
        return vr.m[cy, cx + idx]
    if mode == 1:
        word = vr.m[(tpy + v) % 512, (tpx + u // 2) % 1024]; idx = (word >> ((u & 1) * 8).astype(np.uint16)) & 255
        return vr.m[cy, (cx + idx) % 1024]
    return vr.m[(tpy + v) % 512, (tpx + u) % 1024]

def render_object(objs, anim, vram, size=(96, 128), yaw=0.0, key=0):
    posed = pose(objs, anim, key)
    V = np.concatenate(posed).astype(float)
    cy, sy = np.cos(yaw), np.sin(yaw)
    X = V[:, 0] * cy + V[:, 2] * sy; Z = -V[:, 0] * sy + V[:, 2] * cy; Y = V[:, 1]
    W, H = size
    span = max(Y.max() - Y.min(), (X.max() - X.min()) * H / W, 1)
    sc = (H - 8) / span
    P = np.stack([(X - (X.max() + X.min()) / 2) * sc + W / 2, (Y - Y.min()) * sc + 4], 1)
    img = np.zeros((H, W), np.uint16); zb = np.full((H, W), 1e9)
    rasterize(img, zb, P, Z, triangles(objs, posed, vram))
    return img

def to_rgb(img16):
    c = img16.astype(np.int64)
    r = (c & 31) * 255 // 31; g = ((c >> 5) & 31) * 255 // 31; b = ((c >> 10) & 31) * 255 // 31
    out = np.stack([r, g, b], -1).astype(np.uint8)
    out[c == 0] = (40, 40, 48)
    return out
