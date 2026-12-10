// Bring-up host for the recompiled program: loads MAIN from your disc, runs its entry point, and reports the first
// thing the program needs that the host doesn't provide yet (a BIOS call, a hardware register, a jump).
//   mono Host.exe MAIN.bin DISC.bin [log]
using System;
using System.Collections.Generic;
using System.IO;

static class Host {
    static Psx m; static TextWriter log; static uint lastRead; static int sameReads;
    static readonly Dictionary<string, int> seen = new Dictionary<string, int>();
    static void Note(string s) { int n; seen.TryGetValue(s, out n); seen[s] = n + 1; if (n < 3 && log != null) log.WriteLine(s); }
    static int Main(string[] a) {
        m = new Psx(); PsxProgram.Install(m); Hle.Machine = m;
        m.Load(0x80010000u, File.ReadAllBytes(a[0]));
        if (a.Length > 2 && (a[2].EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || a[2] == a[1])) throw new ArgumentException("the log would overwrite " + a[2]);
        log = a.Length > 2 ? (TextWriter)new StreamWriter(a[2]) { AutoFlush = true } : Console.Out;
        m.BiosCall = Bios; m.SyscallHandler = (mm, pc) => {
            Note("syscall " + mm.R[4] + " at " + pc.ToString("x8"));
            if (mm.R[4] == 1) { mm.R[2] = Hle.IrqOn ? 1u : 0u; Hle.IrqOn = false; }
            else if (mm.R[4] == 2) Hle.IrqOn = true;
        };
        m.Interrupt = Interrupt; Hw.M = m; Cd.ImagePath = a[1]; Hw.At(PollsPerFrame, VBlank);
        var se = Environment.GetEnvironmentVariable("SHOTS"); if (se != null) { shotEvery = int.Parse(se); shotDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a.Length > 2 ? a[2] : ".")), "shots"); Directory.CreateDirectory(shotDir); }
        var inp = Environment.GetEnvironmentVariable("INPUT"); if (inp != null) ParseInput(inp);
        var pb = Environment.GetEnvironmentVariable("PADBUF"); if (pb != null) PadBuf = Convert.ToUInt32(pb, 16);
        var mp = Environment.GetEnvironmentVariable("MAXPOLLS"); if (mp != null) maxPolls = long.Parse(mp);
        Hle.Lenient = Environment.GetEnvironmentVariable("LENIENT") != null;
        m.IoRead = (p, n) => {
            Note("io read  " + p.ToString("x8") + "/" + n);
            if (p == lastRead) { if (++sameReads > 2000000) throw new InvalidOperationException("waiting on hardware register " + p.ToString("x8")); }
            else { lastRead = p; sameReads = 0; }
            return Hw.Read(p, n);
        };
        m.IoWrite = (p, n, v) => { Note("io write " + p.ToString("x8") + "/" + n + " = " + v.ToString("x8")); Hw.Write(p, n, v); };
        var watch = Environment.GetEnvironmentVariable("WATCH");   // comma-separated addresses: log calls and returns
        if (watch != null) {
            var set = new HashSet<uint>(); foreach (var w in watch.Split(',')) set.Add(Convert.ToUInt32(w, 16));
            m.Watch = f => { if (set.Contains(f)) log.WriteLine(string.Format("call {0:x8} a0={1:x8} a1={2:x8} a2={3:x8} a3={4:x8} ra={5:x8} @{6} frame {7}", f, m.R[4], m.R[5], m.R[6], m.R[7], m.R[31], m.Polls, Frames60)); };
        }
        m.R[29] = 0x801ffff0u;
        try { m.CallAt(0x8002ced8u); log.WriteLine("entry returned"); }
        catch (Exception e) { log.WriteLine("stopped: " + e.Message); log.WriteLine(e.StackTrace.Split('\n')[0] + " / " + string.Join(" < ", Frames(e))); }
        log.WriteLine("dispatches " + Dispatches + ", vsync count " + m.Read32(0x8005462cu) + ", I_STAT " + Hw.IStat.ToString("x") + " I_MASK " + Hw.IMask.ToString("x") + ", irq on " + Hle.IrqOn);
        log.WriteLine("frames " + Frames60 + ", CD sectors " + Cd.SectorsRead + ", seeks " + string.Join(" ", Cd.Seeks) + ", GPU drawn " + GpuDraw.Drawn + ", display " + Gpu.DisplayX + "," + Gpu.DisplayY + " " + Gpu.DisplayW + "x" + Gpu.DisplayH);
        log.WriteLine("  boot sub-state " + m.Read32(0x800bb10cu));
        { var sb = new System.Text.StringBuilder("  name: "); for (uint q = 0x800c66acu; q < 0x800c66ccu && m.Read8(q) != 0; q++) sb.Append((char)m.Read8(q)); log.WriteLine(sb); }
        { var sb = new System.Text.StringBuilder("  dma'd at 800c13a8: "); for (uint q = 0x800c13a8u; q < 0x800c13e8u; q++) sb.Append(m.Read8(q).ToString("x2")); log.WriteLine(sb); }
        log.WriteLine(string.Format("  engine: state {0:x} next {1:x} loading {2:x} 8004dd14 {3:x}", m.Read32(0x8004dd20u), m.Read32(0x8004dd18u), m.Read8(0x8004dd1eu), m.Read32(0x8004dd14u)));
        { var sb = new System.Text.StringBuilder("  cd state 80053300:"); for (uint q = 0x80053300u; q < 0x80053340u; q += 4) sb.Append(' ').Append(m.Read32(q).ToString("x")); sb.Append("  3438: ").Append(m.Read32(0x80053438u).ToString("x")); log.WriteLine(sb); }
        foreach (var kv in Samples) log.WriteLine("  at " + kv.Value + "x " + kv.Key);
        int t0 = Math.Max(0, Cd.Trace.Count - 60); for (int i = t0; i < Cd.Trace.Count; i++) log.WriteLine("  cd " + Cd.Trace[i]);
        foreach (var l in Hle.Log) log.WriteLine("  hle " + l);
        if (Hle.Unknown.Count > 0) log.WriteLine("BIOS calls answered 0: " + string.Join(" ", Hle.Unknown));
        log.Flush();
        return 0;
    }
    // ---- interrupts: VBlank once a frame's worth of polls. The BIOS would run its handler chain and then leave
    // through the program's custom exit (B0:19, a setjmp buffer): libapi's `if (setjmp(buf)) dispatcher();`. The
    // host calls that dispatcher on the buffer's stack; it ends with ReturnFromException, which comes back here.
    internal const long PollsPerFrame = 60000;
    internal static int Frames60; static bool inIrq;
    static long maxPolls = long.MaxValue;
    static int Dispatches;
    internal static readonly Dictionary<string, int> Samples = new Dictionary<string, int>();
    // a picture of what the TV shows, every SHOTS frames, as a PPM (shots/f00060.ppm ...)
    static int shotEvery; static string shotDir;
    static void Shot() {
        int w = (int)Gpu.DisplayW, h = (int)Gpu.DisplayH; if (h > 240 && (Gpu.Vram.Length > 0)) h = 480;
        using (var f = new FileStream(Path.Combine(shotDir, string.Format("f{0:D5}.ppm", Frames60)), FileMode.Create)) {
            var hdr = System.Text.Encoding.ASCII.GetBytes("P6\n" + w + " " + h + "\n255\n"); f.Write(hdr, 0, hdr.Length);
            var px = new byte[w * h * 3];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
                ushort c = Gpu.Vram[((Gpu.DisplayY + y) & 511) * 1024 + ((Gpu.DisplayX + x) & 1023)];
                int o = (y * w + x) * 3; px[o] = (byte)((c & 31) << 3); px[o + 1] = (byte)((c >> 5 & 31) << 3); px[o + 2] = (byte)((c >> 10 & 31) << 3);
            }
            f.Write(px, 0, px.Length);
        }
    }
    // ---- the controller: libpad's receive buffer for port 1 (set up by MAIN 0x8002c008: PadInitDirect(0x800bedbe,
    // 0x800bee4e)) gets what a digital pad sends each frame: status 0, id 0x41, buttons (active low). INPUT scripts
    // presses: "frame:buttons,..." with buttons from select,start,up,right,down,left,l2,r2,l1,r1,triangle,circle,cross,square
    internal static uint PadBuf = 0x800bedbeu; static readonly SortedDictionary<int, int> script = new SortedDictionary<int, int>();
    static readonly string[] Names = { "select", "l3", "r3", "start", "up", "right", "down", "left", "l2", "r2", "l1", "r1", "triangle", "circle", "cross", "square" };
    static void ParseInput(string s) {
        foreach (var part in s.Split(',')) {
            var kv = part.Split(':'); int bits = 0;
            foreach (var b in kv[1].Split('+')) { int i = Array.IndexOf(Names, b.Trim()); if (i >= 0) bits |= 1 << i; }
            script[int.Parse(kv[0])] = bits;
        }
    }
    static int held;
    static void Pad() {
        foreach (var kv in script) if (kv.Key <= Frames60) held = kv.Value;
        uint buttons = (uint)~held & 0xffff;
        m.Write8(PadBuf, 0); m.Write8(PadBuf + 1, 0x41); m.Write8(PadBuf + 2, buttons & 255); m.Write8(PadBuf + 3, buttons >> 8);
    }
    static void VBlank() {
        Pad();
        if (Environment.GetEnvironmentVariable("PADLOG") != null && held != 0) { var sb = new System.Text.StringBuilder("pad f" + Frames60 + ":"); for (uint q = 0x800bf068u; q < 0x800bf080u; q += 2) sb.Append(' ').Append(m.Read16(q).ToString("x4")); sb.Append(" raw"); for (uint q = 0x800bed60u; q < 0x800bed68u; q++) sb.Append(' ').Append(m.Read8(q).ToString("x2")); log.WriteLine(sb); }
        if (shotEvery > 0 && Frames60 % shotEvery == 0) Shot();
        if (Frames60 > 450) { var st = new System.Diagnostics.StackTrace().ToString(); var fr = new List<string>(); foreach (var l in st.Split('\n')) { int i = l.IndexOf(".F8"); if (i > 0) fr.Add(l.Substring(i + 1, 9)); } string k = string.Join("<", fr.ToArray()); int c; Samples.TryGetValue(k, out c); Samples[k] = c + 1; }
        Frames60++; Gpu.Field ^= 1; Hw.Raise(0); Hw.At(PollsPerFrame, VBlank); }
    static void Interrupt(Psx mm) {
        if (mm.Polls > maxPolls) throw new InvalidOperationException("ran " + mm.Polls + " polls, " + Frames60 + " frames");
        Hw.RunDue();
        if (!Hw.Pending) return;
        if (inIrq || !Hle.IrqOn) { mm.NextIrq = Math.Min(mm.NextIrq, mm.Polls + 50); return; }
        uint buf = Hle.ExitFromException; if (buf == 0) return;
        uint ra = mm.Read32(buf), w0 = mm.Read32(ra), w2 = mm.Read32(ra + 8);
        if (w0 >> 16 != 0x1040 || w2 >> 26 != 3) throw new InvalidOperationException("custom exit at " + ra.ToString("x8") + " isn't `if (setjmp) handler()`");
        uint handler = (ra & 0xf0000000u) | ((w2 & 0x3ffffffu) << 2);
        var save = (uint[])mm.R.Clone(); uint hi = mm.Hi, lo = mm.Lo;
        inIrq = true; Dispatches++;
        try {
            mm.R[29] = mm.Read32(buf + 4); mm.R[30] = mm.Read32(buf + 8);
            for (int i = 0; i < 8; i++) mm.R[16 + i] = mm.Read32(buf + 12 + 4 * (uint)i);
            mm.R[28] = mm.Read32(buf + 44); mm.R[2] = 1; mm.R[31] = 0;
            mm.CallAt(handler);
        }
        catch (Hle.ReturnFromException) { }
        finally { inIrq = false; Array.Copy(save, mm.R, 32); mm.Hi = hi; mm.Lo = lo; }
        if (Hw.Pending) mm.NextIrq = Math.Min(mm.NextIrq, mm.Polls + 50);
    }
    static IEnumerable<string> Frames(Exception e) {
        int k = 0;
        foreach (var l in e.StackTrace.Split('\n')) { var t = l.Trim(); int i = t.IndexOf(".F"); if (i > 0 && k++ < 12) yield return t.Substring(i + 1, 9); }
    }
    static void Bios(Psx mm, int v) {
        uint f = mm.R[9];
        Note("bios " + v.ToString("x2") + ":" + f.ToString("x2"));
        Hle.Bios(mm, v, f);
    }
}
