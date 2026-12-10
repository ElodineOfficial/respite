"""Decode The Legend of Dragoon's .IKI movies (PlayStation STR video, 'iki' frame variant) and their XA audio.

Frame layout (per jPSXdec's PlayStation 1 STR format document, section on .iki):
  demuxed frame: u16 run-length code count, u16 0x3800, u16 width, u16 height, u16 n,
                 n bytes: LZ-compressed list of each block's first MDEC code (qscale << 10 | DC), stored as all high
                 bytes then all low bytes; then the standard v2 bitstream for the AC coefficients.
LZ: flag byte, bits LSB first; 0 = literal byte; 1 = length byte (+3), offset byte (if its top bit is set, a second
byte makes a 15-bit offset), offset + 1 back in the output.
Bitstream: 16-bit little-endian words read MSB first; MPEG-1 DCT coefficient codes (table B.14), escape 000001 +
6-bit run + 10-bit signed level, end of block 10. Blocks Cr, Cb, Y0..Y3; macroblocks in columns (top to bottom,
then left to right). Dequantised as the PlayStation MDEC does: AC = level * qscale * Q[i] / 8, DC = dc * Q[0].
Audio: CD-XA ADPCM, 18 groups of 128 bytes per sector, 4-bit, 28 samples per unit.
"""
import struct
import numpy as np

SECTOR = 2352
MAGIC = 0x80010160

# MPEG-1 table B.14 (dct_coeff_next), without the sign bit: code -> (run, level)
VLC = {
    '11': (0, 1), '011': (1, 1), '0100': (0, 2), '0101': (2, 1), '00101': (0, 3), '00111': (3, 1), '00110': (4, 1),
    '000110': (1, 2), '000111': (5, 1), '000101': (6, 1), '000100': (7, 1), '0000110': (0, 4), '0000100': (2, 2),
    '0000111': (8, 1), '0000101': (9, 1), '00100110': (0, 5), '00100001': (0, 6), '00100101': (1, 3), '00100100': (3, 2),
    '00100111': (10, 1), '00100011': (11, 1), '00100010': (12, 1), '00100000': (13, 1), '0000001010': (0, 7),
    '0000001100': (1, 4), '0000001011': (2, 3), '0000001111': (4, 2), '0000001001': (5, 2), '0000001110': (14, 1),
    '0000001101': (15, 1), '0000001000': (16, 1), '000000011101': (0, 8), '000000011000': (0, 9), '000000010011': (0, 10),
    '000000010000': (0, 11), '000000011011': (1, 5), '000000010100': (2, 4), '000000011100': (3, 3),
    '000000010010': (4, 3), '000000011110': (6, 2), '000000010101': (7, 2), '000000010001': (8, 2),
    '000000011111': (17, 1), '000000011010': (18, 1), '000000011001': (19, 1), '000000010111': (20, 1),
    '000000010110': (21, 1), '0000000011010': (0, 12), '0000000011001': (0, 13), '0000000011000': (0, 14),
    '0000000010111': (0, 15), '0000000010110': (1, 6), '0000000010101': (1, 7), '0000000010100': (2, 5),
    '0000000010011': (3, 4), '0000000010010': (5, 3), '0000000010001': (9, 2), '0000000010000': (10, 2),
    '0000000011111': (22, 1), '0000000011110': (23, 1), '0000000011101': (24, 1), '0000000011100': (25, 1),
    '0000000011011': (26, 1), '00000000011111': (0, 16), '00000000011110': (0, 17), '00000000011101': (0, 18),
    '00000000011100': (0, 19), '00000000011011': (0, 20), '00000000011010': (0, 21), '00000000011001': (0, 22),
    '00000000011000': (0, 23), '00000000010111': (0, 24), '00000000010110': (0, 25), '00000000010101': (0, 26),
    '00000000010100': (0, 27), '00000000010011': (0, 28), '00000000010010': (0, 29), '00000000010001': (0, 30),
    '00000000010000': (0, 31), '000000000011000': (0, 32), '000000000010111': (0, 33), '000000000010110': (0, 34),
    '000000000010101': (0, 35), '000000000010100': (0, 36), '000000000010011': (0, 37), '000000000010010': (0, 38),
    '000000000010001': (0, 39), '000000000010000': (0, 40), '000000000011111': (1, 8), '000000000011110': (1, 9),
    '000000000011101': (1, 10), '000000000011100': (1, 11), '000000000011011': (1, 12), '000000000011010': (1, 13),
    '000000000011001': (1, 14), '0000000000010011': (1, 15), '0000000000010010': (1, 16), '0000000000010001': (1, 17),
    '0000000000010000': (1, 18), '0000000000010100': (6, 3), '0000000000011010': (11, 2), '0000000000011001': (12, 2),
    '0000000000011000': (13, 2), '0000000000010111': (14, 2), '0000000000010110': (15, 2), '0000000000010101': (16, 2),
    '0000000000011111': (27, 1), '0000000000011110': (28, 1), '0000000000011101': (29, 1), '0000000000011100': (30, 1),
    '0000000000011011': (31, 1)}
assert len(VLC) == 111
# lookup on the next 17 bits (code up to 16 bits + sign): value -> (length incl. sign, run, signed level) / EOB / ESC
LUT_BITS = 17
def _build():
    lut = [None] * (1 << LUT_BITS)
    def fill(prefix, item):
        n = len(prefix); base = int(prefix, 2) << (LUT_BITS - n)
        for k in range(1 << (LUT_BITS - n)): lut[base + k] = item
    fill('10', ('eob',)); fill('000001', ('esc',))
    for code, (run, level) in VLC.items():
        fill(code + '0', (len(code) + 1, run, level)); fill(code + '1', (len(code) + 1, run, -level))
    return lut
LUT = _build()

ZIGZAG = [0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14,
          21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53,
          60, 61, 54, 47, 55, 62, 63]
QUANT = np.array([2, 16, 19, 22, 26, 27, 29, 34, 16, 16, 22, 24, 27, 29, 34, 37, 19, 22, 26, 27, 29, 34, 34, 38,
                  22, 22, 26, 27, 29, 34, 37, 40, 22, 26, 27, 29, 32, 35, 40, 48, 26, 27, 29, 32, 35, 40, 48, 58,
                  26, 27, 29, 34, 38, 46, 56, 69, 27, 29, 35, 38, 46, 56, 69, 83], float)
_c = np.array([[np.sqrt((1 if u == 0 else 2) / 8) * np.cos((2 * x + 1) * u * np.pi / 16) for x in range(8)] for u in range(8)])

def lz(src, size):
    out = bytearray(); p = 0
    while len(out) < size:
        flags = src[p]; p += 1
        for bit in range(8):
            if len(out) >= size: break
            if not (flags >> bit) & 1:
                out.append(src[p]); p += 1
            else:
                length = src[p] + 3; off = src[p + 1]; p += 2
                if off & 0x80: off = ((off & 0x7f) << 8) | src[p]; p += 1
                off += 1
                for _ in range(length): out.append(out[-off])
    return bytes(out[:size])

def decode_frame(data):
    codes, magic, w, h, n = struct.unpack_from('<HHHHH', data, 0)
    assert magic == 0x3800, hex(magic)
    mbw, mbh = (w + 15) // 16, (h + 15) // 16; blocks = mbw * mbh * 6
    first = lz(data[10:10 + n], blocks * 2)
    words = list(np.frombuffer(data[10 + n:] + b'\0' * 8, '<u2').astype(int))   # MSB first within each LE word
    def peek(pos, k):
        wi, sh = pos >> 4, pos & 15
        v = (words[wi] << 32) | (words[wi + 1] << 16) | words[wi + 2]
        return (v >> (48 - sh - k)) & ((1 << k) - 1)
    coef = np.zeros((blocks, 64))
    pos = 0
    for b in range(blocks):
        v = (first[b] << 8) | first[b + blocks]
        q = v >> 10; dc = v & 0x3ff
        if dc & 0x200: dc -= 0x400
        coef[b, 0] = dc * QUANT[0]
        i = 0
        while True:
            e = LUT[peek(pos, LUT_BITS)]
            if e is None: raise ValueError('bad code at block %d bit %d' % (b, pos))
            if e[0] == 'eob': pos += 2; break
            if e[0] == 'esc':
                pos += 6; run = peek(pos, 6); lev = peek(pos + 6, 10); pos += 16
                if lev & 0x200: lev -= 0x400
            else:
                pos += e[0]; run, lev = e[1], e[2]
            i += run + 1
            if i > 63: raise ValueError('coefficient overflow in block %d' % b)
            z = ZIGZAG[i]; coef[b, z] = lev * q * QUANT[z] / 8.0
    # inverse DCT (orthonormal, as the MDEC's)
    blk = coef.reshape(blocks, 8, 8)
    pix = np.einsum('ux,buv,vy->bxy', _c, blk, _c)
    pix = pix.reshape(mbw * mbh, 6, 8, 8)
    Y = np.zeros((mbh * 16, mbw * 16)); Cb = np.zeros((mbh * 8, mbw * 8)); Cr = np.zeros((mbh * 8, mbw * 8))
    for m in range(mbw * mbh):
        mx, my = m // mbh, m % mbh                               # macroblocks run down the columns
        Cr[my * 8:my * 8 + 8, mx * 8:mx * 8 + 8] = pix[m, 0]
        Cb[my * 8:my * 8 + 8, mx * 8:mx * 8 + 8] = pix[m, 1]
        for k, (oy, ox) in enumerate(((0, 0), (0, 8), (8, 0), (8, 8))):
            Y[my * 16 + oy:my * 16 + oy + 8, mx * 16 + ox:mx * 16 + ox + 8] = pix[m, 2 + k]
    Cb = Cb.repeat(2, 0).repeat(2, 1); Cr = Cr.repeat(2, 0).repeat(2, 1)
    Y = Y + 128
    r = Y + 1.402 * Cr; g = Y - 0.3437 * Cb - 0.7143 * Cr; bl = Y + 1.772 * Cb
    rgb = np.clip(np.stack([r, g, bl], -1), 0, 255).astype(np.uint8)
    return rgb[:h, :w]

def frames(raw):
    """Yield (frame number, first sector, demuxed bytes) for each video frame."""
    n = len(raw) // SECTOR; cur = None; chunks = {}; start = 0; need = 0; size = 0
    for i in range(n):
        s = raw[i * SECTOR:(i + 1) * SECTOR]
        if struct.unpack_from('<I', s, 24)[0] != MAGIC: continue
        chunk, count, fno, used = struct.unpack_from('<HHII', s, 28)
        if fno != cur:
            cur = fno; chunks = {}; start = i; need = count
        chunks[chunk] = s[24 + 32:24 + 2048]
        if len(chunks) == need:
            yield fno, start, b''.join(chunks[k] for k in range(need))[:used]

# ---------------------------------------------------------------- XA ADPCM
K = [(0, 0), (60, 0), (115, -52), (98, -55), (122, -60)]
def xa_audio(raw, channel=None):
    """Decode the CD-XA audio sectors; returns (rate, stereo, int16 array [n, channels])."""
    n = len(raw) // SECTOR; out = []; st = [[0, 0], [0, 0]]; rate = stereo = None
    for i in range(n):
        s = raw[i * SECTOR:(i + 1) * SECTOR]
        sm, ci, ch = s[18], s[19], s[17]
        if not sm & 4 or (channel is not None and ch != channel): continue
        stereo = ci & 1; rate = 18900 if ci & 4 else 37800; assert (ci >> 4) & 3 == 0, '8-bit XA not handled'
        data = s[24:24 + 2304]
        for gidx in range(18):
            gr = data[gidx * 128:(gidx + 1) * 128]
            units = []
            for u in range(8):
                param = gr[4 + u]; shift = param & 0xf; filt = (param >> 4) & 3
                k0, k1 = K[filt]; c = u & 1 if stereo else 0
                old, older = st[c]
                samp = []
                for j in range(28):
                    nib = (gr[16 + j * 4 + u // 2] >> (4 * (u & 1))) & 0xf
                    if nib & 8: nib -= 16
                    v = (nib << 12) >> shift
                    v += (old * k0 + older * k1 + 32) >> 6
                    v = max(-32768, min(32767, v)); older, old = old, v; samp.append(v)
                st[c] = [old, older]; units.append(samp)
            if stereo:
                for u in range(0, 8, 2): out.extend(zip(units[u], units[u + 1]))
            else:
                for u in range(8): out.extend((v,) for v in units[u])
    return rate, stereo, np.array(out, np.int16)
