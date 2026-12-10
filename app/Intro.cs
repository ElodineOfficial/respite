using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// The boot movie: the captioned montage the game plays before its title, decoded from your own disc 1
// (/STR/DEMOH.IKI; see tools/export_intro.py and tools/iki.py). Intro.bin holds its 1,364 frames (320x192, 15 a second) as JPEGs with
// their start times; Intro.xa is its soundtrack, the disc's CD-XA ADPCM sectors as they are, decoded here to a WAV
// in memory at startup. The picture is stretched to the field's width, letterboxed as
// the game shows it, and timed against the clock the sound started on. Confirm (X), Back, AI chat or Space skips: picture
// and sound fade out together, then the title begins.
internal sealed class IntroMovie : IDisposable {
    internal const int W = Field.W, H = Field.H;
    internal readonly int[] Pixels = new int[W * H];
    internal bool Done;

    readonly int mw, mh, th, top;
    readonly int[] startMs; readonly byte[][] jpg;
    readonly int[] movie; int shown = -1;
    readonly int[] sx0, sx1, wx; readonly int[] sy0, sy1, wy;     // bilinear stretch tables
    readonly double length;
    SoundPlayer player; MemoryStream wav;
    uint volume; bool volumeSaved;

    double start = -1, now, skipAt = -1;
    const double SkipFade = 0.7, EndHold = 0.3;

    [DllImport("winmm.dll")] static extern int waveOutGetVolume(IntPtr device, out uint volume);
    [DllImport("winmm.dll")] static extern int waveOutSetVolume(IntPtr device, uint volume);

    internal IntroMovie(string path, string soundPath) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODM") throw new Exception(path + " is not a movie file.");
            r.ReadInt32();
            mw = r.ReadUInt16(); mh = r.ReadUInt16();
            int n = r.ReadInt32(); startMs = new int[n]; jpg = new byte[n][];
            for (int i = 0; i < n; i++) { startMs[i] = r.ReadInt32(); int size = r.ReadInt32(); jpg[i] = r.ReadBytes(size); }
        }
        if (jpg.Length == 0) throw new Exception(path + " has no frames.");
        length = startMs[startMs.Length - 1] / 1000.0 + 1.0 / 15;
        movie = new int[mw * mh];
        th = Math.Min(H, mh * W / mw); top = (H - th) / 2;
        sx0 = new int[W]; sx1 = new int[W]; wx = new int[W];
        for (int x = 0; x < W; x++) {
            double f = Math.Max(0, (x + 0.5) * mw / W - 0.5); int a = Math.Min(mw - 1, (int)f);
            sx0[x] = a; sx1[x] = Math.Min(mw - 1, a + 1); wx[x] = (int)((f - a) * 256);
        }
        sy0 = new int[th]; sy1 = new int[th]; wy = new int[th];
        for (int y = 0; y < th; y++) {
            double f = Math.Max(0, (y + 0.5) * mh / th - 0.5); int a = Math.Min(mh - 1, (int)f);
            sy0[y] = a; sy1[y] = Math.Min(mh - 1, a + 1); wy[y] = (int)((f - a) * 256);
        }
        for (int i = 0; i < Pixels.Length; i++) Pixels[i] = unchecked((int)0xff000000);
        if (File.Exists(soundPath)) {
            try { wav = XaToWav(soundPath); player = new SoundPlayer(wav); player.Load(); }
            catch (Exception e) { Runtime.Log("Intro sound unavailable: " + e.Message); player = null; }
        } else Runtime.Log("No Intro.xa: the opening plays silently.");
    }

    internal void Tick(double t) {
        now = t;
        if (Done) return;
        if (start < 0) {
            start = t;
            if (player != null) { try { player.Play(); } catch (Exception e) { Runtime.Log("Intro sound failed: " + e.Message); player = null; } }
        }
        if (skipAt >= 0) {
            double k = Math.Min(1, (now - skipAt) / SkipFade);
            SetVolume(1 - k);
            if (k >= 1) Finish();
        }
        else if (now - start > length + EndHold) Finish();
    }

    // Confirm, Back, AI chat (X, Esc, E by default) or Space: skip. Held keys don't count, so the press that started the game can't skip it.
    internal void Key(Keys k, bool repeat) {
        if (repeat || start < 0 || skipAt >= 0 || Done) return;
        int act = Bindings.Action(k);
        if (act == Bindings.Confirm || act == Bindings.Back || act == Bindings.Chat || (k & Keys.KeyCode) == Keys.Space) skipAt = now;
    }
    internal bool Skipping { get { return skipAt >= 0; } }

    internal void Draw() {
        double t = start < 0 ? 0 : now - start;
        int ms = (int)(t * 1000), i = Math.Max(0, shown);
        while (i + 1 < startMs.Length && startMs[i + 1] <= ms) i++;
        if (i != shown) { Decode(i); shown = i; }
        int f = 256;
        if (skipAt >= 0) { double k = Math.Min(1, (now - skipAt) / SkipFade); k = k * k * (3 - 2 * k); f = (int)((1 - k) * 256); }
        for (int y = 0; y < th; y++) {
            int r0 = sy0[y] * mw, r1 = sy1[y] * mw, b = wy[y], a = 256 - b, o = (top + y) * W;
            for (int x = 0; x < W; x++) {
                int p00 = movie[r0 + sx0[x]], p01 = movie[r0 + sx1[x]], p10 = movie[r1 + sx0[x]], p11 = movie[r1 + sx1[x]];
                int d = wx[x], c = 256 - d;
                int R = Lerp(p00 >> 16, p01 >> 16, p10 >> 16, p11 >> 16, c, d, a, b);
                int G = Lerp(p00 >> 8, p01 >> 8, p10 >> 8, p11 >> 8, c, d, a, b);
                int B = Lerp(p00, p01, p10, p11, c, d, a, b);
                Pixels[o + x] = unchecked((int)0xff000000) | ((R * f >> 8) << 16) | ((G * f >> 8) << 8) | (B * f >> 8);
            }
        }
    }
    static int Lerp(int p00, int p01, int p10, int p11, int c, int d, int a, int b) {
        int upper = (p00 & 255) * c + (p01 & 255) * d, lower = (p10 & 255) * c + (p11 & 255) * d;
        return (upper * a + lower * b) >> 16;
    }

    // CD-XA ADPCM (4-bit): each 128-byte sound group has 8 units of 28 samples; a unit's parameter byte gives its shift
    // and prediction filter. Stereo units alternate left, right. Intro.xa: 'LODX', u32 version, u32 rate, u8 stereo,
    // 3 pad bytes, u32 sectors, then 2,304 bytes a sector.
    static readonly int[] XaK0 = { 0, 60, 115, 98 }, XaK1 = { 0, 0, -52, -55 };
    static MemoryStream XaToWav(string path) {
        byte[] d = File.ReadAllBytes(path);
        if (d.Length < 20 || Encoding.ASCII.GetString(d, 0, 4) != "LODX") throw new Exception(path + " is not a sound file.");
        int rate = BitConverter.ToInt32(d, 8), sectors = BitConverter.ToInt32(d, 16);
        bool stereo = d[12] != 0;
        if (d.Length < 20 + sectors * 2304) throw new Exception(path + " is cut short.");
        int channels = stereo ? 2 : 1, count = sectors * 18 * 8 * 28;
        byte[] buf = new byte[44 + count * 2];
        Encoding.ASCII.GetBytes("RIFF").CopyTo(buf, 0); BitConverter.GetBytes(36 + count * 2).CopyTo(buf, 4);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(buf, 8); BitConverter.GetBytes(16).CopyTo(buf, 16);
        BitConverter.GetBytes((short)1).CopyTo(buf, 20); BitConverter.GetBytes((short)channels).CopyTo(buf, 22);
        BitConverter.GetBytes(rate).CopyTo(buf, 24); BitConverter.GetBytes(rate * channels * 2).CopyTo(buf, 28);
        BitConverter.GetBytes((short)(channels * 2)).CopyTo(buf, 32); BitConverter.GetBytes((short)16).CopyTo(buf, 34);
        Encoding.ASCII.GetBytes("data").CopyTo(buf, 36); BitConverter.GetBytes(count * 2).CopyTo(buf, 40);
        int[] old = new int[2], older = new int[2]; short[] unit = new short[8 * 28];
        int o = 44;
        for (int sec = 0; sec < sectors; sec++)
            for (int g = 0; g < 18; g++) {
                int gp = 20 + sec * 2304 + g * 128;
                for (int u = 0; u < 8; u++) {
                    int param = d[gp + 4 + u], shift = param & 15, filt = (param >> 4) & 3, ch = stereo ? (u & 1) : 0;
                    int k0 = XaK0[filt], k1 = XaK1[filt];
                    for (int j = 0; j < 28; j++) {
                        int nib = (d[gp + 16 + j * 4 + u / 2] >> (4 * (u & 1))) & 15;
                        if ((nib & 8) != 0) nib -= 16;
                        int v = ((nib << 12) >> shift) + ((old[ch] * k0 + older[ch] * k1 + 32) >> 6);
                        v = Math.Max(-32768, Math.Min(32767, v));
                        older[ch] = old[ch]; old[ch] = v; unit[u * 28 + j] = (short)v;
                    }
                }
                for (int j0 = 0; j0 < 8 * 28; j0++) {
                    // stereo: pairs of units interleave L, R sample by sample; mono: units in order
                    int idx = stereo ? ((j0 / 56) * 2 + (j0 & 1)) * 28 + (j0 % 56) / 2 : j0;
                    short v16 = unit[idx];
                    buf[o++] = (byte)v16; buf[o++] = (byte)(v16 >> 8);
                }
            }
        return new MemoryStream(buf);
    }

    void Decode(int i) {
        using (var stream = new MemoryStream(jpg[i]))
        using (var bmp = new Bitmap(stream)) {
            var bits = bmp.LockBits(new Rectangle(0, 0, mw, mh), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            try { for (int y = 0; y < mh; y++) Marshal.Copy(bits.Scan0 + y * bits.Stride, movie, y * mw, mw); }
            finally { bmp.UnlockBits(bits); }
        }
    }

    // Fading the sound uses this program's own wave volume (the mixer's per-application slider); it's put back after.
    void SetVolume(double k) {
        if (player == null) return;
        try {
            if (!volumeSaved) { uint v; if (waveOutGetVolume(IntPtr.Zero, out v) != 0) return; volume = v; volumeSaved = true; }
            double l = (volume & 0xffff) * k, r = (volume >> 16) * k;
            waveOutSetVolume(IntPtr.Zero, (uint)l | ((uint)r << 16));
        } catch (Exception) { }
    }

    void Finish() {
        if (Done) return;
        Done = true;
        if (player != null) { try { player.Stop(); } catch (Exception) { } }
        if (volumeSaved) { try { waveOutSetVolume(IntPtr.Zero, volume); } catch (Exception) { } }
    }

    public void Dispose() {
        Finish();
        if (player != null) { player.Dispose(); player = null; }
        if (wav != null) { wav.Dispose(); wav = null; }
    }
}
