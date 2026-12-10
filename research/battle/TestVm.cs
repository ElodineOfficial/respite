// Test driver for the script VM port: the camera script on app/ScriptVm.cs + app/BattleScripts.cs, replaying a test
// file and printing what vmref.py (the original interpreter, emulated) prints.
//   mono TestVm.exe BattleCode.bin TESTS.txt
// lines: `reset`, `bent SLOT X Y Z s=n:v,... j=x,y,z;...`, `move SLOT X Y Z`, `var N K V`, `frame`
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

static class TestVm {
    static int Main(string[] args) {
        var code = BattleCode.Load(args[0]);
        BattleScripts b = null; var sb = new StringBuilder(); var missing = new HashSet<int>();
        foreach (var line in File.ReadLines(args[1])) {
            var t = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (t.Length == 0) continue;
            try {
                switch (t[0]) {
                    case "reset":
                        b = new BattleScripts(code); if (Environment.GetEnvironmentVariable("TRACE") != null) b.Trace = s => sb.Append(s).Append('\n');
#if WHOLE
                        PsxProgram.Install(b.Psx); PsxProgram.ForceSlot1 = 1; PsxProgram.ForceSlot2 = 1;   // BTTL, S_EFFE
                        b.Psx.BiosCall = (m, v) => { if (v == 0xa0 && m.R[9] == 0x0e) m.BiosAbs(); else throw new InvalidOperationException("BIOS " + v); };
#endif
                        if (Environment.GetEnvironmentVariable("OPTRACE") != null) { var bb = b; b.Vm.OpTrace = (i, op, p, n) => { if (i != 0) return; var v = new List<string>(); for (int k = 0; k < n; k++) v.Add(p[k].Value.ToString()); sb.Append(bb.FrameCount).Append(' ').Append(op).Append(" [").Append(string.Join(", ", v)).Append("]\n"); }; }
                        for (int n = 0; n < 1024; n++) if (b.Vm.Functions[n] == null) { int k = n; b.Vm.Functions[n] = (vm, i, p, op) => { missing.Add(k); return 2; }; }
                        break;
                    case "bent": {
                        var bent = new ScriptBent { Position = new[] { int.Parse(t[2]), int.Parse(t[3]), int.Parse(t[4]) } };
                        foreach (var kv in t[5].Substring(2).Split(',')) { if (kv == "") continue; var q = kv.Split(':'); bent.Stats[int.Parse(q[0])] = (short)int.Parse(q[1]); }
                        var js = new List<int[]>();
                        foreach (var j in t[6].Substring(2).Split(';')) { if (j == "") continue; var q = j.Split(','); js.Add(new[] { int.Parse(q[0]), int.Parse(q[1]), int.Parse(q[2]) }); }
                        bent.Joints = js.ToArray(); bent.Id = short.Parse(t[7].Substring(2));
                        int slot = int.Parse(t[1]); b.Vm.Allocate(slot, bent);
                        break;
                    }
                    case "move": { var bent = b.Bent(int.Parse(t[1])); bent.Position = new[] { int.Parse(t[2]), int.Parse(t[3]), int.Parse(t[4]) }; break; }
                    case "var": b.Vm.Var(int.Parse(t[1]))[int.Parse(t[2])] = int.Parse(t[3]); break;
                    case "frame": {
                        b.Frame();
                        sb.Append("cam ");
                        for (uint a = 0x800c67f0; a < 0x800c67f0 + 0x124; a++) sb.Append(b.Psx.Read8(a).ToString("x2"));
                        sb.Append(" h ").Append((int)b.Psx.Gte.ReadControl(26)).Append(" view ");
                        for (uint a = 0x800c3528; a < 0x800c3528 + 0x20; a++) sb.Append(b.Psx.Read8(a).ToString("x2"));
                        sb.Append(" vars");
                        foreach (int n in new[] { 44, 58, 85, 87, 88, 89 }) sb.Append(' ').Append(b.Vm.Var(n)[0]);
                        var s = b.Vm.State(BattleScripts.CameraSlot);
                        sb.Append(" stor"); for (int k = 0; k < 33; k++) sb.Append(' ').Append(s.Stor[k]);
                        sb.Append(" at ").Append(s.Resume).Append('\n');
                        break;
                    }
                }
            } catch (Exception e) { sb.Append("error ").Append(e.Message.Split('\n')[0]).Append('\n'); }
        }
        if (missing.Count > 0) { sb.Append("missing"); foreach (int n in missing) sb.Append(' ').Append(n); sb.Append('\n'); }
        Console.Out.Write(sb.ToString());
        return 0;
    }
}
