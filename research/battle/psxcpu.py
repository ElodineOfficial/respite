"""A small PlayStation CPU (MIPS R3000A) and GTE, enough to run the game's own battle code here and record what it
does. It's the reference the C# port is checked against: the original machine code, executed.

    cpu = Cpu(); cpu.load(0x80010000, main_bin); cpu.load(0x800c6688, bttl_bin)
    cpu.call(0x800d8f10)            # run one original function to its return

Integer core with load delays; GTE (COP2) data and control registers with their read/write quirks, and the
commands RTPS, RTPT, NCLIP, OP, MVMVA, SQR, AVSZ3, AVSZ4, GPF, GPL. Anything else raises, so a gap can't pass
silently. Specification: the PlayStation's documented behaviour (psx-spx), nothing from another port.
"""
import struct

RAM_SIZE = 0x200000
RETURN = 0x8fff0000        # a return address no game code lives at

def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v
def s32(v): v &= 0xffffffff; return v - 0x100000000 if v & 0x80000000 else v

class Unimplemented(Exception): pass

class Gte:
    def __init__(s):
        s.d = [0] * 32; s.c = [0] * 32
    # ---- register access (mfc2 / cfc2 / mtc2 / ctc2, lwc2 / swc2)
    def read_d(s, r):
        d = s.d
        if r in (1, 3, 5, 8, 9, 10, 11): return s16(d[r]) & 0xffffffff
        if r in (7, 16, 17, 18, 19): return d[r] & 0xffff
        if r == 15: return d[14] & 0xffffffff
        if r in (28, 29):
            c = lambda v: max(0, min(0x1f, s16(v) >> 7))
            return c(d[9]) | (c(d[10]) << 5) | (c(d[11]) << 10)
        if r == 31:
            v = d[30] & 0xffffffff
            if v & 0x80000000: v = ~v & 0xffffffff
            n = 0
            for i in range(31, -1, -1):
                if v >> i & 1: break
                n += 1
            return n if v else 32
        return d[r] & 0xffffffff
    def write_d(s, r, v):
        v &= 0xffffffff; d = s.d
        if r == 15: d[12], d[13], d[14] = d[13], d[14], v; d[15] = v; return
        if r == 28:
            d[28] = v & 0x7fff; d[9] = (v & 0x1f) << 7; d[10] = ((v >> 5) & 0x1f) << 7; d[11] = ((v >> 10) & 0x1f) << 7; return
        if r == 29 or r == 31: return
        d[r] = v
    def read_c(s, r):
        v = s.c[r]
        if r in (4, 12, 20, 26, 27, 29, 30): return s16(v) & 0xffffffff
        if r == 31:
            f = v & 0x7ffff000
            if f & 0x7f87e000: f |= 0x80000000
            return f
        return v & 0xffffffff
    def write_c(s, r, v):
        v &= 0xffffffff
        if r == 31: v &= 0x7ffff000
        s.c[r] = v
    # ---- helpers
    def mat(s, base):
        c = s.c
        return [[s16(c[base]), s16(c[base] >> 16), s16(c[base + 1])],
                [s16(c[base + 1] >> 16), s16(c[base + 2]), s16(c[base + 2] >> 16)],
                [s16(c[base + 3]), s16(c[base + 3] >> 16), s16(c[base + 4])]]
    def vec(s, i):
        if i == 3: return [s16(s.d[9]), s16(s.d[10]), s16(s.d[11])]
        return [s16(s.d[2 * i]), s16(s.d[2 * i] >> 16), s16(s.d[2 * i + 1])]
    def flag(s, bit): s.c[31] |= 1 << bit
    def mac(s, i, v):
        if v > 0x7ffffffffff: s.flag(31 - i)
        elif v < -0x80000000000: s.flag(28 - i)
        return v
    def setmac(s, i, v, sf):
        s.mac(i, v); v = v >> (12 * sf)
        s.d[24 + i] = v & 0xffffffff
        return v
    def setir(s, i, v, lm):
        lo = 0 if lm else -0x8000
        if v < lo: v = lo; s.flag(25 - i)
        elif v > 0x7fff: v = 0x7fff; s.flag(25 - i)
        s.d[8 + i] = v & 0xffffffff
    def setmac0(s, v):
        if v > 0x7fffffff: s.flag(16)
        elif v < -0x80000000: s.flag(15)
        s.d[24] = v & 0xffffffff
    def pushz(s, z):
        if z < 0: z = 0; s.flag(18)
        elif z > 0xffff: z = 0xffff; s.flag(18)
        s.d[16], s.d[17], s.d[18] = s.d[17], s.d[18], s.d[19]; s.d[19] = z
    def unr_div(s, h, sz3):
        # the GTE's UNR division, as specified (table-driven Newton-Raphson)
        if h < sz3 * 2:
            z = 0
            while z < 16 and not (sz3 << z) & 0x8000: z += 1
            n = h << z; d = sz3 << z
            u = UNR[(d - 0x7fc0) >> 7] + 0x101
            d = (0x2000080 - (d * u)) >> 8
            d = (0x0000080 + (d * u)) >> 8
            return min(0x1ffff, (n * d + 0x8000) >> 16)
        s.flag(17); return 0x1ffff
    def rtp(s, i, sf, lm, last):
        R = s.mat(0); V = s.vec(i); c = s.c
        T = [s32(c[5]), s32(c[6]), s32(c[7])]
        m = [s.setmac(k + 1, (T[k] << 12) + R[k][0] * V[0] + R[k][1] * V[1] + R[k][2] * V[2], sf) for k in range(3)]
        s.setir(0, m[0], lm); s.setir(1, m[1], lm)
        # IR3 saturation quirk: flag from the unshifted value when sf=0
        v3 = m[2]; lo = 0 if lm else -0x8000
        s.d[11] = max(lo, min(0x7fff, v3)) & 0xffffffff
        if not -0x8000 <= ((((T[2] << 12) + R[2][0] * V[0] + R[2][1] * V[1] + R[2][2] * V[2]) >> 12)) <= 0x7fff: s.flag(22)
        s.pushz(((T[2] << 12) + R[2][0] * V[0] + R[2][1] * V[1] + R[2][2] * V[2]) >> 12)
        q = s.unr_div(c[26] & 0xffff, s.d[19])
        ofx, ofy = s32(c[24]), s32(c[25])
        x = (q * s16(s.d[9]) + ofx); y = (q * s16(s.d[10]) + ofy)
        s.setmac0(x); sx = x >> 16
        s.setmac0(y); sy = y >> 16
        def clip(v, b):
            if v < -0x400: s.flag(b); return -0x400
            if v > 0x3ff: s.flag(b); return 0x3ff
            return v
        sx = clip(sx, 14); sy = clip(sy, 13)
        s.d[12], s.d[13] = s.d[13], s.d[14]; s.d[14] = ((sy & 0xffff) << 16) | (sx & 0xffff); s.d[15] = s.d[14]
        if last:
            p = q * s16(c[27]) + s32(c[28]); s.setmac0(p)
            s.d[8] = max(0, min(0x1000, p >> 12)) & 0xffffffff
    def command(s, op):
        s.c[31] = 0
        f = op & 0x3f; sf = (op >> 19) & 1; lm = (op >> 10) & 1
        d = s.d
        if f == 0x01: s.rtp(0, sf, lm, True)
        elif f == 0x30: s.rtp(0, sf, lm, False); s.rtp(1, sf, lm, False); s.rtp(2, sf, lm, True)
        elif f == 0x06:
            x0, y0 = s16(d[12]), s16(d[12] >> 16); x1, y1 = s16(d[13]), s16(d[13] >> 16); x2, y2 = s16(d[14]), s16(d[14] >> 16)
            s.setmac0(x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1)
        elif f == 0x0c:
            R = s.mat(0); ir = s.vec(3); D = [R[0][0], R[1][1], R[2][2]]
            m = [D[1] * ir[2] - D[2] * ir[1], D[2] * ir[0] - D[0] * ir[2], D[0] * ir[1] - D[1] * ir[0]]
            for k in range(3): s.setir(k + 1, s.setmac(k + 1, m[k], sf), lm)
        elif f == 0x12:
            mx = (op >> 17) & 3; v = (op >> 15) & 3; cv = (op >> 13) & 3
            if mx == 3 or cv == 2: raise Unimplemented('MVMVA mx=%d cv=%d' % (mx, cv))
            M = s.mat([0, 8, 16][mx]); V = s.vec(v)
            T = [0, 0, 0] if cv == 3 else [s32(s.c[[5, 13, 21][cv] + k]) for k in range(3)]
            for k in range(3): s.setir(k + 1, s.setmac(k + 1, (T[k] << 12) + M[k][0] * V[0] + M[k][1] * V[1] + M[k][2] * V[2], sf), lm)
        elif f == 0x28:
            ir = s.vec(3)
            for k in range(3): s.setir(k + 1, s.setmac(k + 1, ir[k] * ir[k], sf), lm)
        elif f in (0x2d, 0x2e):
            zsf = s16(s.c[29] if f == 0x2d else s.c[30])
            sz = d[17] + d[18] + d[19] if f == 0x2d else d[16] + d[17] + d[18] + d[19]
            m = zsf * sz; s.setmac0(m); z = m >> 12
            if z < 0: z = 0; s.flag(18)
            elif z > 0xffff: z = 0xffff; s.flag(18)
            d[7] = z
        elif f in (0x3d, 0x3e):
            ir0 = s16(d[8]); ir = s.vec(3)
            base = [s32(d[25 + k]) << (12 * sf) for k in range(3)] if f == 0x3e else [0, 0, 0]
            for k in range(3): s.setir(k + 1, s.setmac(k + 1, base[k] + ir0 * ir[k], sf), lm)
        else:
            raise Unimplemented('GTE command 0x%02x (op 0x%08x)' % (f, op))

UNR = [0xff, 0xfd, 0xfb, 0xf9, 0xf7, 0xf5, 0xf3, 0xf1, 0xef, 0xee, 0xec, 0xea, 0xe8, 0xe6, 0xe4, 0xe3, 0xe1, 0xdf, 0xdd, 0xdc,
       0xda, 0xd8, 0xd6, 0xd5, 0xd3, 0xd1, 0xd0, 0xce, 0xcd, 0xcb, 0xc9, 0xc8, 0xc6, 0xc5, 0xc3, 0xc1, 0xc0, 0xbe, 0xbd, 0xbb,
       0xba, 0xb8, 0xb7, 0xb5, 0xb4, 0xb2, 0xb1, 0xb0, 0xae, 0xad, 0xab, 0xaa, 0xa9, 0xa7, 0xa6, 0xa4, 0xa3, 0xa2, 0xa0, 0x9f,
       0x9e, 0x9c, 0x9b, 0x9a, 0x99, 0x97, 0x96, 0x95, 0x94, 0x92, 0x91, 0x90, 0x8f, 0x8d, 0x8c, 0x8b, 0x8a, 0x89, 0x87, 0x86,
       0x85, 0x84, 0x83, 0x82, 0x81, 0x7f, 0x7e, 0x7d, 0x7c, 0x7b, 0x7a, 0x79, 0x78, 0x77, 0x75, 0x74, 0x73, 0x72, 0x71, 0x70,
       0x6f, 0x6e, 0x6d, 0x6c, 0x6b, 0x6a, 0x69, 0x68, 0x67, 0x66, 0x65, 0x64, 0x63, 0x62, 0x61, 0x60, 0x5f, 0x5e, 0x5d, 0x5d,
       0x5c, 0x5b, 0x5a, 0x59, 0x58, 0x57, 0x56, 0x55, 0x54, 0x53, 0x53, 0x52, 0x51, 0x50, 0x4f, 0x4e, 0x4d, 0x4d, 0x4c, 0x4b,
       0x4a, 0x49, 0x48, 0x48, 0x47, 0x46, 0x45, 0x44, 0x43, 0x43, 0x42, 0x41, 0x40, 0x3f, 0x3f, 0x3e, 0x3d, 0x3c, 0x3c, 0x3b,
       0x3a, 0x39, 0x39, 0x38, 0x37, 0x36, 0x36, 0x35, 0x34, 0x33, 0x33, 0x32, 0x31, 0x31, 0x30, 0x2f, 0x2e, 0x2e, 0x2d, 0x2c,
       0x2c, 0x2b, 0x2a, 0x2a, 0x29, 0x28, 0x28, 0x27, 0x26, 0x26, 0x25, 0x24, 0x24, 0x23, 0x22, 0x22, 0x21, 0x20, 0x20, 0x1f,
       0x1e, 0x1e, 0x1d, 0x1d, 0x1c, 0x1b, 0x1b, 0x1a, 0x19, 0x19, 0x18, 0x18, 0x17, 0x16, 0x16, 0x15, 0x15, 0x14, 0x14, 0x13,
       0x12, 0x12, 0x11, 0x11, 0x10, 0x0f, 0x0f, 0x0e, 0x0e, 0x0d, 0x0d, 0x0c, 0x0c, 0x0b, 0x0a, 0x0a, 0x09, 0x09, 0x08, 0x08,
       0x07, 0x07, 0x06, 0x06, 0x05, 0x05, 0x04, 0x04, 0x03, 0x03, 0x02, 0x02, 0x01, 0x01, 0x00, 0x00, 0x00]

class Cpu:
    def __init__(s):
        s.ram = bytearray(RAM_SIZE); s.scratch = bytearray(0x400)
        s.r = [0] * 32; s.hi = s.lo = 0; s.pc = 0; s.gte = Gte()
        s.steps = 0; s.hooks = {}; s.probes = {}; s.watch = None; s.reads = None   # probes: look, then run on   # reads: a set to record data reads in
    # ---- memory
    def _where(s, a):
        a &= 0xffffffff
        if 0x1f800000 <= a < 0x1f800400: return s.scratch, a - 0x1f800000
        p = a & 0x1fffffff
        if p < 0x800000: return s.ram, p & (RAM_SIZE - 1)
        raise Unimplemented('memory access at 0x%08x (pc 0x%08x)' % (a, s.pc))
    def load(s, a, data): m, o = s._where(a); m[o:o + len(data)] = data
    def rb(s, a):
        if s.reads is not None: s.reads.add(a & ~3)
        m, o = s._where(a); return m[o]
    def rh(s, a):
        if s.reads is not None: s.reads.add(a & ~3)
        m, o = s._where(a); return m[o] | (m[o + 1] << 8)
    def rw(s, a):
        if s.reads is not None: s.reads.add(a & ~3)
        m, o = s._where(a); return struct.unpack_from('<I', m, o)[0]
    def wb(s, a, v):
        m, o = s._where(a); m[o] = v & 0xff
        if s.watch: s.watch(a, 1, v)
    def wh(s, a, v):
        m, o = s._where(a); struct.pack_into('<H', m, o, v & 0xffff)
        if s.watch: s.watch(a, 2, v)
    def ww(s, a, v):
        m, o = s._where(a); struct.pack_into('<I', m, o, v & 0xffffffff)
        if s.watch: s.watch(a, 4, v)
    def bytes(s, a, n): m, o = s._where(a); return bytes(m[o:o + n])
    # ---- running
    def call(s, fn, *args, sp=0x801ffe00, limit=5_000_000):
        """Run an original function: a0-a3 from args (extra args on the stack), until it returns."""
        r = s.r
        for i in range(32): pass
        r[29] = sp
        for i, v in enumerate(args[:4]): r[4 + i] = v & 0xffffffff
        for i, v in enumerate(args[4:]): s.ww(sp + 16 + 4 * i, v)
        r[31] = RETURN; s.pc = fn; s.run(limit)
        return r[2]
    def run(s, limit):
        r = s.r; pc = s.pc; npc = pc + 4
        ld_reg = 0; ld_val = 0
        steps = 0
        while pc != RETURN:
            if steps >= limit: raise Unimplemented('ran %d steps without returning (pc 0x%08x)' % (steps, pc))
            steps += 1
            if pc in s.probes: s.pc = pc; s.probes[pc](s)
            if pc in s.hooks:
                # a native stand-in for a routine: it gets the CPU, returns like jr ra
                s.pc = pc; s.hooks[pc](s)
                if ld_reg: r[ld_reg] = ld_val; ld_reg = 0
                pc = r[31]; npc = pc + 4; r[0] = 0; continue
            s.pc = pc
            m_, o_ = s._where(pc); w = struct.unpack_from('<I', m_, o_)[0]
            cur_pc = pc; pc = npc; npc = pc + 4
            op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31
            imm = w & 0xffff; simm = imm - 0x10000 if imm & 0x8000 else imm
            new_ld = 0; new_val = 0; wrote = 0
            if op == 0:
                rd = (w >> 11) & 31; sa = (w >> 6) & 31; f = w & 0x3f
                a = r[rs]; b = r[rt]
                if f == 0x00: v = (b << sa) & 0xffffffff; wrote = rd
                elif f == 0x02: v = b >> sa; wrote = rd
                elif f == 0x03: v = (s32(b) >> sa) & 0xffffffff; wrote = rd
                elif f == 0x04: v = (b << (a & 31)) & 0xffffffff; wrote = rd
                elif f == 0x06: v = b >> (a & 31); wrote = rd
                elif f == 0x07: v = (s32(b) >> (a & 31)) & 0xffffffff; wrote = rd
                elif f == 0x08: npc = a
                elif f == 0x09: v = pc + 4; wrote = rd; npc = a
                elif f == 0x10: v = s.hi; wrote = rd
                elif f == 0x11: s.hi = a
                elif f == 0x12: v = s.lo; wrote = rd
                elif f == 0x13: s.lo = a
                elif f == 0x18: p = s32(a) * s32(b); s.lo = p & 0xffffffff; s.hi = (p >> 32) & 0xffffffff
                elif f == 0x19: p = a * b; s.lo = p & 0xffffffff; s.hi = (p >> 32) & 0xffffffff
                elif f == 0x1a:
                    x, y = s32(a), s32(b)
                    if y == 0: s.lo = 1 if x < 0 else 0xffffffff; s.hi = a
                    elif x == -0x80000000 and y == -1: s.lo = 0x80000000; s.hi = 0
                    else:
                        q = abs(x) // abs(y); q = -q if (x < 0) != (y < 0) else q
                        s.lo = q & 0xffffffff; s.hi = (x - q * y) & 0xffffffff
                elif f == 0x1b:
                    if b == 0: s.lo = 0xffffffff; s.hi = a
                    else: s.lo = a // b; s.hi = a % b
                elif f in (0x20, 0x21): v = (a + b) & 0xffffffff; wrote = rd
                elif f in (0x22, 0x23): v = (a - b) & 0xffffffff; wrote = rd
                elif f == 0x24: v = a & b; wrote = rd
                elif f == 0x25: v = a | b; wrote = rd
                elif f == 0x26: v = a ^ b; wrote = rd
                elif f == 0x27: v = ~(a | b) & 0xffffffff; wrote = rd
                elif f == 0x2a: v = 1 if s32(a) < s32(b) else 0; wrote = rd
                elif f == 0x2b: v = 1 if a < b else 0; wrote = rd
                else: raise Unimplemented('SPECIAL 0x%02x at 0x%08x' % (f, cur_pc))
                if wrote: r[wrote] = v
            elif op == 1:
                a = s32(r[rs]); cond = a < 0 if (rt & 1) == 0 else a >= 0
                if rt & 0x10: r[31] = pc + 4; wrote = 31
                if cond: npc = (pc + (simm << 2)) & 0xffffffff
            elif op == 2: npc = (pc & 0xf0000000) | ((w & 0x3ffffff) << 2)
            elif op == 3: r[31] = pc + 4; wrote = 31; npc = (pc & 0xf0000000) | ((w & 0x3ffffff) << 2)
            elif op == 4:
                if r[rs] == r[rt]: npc = (pc + (simm << 2)) & 0xffffffff
            elif op == 5:
                if r[rs] != r[rt]: npc = (pc + (simm << 2)) & 0xffffffff
            elif op == 6:
                if s32(r[rs]) <= 0: npc = (pc + (simm << 2)) & 0xffffffff
            elif op == 7:
                if s32(r[rs]) > 0: npc = (pc + (simm << 2)) & 0xffffffff
            elif op in (8, 9): r[rt] = (r[rs] + simm) & 0xffffffff; wrote = rt
            elif op == 10: r[rt] = 1 if s32(r[rs]) < simm else 0; wrote = rt
            elif op == 11: r[rt] = 1 if r[rs] < (simm & 0xffffffff) else 0; wrote = rt
            elif op == 12: r[rt] = r[rs] & imm; wrote = rt
            elif op == 13: r[rt] = r[rs] | imm; wrote = rt
            elif op == 14: r[rt] = r[rs] ^ imm; wrote = rt
            elif op == 15: r[rt] = imm << 16; wrote = rt
            elif op == 16:
                pass   # COP0: cache/status writes don't matter here
            elif op == 18:
                if w & 0x02000000: s.gte.command(w)
                else:
                    sub = rs; rd = (w >> 11) & 31
                    if sub == 0: new_ld = rt; new_val = s.gte.read_d(rd)
                    elif sub == 2: new_ld = rt; new_val = s.gte.read_c(rd)
                    elif sub == 4: s.gte.write_d(rd, r[rt])
                    elif sub == 6: s.gte.write_c(rd, r[rt])
                    else: raise Unimplemented('COP2 move %d' % sub)
            else:
                a = (r[rs] + simm) & 0xffffffff
                if op == 0x20: new_ld = rt; v = s.rb(a); new_val = (v - 0x100 if v & 0x80 else v) & 0xffffffff
                elif op == 0x21: new_ld = rt; new_val = s16(s.rh(a)) & 0xffffffff
                elif op == 0x23: new_ld = rt; new_val = s.rw(a)
                elif op == 0x24: new_ld = rt; new_val = s.rb(a)
                elif op == 0x25: new_ld = rt; new_val = s.rh(a)
                elif op in (0x22, 0x26):
                    cur = ld_val if ld_reg == rt else r[rt]
                    al = a & ~3; m = s.rw(al); sh = a & 3
                    if op == 0x22: new_val = (cur & (0x00ffffff >> (8 * sh))) | ((m << (8 * (3 - sh))) & 0xffffffff)
                    else: new_val = (cur & ((0xffffff00 << (8 * (3 - sh))) & 0xffffffff)) | (m >> (8 * sh))
                    new_ld = rt
                elif op == 0x28: s.wb(a, r[rt])
                elif op == 0x29: s.wh(a, r[rt])
                elif op == 0x2b: s.ww(a, r[rt])
                elif op in (0x2a, 0x2e):
                    al = a & ~3; m = s.rw(al); sh = a & 3; v = r[rt]
                    if op == 0x2a: nv = (m & ((0xffffff00 << (8 * sh)) & 0xffffffff)) | (v >> (8 * (3 - sh)))
                    else: nv = (m & (0x00ffffff >> (8 * (3 - sh)))) | ((v << (8 * sh)) & 0xffffffff)
                    s.ww(al, nv)
                elif op == 0x32: s.gte.write_d(rt, s.rw(a))
                elif op == 0x3a: s.ww(a, s.gte.read_d(rt))
                else: raise Unimplemented('opcode 0x%02x at 0x%08x' % (op, cur_pc))
            # the load issued by the previous instruction lands now, unless this one wrote that register itself
            if ld_reg and ld_reg != wrote: r[ld_reg] = ld_val
            ld_reg, ld_val = new_ld, new_val
            r[0] = 0
        if ld_reg: r[ld_reg] = ld_val
        r[0] = 0; s.pc = pc; s.steps += steps
