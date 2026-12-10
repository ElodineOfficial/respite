"""Build Shop.bin from a USA retail MODE2/2352 image. Run beside lod.py and psxiso.py."""
import struct
import sys
from pathlib import Path
from lod import tim, unpack
from psxiso import Disc

def extract(path):
    disc = Disc(path)
    try:
        files = {name: (lba, size) for name, lba, size in disc.walk()}
        base, _ = files['/SECT/DRGN0.BIN']
        header = disc.data(base, 8 + 6667 * 8)
        def entry(number):
            sector, size = struct.unpack_from('<II', header, 8 + number * 8)
            return unpack(disc.data(base + sector, size))
        page = tim(entry(6665)[0x6200:])
        icons = entry(6666)[0xc6a4:]
        overlay = unpack(disc.data(*files['/OVL/S_ITEM.OV_']))
        boot = next(name for name in files if name.startswith('/SCUS_'))
        main = unpack(disc.data(*files[boot])[0xa00:])
    finally:
        disc.f.close()
    # The shop's terminated list of (sprite, x, y) records, including parchment.
    layout = overlay[0x18d98:0x18dce]
    assert struct.unpack_from('<HHH', layout, 48) == (255, 0, 0)
    output = bytearray(b'SHP1' + layout[:48])
    for item in (0xcb, 0xc3):
        # Retail item-icon lookup at 0x800228d0, byte 7 of each consumable record.
        icon = main[0x3f2ac + (item - 192) * 12 + 7]
        part = struct.unpack_from('<I', icons, 520 + icon * 4)[0]
        count, u, v, x, y, clut, flags, w, h = struct.unpack_from('<I4B4H', icons, part)
        assert (count, x, y, w, h) == (1, 0, 0, 16, 16)
        palette = page['clut'][(clut >> 6) - 496]
        indices = page['index'][v-192:v-176, u:u+16]
        output.extend(palette[indices].astype('<u2').tobytes())
    return output

if __name__ == '__main__':
    Path(sys.argv[2]).write_bytes(extract(sys.argv[1]))
