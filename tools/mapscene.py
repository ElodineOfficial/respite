"""Reference renderer for the multi-map engine (mirrors app/Field.cs): Maps.bin + Cast.bin."""
import sys, os, struct, math
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from castrender import load_cast

W, H = 384, 256

class Map:
    pass

def load_maps(path):
    b = open(path, 'rb').read(); assert b[:4] == b'LODM'
    ver, n = struct.unpack('<II', b[4:12]); p = 12; maps = {}
    for _ in range(n):
        m = Map(); m.id, m.cx, m.cy, m.f = struct.unpack('<H3f', b[p:p + 14]); p += 14
        vecs = struct.unpack('<12f', b[p:p + 48]); p += 48
        m.eye, m.right, m.down, m.fwd = [np.array(vecs[i:i + 3]) for i in (0, 3, 6, 9)]
        m.w, m.h = (struct.unpack('<HH', b[p:p + 4]) if ver == 2 else (W, H)); p += 4 if ver == 2 else 0
        m.bg = np.frombuffer(b[p:p + m.w * m.h * 2], '<u2').reshape(m.h, m.w); p += m.w * m.h * 2
        m.depth = np.frombuffer(b[p:p + m.w * m.h * 2], '<u2').reshape(m.h, m.w).astype(np.float32) / 2; p += m.w * m.h * 2
        nv = struct.unpack('<H', b[p:p + 2])[0]; p += 2
        m.V = np.frombuffer(b[p:p + nv * 12], '<f4').reshape(nv, 3).astype(float); p += nv * 12
        npoly = struct.unpack('<H', b[p:p + 2])[0]; p += 2; m.P = []
        for _ in range(npoly):
            c = b[p]; m.P.append(list(struct.unpack('<%dH' % c, b[p + 1:p + 1 + 2 * c]))); p += 1 + 2 * c
        maps[m.id] = m
    return maps

def project(m, P):
    q = np.atleast_2d(P) - m.eye
    vx, vy, vz = q @ m.right, q @ m.down, q @ m.fwd
    return vx * m.f / vz + m.cx, vy * m.f / vz + m.cy, vz

def poly_at(m, x, z):
    """Index of the floor polygon containing (x, z) and the floor height there, or (-1, None)."""
    for k, poly in enumerate(m.P):
        v = m.V[poly]
        for i in range(1, len(poly) - 1):
            a, b, c = v[0], v[i], v[i + 1]
            det = (b[2] - c[2]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[2] - c[2])
            if abs(det) < 1e-9: continue
            l0 = ((b[2] - c[2]) * (x - c[0]) + (c[0] - b[0]) * (z - c[2])) / det
            l1 = ((c[2] - a[2]) * (x - c[0]) + (a[0] - c[0]) * (z - c[2])) / det
            l2 = 1 - l0 - l1
            if min(l0, l1, l2) >= -1e-4: return k, l0 * a[1] + l1 * b[1] + l2 * c[1]
    return -1, None

def begin(m):
    c = m.bg.astype(np.int64)
    img = (0xff000000 | (((c & 31) * 255 // 31) << 16) | ((((c >> 5) & 31) * 255 // 31) << 8) | (((c >> 10) & 31) * 255 // 31)).astype(np.uint32)
    return img, m.depth.copy()

def draw(m, img, zbuf, model, x, z, yaw, role, t, hold=False, shade=1.0, y=None):
    fr, fps = model.anims.get(role, model.anims[0])
    ph = t * fps
    if hold: ph = min(ph, len(fr) - 1.001)
    f0 = int(ph) % len(fr); f1 = (f0 + 1) % len(fr) if not hold else min(f0 + 1, len(fr) - 1); w = ph - int(ph)
    V = fr[f0] + (fr[f1] - fr[f0]) * w
    sn, cs = math.sin(yaw), math.cos(yaw)
    if y is None: y = poly_at(m, x, z)[1] or 0.0
    world = np.stack([V[:, 0] * cs + V[:, 2] * sn + x, V[:, 1] + y, V[:, 2] * cs - V[:, 0] * sn + z], 1)
    sx, sy, dep = project(m, world)
    for (a, b, cc, fl, uv, cols) in model.tris:
        x0, y0, x1, y1, x2, y2 = sx[a], sy[a], sx[b], sy[b], sx[cc], sy[cc]
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if -0.005 < area < 0.005 or min(dep[a], dep[b], dep[cc]) <= 1: continue
        IH, IW = img.shape
        minx = int(np.clip(min(x0, x1, x2), 0, IW - 1)); maxx = int(np.clip(max(x0, x1, x2), 0, IW - 1))
        miny = int(np.clip(min(y0, y1, y2), 0, IH - 1)); maxy = int(np.clip(max(y0, y1, y2), 0, IH - 1))
        gx, gy = np.meshgrid(np.arange(minx, maxx + 1) + .5, np.arange(miny, maxy + 1) + .5)
        w1 = ((gx - x0) * (y2 - y0) - (x2 - x0) * (gy - y0)) / area
        w2 = ((x1 - x0) * (gy - y0) - (gx - x0) * (y1 - y0)) / area
        w0 = 1 - w1 - w2
        ok = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
        if not ok.any(): continue
        zz = w0 * dep[a] + w1 * dep[b] + w2 * dep[cc]
        sub = zbuf[miny:maxy + 1, minx:maxx + 1]; ok &= zz < sub
        if not ok.any(): continue
        if fl & 1:
            u = (w0 * uv[0] + w1 * uv[2] + w2 * uv[4]).astype(np.int64).clip(0, model.tw - 1)
            v = (w0 * uv[1] + w1 * uv[3] + w2 * uv[5]).astype(np.int64).clip(0, model.th - 1)
            tv = model.tex[v * model.tw + u]; ok &= tv != 0
            r = (tv & 31) * 255 // 31; g = ((tv >> 5) & 31) * 255 // 31; bl = ((tv >> 10) & 31) * 255 // 31
        else:
            cv = [((k & 31) * 255 // 31, ((k >> 5) & 31) * 255 // 31, ((k >> 10) & 31) * 255 // 31) for k in cols]
            r = (w0 * cv[0][0] + w1 * cv[1][0] + w2 * cv[2][0]).astype(np.int64)
            g = (w0 * cv[0][1] + w1 * cv[1][1] + w2 * cv[2][1]).astype(np.int64)
            bl = (w0 * cv[0][2] + w1 * cv[1][2] + w2 * cv[2][2]).astype(np.int64)
        r = (r * shade).astype(np.int64); g = (g * shade).astype(np.int64); bl = (bl * shade).astype(np.int64)
        rgb = (0xff000000 | (r << 16) | (g << 8) | bl).astype(np.uint32)
        img[miny:maxy + 1, minx:maxx + 1][ok] = rgb[ok]; sub[ok] = zz[ok]

def to_image(img):
    from PIL import Image
    a = np.zeros(img.shape + (3,), np.uint8)
    a[..., 0] = (img >> 16) & 255; a[..., 1] = (img >> 8) & 255; a[..., 2] = img & 255
    return Image.fromarray(a)
