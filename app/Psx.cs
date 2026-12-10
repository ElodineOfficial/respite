// The PlayStation the recompiled battle code runs on: CPU registers, 2 MB of RAM and the scratchpad, and the GTE
// (the geometry coprocessor). PsxCode.g.cs holds the game's own functions, translated from MAIN and BTTL by
// research/battle/recompile.py; this file is the hardware they expect. The GTE follows the PlayStation's documented
// behaviour (register quirks, saturation and flags, the UNR division) and is checked against the emulated original
// with research/battle/test_port.py.
using System;
using System.IO;

internal sealed class Psx {
    internal readonly uint[] R = new uint[32];
    internal uint Hi, Lo;
    internal readonly byte[] Ram = new byte[0x200000];
    internal readonly byte[] Scratch = new byte[0x400];
    internal readonly Gte Gte = new Gte();
    // the one routine replaced by the host: BIOS abs()

    // ---- memory (KUSEG / KSEG0 / KSEG1 mirrors of RAM, and the scratchpad)
    byte[] Where(uint a, out int o) {
        if (a >= 0x1f800000u && a < 0x1f800400u) { o = (int)(a - 0x1f800000u); return Scratch; }
        uint p = a & 0x1fffffffu;
        if (p < 0x800000u) { o = (int)(p & 0x1fffff); return Ram; }
        throw new InvalidOperationException("memory access at 0x" + a.ToString("x8"));
    }
    // the hardware's registers (0x1f801000-0x1f802fff: interrupts, DMA, timers, CD, GPU, MDEC, SPU): the host's
    static bool IsIo(uint a) { uint p = a & 0x1fffffffu; return p >= 0x1f801000u && p < 0x1f803000u; }
    internal Func<uint, int, uint> IoRead;          // (physical address, bytes) -> value
    internal Action<uint, int, uint> IoWrite;
    uint Io(uint a, int n) { if (IoRead == null) throw new InvalidOperationException("hardware read at 0x" + a.ToString("x8")); return IoRead(a & 0x1fffffffu, n); }
    void Io(uint a, int n, uint v) { if (IoWrite == null) throw new InvalidOperationException("hardware write at 0x" + a.ToString("x8")); IoWrite(a & 0x1fffffffu, n, v); }
    internal uint Read8(uint a) { if (IsIo(a)) return Io(a, 1); int o; var b = Where(a, out o); return b[o]; }
    internal uint Read16(uint a) { if (IsIo(a)) return Io(a, 2); int o; var b = Where(a, out o); return (uint)(b[o] | b[o + 1] << 8); }
    internal uint Read32(uint a) { if (IsIo(a)) return Io(a, 4); int o; var b = Where(a, out o); return (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24); }
    internal void Write8(uint a, uint v) { if (IsIo(a)) { Io(a, 1, v); return; } int o; var b = Where(a, out o); b[o] = (byte)v; }
    internal void Write16(uint a, uint v) { if (IsIo(a)) { Io(a, 2, v); return; } int o; var b = Where(a, out o); b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
    internal void Write32(uint a, uint v) { if (IsIo(a)) { Io(a, 4, v); return; } int o; var b = Where(a, out o); b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
    internal void Load(uint a, byte[] data) { int o; var b = Where(a, out o); Buffer.BlockCopy(data, 0, b, o, data.Length); }
    internal uint Lwl(uint a, uint old) { int sh = (int)(a & 3); uint m = Read32(a & ~3u); return (old & (0x00ffffffu >> (8 * sh))) | (m << (8 * (3 - sh))); }
    internal uint Lwr(uint a, uint old) { int sh = (int)(a & 3); uint m = Read32(a & ~3u); return sh == 0 ? m : (old & (0xffffff00u << (8 * (3 - sh)))) | (m >> (8 * sh)); }
    internal void Swl(uint a, uint v) { int sh = (int)(a & 3); uint m = Read32(a & ~3u); Write32(a & ~3u, sh == 3 ? v : (m & (0xffffff00u << (8 * sh))) | (v >> (8 * (3 - sh)))); }
    internal void Swr(uint a, uint v) { int sh = (int)(a & 3); uint m = Read32(a & ~3u); Write32(a & ~3u, sh == 0 ? v : (m & (0x00ffffffu >> (8 * (3 - sh)))) | (v << (8 * sh))); }

    // ---- multiply / divide, with the R3000's results for division by zero
    internal void Mult(uint a, uint b) { long p = (long)(int)a * (int)b; Lo = (uint)p; Hi = (uint)(p >> 32); }
    internal void Multu(uint a, uint b) { ulong p = (ulong)a * b; Lo = (uint)p; Hi = (uint)(p >> 32); }
    internal void Div(uint a, uint b) {
        int x = (int)a, y = (int)b;
        if (y == 0) { Lo = x < 0 ? 1u : 0xffffffffu; Hi = a; }
        else if (x == int.MinValue && y == -1) { Lo = 0x80000000u; Hi = 0; }
        else { Lo = (uint)(x / y); Hi = (uint)(x % y); }
    }
    internal void Divu(uint a, uint b) { if (b == 0) { Lo = 0xffffffffu; Hi = a; } else { Lo = a / b; Hi = a % b; } }

    // ---- calls
    internal const uint StackTop = 0x801ffe00;
    internal void Call(uint fn, params uint[] args) {
        R[29] = StackTop; for (int i = 0; i < args.Length && i < 4; i++) R[4 + i] = args[i];
        for (int i = 4; i < args.Length; i++) Write32(StackTop + 16 + 4 * (uint)(i - 4), args[i]);
        R[31] = 0; CallIndirect(fn);
    }
    internal void CallIndirect(uint a) {
        if (Router != null) { Router(this, a); return; }
        if (a == 0x8002d210u) { BiosAbs(); return; }
        PsxCode.Run(this, a);
    }
    internal void BiosAbs() { int v = (int)R[4]; R[2] = (uint)(v < 0 ? -v : v); }

    // ---- the whole program (research/battle/recompile_battle.py): calls by address go through the Router, which
    // knows which overlay is in memory; the BIOS, system calls and the interrupt controls are the host's
    internal Action<Psx, uint> Router;
    internal Action<uint> Watch;   // called at each recompiled function's entry, when set (tracing)
    internal int Slot1, Slot2;   // what's loaded in the two overlay slots (PsxProgram.Overlay)
    internal void CallAt(uint a) { if (Router != null) Router(this, a); else CallIndirect(a); }
    internal Action<Psx, int> BiosCall;
    internal void Bios(int vector) {
        if (BiosCall == null) throw new InvalidOperationException("BIOS call " + vector.ToString("x2") + ":" + R[9].ToString("x2"));
        BiosCall(this, vector);
    }
    internal Action<Psx, uint> SyscallHandler;
    internal void Syscall(uint pc) { if (SyscallHandler == null) throw new InvalidOperationException("syscall at 0x" + pc.ToString("x8")); SyscallHandler(this, pc); }
    internal void Break(uint pc) { Trap(pc); }
    internal readonly uint[] Cop0 = new uint[32];
    internal uint Cop0Read(int r) { return Cop0[r]; }
    internal void Cop0Write(int r, uint v) { Cop0[r] = v; }
    internal void Rfe() { }
    // Interrupts: the recompiled code calls Poll at every jump target, and the host takes its interrupts there, as the
    // hardware would between two instructions
    internal long Polls, NextIrq = long.MaxValue;
    internal Action<Psx> Interrupt;
    internal void Poll() { if (++Polls >= NextIrq && Interrupt != null) Interrupt(this); }
    internal void Trap(uint pc) { throw new InvalidOperationException("the game's code stopped itself (break) at 0x" + pc.ToString("x8")); }
    internal void BadJump(uint a) { throw new InvalidOperationException("jump to 0x" + a.ToString("x8") + ", which isn't recompiled"); }
}

// The GTE. Registers: 32 data (vectors, screen XY/Z FIFOs, IR, MAC...), 32 control (rotation, translation, light
// matrices, screen offset, H, flags). Only the commands the battle code uses are implemented; any other throws.
internal sealed class Gte {
    internal readonly uint[] D = new uint[32], C = new uint[32];
    static int S16(uint v) { return (short)(v & 0xffff); }
    internal uint ReadData(int r) {
        switch (r) {
            case 1: case 3: case 5: case 8: case 9: case 10: case 11: return (uint)S16(D[r]);
            case 7: case 16: case 17: case 18: case 19: return D[r] & 0xffff;
            case 15: return D[14];
            case 28: case 29: return Clamp5(D[9]) | Clamp5(D[10]) << 5 | Clamp5(D[11]) << 10;
            case 31: {
                uint v = D[30]; if ((v & 0x80000000u) != 0) v = ~v;
                int n = 0; for (int i = 31; i >= 0 && ((v >> i) & 1) == 0; i--) n++;
                return (uint)n;
            }
            default: return D[r];
        }
    }
    static uint Clamp5(uint v) { int x = S16(v) >> 7; return (uint)(x < 0 ? 0 : x > 0x1f ? 0x1f : x); }
    internal void WriteData(int r, uint v) {
        switch (r) {
            case 15: D[12] = D[13]; D[13] = D[14]; D[14] = v; D[15] = v; return;
            case 28: D[28] = v & 0x7fff; D[9] = (v & 0x1f) << 7; D[10] = ((v >> 5) & 0x1f) << 7; D[11] = ((v >> 10) & 0x1f) << 7; return;
            case 29: case 31: return;
            default: D[r] = v; return;
        }
    }
    internal uint ReadControl(int r) {
        uint v = C[r];
        if (r == 4 || r == 12 || r == 20 || r == 26 || r == 27 || r == 29 || r == 30) return (uint)S16(v);
        if (r == 31) { uint f = v & 0x7ffff000u; if ((f & 0x7f87e000u) != 0) f |= 0x80000000u; return f; }
        return v;
    }
    internal void WriteControl(int r, uint v) { C[r] = r == 31 ? v & 0x7ffff000u : v; }

    int[,] Mat(int b) {
        return new int[,] { { S16(C[b]), S16(C[b] >> 16), S16(C[b + 1]) },
                            { S16(C[b + 1] >> 16), S16(C[b + 2]), S16(C[b + 2] >> 16) },
                            { S16(C[b + 3]), S16(C[b + 3] >> 16), S16(C[b + 4]) } };
    }
    int[] Vec(int i) {
        if (i == 3) return new[] { S16(D[9]), S16(D[10]), S16(D[11]) };
        return new[] { S16(D[2 * i]), S16(D[2 * i] >> 16), S16(D[2 * i + 1]) };
    }
    void Flag(int bit) { C[31] |= 1u << bit; }
    long SetMac(int i, long v, int sf) {
        if (v > 0x7ffffffffffL) Flag(31 - i); else if (v < -0x80000000000L) Flag(28 - i);
        v >>= 12 * sf; D[24 + i] = (uint)v; return v;
    }
    void SetIr(int i, long v, int lm) {
        long lo = lm != 0 ? 0 : -0x8000;
        if (v < lo) { v = lo; Flag(25 - i); } else if (v > 0x7fff) { v = 0x7fff; Flag(25 - i); }
        D[8 + i] = (uint)v;
    }
    void SetMac0(long v) { if (v > 0x7fffffffL) Flag(16); else if (v < -0x80000000L) Flag(15); D[24] = (uint)v; }
    void PushZ(long z) {
        if (z < 0) { z = 0; Flag(18); } else if (z > 0xffff) { z = 0xffff; Flag(18); }
        D[16] = D[17]; D[17] = D[18]; D[18] = D[19]; D[19] = (uint)z;
    }
    static readonly byte[] Unr = BuildUnr();
    static byte[] BuildUnr() {   // the GTE's reciprocal table, as the hardware defines it
        var t = new byte[0x101];
        for (int i = 0; i < 0x101; i++) t[i] = (byte)Math.Max(0, (0x40000 / (i + 0x100) + 1) / 2 - 0x101);
        return t;
    }
    long Divide(uint h, uint sz3) {
        if (h < sz3 * 2) {
            int z = 0; while (z < 16 && ((sz3 << z) & 0x8000) == 0) z++;
            long n = (long)h << z, d = (long)sz3 << z;
            long u = Unr[(d - 0x7fc0) >> 7] + 0x101;
            d = (0x2000080 - d * u) >> 8;
            d = (0x0000080 + d * u) >> 8;
            return Math.Min(0x1ffff, (n * d + 0x8000) >> 16);
        }
        Flag(17); return 0x1ffff;
    }
    void Rtp(int i, int sf, int lm, bool last) {
        var R = Mat(0); var V = Vec(i);
        long[] T = { (int)C[5], (int)C[6], (int)C[7] };
        long[] m = new long[3]; long[] raw = new long[3];
        for (int k = 0; k < 3; k++) { raw[k] = (T[k] << 12) + (long)R[k, 0] * V[0] + (long)R[k, 1] * V[1] + (long)R[k, 2] * V[2]; m[k] = SetMac(k + 1, raw[k], sf); }
        SetIr(1, m[0], lm); SetIr(2, m[1], lm);
        long lo = lm != 0 ? 0 : -0x8000; D[11] = (uint)Math.Max(lo, Math.Min(0x7fff, m[2]));
        long z = raw[2] >> 12; if (z < -0x8000 || z > 0x7fff) Flag(22);
        PushZ(z);
        long q = Divide(C[26] & 0xffff, D[19]);
        long x = q * S16(D[9]) + (int)C[24], y = q * S16(D[10]) + (int)C[25];
        SetMac0(x); long sx = x >> 16; SetMac0(y); long sy = y >> 16;
        if (sx < -0x400) { sx = -0x400; Flag(14); } else if (sx > 0x3ff) { sx = 0x3ff; Flag(14); }
        if (sy < -0x400) { sy = -0x400; Flag(13); } else if (sy > 0x3ff) { sy = 0x3ff; Flag(13); }
        D[12] = D[13]; D[13] = D[14]; D[14] = ((uint)sy & 0xffff) << 16 | ((uint)sx & 0xffff); D[15] = D[14];
        if (last) { long p = q * S16(C[27]) + (int)C[28]; SetMac0(p); D[8] = (uint)Math.Max(0, Math.Min(0x1000, p >> 12)); }
    }
    internal void Command(uint op) {
        C[31] = 0;
        int f = (int)(op & 0x3f), sf = (int)((op >> 19) & 1), lm = (int)((op >> 10) & 1);
        switch (f) {
            case 0x01: Rtp(0, sf, lm, true); break;
            case 0x30: Rtp(0, sf, lm, false); Rtp(1, sf, lm, false); Rtp(2, sf, lm, true); break;
            case 0x06: {
                int x0 = S16(D[12]), y0 = S16(D[12] >> 16), x1 = S16(D[13]), y1 = S16(D[13] >> 16), x2 = S16(D[14]), y2 = S16(D[14] >> 16);
                SetMac0((long)x0 * y1 + (long)x1 * y2 + (long)x2 * y0 - (long)x0 * y2 - (long)x1 * y0 - (long)x2 * y1); break;
            }
            case 0x0c: {
                var R = Mat(0); var ir = Vec(3); long d0 = R[0, 0], d1 = R[1, 1], d2 = R[2, 2];
                long[] m = { d1 * ir[2] - d2 * ir[1], d2 * ir[0] - d0 * ir[2], d0 * ir[1] - d1 * ir[0] };
                for (int k = 0; k < 3; k++) SetIr(k + 1, SetMac(k + 1, m[k], sf), lm);
                break;
            }
            case 0x12: {
                int mx = (int)((op >> 17) & 3), v = (int)((op >> 15) & 3), cv = (int)((op >> 13) & 3);
                if (mx == 3 || cv == 2) throw new InvalidOperationException("GTE MVMVA form not implemented: 0x" + op.ToString("x8"));
                var M = Mat(new[] { 0, 8, 16 }[mx]); var V = Vec(v);
                for (int k = 0; k < 3; k++) {
                    long t = cv == 3 ? 0 : (int)C[new[] { 5, 13, 21 }[cv] + k];
                    SetIr(k + 1, SetMac(k + 1, (t << 12) + (long)M[k, 0] * V[0] + (long)M[k, 1] * V[1] + (long)M[k, 2] * V[2], sf), lm);
                }
                break;
            }
            case 0x28: { var ir = Vec(3); for (int k = 0; k < 3; k++) SetIr(k + 1, SetMac(k + 1, (long)ir[k] * ir[k], sf), lm); break; }
            case 0x2d: case 0x2e: {
                long zsf = S16(f == 0x2d ? C[29] : C[30]);
                long sz = f == 0x2d ? (long)D[17] + D[18] + D[19] : (long)D[16] + D[17] + D[18] + D[19];
                long mm = zsf * sz; SetMac0(mm); long z = mm >> 12;
                if (z < 0) { z = 0; Flag(18); } else if (z > 0xffff) { z = 0xffff; Flag(18); }
                D[7] = (uint)z; break;
            }
            case 0x3d: case 0x3e: {
                long ir0 = S16(D[8]); var ir = Vec(3);
                for (int k = 0; k < 3; k++) {
                    long b = f == 0x3e ? (long)(int)D[25 + k] << (12 * sf) : 0;
                    SetIr(k + 1, SetMac(k + 1, b + ir0 * ir[k], sf), lm);
                }
                break;
            }
            default: throw new InvalidOperationException("GTE command not implemented: 0x" + op.ToString("x8"));
        }
    }
}
