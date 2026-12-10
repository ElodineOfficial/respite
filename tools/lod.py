"""Legend of Dragoon container helpers: MRG archives, BPE decompression, TIM decoding."""
import struct, numpy as np

def mrg(data):
    if data[:4] != b'MRG\x1a': return None
    n = struct.unpack('<I', data[4:8])[0]
    out = []
    for i in range(n):
        off, size = struct.unpack('<II', data[8 + i * 8:16 + i * 8])
        out.append((off, size))
    return out

def mrg_entries(data, sector=2048):
    ents = mrg(data)
    if ents is None: return None
    res = []
    for off, size in ents:
        res.append(data[off * sector: off * sector + size])
    return res

def is_bpe(b): return len(b) >= 8 and b[4:8] == b'BPE\x1a'

def bpe(b):
    """LoD BPE (byte pair encoding) as implemented in the game (blocks of up to 0x800 bytes with pair tables)."""
    usize = struct.unpack('<I', b[0:4])[0]
    p = 8; out = bytearray()
    while len(out) < usize:
        bsize = struct.unpack('<I', b[p:p + 4])[0]; p += 4
        if bsize == 0: break
        # dictionary: left/right tables, run-length encoded like the classic Gage BPE
        left = list(range(256)); right = [0] * 256
        c = 0
        while c < 256:
            count = b[p]; p += 1
            if count > 127:
                c += count - 127; count = 0
                if c == 256: break
            for _ in range(count + 1):
                if c >= 256: break
                left[c] = b[p]; p += 1
                if c != left[c]: right[c] = b[p]; p += 1
                c += 1
        produced = 0; stack = []
        while produced < bsize:
            if stack: ch = stack.pop()
            else: ch = b[p]; p += 1
            if ch == left[ch]:
                out.append(ch); produced += 1
            else:
                stack.append(right[ch]); stack.append(left[ch])
        p = (p + 3) & ~3
    return bytes(out[:usize])

def unpack(b):
    return bpe(b) if is_bpe(b) else b

def kind(b):
    if not b: return 'empty'
    if b[:4] == b'MRG\x1a': return 'MRG(%d)' % struct.unpack('<I', b[4:8])[0]
    if is_bpe(b): return 'BPE'
    if b[:4] == b'\x41\x00\x00\x00': return 'TMD'
    if b[:4] == b'\x10\x00\x00\x00' and len(b) > 8 and b[4] in (0, 1, 2, 3, 8, 9): return 'TIM'
    if b[:4] == b'\x0c\x00\x00\x00': return 'CTMD?'
    return b[:4].hex()

def tim(b):
    """Decode a TIM to (rgba array, info). Returns list of images for each CLUT row when CLUT present."""
    flags = struct.unpack('<I', b[4:8])[0]; bpp = flags & 3; has_clut = flags & 8; p = 8
    cluts = None; info = {}
    if has_clut:
        ln, cx, cy, cw, ch = struct.unpack('<IHHHH', b[p:p + 12])
        cluts = np.frombuffer(b[p + 12:p + 12 + cw * ch * 2], '<u2').reshape(ch, cw)
        info.update(clut_xy=(cx, cy), clut_wh=(cw, ch)); p += ln
    ln, ix, iy, iw, ih = struct.unpack('<IHHHH', b[p:p + 12])
    raw = np.frombuffer(b[p + 12:p + 12 + iw * ih * 2], np.uint8)
    info.update(img_xy=(ix, iy), img_wh=(iw, ih), bpp=bpp)
    if bpp == 0:
        idx = np.empty(raw.size * 2, np.uint8); idx[0::2] = raw & 15; idx[1::2] = raw >> 4
        idx = idx.reshape(ih, iw * 4)
    elif bpp == 1: idx = raw.reshape(ih, iw * 2)
    else: idx = None
    info['index'] = idx; info['clut'] = cluts
    if bpp == 2: info['direct'] = np.frombuffer(raw.tobytes(), '<u2').reshape(ih, iw)
    return info

def c15_to_rgba(c):
    c = c.astype(np.int64)
    r = (c & 31) * 255 // 31; g = ((c >> 5) & 31) * 255 // 31; b = ((c >> 10) & 31) * 255 // 31
    a = np.where(c == 0, 0, 255)
    return np.stack([r, g, b, a], -1).astype(np.uint8)
