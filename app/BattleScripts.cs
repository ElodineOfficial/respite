// Battles run on the game's own scripts: the camera "director" (DRGN1 file 401) on the ported interpreter
// (ScriptVm.cs), driving the game's own camera code, recompiled from BTTL (PsxCode.g.cs on Psx.cs).
//
// BattleCode.bin (tools/export_battle_code.py, from your Disc 4) holds the camera script and the parts of the
// original memory that code reads: BTTL's dispatch tables and constants, MAIN's sine and arctangent tables.
// The battle tells the scripts who's who through script slots: each combatant gets one (ScriptBent), and the
// game variables the camera reads (var[59] the combatant taking its turn, var[81] its target...) hold slot numbers.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// what the original keeps in a combatant's battle record, as far as the camera's functions read it
internal sealed class ScriptBent {
    internal int[] Position = new int[3];        // record +0x174: where it stands (calls 482; the camera's 0x800dd02c)
    internal short[] Stats = new short[128];     // record +4: the stat array (call 169; stat 2 unsigned)
    internal int[][] Joints = new int[0][];      // its model's part coordinates, translation (call 835)
    internal short Id;                           // record +0x272: character id (party) or monster id (call 167)
    internal object Who;                         // the host's combatant
}

internal sealed class BattleCode {
    internal readonly List<KeyValuePair<uint, byte[]>> Memory = new List<KeyValuePair<uint, byte[]>>();
    internal int[] CameraScript;
    internal byte[][] Stages = new byte[0][];   // S_BTLD's stage camera records, 16 bytes each
    internal static BattleCode Load(string path) {
        var c = new BattleCode();
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODP") throw new InvalidDataException("BattleCode.bin has the wrong header.");
            r.ReadUInt32();
            int regions = r.ReadInt32();
            for (int i = 0; i < regions; i++) { uint a = r.ReadUInt32(); int n = r.ReadInt32(); c.Memory.Add(new KeyValuePair<uint, byte[]>(a, r.ReadBytes(n))); }
            int words = r.ReadInt32(); c.CameraScript = new int[words];
            for (int i = 0; i < words; i++) c.CameraScript[i] = r.ReadInt32();
            int stages = r.ReadInt32(); c.Stages = new byte[stages][];
            for (int i = 0; i < stages; i++) c.Stages[i] = r.ReadBytes(16);
        }
        return c;
    }
}

internal sealed class BattleScripts {
    internal const int CameraSlot = 5, FirstBentSlot = 9;   // S_BTLD 0x80109170 puts the camera script in slot 5
    // game variables the camera script reads or writes (MAIN's variable table, 0x8004de58)
    internal const int VarCameraRequest = 44, VarBattleState = 45, VarPresets = 46, VarMonsters = 50, VarMonsterCount = 51,
        VarJumpBackFrames = 54, VarBattleFlags = 58, VarTurn = 59, VarFocus = 80, VarTarget = 81, VarStage = 88,
        VarSubStage = 89, VarPreset = 90;
    internal readonly Psx Psx = new Psx();
    internal readonly ScriptVm Vm = new ScriptVm();
    internal int FrameCount;
    internal Action<int, int> Fade = (type, frames) => { };
    internal Action<string> Trace;                             // research: each camera call, after it ran   // call 6 (MAIN 0x8001751c): the screen fade

    internal BattleScripts(BattleCode code) {
        foreach (var kv in code.Memory) Psx.Load(kv.Key, kv.Value);
        // what the library sets up at boot (GsInitGraph): the identity matrices GsSetRefView2L and the rotation
        // builder start from
        foreach (uint a in new uint[] { 0x800c3568, 0x800c3588 }) {
            Psx.Write16(a, 0x1000); Psx.Write16(a + 8, 0x1000); Psx.Write16(a + 16, 0x1000);
        }
        // the script slots, as the camera code reads them: MAIN's table of state pointers (0x800bc1c0), empty
        // slots pointing at the sentinel (0x800bc0c0); a combatant's state points at its battle record
        for (uint i = 0; i < ScriptVm.Slots; i++) Psx.Write32(StateTable + 4 * i, Sentinel);
        Psx.Call(0x800dabecu);                 // reset camera movement
        Psx.Gte.WriteControl(26, 320);         // the battle's projection plane (BTTL 0x800c76a0)
        Vm.Random = Vm.RandomNumber; Vm.FrameCounter = () => FrameCount;
        Vm.Sqrt = v => { Psx.R[4] = (uint)v; Psx.Call(0x80021fc4u, (uint)v); return (int)Psx.R[2]; };
        Vm.Atan2 = (y, x) => { Psx.Call(0x80040b90u, (uint)y, (uint)x); return (int)Psx.R[2]; };
        Vm.Sin = a => (short)Psx.Read16(0x80054d0cu + (uint)((a & 0xfff) * 4));
        Vm.Cos = a => (short)Psx.Read16(0x80054d0eu + (uint)((a & 0xfff) * 4));
        for (int n = 32; n <= 50; n++) { int k = n; Vm.Functions[n] = (vm, idx, p, op) => CameraCall(k, p); }
        Vm.Functions[6] = (vm, idx, p, op) => { int f = p[1].Value; Fade(p[0].Value, f > 0 ? f : 1); return 0; };
        Vm.Functions[167] = (vm, idx, p, op) => { var b = Bent(p[0].Value); p[1].Value = b != null ? b.Id : 0; return 0; };   // BTTL 0x800cccf4
        Vm.Functions[169] = (vm, idx, p, op) => {                     // BTTL 0x800cce04
            var b = Bent(p[0].Value); int s = p[1].Value;
            p[2].Value = b == null || s < 0 || s >= b.Stats.Length ? 0 : s == 2 ? (int)(ushort)b.Stats[2] : (int)b.Stats[s];
            return 0;
        };
        Vm.Functions[482] = (vm, idx, p, op) => {                     // BTTL 0x800f96d4
            var b = Bent(p[0].Value); var q = b != null ? b.Position : new int[3];
            p[1].Value = q[0]; p[2].Value = q[1]; p[3].Value = q[2]; return 0;
        };
        Vm.Functions[835] = (vm, idx, p, op) => {                     // BTTL 0x800cfdf8: the spread of its joints
            var b = Bent(p[0].Value); int c = p[1].Value;
            int hi = unchecked((int)0x80000001), lo = 0x7fffffff;
            if (b != null) for (int i = b.Joints.Length - 1; i >= 0; i--) {
                int v = b.Joints[i][c];
                if (v >= hi) hi = v; else if (v <= lo) lo = v;   // as the original: a new high never counts as a low
            }
            p[2].Value = unchecked(hi - lo); return 0;
        };
        Vm.Functions[544] = (vm, idx, p, op) => { p[2].Value = 0; p[3].Value = 0; p[4].Value = 0; return 0; };   // effects: none yet
        // the camera script, in its slot
        Vm.Allocate(CameraSlot, null); Vm.Load(CameraSlot, code.CameraScript, 0);
        Vm[VarCameraRequest] = -1;
        Stages = code.Stages;
    }
    readonly byte[][] Stages;

    // S_BTLD 0x80109050 and 0x80109170, as a battle starts: the stage's camera record into var 46, then two random
    // numbers: the opening (record byte 4 or 5, + 1, by bit 15 of the first) and the starting preset (the second & 3)
    internal void Start(int stage) {
        var rec = Stages[stage]; var v = Vm.Var(VarPresets);
        for (int i = 0; i < 6; i++) v[i] = rec[i];
        for (int i = 0; i < 4; i++) v[6 + i] = BitConverter.ToInt16(rec, 6 + 2 * i);
        v[10] = BitConverter.ToUInt16(rec, 14);
        Vm[VarCameraRequest] = v[(Vm.RandomNumber() & 0x8000) != 0 ? 4 : 5] + 1;
        Vm[VarPreset] = Vm.RandomNumber() & 3;
    }
    internal int Opening { get { return Vm[VarCameraRequest]; } }

    // ---- combatants: one script slot each (they don't run scripts yet: flag 0x20000, "no script loaded")
    internal const uint StateTable = 0x800bc1c0, Sentinel = 0x800bc0c0, StateArea = 0x801e0000, RecordArea = 0x801a0000;
    internal ScriptBent Bent(int slot) { var s = Vm.State(slot); return s.Owner as ScriptBent; }
    internal int AddBent(ScriptBent b) {
        for (int i = FirstBentSlot; i < ScriptVm.Slots; i++) if (Vm.States[i] == null) { Vm.Allocate(i, b); Sync(); return i; }
        throw new InvalidOperationException("no script slot free");
    }
    // mirror each combatant into the original's memory: state +0 -> battle record, record +0x174 = position
    internal void Sync() {
        for (uint i = 0; i < ScriptVm.Slots; i++) {
            var b = Vm.States[i] != null ? Vm.States[i].Owner as ScriptBent : null;
            if (b == null) { Psx.Write32(StateTable + 4 * i, Sentinel); continue; }
            uint st = StateArea + 0x200 * i, rec = RecordArea + 0x800 * i;
            Psx.Write32(StateTable + 4 * i, st); Psx.Write32(st, rec); Psx.Write32(rec, 0);
            for (uint k = 0; k < 3; k++) Psx.Write32(rec + 0x174 + 4 * k, (uint)b.Position[k]);
        }
    }

    // ---- the 19 camera calls, through the game's own handlers (script function slots 32-50)
    const uint Ctx = 0x801f8000, Params = 0x801f8100;
    int CameraCall(int n, ScriptRef[] p) {
        Sync();
        for (int i = 0; i < 10; i++) {
            Psx.Write32(Ctx + 0x20 + 4 * (uint)i, Params + 4 * (uint)i);
            Psx.Write32(Params + 4 * (uint)i, p[i].A != null ? (uint)p[i].Value : 0);
        }
        Psx.Call(PsxCode.CameraCalls[n - 32], Ctx);
        for (int i = 0; i < 10; i++) if (p[i].A != null) p[i].Value = (int)Psx.Read32(Params + 4 * (uint)i);
        if (Trace != null) { var sb = new StringBuilder("call " + n); for (int i = 0; i < 10 && p[i].A != null; i++) sb.Append(' ').Append(p[i].Value); Trace(sb.ToString()); }
        return (int)Psx.R[2];
    }

    internal int CameraCall(int n, int[] values) {
        var p = new ScriptRef[10]; var box = new int[10]; Array.Copy(values, box, Math.Min(10, values.Length));
        for (int i = 0; i < values.Length && i < 10; i++) p[i] = new ScriptRef(box, i);
        int r = CameraCall(n, p); Array.Copy(box, values, Math.Min(10, values.Length)); return r;
    }

    internal void CameraFrame() { Sync(); Psx.Call(0x800d8f10u); }   // the camera alone, without the scripts

    // ---- once a battle frame: the scripts, then the camera (MAIN 0x8001890c calls BTTL 0x800d8f10)
    internal void Frame() {
        Vm.Tick();
        Sync();
        Psx.Call(0x800d8f10u);
        FrameCount++;
    }

    // ---- what the renderer needs: the view, as GsSetRefView2L made it, and the lens
    internal const uint Camera = 0x800c67f0, View = 0x800c3528;
    internal int[] Viewpoint { get { return new[] { (int)Psx.Read32(Camera), (int)Psx.Read32(Camera + 4), (int)Psx.Read32(Camera + 8) }; } }
    internal int[] Refpoint { get { return new[] { (int)Psx.Read32(Camera + 12), (int)Psx.Read32(Camera + 16), (int)Psx.Read32(Camera + 20) }; } }
    internal float[] ViewMatrix {   // rows: screen right, screen down, depth (4.12 fixed point -> float)
        get { var m = new float[9]; for (int i = 0; i < 9; i++) m[i] = (short)Psx.Read16(View + 2 * (uint)i) / 4096f; return m; }
    }
    internal int ProjectionPlane { get { return (int)Psx.Gte.ReadControl(26); } }
    // the camera's own "moving" bytes (struct +0x122 viewpoint, +0x123 refpoint)
    internal bool Moving { get { return Psx.Read8(Camera + 0x122) != 0 || Psx.Read8(Camera + 0x123) != 0; } }
}
