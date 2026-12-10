// The PlayStation's hardware, for the recompiled program: interrupt controller, DMA, timers, CD drive, GPU ports
// and SPU registers. The program's own libraries (libapi, libcd, libgpu, libspu) drive these registers exactly as on
// the console; the host answers as the hardware would. Timing is counted in "polls" (Psx.Poll, at every jump target
// of the recompiled code), a stand-in for CPU cycles.
using System;
using System.Collections.Generic;
using System.IO;

internal static class Hw {
    internal static Psx M;
    static readonly uint[] regs = new uint[0x2000 / 4];
    internal static long Now { get { return M.Polls; } }

    // ---- scheduler: (when, what); the earliest decides Psx.NextIrq
    static readonly List<KeyValuePair<long, Action>> events = new List<KeyValuePair<long, Action>>();
    internal static void At(long delay, Action a) { events.Add(new KeyValuePair<long, Action>(Now + Math.Max(1, delay), a)); Reschedule(); }
    internal static void Reschedule() { long n = long.MaxValue; foreach (var e in events) n = Math.Min(n, e.Key); M.NextIrq = n; }
    internal static void RunDue() {
        for (;;) {
            int k = -1; long best = long.MaxValue;
            for (int i = 0; i < events.Count; i++) if (events[i].Key <= Now && events[i].Key < best) { best = events[i].Key; k = i; }
            if (k < 0) break;
            var a = events[k].Value; events.RemoveAt(k); a();
        }
        Reschedule();
    }

    // ---- interrupt controller: I_STAT 0x1f801070, I_MASK 0x1f801074
    internal static uint IStat { get { return regs[0x70 / 4]; } }
    internal static uint IMask { get { return regs[0x74 / 4]; } }
    internal static void Raise(int bit) { regs[0x70 / 4] |= 1u << bit; }
    internal static bool Pending { get { return (IStat & IMask & 0x7ff) != 0; } }

    internal static uint Read(uint p, int n) {
        uint o = p - 0x1f801000u;
        if (p >= 0x1f801800u && p < 0x1f801804u) return Cd.Read(p - 0x1f801800u);
        if (p == 0x1f801810u) return Gpu.ReadData();
        if (p == 0x1f801814u) return Gpu.Status();
        if (p >= 0x1f801100u && p < 0x1f801130u) return Timer(o);
        if (p >= 0x1f801c00u && p < 0x1f802000u) return Spu.Read(p, n);
        uint v = regs[o / 4];
        return n == 4 ? v : n == 2 ? (v >> (int)(8 * (o & 2))) & 0xffff : (v >> (int)(8 * (o & 3))) & 0xff;
    }
    internal static void Write(uint p, int n, uint v) {
        uint o = p - 0x1f801000u;
        if (p == 0x1f801070u) { regs[0x70 / 4] &= v | 0xffff0000u; return; }   // writing 0s acknowledges
        if (p >= 0x1f801800u && p < 0x1f801804u) { Cd.Write(p - 0x1f801800u, v & 0xff); return; }
        if (p == 0x1f801810u) { Gpu.Gp0(v); return; }
        if (p == 0x1f801814u) { Gpu.Gp1(v); return; }
        if (p >= 0x1f801c00u && p < 0x1f802000u) { Spu.Write(p, n, v); return; }
        if (p == 0x1f8010f4u && n == 4) {   // DICR: flags (24-30) clear on 1, bit 31 is their summary
            uint d = regs[0xf4 / 4], fl = d & 0x7f000000u & ~(v & 0x7f000000u);
            regs[0xf4 / 4] = (v & 0x00ffffffu) | fl | (fl != 0 && (v & 0x00800000u) != 0 ? 0x80000000u : 0); return;
        }
        if (n == 4) regs[o / 4] = v;
        else if (n == 2) { int sh = (int)(8 * (o & 2)); regs[o / 4] = (regs[o / 4] & ~(0xffffu << sh)) | ((v & 0xffff) << sh); }
        else { int sh = (int)(8 * (o & 3)); regs[o / 4] = (regs[o / 4] & ~(0xffu << sh)) | ((v & 0xff) << sh); }
        if (p >= 0x1f801080u && p < 0x1f8010f0u && (o & 0xf) == 8 && (v & 0x01000000u) != 0) Dma((int)((o - 0x80) >> 4));
    }
    // root counters: 0 (pixel clock), 1 (hblank), 2 (sysclock/8); a free-running count from the poll clock is enough
    static uint Timer(uint o) {
        int t = (int)((o - 0x100) >> 4), r = (int)(o & 0xf);
        if (r == 0) return (uint)((Now * (t == 2 ? 2L : t == 1 ? 1L : 8L)) & 0xffffL);
        return regs[o / 4];
    }

    // ---- DMA: 0 MDECin, 1 MDECout, 2 GPU, 3 CD, 4 SPU, 5 PIO, 6 OTC
    static void Dma(int ch) {
        uint b = 0x80u + (uint)ch * 0x10u;
        uint madr = regs[b / 4] & 0x1ffffc, bcr = regs[(b + 4) / 4], chcr = regs[(b + 8) / 4];
        int words = (int)((bcr & 0xffff) == 0 ? 0x10000 : bcr & 0xffff) * (int)Math.Max(1u, bcr >> 16);
        bool toRam = (chcr & 1) == 0;
        if (ch == 3) Cd.Trace.Add("dma3 " + words + " words to " + madr.ToString("x6") + " fifo " + Cd.Pending + " @" + Now);
        switch (ch) {
            case 2:
                if ((chcr >> 9 & 3) == 2) {   // linked list: the ordering table's display list
                    uint a = madr; int guard = 0;
                    while (guard++ < 0x100000) {
                        uint h = M.Read32(0x80000000u | a); int cnt = (int)(h >> 24);
                        for (int i = 0; i < cnt; i++) Gpu.Gp0(M.Read32(0x80000000u | (a + 4 + 4 * (uint)i)));
                        if ((h & 0x800000) != 0 || (h & 0xffffff) == 0xffffff) break;
                        a = h & 0x1ffffc;
                    }
                } else if (toRam) for (int i = 0; i < words; i++) M.Write32(0x80000000u | (madr + 4 * (uint)i), Gpu.ReadData());
                else for (int i = 0; i < words; i++) Gpu.Gp0(M.Read32(0x80000000u | (madr + 4 * (uint)i)));
                break;
            case 3: for (int i = 0; i < words; i++) M.Write32(0x80000000u | (madr + 4 * (uint)i), Cd.DataWord()); break;
            case 4: Spu.Dma(madr, words, toRam); break;
            case 6:   // ordering table clear: each entry points at the one before; the first ends the list
                for (int i = 0; i < words; i++) {
                    uint a = madr - 4 * (uint)i;
                    M.Write32(0x80000000u | a, i == words - 1 ? 0x00ffffffu : (a - 4) & 0x1fffff);
                }
                break;
        }
        regs[(b + 8) / 4] = chcr & ~0x11000000u;
        uint dicr = regs[0xf4 / 4];
        if ((dicr & (1u << (16 + ch))) != 0) {
            dicr |= 1u << (24 + ch);
            if ((dicr & 0x00800000u) != 0) { dicr |= 0x80000000u; Raise(3); }
            regs[0xf4 / 4] = dicr;
        }
    }
}

// ---- the CD drive (register interface as in nocash's psx-spx), reading the disc image you supplied
internal static class Cd {
    internal static string ImagePath; static FileStream img;
    static int index, intEnable = 0x1f, intFlag; static bool reading;   // the BIOS leaves interrupts enabled after booting the disc
    static readonly Queue<byte> param = new Queue<byte>(), resp = new Queue<byte>();
    static readonly Queue<KeyValuePair<int, byte[]>> pendingIrq = new Queue<KeyValuePair<int, byte[]>>();
    static byte[] data = new byte[0]; static int dataPos; static byte[] sector;
    static int loc, mode; static byte stat = 0x02;
    const long ResponseDelay = 400, SectorPolls = 9000;   // a response; one sector at double speed
    static void Open() { if (img == null) img = new FileStream(ImagePath, FileMode.Open, FileAccess.Read); }
    internal static uint Read(uint r) {
        switch (r) {
            case 0:
                return (uint)(index | (param.Count == 0 ? 8 : 0) | (param.Count < 16 ? 16 : 0) | (resp.Count > 0 ? 32 : 0) | (dataPos < data.Length ? 64 : 0));
            case 1: return resp.Count > 0 ? resp.Dequeue() : 0u;
            case 2: return dataPos < data.Length ? data[dataPos++] : 0u;
            default: return (index & 1) == 0 ? (uint)(intEnable | 0xe0) : (uint)(intFlag | 0xe0);
        }
    }
    internal static int Pending { get { return data.Length - dataPos; } }
    internal static uint DataWord() {
        uint v = 0; for (int i = 0; i < 4; i++) v |= (dataPos < data.Length ? (uint)data[dataPos++] : 0u) << (8 * i); return v;
    }
    internal static void Write(uint r, uint v) {
        int k = (int)(r << 4 | (uint)(r == 0 ? 0 : index));
        if (r == 0) { index = (int)(v & 3); return; }
        if (Trace.Count < 4000) Trace.Add("w " + k.ToString("x2") + "=" + v.ToString("x2") + " flag " + intFlag + " @" + Hw.Now);
        switch (k) {
            case 0x10: Command((int)v); break;
            case 0x20: param.Enqueue((byte)v); break;
            case 0x21: intEnable = (int)(v & 0x1f); if ((intEnable & intFlag) != 0) Hw.Raise(2); break;   // a waiting flag fires once enabled
            case 0x30: if ((v & 0x80) != 0) { if (sector != null) { data = sector; dataPos = 0; sector = null; } } else { data = new byte[0]; dataPos = 0; } break;
            case 0x31:
                intFlag &= ~(int)(v & 0x1f); if ((v & 0x40) != 0) param.Clear();
                if (intFlag == 0 && pendingIrq.Count > 0) Hw.At(ResponseDelay, Next);
                break;
        }
    }
    static void Queue(int type, params byte[] r) { pendingIrq.Enqueue(new KeyValuePair<int, byte[]>(type, r)); if (pendingIrq.Count == 1 && intFlag == 0) Hw.At(ResponseDelay, Next); }
    static void Next() {
        if (intFlag != 0 || pendingIrq.Count == 0) return;
        var e = pendingIrq.Dequeue(); resp.Clear(); foreach (var b in e.Value) resp.Enqueue(b);
        intFlag = e.Key; if ((intEnable & intFlag) != 0) Hw.Raise(2);
        Trace.Add("int" + e.Key + " " + BitConverter.ToString(e.Value) + ((intEnable & intFlag) != 0 ? "" : " (masked)") + " @" + Hw.Now);
    }
    static int Bcd(byte b) { return (b >> 4) * 10 + (b & 15); }
    internal static readonly List<string> Trace = new List<string>();
    internal static string Who() { var fr = new List<string>(); foreach (var l in new System.Diagnostics.StackTrace().ToString().Split('\n')) { int i = l.IndexOf(".F8"); if (i > 0) fr.Add(l.Substring(i + 1, 9)); } return string.Join("<", fr.ToArray()); }
    static void Command(int c) {
        var p = param.ToArray(); param.Clear();
        Trace.Add("cmd " + c.ToString("x2") + (p.Length > 0 ? " " + BitConverter.ToString(p) : "") + " @" + Hw.Now + (Trace.Count < 30 ? " " + Who() : ""));
        switch (c) {
            case 0x01: Queue(3, stat); break;                                    // Getstat
            case 0x02: loc = (Bcd(p[0]) * 60 + Bcd(p[1])) * 75 + Bcd(p[2]) - 150; Seeks.Add(loc); Queue(3, stat); break;   // Setloc
            case 0x06: case 0x1b:                                                // ReadN / ReadS
                reading = true; stat = 0x22; Queue(3, stat); readGen++; int g = readGen; Hw.At(SectorPolls, () => ReadSector(g)); break;
            case 0x09: reading = false; readGen++; stat = 0x02; Queue(3, stat); Queue(2, stat); break;   // Pause
            case 0x0a: reading = false; readGen++; stat = 0x02; mode = 0; Queue(3, stat); Queue(2, stat); break;   // Init
            case 0x0b: case 0x0c: case 0x0d: Queue(3, stat); break;               // Mute / Demute / Setfilter
            case 0x03: reading = false; readGen++; stat = 0x82; Queue(3, stat); break;   // Play (CD audio: silent for now)
            case 0x04: case 0x05: Queue(3, stat); break;                          // Forward / Backward
            case 0x07: reading = false; readGen++; stat = 0x02; Queue(3, stat); Queue(2, stat); break;   // Standby
            case 0x08: reading = false; readGen++; stat = 0x00; Queue(3, stat); Queue(2, stat); break;   // Stop
            case 0x0f: Queue(3, stat, (byte)mode, 0, 0, 0); break;                // Getparam
            case 0x10: Queue(3, 0, 0, 0, 0, 0, 0, 0, 0); break;                   // GetlocL
            case 0x11: Queue(3, 1, 1, 0, 0, 0, 0, 0, 0); break;                   // GetlocP
            case 0x12: Queue(3, stat); Queue(2, stat); break;                     // SetSession
            case 0x0e: mode = p.Length > 0 ? p[0] : 0; Queue(3, stat); break;     // Setmode
            case 0x13: Queue(3, stat, 1, 1); break;                               // GetTN
            case 0x14: Queue(3, stat, 0, 2); break;                               // GetTD
            case 0x15: case 0x16: Queue(3, stat); Queue(2, stat); break;          // SeekL / SeekP
            case 0x19: Queue(3, 0x94, 0x09, 0x19, 0xc0); break;                   // Test 20h: BIOS date
            case 0x1a: Queue(3, stat); Queue(2, 0x02, 0x00, 0x20, 0x00, (byte)'S', (byte)'C', (byte)'E', (byte)'A'); break;   // GetID
            case 0x1e: Queue(3, stat); Queue(2, stat); break;                     // ReadTOC
            default: throw new InvalidOperationException("CD command " + c.ToString("x2"));
        }
    }
    static int readGen; internal static int SectorsRead; internal static readonly List<int> Seeks = new List<int>();
    static void ReadSector(int g) {
        if (!reading || g != readGen) return;
        Open(); var raw = new byte[2352]; img.Position = (long)(loc + 150 - 150) * 2352 + 0; img.Read(raw, 0, 2352);
        bool whole = (mode & 0x20) != 0;
        sector = new byte[whole ? 0x924 : 0x800]; Buffer.BlockCopy(raw, whole ? 12 : 24, sector, 0, sector.Length);
        loc++; SectorsRead++;
        Queue(1, stat);
        Hw.At((mode & 0x80) != 0 ? SectorPolls : SectorPolls * 2, () => ReadSector(g));
    }
}

// ---- GPU ports: VRAM, transfers, and the drawing commands collected for the renderer (rasterizer next)
internal static class Gpu {
    internal static readonly ushort[] Vram = new ushort[1024 * 512];
    static uint status = 0x14802000u; static readonly List<uint> cmd = new List<uint>(); static int need;
    static int upX, upY, upW, upH, upN; static bool uploading;
    static int dnX, dnY, dnW, dnH, dnN; static bool downloading;
    internal static uint DisplayX, DisplayY, DisplayW = 320, DisplayH = 240;
    internal static readonly List<uint[]> Prims = new List<uint[]>();   // this frame's drawing commands
    internal static uint Field;   // toggled at each VBlank: GPUSTAT bit 31 (the field being shown, in interlaced modes)
    internal static uint Status() {
        bool interlaced = (status & 0x00400000u) != 0;
        uint odd = interlaced ? Field : (uint)(Hw.Now & 1);   // otherwise it flips every line
        return (status & 0x7fffffffu) | 0x1c000000u | (odd << 31);
    }
    internal static uint ReadData() {
        if (!downloading) return 0;
        uint v = 0;
        for (int k = 0; k < 2; k++) {
            int x = dnX + dnN % dnW, y = dnY + dnN / dnW; v |= (uint)Vram[(y & 511) * 1024 + (x & 1023)] << (16 * k); dnN++;
        }
        if (dnN >= dnW * dnH) downloading = false;
        return v;
    }
    static int Words(uint op) {
        uint c = op >> 24;
        if (c >= 0x20 && c < 0x40) { bool quad = (c & 8) != 0, tex = (c & 4) != 0, shade = (c & 0x10) != 0; int v = quad ? 4 : 3; return 1 + v * (1 + (tex ? 1 : 0)) + (shade ? v - 1 : 0); }
        if (c >= 0x40 && c < 0x60) return (c & 8) != 0 ? -1 : (c & 0x10) != 0 ? 4 : 3;   // lines; polylines end with 0x5xxx5xxx
        if (c >= 0x60 && c < 0x80) { int sz = (int)(c >> 3 & 3); return 2 + ((c & 4) != 0 ? 1 : 0) + (sz == 0 ? 1 : 0); }
        if (c == 0x02) return 3; if (c == 0xa0 || c == 0xc0) return 3; if (c == 0x80) return 4;
        return 1;
    }
    internal static void Gp0(uint v) {
        if (uploading) {
            for (int k = 0; k < 2 && upN < upW * upH; k++) {
                int x = upX + upN % upW, y = upY + upN / upW; Vram[(y & 511) * 1024 + (x & 1023)] = (ushort)(v >> (16 * k)); upN++;
            }
            if (upN >= upW * upH) uploading = false;
            return;
        }
        cmd.Add(v);
        if (cmd.Count == 1) need = Words(v);
        if (need < 0) {   // polyline: until the terminator
            uint c = cmd[0] >> 24;
            if (cmd.Count > 3 && (v & 0xf000f000u) == 0x50005000u) { GpuDraw.Command(cmd.ToArray()); cmd.Clear(); }
            return;
        }
        if (cmd.Count < need) return;
        var w = cmd.ToArray(); cmd.Clear(); uint op = w[0] >> 24;
        if (op == 0xa0) { upX = (int)(w[1] & 0x3ff); upY = (int)(w[1] >> 16 & 0x1ff); upW = (int)(((w[2] & 0xffff) - 1 & 0x3ff) + 1); upH = (int)(((w[2] >> 16) - 1 & 0x1ff) + 1); upN = 0; uploading = true; return; }
        if (op == 0xc0) { dnX = (int)(w[1] & 0x3ff); dnY = (int)(w[1] >> 16 & 0x1ff); dnW = (int)(((w[2] & 0xffff) - 1 & 0x3ff) + 1); dnH = (int)(((w[2] >> 16) - 1 & 0x1ff) + 1); dnN = 0; downloading = true; return; }
        if (op == 0x80) {   // VRAM to VRAM
            int sx = (int)(w[1] & 0x3ff), sy = (int)(w[1] >> 16 & 0x1ff), dx = (int)(w[2] & 0x3ff), dy = (int)(w[2] >> 16 & 0x1ff);
            int ww = (int)(((w[3] & 0xffff) - 1 & 0x3ff) + 1), hh = (int)(((w[3] >> 16) - 1 & 0x1ff) + 1);
            var tmp = new ushort[ww * hh];
            for (int y = 0; y < hh; y++) for (int x = 0; x < ww; x++) tmp[y * ww + x] = Vram[((sy + y) & 511) * 1024 + ((sx + x) & 1023)];
            for (int y = 0; y < hh; y++) for (int x = 0; x < ww; x++) Vram[((dy + y) & 511) * 1024 + ((dx + x) & 1023)] = tmp[y * ww + x];
            return;
        }
        GpuDraw.Command(w);
    }
    internal static void Gp1(uint v) {
        switch (v >> 24) {
            case 0x00: status = 0x14802000u; cmd.Clear(); uploading = downloading = false; break;
            case 0x01: cmd.Clear(); uploading = false; break;
            case 0x03: status = (status & ~0x00800000u) | ((v & 1) << 23); break;
            case 0x04: status = (status & ~0x60000000u) | ((v & 3) << 29); break;
            case 0x05: DisplayX = v & 0x3ff; DisplayY = v >> 10 & 0x1ff; break;
            case 0x08: status = (status & ~0x007f4000u) | ((v & 0x3f) << 17) | ((v & 0x40) << 10); DisplayW = (v & 0x40) != 0 ? 368u : (v & 3) == 1 ? 320u : (v & 3) == 0 ? 256u : (v & 3) == 2 ? 512u : 640u; DisplayH = (v & 4) != 0 ? 480u : 240u; break;
        }
    }
}

// ---- SPU: registers and sound RAM (the sound itself comes later)
internal static class Spu {
    static readonly ushort[] reg = new ushort[0x200];
    internal static readonly byte[] Ram = new byte[0x80000];
    static int addr;
    internal static uint Read(uint p, int n) {
        int i = (int)(p - 0x1f801c00u) >> 1;
        if (p == 0x1f801daeu) return (uint)(reg[0x1aa >> 1] & 0x3f);   // SPUSTAT mirrors SPUCNT's mode bits, never busy
        return reg[i & 0x1ff] | (n == 4 ? (uint)reg[(i + 1) & 0x1ff] << 16 : 0);
    }
    internal static void Write(uint p, int n, uint v) {
        int i = (int)(p - 0x1f801c00u) >> 1;
        reg[i & 0x1ff] = (ushort)v; if (n == 4) reg[(i + 1) & 0x1ff] = (ushort)(v >> 16);
        if (p == 0x1f801da6u) addr = (int)(v & 0xffff) * 8;
        if (p == 0x1f801da8u) { Ram[addr & 0x7ffff] = (byte)v; Ram[(addr + 1) & 0x7ffff] = (byte)(v >> 8); addr += 2; }
    }
    internal static void Dma(uint madr, int words, bool toRam) {
        for (int k = 0; k < words; k++) {
            uint a = 0x80000000u | (madr + 4 * (uint)k);
            if (toRam) Hw.M.Write32(a, (uint)(Ram[addr & 0x7ffff] | Ram[(addr + 1) & 0x7ffff] << 8 | Ram[(addr + 2) & 0x7ffff] << 16 | Ram[(addr + 3) & 0x7ffff] << 24));
            else { uint v = Hw.M.Read32(a); for (int b = 0; b < 4; b++) Ram[(addr + b) & 0x7ffff] = (byte)(v >> (8 * b)); }
            addr += 4;
        }
    }
}
