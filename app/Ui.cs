using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// Legend of Dragoon dialogue UI drawn straight into the 384x256 field buffer, using the game's own art
// (font, text box frame and 'next' arrow) extracted from the player's disc into Ui.bin by tools/export_ui.py.
internal sealed class UiArt {
    readonly byte[] mask; readonly int maskW;
    readonly int cellW, cellH;
    readonly Dictionary<char, int[]> glyphs = new Dictionary<char, int[]>();   // col, row, left, width
    readonly ushort[] frame; readonly int frameW, frameH;
    readonly ushort[] arrow; readonly int arrowW, arrowH, arrowFrames;
    readonly ushort[] marker; readonly int markerW, markerH, markerFrames;   // spinning red exit triangle (Ui.bin v2)
    readonly ushort[] icon; readonly int iconW, iconH;                       // '!' interaction icon (Ui.bin v3)

    // How much of the scene shows through a text box: 0.5 is PS1 mode 0 (indoors); lower is darker (outdoors).
    internal float BackgroundKeep = 0.5f;

    // Look: PS1 semi-transparency mode 0 (half background, half fill) over a dark navy gradient.
    internal static int FillTopR = 18, FillTopG = 26, FillTopB = 66, FillBottomR = 2, FillBottomG = 6, FillBottomB = 26;
    internal const int TextColour = unchecked((int)0xfff8f8f8);
    internal const int PadX = 10, PadY = 7, LineHeight = 13, MaxTextWidth = 232, MaxLines = 4;

    internal UiArt(string path) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODU") throw new Exception("Ui.bin has the wrong header.");
            uint version = r.ReadUInt32();
            maskW = r.ReadUInt16(); int maskH = r.ReadUInt16();
            mask = r.ReadBytes(maskW * maskH);
            cellW = r.ReadByte(); cellH = r.ReadByte(); int count = r.ReadUInt16();
            for (int i = 0; i < count; i++) {
                char c = (char)r.ReadUInt16();
                glyphs[c] = new int[] { r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte() };
            }
            frameW = r.ReadUInt16(); frameH = r.ReadUInt16();
            frame = new ushort[frameW * frameH];
            for (int i = 0; i < frame.Length; i++) frame[i] = r.ReadUInt16();
            arrowW = r.ReadUInt16(); arrowH = r.ReadUInt16(); arrowFrames = r.ReadByte();
            arrow = new ushort[arrowW * arrowH];
            for (int i = 0; i < arrow.Length; i++) arrow[i] = r.ReadUInt16();
            if (version >= 2) {
                markerW = r.ReadUInt16(); markerH = r.ReadUInt16(); markerFrames = r.ReadByte();
                marker = new ushort[markerW * markerH];
                for (int i = 0; i < marker.Length; i++) marker[i] = r.ReadUInt16();
            }
            if (version >= 3) {
                iconW = r.ReadUInt16(); iconH = r.ReadUInt16();
                icon = new ushort[iconW * iconH];
                for (int i = 0; i < icon.Length; i++) icon[i] = r.ReadUInt16();
            }
        }
    }

    // The game's Latin font has no ';', curly quotes or ellipsis: map them to what it does have.
    internal string Normalize(string text) {
        var sb = new StringBuilder();
        foreach (char raw in text) {
            string c;
            switch (raw) {
                case '’': case '‘': case '`': c = "'"; break;
                case '“': case '”': c = "\""; break;
                case '…': c = "..."; break;
                case '–': c = "-"; break;
                case ';': c = ","; break;
                case '\r': case '\n': case '\t': c = " "; break;
                default: c = raw.ToString(); break;
            }
            foreach (char d in c) sb.Append(glyphs.ContainsKey(d) ? d : (char.IsWhiteSpace(d) ? ' ' : '?'));
        }
        return sb.ToString();
    }
    internal int Width(string text) {
        int w = 0;
        foreach (char c in text) w += glyphs[c][3] + 1;
        return text.Length > 0 ? w - 1 : 0;
    }
    internal List<string> Wrap(string text, int maxWidth) {
        var lines = new List<string>(); string line = "";
        foreach (string word in Normalize(text).Split(' ')) {
            if (word.Length == 0) continue;
            if (Width(word) > maxWidth) {
                if (line.Length > 0) { lines.Add(line); line = ""; }
                foreach (char c in word) {
                    if (Width(line+c) > maxWidth) { lines.Add(line); line = ""; }
                    line += c;
                }
                continue;
            }
            string attempt = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Width(attempt) > maxWidth) { lines.Add(line); line = word; }
            else line = attempt;
        }
        lines.Add(line);
        return lines;
    }

    internal void Text(int[] px, int x, int y, string text, int colour) {
        foreach (char c in text) {
            int[] g = glyphs[c];
            int sx = g[0] * cellW + g[2], sy = g[1] * cellH;
            for (int j = 0; j < cellH; j++) {
                int yy = y + j; if (yy < 0 || yy >= Field.H) continue;
                for (int i = 0; i < g[3]; i++) {
                    int xx = x + i; if (xx < 0 || xx >= Field.W) continue;
                    if (mask[(sy + j) * maskW + sx + i] != 0) px[yy * Field.W + xx] = colour;
                }
            }
            x += g[3] + 1;
        }
    }

    static int C15(int v) {
        int r = (v & 31) * 255 / 31, g = ((v >> 5) & 31) * 255 / 31, b = ((v >> 10) & 31) * 255 / 31;
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    }
    static int Slice(int i, int n, int src) {          // 9-slice: 3-pixel corners fixed, middle stretched
        const int m = 3;
        if (i < m) return i;
        if (i >= n - m) return src - (n - i);
        return m + (i - m) * (src - 2 * m) / Math.Max(1, n - 2 * m);
    }

    internal void Box(int[] px, int x, int y, int w, int h) {
        for (int j = 2; j < h - 2; j++) {
            int yy = y + j; if (yy < 0 || yy >= Field.H) continue;
            float t = (j - 2) / (float)Math.Max(1, h - 5);
            int fr = (int)(FillTopR + (FillBottomR - FillTopR) * t), fg = (int)(FillTopG + (FillBottomG - FillTopG) * t), fb = (int)(FillTopB + (FillBottomB - FillTopB) * t);
            for (int i = 2; i < w - 2; i++) {
                int xx = x + i; if (xx < 0 || xx >= Field.W) continue;
                int o = yy * Field.W + xx, d = px[o];
                float k = BackgroundKeep;
                int r = (int)(((d >> 16) & 255) * k + fr * (1 - k)), g = (int)(((d >> 8) & 255) * k + fg * (1 - k)), b = (int)((d & 255) * k + fb * (1 - k));
                px[o] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
        for (int j = 0; j < h; j++) {
            int yy = y + j; if (yy < 0 || yy >= Field.H) continue;
            int sy = Slice(j, h, frameH);
            for (int i = 0; i < w; i++) {
                if (j >= 3 && j < h - 3 && i >= 3 && i < w - 3) continue;
                int xx = x + i; if (xx < 0 || xx >= Field.W) continue;
                int v = frame[sy * frameW + Slice(i, w, frameW)];
                if (v != 0) px[yy * Field.W + xx] = C15(v);
            }
        }
    }

    internal void Arrow(int[] px, int x, int y, int step) {
        int f = ((step % arrowFrames) + arrowFrames) % arrowFrames;
        for (int j = 0; j < arrowH; j++) {
            int yy = y + j; if (yy < 0 || yy >= Field.H) continue;
            for (int i = 0; i < 16; i++) {
                int xx = x + i; if (xx < 0 || xx >= Field.W) continue;
                int v = arrow[j * arrowW + f * 16 + i];
                if (v != 0) px[yy * Field.W + xx] = C15(v);
            }
        }
    }

    // Exit marker: 16x16 frame centred on x, sitting on 'bottom'. 12 frames make one full spin.
    internal void Marker(int[] px, float cx, float bottom, int step) {
        DrawMarker(px,cx,bottom,step,2);
    }

    internal void DrawMarker(int[] px, float cx, float bottom, int step, int danger) {
        if (marker == null) return;
        int f = ((step % markerFrames) + markerFrames) % markerFrames;
        int x0 = (int)cx - 8, y0 = (int)bottom - 16;
        for (int j = 0; j < 16; j++) {
            int yy = y0 + j; if (yy < 0 || yy >= Field.H) continue;
            for (int i = 0; i < 16; i++) {
                int xx = x0 + i; if (xx < 0 || xx >= Field.W) continue;
                int v = marker[j * markerW + f * 16 + i];
                if (v == 0) continue;
                int red = v & 31, green = (v >> 5) & 31, blue = (v >> 10) & 31;
                if (danger == 0) v = blue | (green << 5) | (red << 10);
                else if (danger == 1) v = red | (red << 5) | (blue << 10);
                px[yy * Field.W + xx] = C15(v);
            }
        }
    }

    // The '!' the game shows over something Rose can use, centred on x with its bottom at 'bottom'.
    internal void Icon(int[] px, float cx, float bottom) {
        if (icon == null) return;
        int x0 = (int)cx - iconW / 2, y0 = (int)bottom - iconH;
        for (int j = 0; j < iconH; j++) {
            int yy = y0 + j; if (yy < 0 || yy >= Field.H) continue;
            for (int i = 0; i < iconW; i++) {
                int xx = x0 + i; if (xx < 0 || xx >= Field.W) continue;
                int v = icon[j * iconW + i];
                if (v != 0) px[yy * Field.W + xx] = C15(v);
            }
        }
    }

    // A speech box with a name plate. 'shown' = characters revealed so far (typewriter effect).
    internal void Speech(int[] px, string name, string text, float headX, float headY, float feetY, int shown, int arrowStep) {
        List<string> lines = Wrap(text, MaxTextWidth);
        int tw = 0; foreach (string l in lines) tw = Math.Max(tw, Width(l));
        int w = tw + 2 * PadX, h = lines.Count * LineHeight + 2 * PadY - 1;
        int bx = Math.Max(4, Math.Min(Field.W - w - 4, (int)(headX - w / 2f)));
        int by = (int)headY - h - 4;
        if (by < 14) by = (int)feetY + 16;                       // no room above the head: sit under the feet
        by = Math.Max(14, Math.Min(Field.H - h - 24, by));       // stay clear of the input strip
        Box(px, bx, by, w, h);
        int left = shown;
        for (int k = 0; k < lines.Count && left > 0; k++) {
            string l = lines[k].Substring(0, Math.Min(lines[k].Length, left));
            Text(px, bx + PadX, by + PadY + k * LineHeight, l, TextColour);
            left -= lines[k].Length + 1;
        }
        if (!string.IsNullOrEmpty(name)) {
            string n = Normalize(name);
            Box(px, bx + 8, by - 12, Width(n) + 14, 19);
            Text(px, bx + 15, by - 8, n, TextColour);
        }
        if (arrowStep >= 0) Arrow(px, bx + w / 2 - 8, by + h - 8, arrowStep);
    }

    internal void Caption(int[] px, string text) {
        string t = Normalize(text);
        int w = Width(t) + 2 * PadX, h = LineHeight + 2 * PadY - 1;
        int x = (Field.W - w) / 2, y = 10;
        Box(px, x, y, w, h);
        Text(px, x + PadX, y + PadY, t, TextColour);
    }
}

// Two output pixels per source axis. Keep straight sprite strokes defined
// while rounding their diagonal corners and lightly filtering painted faces.
internal static class InterfaceScaler {
    static uint Average(uint a, uint b) {
        return (a & b) + (((a ^ b) & 0xfefefefeu) >> 1);
    }

    static uint Corner(uint centre, uint side, uint vertical, bool diagonal) {
        if (side == vertical && diagonal) return Average(centre, side);
        return Average(centre, Average(centre, Average(side, vertical)));
    }

    // Packed premultiplied ARGB also lets the edge filter operate on coverage.
    static int Over(uint colour, int scene) {
        int alpha = (int)(colour >> 24);
        if (alpha == 255) return (int)colour;
        if (alpha == 0) return scene;
        int keep = 255 - alpha;
        int r = (int)((colour >> 16) & 255) + (((scene >> 16) & 255) * keep + 127) / 255;
        int g = (int)((colour >> 8) & 255) + (((scene >> 8) & 255) * keep + 127) / 255;
        int b = (int)(colour & 255) + ((scene & 255) * keep + 127) / 255;
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    }

    internal static void Draw2x(int[] source, int[] target) {
        const int w = Field.W, h = Field.H;
        for (int y = 0; y < h; y++) {
            int row = y*w, up = Math.Max(0,y-1)*w, down = Math.Min(h-1,y+1)*w;
            for (int x = 0; x < w; x++) {
                uint c = (uint)source[row+x], n = (uint)source[up+x], s = (uint)source[down+x];
                uint l = (uint)source[row+Math.Max(0,x-1)], r = (uint)source[row+Math.Min(w-1,x+1)];
                if ((c|n|s|l|r)==0) continue;
                int o = (row*2+x)*2, below = o+2*w;
                bool diagonal = n!=s && l!=r;
                target[o] = Over(Corner(c,l,n,diagonal),target[o]);
                target[o+1] = Over(Corner(c,r,n,diagonal),target[o+1]);
                target[below] = Over(Corner(c,l,s,diagonal),target[below]);
                target[below+1] = Over(Corner(c,r,s,diagonal),target[below+1]);
            }
        }
    }
}
