"""MapsHD.bin: the field maps at twice the width and height, for Enhanced mode.

    python tools/export_maps_hd.py app/Maps.bin app/MapsHD.bin

Each map in Maps.bin is a painted background plus foreground cut-outs, with a depth for every pixel (the background
at 32000; each cut-out on its own plane). A plain smooth upscale blends each cut-out's edge with the painting behind
it, which shows as a halo whenever a character walks behind the cut-out. So the upscale works layer by layer, and
keeps cut-out edges anti-aliased *over whatever is behind them at run time*:

1. Layers. Neighbouring pixels belong to one layer when their depths agree (within 3 units or 3%); the background
   is one layer. (Connected components over the 4-neighbour grid.)
2. Coverage. For each new pixel, each layer's coverage is its Catmull-Rom-interpolated share of the 4 x 4 source
   pixels around it. The two strongest layers there are kept; the nearer one is the front.
3. Colour. Catmull-Rom (a sharp cubic) over each kept layer's own source pixels, renormalised; where too little of a
   layer is in reach, its nearest pixel. Nothing bleeds across layers.
4. Depth. Bilinear over each layer's own nearest pixels, so characters still pass in front of and behind each
   cut-out exactly where they did.
5. Detail. A light unsharp mask (0.6, radius 1) brings back the fine contrast an upscale softens, except within two
   pixels of a layer boundary, so cut-outs never pick up a halo.

Most new pixels belong wholly to one layer. Along cut-out edges the front layer covers only part of the pixel; those
are listed separately with the front's colour, its coverage and the depth of the layer behind, so Field.cs can blend
the edge over a character standing between the two layers instead of over the painting.

Output ('LOMH', version 1): count, then per map: id u16, width u16, height u16 (both doubled); RGB u8 x 3 per pixel
(the two layers already blended); depth u16 per pixel (the front layer's, in Maps.bin's half-unit encoding); then
the edge list: count u32, and per edge pixel: index u32, coverage u8 (front, 1..254), front RGB u8 x 3, back depth u16.
"""
import sys, os, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from scipy.sparse import coo_matrix
from scipy.sparse.csgraph import connected_components
import mapscene as ms
from scipy.ndimage import gaussian_filter, maximum_filter, minimum_filter

BG = 32000.0
SHARPEN, SHARPEN_RADIUS = 0.6, 1.0   # unsharp mask on the new pixels, kept away from layer boundaries
EDGE = np.dtype([('i', '<u4'), ('a', 'u1'), ('rgb', 'u1', 3), ('d', '<u2')])

def rgb15(c):
    """The game's 15-bit colours as Field.cs expands them (n * 255 / 31, integer)."""
    c = c.astype(np.int32)
    return np.stack([(c & 31) * 255 // 31, ((c >> 5) & 31) * 255 // 31, ((c >> 10) & 31) * 255 // 31], -1)

def layers(depth):
    h, w = depth.shape
    idx = np.arange(h * w).reshape(h, w)
    tol = lambda a, b: np.abs(a - b) <= np.maximum(3.0, 0.03 * np.minimum(a, b))
    rows, cols = [], []
    for a, b, da, db in ((idx[:, :-1], idx[:, 1:], depth[:, :-1], depth[:, 1:]), (idx[:-1, :], idx[1:, :], depth[:-1, :], depth[1:, :])):
        ok = tol(da, db) | ((da >= BG) & (db >= BG))
        rows.append(a[ok]); cols.append(b[ok])
    r = np.concatenate(rows); c = np.concatenate(cols)
    g = coo_matrix((np.ones(len(r), np.int8), (r, c)), shape=(h * w, h * w))
    n, lab = connected_components(g, directed=False)
    return lab.reshape(h, w), n

def catmull(t):
    """Catmull-Rom weights for taps at offsets -1, 0, 1, 2 from floor(s), t = s - floor(s)."""
    t2, t3 = t * t, t * t * t
    return np.array([(-t3 + 2 * t2 - t) / 2, (3 * t3 - 5 * t2 + 2) / 2, (-3 * t3 + 4 * t2 + t) / 2, (t3 - t2) / 2])

def upscale(colour, depth):
    h, w = depth.shape
    lab, n = layers(depth)
    H, W = h * 2, w * 2
    def taps(N, size):   # the new pixel's centre sits at source coordinate (X + 0.5) / 2 - 0.5
        s = (np.arange(N) + 0.5) / 2 - 0.5; f = np.floor(s).astype(int); t = s - f
        idx = np.stack([np.clip(f + k, 0, size - 1) for k in (-1, 0, 1, 2)], 1)
        lin = np.stack([np.zeros_like(t), 1 - t, t, np.zeros_like(t)], 1)
        return idx, catmull(t).T, lin
    yi, yw, yl = taps(H, h); xi, xw, xl = taps(W, w)
    Y = yi[:, None, :, None]; X = xi[None, :, None, :]
    L = lab[Y, X].reshape(H, W, 16)
    C = colour[Y, X].reshape(H, W, 16, 3)
    D = depth[Y, X].reshape(H, W, 16)
    Wc = (yw[:, None, :, None] * xw[None, :, None, :]).reshape(H, W, 16).astype(np.float32)
    Wl = (yl[:, None, :, None] * xl[None, :, None, :]).reshape(H, W, 16).astype(np.float32)
    near = np.argmax(Wl, axis=2)
    # each tap's layer coverage; the nearest tap breaks ties
    score = np.zeros((H, W, 16), np.float32)
    for j in range(16):
        score[:, :, j] = (Wc * (L == L[:, :, j:j + 1])).sum(2)
    score += 1e-4 * (np.arange(16)[None, None, :] == near[:, :, None])
    first = np.argmax(score, 2)[:, :, None]
    la = np.take_along_axis(L, first, 2)                                   # strongest layer
    s2 = np.where(L == la, -1e9, score); second = np.argmax(s2, 2)[:, :, None]
    lb = np.take_along_axis(L, second, 2)                                  # next strongest (if any)
    has_b = (np.take_along_axis(s2, second, 2) > -1e8)[:, :, 0]
    def layer(lid):
        same = L == lid
        wc = Wc * same; sw = wc.sum(2)
        col = (wc[..., None] * C).sum(2) / np.where(np.abs(sw) > 1e-6, sw, 1)[..., None]
        dist = np.where(same, -Wl, 1.0) + np.where(same, 0, 10)
        nearest = np.argmin(dist, 2)[:, :, None]
        ncol = np.take_along_axis(C, nearest[..., None].repeat(3, 3), 2)[:, :, 0]
        weak = sw < 0.35; col[weak] = ncol[weak]
        wl = Wl * same; sl = wl.sum(2)
        nd = np.take_along_axis(D, nearest, 2)[:, :, 0]
        dep = np.where(sl > 1e-6, (wl * D).sum(2) / np.where(sl > 1e-6, sl, 1), nd)
        dep[nd >= BG] = BG
        cov = np.clip(sw, 0, 1)
        return np.clip(col, 0, 255), dep, cov
    ca, da, sa = layer(la); cb, db, sb = layer(lb)
    sb = np.where(has_b, sb, 0)
    front_is_a = da <= db
    # front = the nearer of the two; its share of the pixel, normalised over the two layers
    a_front = np.where(front_is_a, sa, sb) / np.maximum(sa + sb, 1e-6)
    a_front = np.where(has_b, a_front, 1.0)
    cf = np.where(front_is_a[..., None], ca, cb); cbk = np.where(front_is_a[..., None], cb, ca)
    df = np.where(front_is_a, da, db); dbk = np.where(front_is_a, db, da)
    q = np.round(a_front * 255)
    edge = has_b & (q >= 1) & (q <= 254)
    whole_front = ~has_b | (q >= 255)
    k = (q / 255)[..., None]
    out_col = np.where(edge[..., None], cf * k + cbk * (1 - k), np.where(whole_front[..., None], cf, cbk))
    # 5. Detail. An upscale lowers fine contrast; a light unsharp mask restores it. It is skipped within two pixels of
    #    a layer boundary, so cut-outs never pick up a halo.
    if SHARPEN > 0:
        own = la[:, :, 0]
        inner = (maximum_filter(own, 5) == minimum_filter(own, 5)) & ~edge
        blur = np.stack([gaussian_filter(out_col[..., c], SHARPEN_RADIUS) for c in range(3)], -1)
        out_col = np.where(inner[..., None], out_col + SHARPEN * (out_col - blur), out_col)
    out_dep = np.where(edge | whole_front, df, dbk)
    rec = np.zeros(int(edge.sum()), EDGE)
    rec['i'] = np.nonzero(edge.ravel())[0]; rec['a'] = q[edge]
    rec['rgb'] = np.clip(np.round(cf[edge]), 0, 255); rec['d'] = np.clip(np.round(dbk[edge] * 2), 0, 65535)
    return np.clip(np.round(out_col), 0, 255).astype(np.uint8), out_dep, n, rec

def load(path):
    """Read MapsHD.bin back: {id: (rgb (H, W, 3), depth (H, W), edges)}."""
    b = open(path, 'rb').read(); assert b[:4] == b'LOMH'
    n = struct.unpack_from('<I', b, 8)[0]; p = 12; out = {}
    for _ in range(n):
        k, W, H = struct.unpack_from('<HHH', b, p); p += 6
        col = np.frombuffer(b, np.uint8, W * H * 3, p).reshape(H, W, 3); p += W * H * 3
        dep = np.frombuffer(b, '<u2', W * H, p).reshape(H, W) / 2; p += W * H * 2
        ne = struct.unpack_from('<I', b, p)[0]; p += 4
        edges = np.frombuffer(b, EDGE, ne, p); p += ne * EDGE.itemsize
        out[k] = (col, dep, edges)
    return out

def main():
    src, dst = sys.argv[1], sys.argv[2]
    M = ms.load_maps(src)
    with open(dst, 'wb') as f:
        f.write(b'LOMH' + struct.pack('<II', 1, len(M)))
        for k in sorted(M):
            m = M[k]
            col, dep, n, rec = upscale(rgb15(m.bg).astype(np.float32), m.depth.astype(np.float32))
            H, W = dep.shape
            f.write(struct.pack('<HHH', k, W, H)); f.write(col.tobytes())
            f.write(np.clip(np.round(dep * 2), 0, 65535).astype('<u2').tobytes())
            f.write(struct.pack('<I', len(rec))); f.write(rec.tobytes())
            print('map', k, 'from', m.w, 'x', m.h, 'to', W, 'x', H, '-', n, 'layers,', len(rec), 'anti-aliased edge pixels')

if __name__ == '__main__':
    main()
