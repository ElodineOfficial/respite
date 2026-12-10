"""PS1 TMD parser (LoD flavour) + LoD submap animation reader + VRAM/texturing helpers."""
import struct, numpy as np

def parse_tmd(b):
    """Return list of objects: {verts: (n,3) int, prims: [dict]}"""
    assert struct.unpack('<I', b[0:4])[0] == 0x41
    flags, nobj = struct.unpack('<II', b[4:12])
    base = 12; objs = []
    for o in range(nobj):
        vt, nv, nt, nn, pt, np_, scale = struct.unpack('<IIIIIIi', b[base + o * 28: base + o * 28 + 28])
        rel = base  # pointers relative to object table
        V = np.frombuffer(b[rel + vt: rel + vt + nv * 8], '<i2').reshape(nv, 4)[:, :3].astype(np.int32)
        prims = []; p = rel + pt
        for _ in range(np_):
            olen, ilen, flag, mode = b[p], b[p + 1], b[p + 2], b[p + 3]
            data = b[p + 4: p + 4 + ilen * 4]
            prims.append(decode_prim(mode, flag, data))
            p += 4 + ilen * 4
        normals = np.frombuffer(b, '<i2', count=nn * 4, offset=rel + nt).reshape(nn, 4)[:, :3]
        objs.append(dict(verts=V, normals=normals, prims=prims))
    return objs

def decode_prim(mode, flag, d):
    code = mode & 0xe0; opt = mode & 0x1f
    tme = bool(opt & 4); quad = bool(opt & 8); gouraud = bool(opt & 0x10)
    lgt_off = bool(flag & 1)
    nverts = 4 if quad else 3
    r = dict(mode=mode, flag=flag, n=nverts, tex=tme)
    if code != 0x20:
        r['skip'] = True; return r
    p = 0
    if tme:
        uv = []; cba = tsb = 0
        for i in range(nverts):
            u, v, extra = d[p], d[p + 1], struct.unpack('<H', d[p + 2:p + 4])[0]; p += 4
            uv.append((u, v))
            if i == 0: cba = extra
            if i == 1: tsb = extra
        r.update(uv=uv, cba=cba, tsb=tsb)
    # colours
    if lgt_off:
        ncol = nverts if gouraud else 1
        if not tme or True:
            if not tme:
                r['rgb'] = [tuple(d[p + 4 * i:p + 4 * i + 3]) for i in range(ncol)]; p += 4 * ncol
            # textured + no light: no colour words in TMD spec
        # normals absent
        idx = [struct.unpack('<H', d[p + 2 * i:p + 2 * i + 2])[0] for i in range(nverts)]
        r['idx'] = idx
        r['nrm'] = None
    else:
        if not tme:
            ncol = nverts if (flag & 4) else 1
            r['rgb'] = [tuple(d[p + 4 * i:p + 4 * i + 3]) for i in range(ncol)]; p += 4 * ncol
        # normal/vertex interleaved: gouraud -> n0 v0 n1 v1 ...; flat -> n0 v0 v1 v2
        hs = [struct.unpack('<H', d[p + 2 * i:p + 2 * i + 2])[0] for i in range((len(d) - p) // 2)]
        if gouraud:
            r['idx'] = hs[1:2*nverts:2]
            r['nrm'] = hs[:2*nverts:2]
        else:
            r['idx'] = hs[1:1 + nverts]
            r['nrm'] = [hs[0]] * nverts
    return r

def read_anim(b):
    """LoD submap anim: 12-byte prefix, u16 nparts, u16 nframes(half?), then nparts*keys*(rot3,trans3) shorts."""
    nparts, nfr = struct.unpack('<HH', b[12:16])
    body = np.frombuffer(b[16:], '<i2')
    keys = len(body) // (nparts * 6)
    return body[:keys * nparts * 6].reshape(keys, nparts, 6), nfr

def rotmat(rx, ry, rz):
    """LoD part rotation: R = Rz*Ry*Rx (X applied first) with 4096 = 360 deg."""
    a, b, c = [v * 2 * np.pi / 4096 for v in (rx, ry, rz)]
    X = np.array([[1, 0, 0], [0, np.cos(a), -np.sin(a)], [0, np.sin(a), np.cos(a)]])
    Y = np.array([[np.cos(b), 0, np.sin(b)], [0, 1, 0], [-np.sin(b), 0, np.cos(b)]])
    Z = np.array([[np.cos(c), -np.sin(c), 0], [np.sin(c), np.cos(c), 0], [0, 0, 1]])
    return Z @ Y @ X

class VRAM:
    def __init__(s): s.m = np.zeros((512, 1024), np.uint16)
    def put(s, x, y, w, h, data):
        s.m[y:y + h, x:x + w] = np.frombuffer(data[:w * h * 2], '<u2').reshape(h, w)
    def put_tim_like(s, b):
        # LoD 0x11 entries: u32 flags?, u32 ?, u32 len, x,y,w,h, data  (seen as 11 00 00 00 | 00 00 00 00?)
        pass
    def sample(s, tsb, cba, u, v):
        tpx = (tsb & 15) * 64; tpy = ((tsb >> 4) & 1) * 256; mode = (tsb >> 7) & 3
        cx = (cba & 63) * 16; cy = (cba >> 6) & 511
        if mode == 0:
            word = s.m[tpy + v, tpx + u // 4]; idx = (word >> ((u & 3) * 4)) & 15
            return s.m[cy, cx + idx]
        if mode == 1:
            word = s.m[tpy + v, tpx + u // 2]; idx = (word >> ((u & 1) * 8)) & 255
            return s.m[cy, cx + idx]
        return s.m[tpy + v, tpx + u]
