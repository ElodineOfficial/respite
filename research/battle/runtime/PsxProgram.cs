// The whole program, recompiled (research/battle/recompile_battle.py): routes a call by address to the module in
// memory there. MAIN is always resident. Slot 1 (0x800c6688) holds MAIN's start-up tail, then the title, field,
// world map or battle overlay; slot 2 (0x800fb778) holds the start-up, streaming, battle loading, effects or menu
// overlay. Which one is loaded is read from memory itself (PsxModules.g.cs: a few code words that tell them apart), so the
// game's own loading decides, as on the console.
using System;

internal static partial class PsxModules {
    internal sealed class Mod {
        internal readonly string Name; internal readonly Func<Psx, uint, bool> Run; internal readonly uint[] At, Sig;
        internal Mod(string n, Func<Psx, uint, bool> r, uint[] at, uint[] sig) { Name = n; Run = r; At = at; Sig = sig; }
    }
}

internal static class PsxProgram {
    internal const uint MainBase = 0x80010000u, Slot1Base = 0x800c6688u, Slot2Base = 0x800fb778u, Slot2End = 0x80120000u;
    internal static void Install(Psx m) { m.Router = Route; m.Slot1 = 0; m.Slot2 = -1; }
    static bool Is(Psx m, PsxModules.Mod d, uint b) {
        for (int i = 0; i < d.At.Length; i++) if (m.Read32(d.At[i]) != d.Sig[i]) return false;
        return true;
    }
    // which overlay is in a slot now (cached; checked against memory on every use)
    // tests that load only part of an overlay say which one it is
    internal static int ForceSlot1 = -1, ForceSlot2 = -1;
    internal static PsxModules.Mod Resident(Psx m, int slot) {
        var mods = slot == 1 ? PsxModules.Slot1 : PsxModules.Slot2; uint b = slot == 1 ? Slot1Base : Slot2Base;
        int forced = slot == 1 ? ForceSlot1 : ForceSlot2; if (forced >= 0) return mods[forced];
        int k = slot == 1 ? m.Slot1 : m.Slot2;
        // MAIN's start-up tail (slot 1's first entry) lies past the end of the smaller overlays, so its code can still
        // be there under one: it's only taken when no overlay matches
        if (k > 0 || slot == 2 && k == 0) { if (k < mods.Length && Is(m, mods[k], b)) return mods[k]; }
        int first = slot == 1 ? 1 : 0;
        for (int i = first; i < mods.Length; i++) if (Is(m, mods[i], b)) { if (slot == 1) m.Slot1 = i; else m.Slot2 = i; return mods[i]; }
        if (slot == 1 && Is(m, mods[0], b)) { m.Slot1 = 0; return mods[0]; }
        return null;
    }
    static void Route(Psx m, uint a) {
        if (a == 0xa0u || a == 0xb0u || a == 0xc0u) { m.Bios((int)a); return; }   // the BIOS's call vectors
        if (a >= MainBase && a < Slot1Base) { if (PsxMain.Run(m, a)) return; }
        else if (a >= Slot1Base && a < Slot2Base) { var d = Resident(m, 1); if (d != null && d.Run(m, a)) return; }
        else if (a >= Slot2Base && a < Slot2End) { var d = Resident(m, 2); if (d != null && d.Run(m, a)) return; }
        if (a >= Slot1Base && a < Slot2End) {
            var sb = new System.Text.StringBuilder();
            foreach (var d in a < Slot2Base ? PsxModules.Slot1 : PsxModules.Slot2) {
                int ok = 0; for (int i = 0; i < d.At.Length; i++) if (m.Read32(d.At[i]) == d.Sig[i]) ok++;
                sb.Append(d.Name).Append(' ').Append(ok).Append('/').Append(d.At.Length).Append(", ");
            }
            sb.Append("word there ").Append(m.Read32(a).ToString("x8"));
            throw new InvalidOperationException("jump to 0x" + a.ToString("x8") + ": no overlay recognised (" + sb + ")");
        }
        m.BadJump(a);
    }
}

// Routines the host replaces (see HleBios.cs)
internal static partial class Hle { }
