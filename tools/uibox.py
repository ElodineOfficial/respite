"""Reference implementation of the C# text box renderer (Ui.cs), used for previews."""
import struct
import numpy as np

class Ui:
    def __init__(s, path):
        b = open(path, 'rb').read(); assert b[:4] == b'LODU'; p = 8
        w, h = struct.unpack('<HH', b[p:p + 4]); p += 4
        s.mask = np.frombuffer(b[p:p + w * h], np.uint8).reshape(h, w); p += w * h
        s.cw, s.ch, n = struct.unpack('<BBH', b[p:p + 4]); p += 4
        s.glyphs = {}
        for _ in range(n):
            cp, col, row, left, width = struct.unpack('<HBBBB', b[p:p + 6]); p += 6
            s.glyphs[chr(cp)] = (col, row, left, width)
        fw, fh = struct.unpack('<HH', b[p:p + 4]); p += 4
        s.frame = np.frombuffer(b[p:p + fw * fh * 2], '<u2').reshape(fh, fw); p += fw * fh * 2
        aw, ah, af = struct.unpack('<HHB', b[p:p + 5]); p += 5
        s.arrow = np.frombuffer(b[p:p + aw * ah * 2], '<u2').reshape(ah, aw); s.arrow_frames = af; p += aw * ah * 2
        s.marker = None
        if p < len(b):
            mw, mh, mf = struct.unpack('<HHB', b[p:p + 5]); p += 5
            s.marker = np.frombuffer(b[p:p + mw * mh * 2], '<u2').reshape(mh, mw); s.marker_frames = mf
        s.keep = 0.5

    SUB = {'’': "'", '‘': "'", '“': '"', '”': '"', '…': '...', '–': '-', ';': ',', '`': "'"}
    def norm(s, text):
        out = []
        for c in text:
            c = s.SUB.get(c, c)
            for d in c: out.append(d if d in s.glyphs else ('?' if d.strip() else ' '))
        return ''.join(out)
    def width(s, text): return sum(s.glyphs[c][3] + 1 for c in text) - (1 if text else 0)
    def wrap(s, text, maxw):
        lines, line = [], ''
        for word in s.norm(text).split():
            t = word if not line else line + ' ' + word
            if line and s.width(t) > maxw: lines.append(line); line = word
            else: line = t
        lines.append(line); return lines

    def text(s, px, x, y, txt, col=0xfff8f8f8):
        H, W = px.shape
        for c in txt:
            cc, rr, left, w = s.glyphs[c]
            cell = s.mask[rr * s.ch:(rr + 1) * s.ch, cc * s.cw + left: cc * s.cw + left + w]
            for j in range(cell.shape[0]):
                for i in range(cell.shape[1]):
                    if cell[j, i] and 0 <= y + j < H and 0 <= x + i < W: px[y + j, x + i] = col
            x += w + 1

    @staticmethod
    def c15(v):
        v = int(v); return 0xff000000 | (((v & 31) * 255 // 31) << 16) | ((((v >> 5) & 31) * 255 // 31) << 8) | (((v >> 10) & 31) * 255 // 31)

    def box(s, px, x, y, w, h, top=(18, 26, 66), bottom=(2, 6, 26)):
        H, W = px.shape
        for j in range(2, h - 2):
            t = (j - 2) / max(1, h - 5)
            fr = int(top[0] + (bottom[0] - top[0]) * t); fg = int(top[1] + (bottom[1] - top[1]) * t); fb = int(top[2] + (bottom[2] - top[2]) * t)
            yy = y + j
            if not 0 <= yy < H: continue
            for i in range(2, w - 2):
                xx = x + i
                if not 0 <= xx < W: continue
                d = int(px[yy, xx])
                k = s.keep
                r = int(((d >> 16) & 255) * k + fr * (1 - k)); g = int(((d >> 8) & 255) * k + fg * (1 - k)); b = int((d & 255) * k + fb * (1 - k))
                px[yy, xx] = 0xff000000 | (r << 16) | (g << 8) | b
        fh, fw = s.frame.shape; m = 3
        def src(i, n, fn):  # 9-slice coordinate mapping (corners fixed, middle stretched)
            if i < m: return i
            if i >= n - m: return fn - (n - i)
            return m + (i - m) * (fn - 2 * m) // max(1, n - 2 * m)
        for j in range(h):
            sy = src(j, h, fh)
            for i in range(w):
                if m <= j < h - m and m <= i < w - m: continue
                v = s.frame[sy, src(i, w, fw)]
                if v and 0 <= y + j < H and 0 <= x + i < W: px[y + j, x + i] = s.c15(v)

    def arrow_at(s, px, x, y, frame):
        H, W = px.shape; f = frame % s.arrow_frames
        a = s.arrow[:, f * 16:(f + 1) * 16]
        for j in range(a.shape[0]):
            for i in range(16):
                if a[j, i] and 0 <= y + j < H and 0 <= x + i < W: px[y + j, x + i] = s.c15(a[j, i])

    def marker_at(s, px, cx, bottom, step):
        H, W = px.shape; f = step % s.marker_frames; m = s.marker[:, f * 16:(f + 1) * 16]
        x0, y0 = int(cx) - 8, int(bottom) - 16
        for j in range(16):
            for i in range(16):
                if m[j, i] and 0 <= y0 + j < H and 0 <= x0 + i < W: px[y0 + j, x0 + i] = s.c15(m[j, i])

    PADX, PADY, LINE, MAXW, MAXL = 10, 7, 13, 232, 4
    def speech(s, px, name, text, anchor_head, anchor_feet, shown=None, arrow_frame=None):
        lines = s.wrap(text, s.MAXW)[:s.MAXL]
        tw = max(s.width(l) for l in lines)
        w = tw + 2 * s.PADX; h = len(lines) * s.LINE + 2 * s.PADY - 1
        bx = max(4, min(384 - w - 4, int(anchor_head[0] - w / 2)))
        by = int(anchor_head[1]) - h - 4
        if by < 14: by = int(anchor_feet[1]) + 16
        by = max(14, min(256 - h - 24, by))
        s.box(px, bx, by, w, h)
        for k, l in enumerate(lines): s.text(px, bx + s.PADX, by + s.PADY + k * s.LINE, l)
        if name:
            nw = s.width(s.norm(name)) + 14
            s.box(px, bx + 8, by - 12, nw, 19)
            s.text(px, bx + 15, by - 12 + 4, s.norm(name))
        if arrow_frame is not None: s.arrow_at(px, bx + w // 2 - 8, by + h - 8, arrow_frame)
        return bx, by, w, h
