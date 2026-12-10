// Test driver for the camera port: replays a test file through the recompiled code (app/PsxCode.g.cs on app/Psx.cs,
// via app/BattleScripts.cs) and prints the same state the reference (camref.py, the emulated original) prints, for
// test_port.py to compare.
//   mono TestPort.exe MEMORY.bin TESTS.txt > out.txt
// MEMORY.bin: regions of the original memory, as `u32 address, u32 length, bytes` records.
// TESTS.txt lines: `reset`, `pos INDEX X Y Z`, `call N P0 P1 ...`, `frame`.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class TestPort {
    static int Main(string[] args) {
        var image = File.ReadAllBytes(args[0]);
        var code = new BattleCode { CameraScript = new int[] { 0x40 } };
        for (int p = 0; p < image.Length; ) {
            uint a = BitConverter.ToUInt32(image, p), n = BitConverter.ToUInt32(image, p + 4);
            var b = new byte[n]; Buffer.BlockCopy(image, p + 8, b, 0, (int)n); code.Memory.Add(new KeyValuePair<uint, byte[]>(a, b)); p += 8 + (int)n;
        }
        BattleScripts s = null;
        var sb = new StringBuilder();
        foreach (var line in File.ReadLines(args[1])) {
            var t = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (t.Length == 0) continue;
            try {
                switch (t[0]) {
                    case "reset": s = new BattleScripts(code); s.Vm.States[BattleScripts.CameraSlot] = null;
#if WHOLE
                        // the whole recompiled program (recompile_battle.py) instead of the camera's own
                        PsxProgram.Install(s.Psx); PsxProgram.ForceSlot1 = 1; PsxProgram.ForceSlot2 = 1;   // BTTL, S_EFFE
                        s.Psx.BiosCall = (m, v) => { if (v == 0xa0 && m.R[9] == 0x0e) m.BiosAbs(); else throw new System.InvalidOperationException("BIOS " + v); };
#endif
                        break;
                    case "pos": {
                        int i = int.Parse(t[1]); var pos = new[] { int.Parse(t[2]), int.Parse(t[3]), int.Parse(t[4]) };
                        var b = s.Bent(i); if (b == null) s.Vm.Allocate(i, b = new ScriptBent()); b.Position = pos;
                        break;
                    }
                    case "call": {
                        int n = int.Parse(t[1]); var v = new int[t.Length - 2];
                        for (int i = 0; i < v.Length; i++) v[i] = int.Parse(t[2 + i]);
                        int r = s.CameraCall(n, v);
                        sb.Append("ret ").Append(r); foreach (int x in v) sb.Append(' ').Append(x); sb.Append('\n');
                        break;
                    }
                    case "frame": {
                        s.CameraFrame();
                        sb.Append("cam ");
                        for (uint a = 0x800c67f0; a < 0x800c67f0 + 0x124; a++) sb.Append(s.Psx.Read8(a).ToString("x2"));
                        sb.Append(" h ").Append((int)s.Psx.Gte.ReadControl(26)).Append(" view ");
                        for (uint a = 0x800c3528; a < 0x800c3528 + 0x20; a++) sb.Append(s.Psx.Read8(a).ToString("x2"));
                        sb.Append('\n');
                        break;
                    }
                }
            } catch (Exception e) { sb.Append("error ").Append(e.Message.Split('\n')[0]).Append('\n'); }
        }
        Console.Out.Write(sb.ToString());
        return 0;
    }
}
