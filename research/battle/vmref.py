"""The reference for the script VM: the game's own interpreter (MAIN 0x80015f6c) running the camera script, with
the game's own camera code and battle functions, in psxcpu. Combatants are battle records built in emulated memory
from the same data the C# side gets.
"""
import json, os, struct
from psxcpu import Cpu, s32
from camref import BOOT_IDENTITY, IDENTITY, MAIN_BASE, SLOT1, SLOT2

STATES, SENTINEL, VARS, FUNCS = 0x800bc1c0, 0x800bc0c0, 0x8004de58, 0x8004e29c
CODE, STATE0, RECORD0 = 0x801c0000, 0x801e0000, 0x801a0000
CAMERA_SLOT = 5        # S_BTLD 0x80109170

class VmRef:
    def __init__(s, code_dir, camera_script, slots_json):
        c = s.cpu = Cpu()
        for base, name in ((MAIN_BASE, 'MAIN.bin'), (SLOT1, 'BTTL.bin'), (SLOT2, 'S_EFFE.bin')):
            c.load(base, open(os.path.join(code_dir, name), 'rb').read())
        for a in BOOT_IDENTITY: c.load(a, IDENTITY)
        for k, v in json.load(open(slots_json)).items(): c.ww(FUNCS + 4 * int(k), v)   # MAIN's boot registration
        for i in range(72): c.ww(STATES + 4 * i, SENTINEL)
        c.hooks[0xa0] = s._bios_a
        c.hooks[0x80037490] = lambda c: c.r.__setitem__(2, s.frames & 0xffffffff)   # VSync(-1): the frame counter
        c.hooks[0x801115ec] = s._effect_pos                                             # call 544: no effects
        s.frames = 0
        c.call(0x800dabec); c.call(0x8003f8f0, 320)
        # the camera script in slot 0, laid out as MAIN 0x80015918 / 0x80015bb8 would
        c.load(CODE, camera_script)
        s._state(CAMERA_SLOT, 0, CODE, CODE + struct.unpack_from('<I', camera_script, 0)[0], flags=0x080d0000)
        s.var_set(44, -1)
    def _bios_a(s, c):
        if c.r[9] in (0x0e, 0x0f): c.r[2] = abs(s32(c.r[4])) & 0xffffffff
        else: raise NotImplementedError('BIOS A(0x%02x)' % c.r[9])
    def _effect_pos(s, c):
        ctx = c.r[4]
        for k in (2, 3, 4): c.ww(c.rw(ctx + 0x20 + 4 * k), 0)
        c.r[2] = 0
    def _state(s, slot, owner, base, resume, flags):
        c = s.cpu; st = STATE0 + 0x200 * slot
        c.load(st, bytes(0x200))
        c.ww(st, owner); c.ww(st + 0x14, base); c.ww(st + 0x18, resume)
        c.ww(st + 0x44, slot)
        for k in range(1, 7): c.ww(st + 0x44 + 4 * k, 0xffffffff)
        c.ww(st + 0x60, flags)
        for k in range(8, 25): c.ww(st + 0x44 + 4 * k, 0xffffffff)
        c.ww(STATES + 4 * slot, st)
    def add_bent(s, slot, pos, stats, joints, ident=0):
        """A combatant's battle record: stats (shorts at +4), position (+0x174), joints (+0x14c table, +0x1e0 count)."""
        c = s.cpu; rec = RECORD0 + 0x800 * slot
        c.load(rec, bytes(0x800))
        for n, v in stats.items(): c.wh(rec + 4 + 2 * n, v)
        for k in range(3): c.ww(rec + 0x174 + 4 * k, pos[k])
        c.ww(rec + 0x14c, rec + 0x400); c.wh(rec + 0x1e0, len(joints)); c.wh(rec + 0x272, ident)   # joint table clear of the record
        for i, j in enumerate(joints):
            for k in range(3): c.ww(rec + 0x400 + 0x50 * i + 0x18 + 4 * k, j[k])
        s._state(slot, rec, 0, 0, flags=0x080f0000)
    def move_bent(s, slot, pos):
        rec = RECORD0 + 0x800 * slot
        for k in range(3): s.cpu.ww(rec + 0x174 + 4 * k, pos[k])
    def var_addr(s, n, k=0): return s.cpu.rw(VARS + 4 * n) + 4 * k
    def var_set(s, n, v, k=0): s.cpu.ww(s.var_addr(n, k), v)
    def var_get(s, n, k=0): return s32(s.cpu.rw(s.var_addr(n, k)))
    def frame(s):
        s.cpu.call(0x80015f6c)      # every script slot, once
        s.cpu.call(0x800d8f10)      # the camera
        s.frames += 1
    def camera_script_state(s):
        c = s.cpu; st = STATE0 + 0x200 * CAMERA_SLOT
        return [s32(c.rw(st + 0x44 + 4 * k)) for k in range(33)], (c.rw(st + 0x18) - CODE) // 4
