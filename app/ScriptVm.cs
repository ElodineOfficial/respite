// The game's script interpreter, ported from its machine code (MAIN 0x80015f6c-0x8001734c; addresses below).
// Battles run their camera (DRGN1 file 401) on it; the party's and the monsters' scripts can follow.
//
// The model is the original's: 72 script slots run in order once a frame. A script's parameters are *locations*
// (its storage, another script's storage, a game variable, or a word of the script itself, which scripts do
// rewrite), so every instruction reads and writes through them exactly as the original's pointers do.
using System;
using System.Collections.Generic;

internal struct ScriptRef {
    internal readonly int[] A; internal readonly int I;
    internal ScriptRef(int[] a, int i) { A = a; I = i; }
    internal int Value { get { return A[I]; } set { A[I] = value; } }
}

internal sealed class ScriptState {
    // the state struct, as MAIN 0x80015918 lays it out: +0x14 code base, +0x18 resume point, +0x1c..0x40 the
    // gosub stack (10 deep), +0x44 storage (stor[0] = own slot, stor[5] parent, stor[6] child, stor[7] flags)
    internal int[] Code; internal int Base, Resume;
    internal readonly int[] Stack = new int[10];
    internal readonly int[] Stor = new int[64];
    internal object Owner;   // what the original's +0x00 points at: a combatant, an effect, or nothing
    internal int Flags { get { return Stor[7]; } set { Stor[7] = value; } }
}

internal sealed class ScriptVm {
    internal const int Slots = 72;
    internal readonly ScriptState[] States = new ScriptState[Slots];
    readonly ScriptState none = new ScriptState();   // the original's empty-slot sentinel (0x800bc0c0)
    internal readonly Func<ScriptVm, int, ScriptRef[], int, int>[] Functions = new Func<ScriptVm, int, ScriptRef[], int, int>[1024];
    internal readonly Dictionary<int, int[]> Vars = new Dictionary<int, int[]>();
    internal Func<int> Random;          // MAIN 0x800133ac (see RandomNumber)
    internal Func<int, int> Sqrt;       // MAIN 0x80021fc4
    internal Func<int, int, int> Atan2; // MAIN 0x80040b90
    internal Func<int, int> Sin, Cos;   // MAIN's table at 0x80054d0c
    int allocCursor;                    // MAIN 0x8004de4c: where the search for a free slot resumes
    internal Action<int, int, ScriptRef[], int> OpTrace;   // research: slot, instruction (word index), its parameters, count

    internal ScriptState State(int i) { return i >= 0 && i < Slots && States[i] != null ? States[i] : none; }
    internal int[] Var(int n) { int[] v; if (!Vars.TryGetValue(n, out v)) Vars[n] = v = new int[512]; return v; }
    internal int this[int n] { get { return Var(n)[0]; } set { Var(n)[0] = value; } }

    // ---- slots (MAIN 0x80015800 find, 0x80015918 allocate, 0x80015bb8 load, 0x80015c20 / 0x80015c9c free)
    internal int FindFree() {
        allocCursor++; if (allocCursor >= Slots) allocCursor = 9;
        for (int i = allocCursor; i < Slots; i++) if (States[i] == null) { allocCursor = i; return i; }
        for (int i = 9; i < allocCursor; i++) if (States[i] == null) { allocCursor = i; return i; }
        return -1;
    }
    internal ScriptState Allocate(int i, object owner) {
        var s = new ScriptState { Owner = owner };
        s.Stor[0] = i; for (int k = 1; k <= 6; k++) s.Stor[k] = -1;
        s.Flags = 0x080f0000;
        for (int k = 8; k <= 24; k++) s.Stor[k] = -1;
        States[i] = s; return s;
    }
    internal void Load(int i, int[] code, int entry) {   // 0x80015bb8: entry points are byte offsets in the header
        var s = States[i]; s.Code = code; s.Base = 0; s.Flags &= ~0x20000; s.Resume = code[entry] / 4;
    }
    internal void Free(int i) {   // 0x80015c20 (the owner's own clean-up is the host's business)
        States[i] = null;
    }
    internal void FreeChildren(int i) {   // 0x80015c9c
        var s = States[i]; int c = s.Stor[6];
        while (c >= 0) { int next = States[c].Stor[6]; Free(c); c = next; }
        s.Stor[6] = -1; s.Flags &= unchecked((int)0xffdfffff);
    }
    int Fork(int i) {   // 0x80015d74: the script's current activity moves to a new child slot
        var p = States[i]; int c = FindFree(); if (c < 0) return -1;
        var ch = Allocate(c, null);
        ch.Flags = p.Flags | 0x100000; p.Flags |= 0x200000;
        Array.Copy(p.Stor, 8, ch.Stor, 8, 25);
        ch.Stor[5] = i; ch.Stor[6] = p.Stor[6]; p.Stor[6] = c;
        ch.Code = p.Code; ch.Base = p.Base; ch.Resume = p.Resume;
        return c;
    }
    int Consume(int i) {   // 0x80015e68: take the forked activity back; returns where it was
        var s = States[i]; int c = s.Stor[6];
        if (c < 0) return 0;
        var ch = States[c];
        if ((ch.Flags & 0x200000) != 0) { s.Flags |= 0x200000; s.Stor[6] = ch.Stor[6]; States[ch.Stor[6]].Stor[5] = i; }
        else { s.Stor[6] = -1; s.Flags &= unchecked((int)0xffdfffff); }
        Array.Copy(ch.Stor, 8, s.Stor, 8, 25);
        s.Code = ch.Code; s.Base = ch.Base; int resume = ch.Resume;
        Free(c);
        return resume;
    }

    // ---- one frame: every slot in order (MAIN 0x80015f6c)
    internal void Tick() {
        for (int i = 0; i < Slots; i++) {
            var s = States[i];
            if (s == null || (s.Flags & 0x120000) != 0) continue;
            int start = Run(i, s);
            if (States[i] == s) s.Resume = start;
        }
    }

    // compare (MAIN 0x8001664c and its table at 0x80010300)
    static bool Compare(int a, int b, int op) {
        switch (op) {
            case 0: return a <= b; case 1: return a < b; case 2: return a == b; case 3: return a != b;
            case 4: return a > b; case 5: return a >= b; case 6: return (a & b) != 0; case 7: return (a & b) == 0;
            default: return false;
        }
    }
    static int Div(int a, int b) { if (b == 0) return a < 0 ? 1 : -1; if (a == int.MinValue && b == -1) return int.MinValue; return a / b; }
    static int Mod(int a, int b) { if (b == 0) return a; if (a == int.MinValue && b == -1) return 0; return a % b; }

    // runs script i until it yields, rewinds or stops; returns where it starts next frame
    int Run(int index, ScriptState s) {
        int[] code = s.Code; int cursor = s.Resume; var p = new ScriptRef[10];
        while (true) {
            int opStart = cursor;
            int w = code[cursor++];
            int op = w & 0xff, n = (w >> 8) & 0xff, opParam = (int)((uint)w >> 16);
            for (int k = 0; k < n && k < 10; k++) p[k] = Param(s, code, opStart, ref cursor);
            if (OpTrace != null) OpTrace(index, opStart, p, n);
            int result = Execute(index, s, code, op, opParam, p, opStart, ref cursor);
            if (result == 0) continue;
            if (result == 1) return cursor;
            return opStart;
        }
    }

    // parameter kinds (MAIN 0x80016050-0x80016580)
    ScriptRef Param(ScriptState s, int[] code, int op, ref int cursor) {
        int at = cursor; int w = code[cursor++];
        int kind = (int)((uint)w >> 24), c0 = w & 0xff, c1 = (w >> 8) & 0xff, c2 = (w >> 16) & 0xff;
        int s16 = (short)(w & 0xffff);
        switch (kind) {
            case 0x01: cursor++; return new ScriptRef(code, at + 1);
            case 0x02: return new ScriptRef(s.Stor, c0);
            case 0x03: return new ScriptRef(State(State(s.Stor[c0]).Stor[c1]).Stor, c2);
            case 0x04: return new ScriptRef(State(s.Stor[c0]).Stor, c1 + s.Stor[c2]);
            case 0x05: return new ScriptRef(Var(c0), 0);
            case 0x06: return new ScriptRef(Var(c0 + s.Stor[c1]), 0);
            case 0x07: return new ScriptRef(Var(c0), s.Stor[c1]);
            case 0x08: return new ScriptRef(Var(c0 + s.Stor[c1]), s.Stor[c2]);
            case 0x09: return new ScriptRef(code, op + s16);
            case 0x0a: return new ScriptRef(code, op + s16 + s.Stor[c2]);
            case 0x0b: { int b = op + s16; return new ScriptRef(code, b + code[b + s.Stor[c2]]); }
            case 0x0c: { int b = cursor++; return new ScriptRef(code, b + code[b + s.Stor[c0]] + s.Stor[c1]); }
            case 0x0d: return new ScriptRef(State(s.Stor[c0]).Stor, c1 + c2);
            case 0x0e: return new ScriptRef(Var(c0 + c1), 0);
            case 0x0f: return new ScriptRef(Var(c0), c1);
            case 0x10: return new ScriptRef(Var(c0 + s.Stor[c1]), c2);
            case 0x11: return new ScriptRef(Var(c0 + c1), s.Stor[c2]);
            case 0x12: return new ScriptRef(Var(c0 + c1), c2);
            case 0x13: return new ScriptRef(code, op + s16 + c2);
            case 0x14: { int b = op + s16; return new ScriptRef(code, b + code[b + c2]); }
            case 0x15: { int b = cursor++; return new ScriptRef(code, b + code[b + s.Stor[c0]] + c1); }
            case 0x16: { int b = cursor++; return new ScriptRef(code, b + code[b + c0] + s.Stor[c1]); }
            case 0x17: { int b = cursor++; return new ScriptRef(code, b + code[b + c0] + c1); }
            default: return new ScriptRef(code, at);   // kind 0 and 0x18 up: the word itself, as a value
        }
    }

    void Push(ScriptState s, int ret) { for (int k = 9; k > 0; k--) s.Stack[k] = s.Stack[k - 1]; s.Stack[0] = ret; }

    // the opcode table (MAIN 0x8004e098). 0 continue, 1 yield (resume at the next op), 2 rewind (retry this op)
    int Execute(int index, ScriptState s, int[] code, int op, int opParam, ScriptRef[] p, int opStart, ref int cursor) {
        switch (op) {
            case 0: return 1;                                                       // yield 0x800166d0
            case 1: return 2;                                                       // rewind 0x800166d8
            case 2: { int v = p[0].Value; if (v == 0) return 0; p[0].Value = v - 1; return 2; }   // wait 0x800166e0
            case 3: return Compare(p[0].Value, p[1].Value, opParam) ? 0 : 2;        // wait until 0x8001670c
            case 4: return Compare(0, p[0].Value, opParam) ? 0 : 2;                 // 0x80016744
            case 8: p[1].Value = p[0].Value; return 0;                              // mov 0x80016774
            case 9: { int v = p[0].Value; p[1].Value = v; p[0].Value = v; return 0; }   // 0x80016790
            case 10: {                                                              // memcpy 0x800167bc
                int count = (p[0].Value << 2) >> 2; var src = p[1]; var dst = p[2];
                bool forward = src.A != dst.A || dst.I < src.I;
                if (src.A == dst.A && dst.I == src.I) return 0;
                if (forward) for (int k = 0; k < count; k++) dst.A[dst.I + k] = src.A[src.I + k];
                else for (int k = count - 1; k >= 0; k--) dst.A[dst.I + k] = src.A[src.I + k];
                return 0;
            }
            case 12: p[0].Value = 0; return 0;                                      // 0x80016854
            case 16: p[1].Value &= p[0].Value; return 0;                            // and
            case 17: p[1].Value |= p[0].Value; return 0;                            // or
            case 18: p[1].Value ^= p[0].Value; return 0;                            // xor
            case 19: p[2].Value = (p[2].Value & p[0].Value) | p[1].Value; return 0; // 0x800168d4
            case 20: p[0].Value = ~p[0].Value; return 0;                            // not
            case 21: p[1].Value <<= p[0].Value & 31; return 0;                      // shl (sllv)
            case 22: p[1].Value >>= p[0].Value & 31; return 0;                      // shr (srav)
            case 24: p[1].Value += p[0].Value; return 0;                            // add
            case 25: p[1].Value -= p[0].Value; return 0;                            // sub
            case 26: p[1].Value = p[0].Value - p[1].Value; return 0;                // sub, reversed
            case 27: p[0].Value++; return 0;
            case 28: p[0].Value--; return 0;
            case 29: p[0].Value = -p[0].Value; return 0;
            case 30: if (p[0].Value < 0) p[0].Value = -p[0].Value; return 0;
            case 32: p[1].Value = p[1].Value * p[0].Value; return 0;                // mul (low word)
            case 33: p[1].Value = Div(p[1].Value, p[0].Value); return 0;
            case 34: p[1].Value = Div(p[0].Value, p[1].Value); return 0;
            case 35: case 43: p[1].Value = Mod(p[1].Value, p[0].Value); return 0;
            case 36: case 44: p[1].Value = Mod(p[0].Value, p[1].Value); return 0;
            case 40: p[1].Value = ((p[1].Value >> 4) * (p[0].Value >> 4)) >> 4; return 0;   // 0x80016b2c
            case 41: p[1].Value = Div(p[1].Value << 4, p[0].Value) << 8; return 0;          // 0x80016b5c
            case 42: p[1].Value = Div(p[0].Value << 4, p[1].Value) << 8; return 0;          // 0x80016b8c
            case 48: p[1].Value = Sqrt(p[0].Value); return 0;                              // 0x80016bbc
            case 49: p[1].Value = (int)((uint)(p[0].Value * Random()) >> 16); return 0;    // 0x80016c00
            case 50: p[1].Value = Sin(p[0].Value); return 0;
            case 51: p[1].Value = Cos(p[0].Value); return 0;
            case 52: p[2].Value = Atan2(p[0].Value, p[1].Value); return 0;                 // 0x80016cb4
            case 56: {                                                                      // call 0x80016cfc
                var f = Functions[opParam];
                if (f == null) return 2;   // the original's empty slot (0x8001734c) rewinds forever
                return f(this, index, p, opParam);
            }
            case 64: cursor = p[0].I; return 0;                                             // jmp
            case 65: if (Compare(p[0].Value, p[1].Value, opParam)) cursor = p[2].I; return 0;
            case 66: if (Compare(0, p[0].Value, opParam)) cursor = p[1].I; return 0;
            case 67: { int v = p[0].Value - 1; p[0].Value = v; if (v != 0) cursor = p[1].I; return 0; }
            case 68: cursor = p[1].I + code[p[1].I + p[0].Value]; return 0;                // jmp_table
            case 72: Push(s, cursor); cursor = p[0].I; return 0;                           // gosub
            case 73: cursor = s.Stack[0]; for (int k = 0; k < 9; k++) s.Stack[k] = s.Stack[k + 1]; s.Stack[9] = 0; return 0;
            case 74: Push(s, cursor); cursor = p[1].I + code[p[1].I + p[0].Value]; return 0;
            case 80: case 82: FreeChildren(index); Free(index); return 2;                 // 0x800170f4, 0x80017138
            case 83: { int o = p[0].Value; FreeChildren(o); Free(o); return o == index ? 2 : 0; }
            case 86: { int o = p[0].Value; Fork(o); var t = State(o); t.Resume = p[1].I; t.Stor[32] = p[2].Value; return 0; }
            case 87: { int o = p[0].Value; Fork(o); var t = State(o); t.Resume = t.Base + t.Code[t.Base + p[1].Value] / 4; t.Stor[32] = p[2].Value; return 0; }
            case 88: cursor = Consume(index); return 0;                                    // 0x800172c0
            case 96: case 97: case 98: return 0;                                           // debug output, off in retail
            case 99: { int k = 0; while (k < 10 && s.Stack[k] != 0) k++; p[0].Value = k; return 0; }
            default: return 2;                                                              // 0x80015f64
        }
    }

    // MAIN 0x800133ac: seed = seed * 9 + 0x3711, reseeded from the frame counter whenever its low 12 bits are 0
    internal int Seed = 3;   // MAIN 0x8004dd44 as the program image holds it; the game's own seed has moved on by any battle
    internal Func<int> FrameCounter = () => 0;
    internal int RandomNumber() {
        int v = Seed;
        if ((v & 0xfff) == 0) v = FrameCounter() * 9;
        v = v * 9 + 0x3711; Seed = v;
        return (v >> 1) & 0xffff;
    }
}
