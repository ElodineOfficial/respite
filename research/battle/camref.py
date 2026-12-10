"""The reference: the game's own camera code (BTTL) and script interpreter (MAIN), running in psxcpu.

    ref = CameraRef(code_dir)            # code_dir holds MAIN.bin and BTTL.bin (extract_battle_code.py)
    ref.call(33, [mode, x, y, z, script])  # a camera script call, through the game's own handler
    ref.frame()                          # BTTL 0x800d8f10, once a battle frame
    ref.state()                          # the camera struct (0x800c67f0, 0x124 bytes) and the lens

Combatant positions come from `positions` (script index -> [x, y, z]). They're laid out as the game keeps them, which is
how its camera code reads them: MAIN's table of script states (0x800bc1c0, empty slots -> 0x800bc0c0), each state's +0
pointing at the combatant's battle record, its position at record +0x174 (the same layout app/BattleScripts.cs mirrors).
"""
import os, struct
from psxcpu import Cpu, s32

MAIN_BASE, SLOT1, SLOT2 = 0x80010000, 0x800c6688, 0x800fb778
CAMERA = 0x800c67f0; CAMERA_SIZE = 0x124
CALL_TABLE = 0x800e7048          # MAIN boot data: the 19 camera calls, copied to script function slots 32-50
BENT_POS = 0x800dd02c            # BTTL: script index -> pointer to that combatant's position
SET_H, GET_H = 0x8003f8f0, 0x8003f8c0   # ctc2 / cfc2 GTE register 26 (H)
CTX, PARAMS, POS = 0x801f8000, 0x801f8100, 0x801f9000
BIOS_A, BIOS_B, BIOS_C = 0xa0, 0xb0, 0xc0
BOOT_IDENTITY = (0x800c3568, 0x800c3588)
STATE_TABLE, SENTINEL, STATE_AREA, RECORD_AREA = 0x800bc1c0, 0x800bc0c0, 0x801e0000, 0x801a0000
IDENTITY = struct.pack('<10h3i', 0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0)

class CameraRef:
    def __init__(s, code_dir):
        c = s.cpu = Cpu()
        main = open(os.path.join(code_dir, 'MAIN.bin'), 'rb').read()
        s.calls = [struct.unpack_from('<I', main, CALL_TABLE - MAIN_BASE + 4 * i)[0] for i in range(19)]
        c.load(MAIN_BASE, main)
        c.load(SLOT1, open(os.path.join(code_dir, 'BTTL.bin'), 'rb').read())
        s.positions = {}
        for i in range(72): c.ww(STATE_TABLE + 4 * i, SENTINEL)
        c.hooks[BIOS_A] = s._bios_a
        c.hooks[BIOS_B] = s._bios_b
        c.hooks[BIOS_C] = s._bios_c
        s.trace = None
        # Boot state the library sets up in GsInitGraph: two identity matrices, 0x800c3568 (the rotation builder at
        # MAIN 0x8003cee0 starts from it) and 0x800c3588 (GsSetRefView2L starts every view from it)
        for a in BOOT_IDENTITY: c.load(a, IDENTITY)
        c.call(0x800dabec)                 # reset camera movement
        c.call(SET_H, 320)                 # the battle's projection plane (BTTL 0x800c76a0 does this)
    # ---- hooks
    def _sync(s):
        c = s.cpu
        for i in range(72):
            if i not in s.positions: c.ww(STATE_TABLE + 4 * i, SENTINEL); continue
            st, rec = STATE_AREA + 0x200 * i, RECORD_AREA + 0x800 * i
            c.ww(STATE_TABLE + 4 * i, st); c.ww(st, rec); c.ww(rec, 0)
            for k in range(3): c.ww(rec + 0x174 + 4 * k, s.positions[i][k])
    def _bios_a(s, c):
        f = c.r[9]
        if f == 0x0e or f == 0x0f: c.r[2] = abs(s32(c.r[4])) & 0xffffffff   # abs / labs
        else: raise NotImplementedError('BIOS A(0x%02x)' % f)
    def _bios_b(s, c): raise NotImplementedError('BIOS B(0x%02x)' % c.r[9])
    def _bios_c(s, c): raise NotImplementedError('BIOS C(0x%02x)' % c.r[9])
    # ---- driving
    def call(s, n, params):
        """Script function n (32-50) with these parameter values, through the game's own handler. Returns the
        parameter values afterwards (some calls write results into them) and the handler's return value."""
        c = s.cpu; s._sync()
        for i in range(10):
            c.ww(CTX + 0x20 + 4 * i, PARAMS + 4 * i)
            c.ww(PARAMS + 4 * i, params[i] if i < len(params) else 0)
        r = c.call(s.calls[n - 32], CTX)
        return [s32(c.rw(PARAMS + 4 * i)) for i in range(len(params))], r
    def frame(s): s._sync(); s.cpu.call(0x800d8f10)
    def view(s):
        """GsWSMATRIX (0x800c3528), as GsSetRefView2L left it: 3x3 rotation (4.12) and translation."""
        b = s.cpu.bytes(0x800c3528, 0x20)
        return struct.unpack_from('<9h', b, 0), struct.unpack_from('<3i', b, 0x14)
    def state(s):
        c = s.cpu
        return c.bytes(CAMERA, CAMERA_SIZE), s32(c.call(GET_H))
