"""Extract Legend of Dragoon's dialogue UI art (font, text box frame, 'next' arrow) from DRGN0.BIN into Ui.bin.

Source: DRGN0 entry 6669 (an MRG of five TIMs): 0 = Latin font (16x12 cells, 1 bit in plane 0),
3 = text box frame (64x46, transparent centre), 4 = 'next' arrow (7 frames of 16x14).

Ui.bin (little endian):
  'LODU' u32 version=1
  font: u16 w, u16 h, w*h bytes (1 = ink), u8 cellW, u8 cellH, u16 glyphCount,
        glyphCount * { u16 codepoint, u8 col, u8 row, u8 left, u8 width }
  frame: u16 w, u16 h, w*h u16 (15-bit, 0 = transparent)
  arrow: u16 w, u16 h, u8 frames, w*h u16
  (version 2) exit marker: u16 w, u16 h, u8 frames, w*h u16  -- the spinning red triangle from the SMAP overlay
  (version 3) '!' icon: u16 w, u16 h, w*h u16                -- the field interaction icon from the SMAP overlay
"""
import sys, os, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
from lod import mrg_entries, tim

CHARS = [' ', ',', '.', '-', ':', '?', '!', '_', '/', "'", '"', '(', ')', '—', '×', '%',
         '&', '*', '○', '□', '△', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'A'] + \
        list('BCDEFGHIJKLMNOPQ') + list('RSTUVWXYZabcdefg') + list('hijklmnopqrstuvw') + ['x', 'y', 'z', '[', ']']
CW, CH = 16, 12

def build(drgn0):
    top = mrg_entries(open(drgn0, 'rb').read())
    parts = mrg_entries(top[6669], 1)
    f = tim(parts[0]); mask = (f['index'] & 1).astype(np.uint8)
    glyphs = []
    for i, ch in enumerate(CHARS):
        col, row = i % 16, i // 16
        cell = mask[row * CH:(row + 1) * CH, col * CW:(col + 1) * CW]
        xs = np.where(cell.any(0))[0]
        if ch == ' ': left, width = 0, 3
        elif len(xs): left, width = int(xs.min()), int(xs.max() - xs.min() + 1)
        else: continue
        glyphs.append((ord(ch), col, row, left, width))
    fr = tim(parts[3]); frame = fr['clut'][0][fr['index']].astype(np.uint16)
    ar = tim(parts[4]); arrow = ar['clut'][0][ar['index']].astype(np.uint16)
    return mask, glyphs, frame, arrow

def smap_tim(smap_ov, xy, wh):
    from lod import bpe
    raw = open(smap_ov, 'rb').read()
    b = bpe(raw) if raw[4:8] == b'BPE\x1a' else raw
    for off in range(0, len(b) - 20, 4):
        if b[off:off + 4] == b'\x10\x00\x00\x00' and b[off + 4] in (8, 9):
            try: t = tim(b[off:])
            except Exception: continue
            if t['img_xy'] == xy and t['img_wh'] == wh: return t['clut'][0][t['index']].astype(np.uint16)
    raise SystemExit('texture %s not found in %s' % (xy, smap_ov))

def exit_marker(smap_ov):
    """Spinning red exit triangle (12 frames of 16x16) from the field overlay. SMAP.OV_ is BPE-compressed."""
    from lod import bpe
    raw = open(smap_ov, 'rb').read()
    b = bpe(raw) if raw[4:8] == b'BPE\x1a' else raw
    for off in range(0, len(b) - 20, 4):            # find the TIM placed at VRAM (960, 352)
        if b[off:off + 8] == b'\x10\x00\x00\x00\x08\x00\x00\x00':
            t = tim(b[off:])
            if t['img_xy'] == (960, 352) and t['img_wh'] == (48, 16):
                return t['clut'][0][t['index']].astype(np.uint16)
    raise SystemExit('exit marker not found in ' + smap_ov)

def write(path, mask, glyphs, frame, arrow, marker, icon):
    with open(path, 'wb') as o:
        o.write(b'LODU' + struct.pack('<I', 3))
        o.write(struct.pack('<HH', mask.shape[1], mask.shape[0])); o.write(mask.tobytes())
        o.write(struct.pack('<BBH', CW, CH, len(glyphs)))
        for g in glyphs: o.write(struct.pack('<HBBBB', *g))
        o.write(struct.pack('<HH', frame.shape[1], frame.shape[0])); o.write(frame.astype('<u2').tobytes())
        o.write(struct.pack('<HHB', arrow.shape[1], arrow.shape[0], arrow.shape[1] // 16)); o.write(arrow.astype('<u2').tobytes())
        o.write(struct.pack('<HHB', marker.shape[1], marker.shape[0], marker.shape[1] // 16)); o.write(marker.astype('<u2').tobytes())
        o.write(struct.pack('<HH', icon.shape[1], icon.shape[0])); o.write(icon.astype('<u2').tobytes())

if __name__ == '__main__':
    # usage: export_ui.py OUT.bin DRGN0.BIN SMAP.OV_
    m, g, f, a = build(sys.argv[2] if len(sys.argv) > 2 else 'DRGN0.BIN')
    smap = sys.argv[3] if len(sys.argv) > 3 else 'SMAP.OV_'
    mk = exit_marker(smap)
    icon = smap_tim(smap, (966, 320), (6, 24))       # the '!' shown over things you can interact with
    write(sys.argv[1], m, g, f, a, mk, icon)
    print('glyphs', len(g), 'frame', f.shape, 'arrow', a.shape, 'exit marker', mk.shape, 'icon', icon.shape)
