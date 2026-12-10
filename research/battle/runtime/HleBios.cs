// The BIOS calls the program makes (A0, B0, C0 tables), done by the host. Only what the program uses, added as the
// bring-up meets it; anything else stops with its number.
using System;
using System.Collections.Generic;
internal static partial class Hle {
    // events (B0:08 OpenEvent ...): the host's own table; handles are 0xf1000000 + index, as on the console
    sealed class Event { public uint Class, Spec, Mode, Func; public bool Enabled, Ready; }
    static readonly List<Event> events = new List<Event>();
    internal static readonly List<uint> IrqHandlers = new List<uint>();   // C0:02 SysEnqIntRP entries (priority, struct)
    internal static uint ExitFromException;
    internal static void Bios(Psx m, int v, uint f) {
        uint a0 = m.R[4], a1 = m.R[5], a2 = m.R[6];
        switch (v << 8 | (int)f) {
            // ---- A0
            case 0xa013:   // setjmp(buf): ra, sp, fp, s0-s7, gp; returns 0 (longjmp is never taken in these runs)
                m.Write32(a0, m.R[31]); m.Write32(a0 + 4, m.R[29]); m.Write32(a0 + 8, m.R[30]);
                for (int i = 0; i < 8; i++) m.Write32(a0 + 12 + 4 * (uint)i, m.R[16 + i]);
                m.Write32(a0 + 44, m.R[28]); m.R[2] = 0; return;
            case 0xa00e: m.BiosAbs(); return;
            case 0xa015: { uint d = a0; while (m.Read8(d) != 0) d++; Copy(m, d, a1, uint.MaxValue); m.R[2] = a0; return; }   // strcat
            case 0xa016: { uint d = a0; while (m.Read8(d) != 0) d++; uint i = 0; for (; i < a2 && m.Read8(a1 + i) != 0; i++) m.Write8(d + i, m.Read8(a1 + i)); m.Write8(d + i, 0); m.R[2] = a0; return; }   // strncat
            case 0xa017: m.R[2] = (uint)Cmp(m, a0, a1, uint.MaxValue); return;   // strcmp
            case 0xa018: m.R[2] = (uint)Cmp(m, a0, a1, a2); return;              // strncmp
            case 0xa019: Copy(m, a0, a1, uint.MaxValue); m.R[2] = a0; return;   // strcpy
            case 0xa01a: { uint i = 0; bool end = false; for (; i < a2; i++) { uint c = end ? 0 : m.Read8(a1 + i); if (c == 0) end = true; m.Write8(a0 + i, c); } m.R[2] = a0; return; }   // strncpy
            case 0xa01b: { uint i = 0; while (m.Read8(a0 + i) != 0) i++; m.R[2] = i; return; }   // strlen
            case 0xa01c: case 0xa01e: { uint q = a0; for (;; q++) { uint c = m.Read8(q); if (c == (a1 & 255)) { m.R[2] = q; return; } if (c == 0) { m.R[2] = 0; return; } } }   // index / strchr
            case 0xa01d: case 0xa01f: { uint q = a0, last = 0; for (;; q++) { uint c = m.Read8(q); if (c == (a1 & 255)) last = q; if (c == 0) break; } m.R[2] = last; return; }   // rindex / strrchr
            case 0xa024: {   // strstr
                for (uint q = a0; ; q++) { uint k = 0; while (m.Read8(a1 + k) != 0 && m.Read8(q + k) == m.Read8(a1 + k)) k++; if (m.Read8(a1 + k) == 0) { m.R[2] = q; return; } if (m.Read8(q) == 0) { m.R[2] = 0; return; } }
            }
            case 0xa025: m.R[2] = a0 >= 'a' && a0 <= 'z' ? a0 - 32 : a0; return;   // toupper
            case 0xa026: m.R[2] = a0 >= 'A' && a0 <= 'Z' ? a0 + 32 : a0; return;   // tolower
            case 0xa027: for (uint i = 0; i < a2; i++) m.Write8(a1 + i, m.Read8(a0 + i)); return;   // bcopy(src, dst, n)
            case 0xa029: case 0xa02d: { int r = 0; for (uint i = 0; i < a2 && r == 0; i++) r = (int)m.Read8(a0 + i) - (int)m.Read8(a1 + i); m.R[2] = (uint)r; return; }   // bcmp / memcmp
            case 0xa02c: { var tmp = new byte[a2]; for (uint i = 0; i < a2; i++) tmp[i] = (byte)m.Read8(a1 + i); for (uint i = 0; i < a2; i++) m.Write8(a0 + i, tmp[i]); m.R[2] = a0; return; }   // memmove
            case 0xa02e: { for (uint i = 0; i < a2; i++) if (m.Read8(a0 + i) == (a1 & 255)) { m.R[2] = a0 + i; return; } m.R[2] = 0; return; }   // memchr
            case 0xa028: for (uint i = 0; i < a1; i++) m.Write8(a0 + i, 0); m.R[2] = a0; return;   // bzero
            case 0xa02a: for (uint i = 0; i < a2; i++) m.Write8(a0 + i, m.Read8(a1 + i)); m.R[2] = a0; return;   // memcpy
            case 0xa02b: for (uint i = 0; i < a2; i++) m.Write8(a0 + i, a1); m.R[2] = a0; return;   // memset
            case 0xa03f: m.R[2] = 0; return;   // printf
            case 0xa044: return;               // FlushCache
            case 0xa049: m.R[2] = 0; return;   // GPU_cw (unused path)
            case 0xa072: return;               // CdRemove: the BIOS's own CD handlers out (the host has none)
            // ---- B0
            case 0xb007: Deliver(a0, a1); return;
            case 0xb008: events.Add(new Event { Class = a0, Spec = a1, Mode = a2, Func = m.R[7] }); m.R[2] = 0xf1000000u + (uint)(events.Count - 1);
                Log.Add(string.Format("OpenEvent({0:x8}, {1:x4}, {2:x4}, {3:x8}) = {4:x8}", a0, a1, a2, m.R[7], m.R[2])); return;
            case 0xa0ab: case 0xa0af:   // _card_info / _card_load: no memory card in the slot (the console times out)
                Log.Add("card " + f.ToString("x2") + " port " + a0.ToString("x")); Deliver(0xf4000001u, 0x0100); Deliver(0xf0000011u, 0x0100); m.R[2] = 1; return;
            case 0xb009: m.R[2] = 1; return;   // CloseEvent
            case 0xb00a: m.R[2] = 1; return;   // WaitEvent: the host has already finished whatever it waited on
            case 0xb00b: { var e = Ev(a0); bool r = e != null && e.Ready; if (r) e.Ready = false; m.R[2] = r ? 1u : 0u; return; }
            case 0xb00c: { var e = Ev(a0); if (e != null) e.Enabled = true; m.R[2] = 1; return; }
            case 0xb00d: { var e = Ev(a0); if (e != null) e.Enabled = false; m.R[2] = 1; return; }
            case 0xb012: case 0xb013: case 0xb014: m.R[2] = 1; return;   // InitPAD / StartPAD / StopPAD
            case 0xb017: throw new ReturnFromException();   // back to whatever the interrupt stopped (Host.Interrupt)
            case 0xb018: return;               // SetDefaultExitFromException
            case 0xb019: ExitFromException = a0; return;
            case 0xb020: { var e = Find(a0, a1); if (e != null) e.Ready = false; return; }   // UnDeliverEvent
            case 0xb03d: return;               // putchar
            case 0xb04a: case 0xb04b: m.R[2] = 1; return;   // InitCard / StartCard
            case 0xb05b: return;               // ChangeClearPad
            // ---- C0
            case 0xc002: IrqHandlers.Add(a1); Log.Add(string.Format("SysEnqIntRP({0}, {1:x8}: {2:x8} {3:x8} {4:x8}) from {5}", a0, a1, m.Read32(a1 + 4), m.Read32(a1 + 8), m.Read32(a1 + 12), Cd.Who())); m.R[2] = 0; return;   // SysEnqIntRP(priority, struct)
            case 0xc003: IrqHandlers.Remove(a1); Log.Add(string.Format("SysDeqIntRP({0}, {1:x8})", a0, a1)); m.R[2] = 0; return;
            case 0xc00a: m.R[2] = 0; return;   // ChangeClearRCnt
        }
        if (Lenient) { Unknown.Add(v.ToString("x2") + ":" + f.ToString("x2")); m.R[2] = 0; return; }
        throw new InvalidOperationException("BIOS " + v.ToString("x2") + ":" + f.ToString("x2") + " not provided");
    }
    internal sealed class ReturnFromException : Exception { }
    internal static bool IrqOn = true;   // syscall 1 / 2: EnterCriticalSection / ExitCriticalSection
    static void Copy(Psx m, uint d, uint src, uint n) { uint i = 0; for (; i < n; i++) { uint c = m.Read8(src + i); m.Write8(d + i, c); if (c == 0) break; } }
    static int Cmp(Psx m, uint a, uint b, uint n) {
        for (uint i = 0; i < n; i++) { int x = (int)m.Read8(a + i), y = (int)m.Read8(b + i); if (x != y) return x - y; if (x == 0) return 0; }
        return 0;
    }
    internal static readonly List<string> Log = new List<string>();
    internal static bool Lenient; internal static readonly HashSet<string> Unknown = new HashSet<string>();
    static Event Ev(uint h) { int i = (int)(h - 0xf1000000u); return i >= 0 && i < events.Count ? events[i] : null; }
    static Event Find(uint cls, uint spec) { foreach (var e in events) if (e.Class == cls && e.Spec == spec) return e; return null; }
    // An event delivered: one opened with EvMdINTR (0x1000) has its function called there and then; EvMdNOINTR
    // (0x2000) is marked ready for TestEvent / WaitEvent
    internal static Psx Machine;
    internal static void Deliver(uint cls, uint spec) {
        foreach (var e in events.ToArray()) {
            if (e.Class != cls || e.Spec != spec || !e.Enabled) continue;
            if (e.Mode == 0x1000 && e.Func != 0 && Machine != null) {
                var m = Machine; var save = (uint[])m.R.Clone(); uint hi = m.Hi, lo = m.Lo;
                m.R[29] -= 0x100; m.R[31] = 0;
                try { m.CallAt(e.Func); } finally { Array.Copy(save, m.R, 32); m.Hi = hi; m.Lo = lo; }
            } else e.Ready = true;
        }
    }
}
