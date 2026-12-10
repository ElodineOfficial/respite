"""Reference implementation of the new C# renderer (Field.cs): DLL backgrounds + Cast.bin characters."""
import sys, struct, math
sys.path.insert(0, __import__('os').path.dirname(__import__('os').path.abspath(__file__)))
import numpy as np
try:
    from fieldscene import Scene, CAM, to_png   # only for the old FieldScene.dll previews
except ImportError:
    Scene = CAM = to_png = None

class Model:
    pass

def load_cast(path):
    b = open(path, 'rb').read(); assert b[:4] == b'LODC'
    ver, n = struct.unpack('<II', b[4:12]); p = 12; models = {}
    for _ in range(n):
        m = Model(); ln = b[p]; m.name = b[p + 1:p + 1 + ln].decode(); p += 1 + ln
        m.nv, m.nt, m.tw, m.th = struct.unpack('<HHHH', b[p:p + 8]); p += 8
        m.tex = np.frombuffer(b[p:p + m.tw * m.th * 2], '<u2').astype(np.int64); p += m.tw * m.th * 2
        m.tris = []
        for _ in range(m.nt):
            a, bb, c, fl = struct.unpack('<HHHH', b[p:p + 8]); uv = struct.unpack('<6H', b[p + 8:p + 20]); cols = struct.unpack('<3H', b[p + 20:p + 26]); p += 26
            m.tris.append((a, bb, c, fl, uv, cols))
        na = b[p]; p += 1; m.anims = {}
        for _ in range(na):
            role, fc, fps = struct.unpack('<BHf', b[p:p + 7]); p += 7
            fr = np.frombuffer(b[p:p + fc * m.nv * 12], '<f4').reshape(fc, m.nv, 3); p += fc * m.nv * 12
            m.anims[role] = (fr, fps)
        models[m.name] = m
    return models

def draw(scene, img, zbuf, field, m, x, z, yaw, role, t):
    fr, fps = m.anims.get(role, m.anims[0])
    ph = t * fps; f0 = int(ph) % len(fr); f1 = (f0 + 1) % len(fr); w = ph - int(ph)
    V = fr[f0] + (fr[f1] - fr[f0]) * w
    sn, cs = math.sin(yaw), math.cos(yaw)
    floor = scene.height(x, z) if field == 1 else 0.0
    c = CAM[field]
    X, Y, Z = V[:, 0], V[:, 1], V[:, 2]
    wx = X * cs + Z * sn + x + c['dx']; wy = Y + c['dy'] + floor; wz = Z * cs - X * sn + z + c['dz']
    cy_ = wy * c['ca'] - wz * c['sa']; dep = wz * c['ca'] + wy * c['sa']
    sx = wx * c['f'] / dep + c['cx']; sy = cy_ * c['f'] / dep + c['cy']
    for (a, b, cc, fl, uv, cols) in m.tris:
        x0, y0, x1, y1, x2, y2 = sx[a], sy[a], sx[b], sy[b], sx[cc], sy[cc]
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if -0.005 < area < 0.005: continue
        minx = int(np.clip(min(x0, x1, x2), 0, 383)); maxx = int(np.clip(max(x0, x1, x2), 0, 383))
        miny = int(np.clip(min(y0, y1, y2), 0, 255)); maxy = int(np.clip(max(y0, y1, y2), 0, 255))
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
            u = (w0 * uv[0] + w1 * uv[2] + w2 * uv[4]).astype(np.int64).clip(0, m.tw - 1)
            v = (w0 * uv[1] + w1 * uv[3] + w2 * uv[5]).astype(np.int64).clip(0, m.th - 1)
            tv = m.tex[v * m.tw + u]; ok &= tv != 0
            r = (tv & 31) * 255 // 31; g = ((tv >> 5) & 31) * 255 // 31; bl = ((tv >> 10) & 31) * 255 // 31
        else:
            cv = [((k & 31) * 255 // 31, ((k >> 5) & 31) * 255 // 31, ((k >> 10) & 31) * 255 // 31) for k in cols]
            r = (w0 * cv[0][0] + w1 * cv[1][0] + w2 * cv[2][0]).astype(np.int64)
            g = (w0 * cv[0][1] + w1 * cv[1][1] + w2 * cv[2][1]).astype(np.int64)
            bl = (w0 * cv[0][2] + w1 * cv[1][2] + w2 * cv[2][2]).astype(np.int64)
        rgb = (0xff000000 | (r << 16) | (g << 8) | bl).astype(np.uint32)
        img[miny:maxy + 1, minx:maxx + 1][ok] = rgb[ok]; sub[ok] = zz[ok]
    return sx, sy
