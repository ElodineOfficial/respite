"""BattleCode.bin: what the battle's original code needs at run time, from your US Disc 4.

    python tools/export_battle_code.py app/BattleCode.bin SCUS_945.86 BTTL.OV_ S_BTLD.OV_ DRGN1.BIN

Holds the camera script (DRGN1 file 401) and slices of the original memory that the recompiled camera code
(app/PsxCode.g.cs) and the ported interpreter read: MAIN's sine / cosine and arctangent tables, BTTL's camera dispatch
tables and constants, and the camera's own state as BTTL loads it. The slices were found by recording every read the
game's code makes while running the camera (research/battle/test_port.py), and taking the pages they fall in.

It also holds S_BTLD's stage camera records (16 bytes per stage, table at S_BTLD 0x80109a98): S_BTLD 0x80109050
copies the battle's record into game variable 46 (bytes 0-5, the four preset ids, a final half-word) before the camera
script starts.

Layout (little endian): 'LODP', u32 version 2, u32 regions, regions * (u32 address, u32 length, bytes),
u32 words, the camera script as words, u32 stages, stages * 16 bytes.
"""
import os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import lod
from lod import mrg_entries

MAIN_BASE, SLOT1 = 0x80010000, 0x800c6688
CAMERA_SCRIPT = 401
STAGE_RECORDS, STAGE_COUNT = 0xe320, 96   # in S_BTLD as loaded (0x800fb778): 0x80109a98
# (start, end): MAIN below 0x800c6688, BTTL from there (the overlay replaces MAIN's tail while a battle runs)
REGIONS = [(0x80011000, 0x80012000), (0x80054000, 0x8005a000), (0x800bb000, 0x800bd000), (0x800c3000, 0x800c4000),
           (0x800c6000, 0x800c7000), (0x800fa000, 0x800fb774)]

def main():
    out, scus, bttl_ov, btld_ov, drgn1 = sys.argv[1:6]
    btld = lod.unpack(open(btld_ov, 'rb').read())
    s = open(scus, 'rb').read(); assert s[0xa04:0xa08] == b'BPE\x1a', 'not the US Disc 4 SCUS_945.86'
    main_b = lod.bpe(s[0xa00:]); bttl = lod.unpack(open(bttl_ov, 'rb').read())
    def mem(a, n):
        out = bytearray()
        for x in range(a, a + n):
            if x >= SLOT1: out.append(bttl[x - SLOT1] if x - SLOT1 < len(bttl) else 0)
            else: out.append(main_b[x - MAIN_BASE])
        return bytes(out)
    cam = lod.unpack(mrg_entries(open(drgn1, 'rb').read())[CAMERA_SCRIPT])
    assert struct.unpack_from('<I', cam, 0)[0] == 0x40 and struct.unpack_from('<I', cam, 0x40)[0] == 0x200038, "DRGN1 401 is not the camera script"
    with open(out, 'wb') as f:
        f.write(b'LODP' + struct.pack('<II', 2, len(REGIONS)))
        for a, e in REGIONS: f.write(struct.pack('<II', a, e - a) + mem(a, e - a))
        f.write(struct.pack('<I', len(cam) // 4) + cam[:len(cam) // 4 * 4])
        f.write(struct.pack('<I', STAGE_COUNT) + btld[STAGE_RECORDS:STAGE_RECORDS + 16 * STAGE_COUNT])
    st10 = btld[STAGE_RECORDS + 160:STAGE_RECORDS + 176]
    assert struct.unpack_from('<4h', st10, 6) == (16, 1, 21, 19), struct.unpack_from('<4h', st10, 6)   # the Prairie's presets
    print('BattleCode.bin: %d regions, %d bytes of memory; camera script %d bytes; %d stage records' % (len(REGIONS), sum(e - a for a, e in REGIONS), len(cam), STAGE_COUNT))

if __name__ == '__main__':
    main()
