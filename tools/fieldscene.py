"""Python port of FieldScene.dll (static data + renderer) for previewing frames without Windows.
Mirrors the x86 code: vertex lerp *1/32, yaw, per-field camera pitch, perspective, z-buffered textured tris.
"""
import numpy as np

RDATA_VA, RDATA_OFF = 0x180003000, 0x1600
W, H = 384, 256

ROSE_ANIMS = {2: (0x180bdcdc0, 12), 1: (0x180be2160, 10), 0: (0x180be6700, 20)}
ROSE = dict(nverts=0x129, tris=0x180d50360, uvs=0x180d4f240, tex=0x180bef240, ntris=0x1e5)
COMPANIONS = {
    0: dict(anim=0x180a0c360, frames=13, nverts=0x27a, tris=0x180bdab60, uvs=0x180bd84a0, tex=0x180a184a0, ntris=0x44c),
    1: dict(anim=0x1807bef20, frames=12, nverts=0x21f, tris=0x180a0a760, uvs=0x180a087e0, tex=0x1807c87e0, ntris=0x380),
    2: dict(anim=0x18012cfe0, frames=20, talk=(0x180123440, 21), nverts=0x13c, tris=0x180297440, uvs=0x180296400, tex=0x180136400, ntris=0x1cd),
    3: dict(anim=0x1803a3be0, frames=12, nverts=0x1ff, tris=0x18056e980, uvs=0x18056cba0, tex=0x1803acba0, ntris=0x350),
    4: dict(anim=0x180570400, frames=13, nverts=0x234, tris=0x1807bd160, uvs=0x1807bafe0, tex=0x18057afe0, ntris=0x3b6),
    5: dict(anim=0x1802982c0, frames=12, nverts=0x1d3, tris=0x1803a22a0, uvs=0x1803a0620, tex=0x1802a0620, ntris=0x328),
}
BG = {0: (0x180093440, 0x1800c3440), 1: (0x180003300, 0x180033300)}
# field: x offset, y offset (field 1 also adds floor height), z offset, pitch cos/sin, focal, centre
CAM = {0: dict(dx=-42., dy=221., dz=315., ca=0.89275229, sa=0.45054787, f=469., cx=192., cy=128.),
       1: dict(dx=-5., dy=933., dz=1942., ca=0.90893316, sa=0.41694182, f=1504., cx=192., cy=96.)}

class Scene:
    def __init__(s, path): s.d = open(path, 'rb').read(); s._tc = {}
    def at(s, va, n): o = va - RDATA_VA + RDATA_OFF; return s.d[o:o + n]
    def s16(s, va, n): return np.frombuffer(s.at(va, 2 * n), '<i2').astype(np.int32)

    def height(s, x, z):  # field 1 walkmesh (fn 0x180001000): 34 quads, fans, barycentric in x/z
        idx = s.s16(0x180003020, 34 * 4); V = s.s16(0x180003140, 3 * 400).reshape(-1, 3)
        for q in range(34):
            a, b, c, d = idx[q * 4:q * 4 + 4]
            for t in ((a, b, c), (a, c, d)):
                (x0, y0, z0), (x1, y1, z1), (x2, y2, z2) = V[list(t)]
                det = (z2 - z0) * (x1 - x0) - (x2 - x0) * (z1 - z0)
                if det == 0: continue
                l1 = ((x2 - x0) * (z - z0) * -1 + (z2 - z0) * (x - x0)) / det
                l2 = ((x1 - x0) * (z - z0) - (z1 - z0) * (x - x0)) / det
                if l1 >= -1e-4 and l2 >= -1e-4 and 1 - l1 - l2 >= -1e-4:
                    return (1 - l1 - l2) * y0 + l1 * y1 + l2 * y2
        return 10000.0

    def background(s, field):
        dva, cva = BG[field]
        depth = np.frombuffer(s.at(dva, 2 * W * H), '<u2').astype(np.float32).reshape(H, W).copy()
        col = np.frombuffer(s.at(cva, 4 * W * H), '<u4').reshape(H, W).copy()
        return col, depth

    def tex(s, base):
        if base not in s._tc: s._tc[base] = np.frombuffer(s.at(base, 2 * 256 * 256 * 4), '<u2').astype(np.int64)
        return s._tc[base]

    def draw(s, img, zbuf, field, m, x, z, sn, cs, phase, anim, frames):
        floor = s.height(x, z) if field == 1 else 0.0
        nv = m['nverts']; f0 = int(phase) % frames; f1 = (int(phase) + 1) % frames; t = phase - int(phase)
        A = s.s16(anim + f0 * nv * 6, nv * 3).reshape(nv, 3).astype(np.float64)
        B = s.s16(anim + f1 * nv * 6, nv * 3).reshape(nv, 3).astype(np.float64)
        Vt = (A + (B - A) * t) * 0.03125
        X, Y, Z = Vt[:, 0], Vt[:, 1], Vt[:, 2]
        c = CAM[field]
        wx = X * cs + Z * sn + x + c['dx']
        wy = Y + c['dy'] + (floor if field == 1 else 0)
        wz = Z * cs - X * sn + z + c['dz']
        cy_ = wy * c['ca'] - wz * c['sa']
        dep = wz * c['ca'] + wy * c['sa']
        sx = wx * c['f'] / dep + c['cx']; sy = cy_ * c['f'] / dep + c['cy']
        tris = s.s16(m['tris'], m['ntris'] * 4).reshape(-1, 4)
        uvs = np.frombuffer(s.at(m['uvs'], m['ntris'] * 9), np.uint8).reshape(-1, 9).astype(np.float64)
        tex = s.tex(m['tex'])
        for (i0, i1, i2, page), uv in zip(tris, uvs):
            x0, y0, x1, y1, x2, y2 = sx[i0], sy[i0], sx[i1], sy[i1], sx[i2], sy[i2]
            area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
            if -0.005 < area < 0.005: continue
            minx = int(np.clip(min(x0, x1, x2), 0, 383)); maxx = int(np.clip(max(x0, x1, x2), 0, 383))
            miny = int(np.clip(min(y0, y1, y2), 0, 255)); maxy = int(np.clip(max(y0, y1, y2), 0, 255))
            gx, gy = np.meshgrid(np.arange(minx, maxx + 1) + .5, np.arange(miny, maxy + 1) + .5)
            w1 = ((gx - x0) * (y2 - y0) - (x2 - x0) * (gy - y0)) / area
            w2 = ((x1 - x0) * (gy - y0) - (gx - x0) * (y1 - y0)) / area
            w0 = 1 - w1 - w2
            inside = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
            if not inside.any(): continue
            zz = w0 * dep[i0] + w1 * dep[i1] + w2 * dep[i2]
            sub = zbuf[miny:maxy + 1, minx:maxx + 1]
            ok = inside & (zz < sub)
            if not ok.any(): continue
            u = (w0 * uv[0] + w1 * uv[3] + w2 * uv[6]).astype(np.int64)
            v = (w0 * uv[1] + w1 * uv[4] + w2 * uv[7]).astype(np.int64)
            pg = np.full_like(u, page) if page >= 0 else (w0 * uv[2] + w1 * uv[5] + w2 * uv[8]).astype(np.int64)
            tv = tex[np.clip((pg * 256 + v) * 256 + u, 0, len(tex) - 1)]
            ok &= tv != 0
            r = (tv & 31) * 255 // 31; g = ((tv >> 5) & 31) * 255 // 31; b = ((tv >> 10) & 31) * 255 // 31
            rgb = (0xff000000 | (r << 16) | (g << 8) | b).astype(np.uint32)
            img[miny:maxy + 1, minx:maxx + 1][ok] = rgb[ok]; sub[ok] = zz[ok]

def to_png(img, path, scale=2):
    from PIL import Image
    a = np.zeros(img.shape + (3,), np.uint8)
    a[..., 0] = (img >> 16) & 255; a[..., 1] = (img >> 8) & 255; a[..., 2] = img & 255
    im = Image.fromarray(a); im = im.resize((img.shape[1] * scale, img.shape[0] * scale), Image.NEAREST); im.save(path)
