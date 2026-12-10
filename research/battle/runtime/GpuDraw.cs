// The GPU's drawing, in software: the commands the game sends (GP0) drawn into VRAM as the console's GPU draws them.
// Polygons (flat, shaded, textured: 4-, 8- and 15-bit textures through CLUTs), rectangles and sprites, lines, fills;
// semi-transparency, texture windows, the drawing area and offset, raw and modulated texturing. Dithering is left out.
using System;

internal static class GpuDraw {
    static ushort[] V { get { return Gpu.Vram; } }
    // drawing environment (E1-E6)
    static int pageX, pageY, semi, depth; static bool texOff;
    static int twMaskX, twMaskY, twOffX, twOffY;
    static int clipX1, clipY1, clipX2 = 1023, clipY2 = 511, offX, offY;
    static bool setMask, checkMask;
    internal static int Drawn;

    static int S11(uint v) { return ((int)(v << 21)) >> 21; }
    internal static void Command(uint[] w) {
        uint c = w[0] >> 24;
        switch (c) {
            case 0xe1: SetPage(w[0]); return;
            case 0xe2: twMaskX = (int)(w[0] & 31); twMaskY = (int)(w[0] >> 5 & 31); twOffX = (int)(w[0] >> 10 & 31); twOffY = (int)(w[0] >> 15 & 31); return;
            case 0xe3: clipX1 = (int)(w[0] & 1023); clipY1 = (int)(w[0] >> 10 & 511); return;
            case 0xe4: clipX2 = (int)(w[0] & 1023); clipY2 = (int)(w[0] >> 10 & 511); return;
            case 0xe5: offX = S11(w[0]); offY = S11(w[0] >> 11); return;
            case 0xe6: setMask = (w[0] & 1) != 0; checkMask = (w[0] & 2) != 0; return;
            case 0x02: Fill(w); return;
            case 0x00: case 0x01: return;
        }
        if (c >= 0x20 && c < 0x40) { Polygon(w, c); Drawn++; return; }
        if (c >= 0x40 && c < 0x60) { Line(w, c); Drawn++; return; }
        if (c >= 0x60 && c < 0x80) { Rect(w, c); Drawn++; return; }
    }
    static void SetPage(uint v) {
        pageX = (int)(v & 15) * 64; pageY = (int)(v >> 4 & 1) * 256; semi = (int)(v >> 5 & 3); depth = (int)(v >> 7 & 3); texOff = (v & 0x800) != 0;
    }
    static void Fill(uint[] w) {
        ushort col = Rgb15(w[0]);
        int x0 = (int)(w[1] & 0x3f0), y0 = (int)(w[1] >> 16 & 0x1ff), ww = (int)(((w[2] & 0x3ff) + 15) & ~15), hh = (int)(w[2] >> 16 & 0x1ff);
        for (int y = 0; y < hh; y++) for (int x = 0; x < ww; x++) V[((y0 + y) & 511) * 1024 + ((x0 + x) & 1023)] = col;
    }
    static ushort Rgb15(uint c) { return (ushort)((c >> 3 & 31) | (c >> 11 & 31) << 5 | (c >> 19 & 31) << 10); }

    // ---- one pixel: texture, modulation, blending, mask
    static int clutX, clutY, tPageX, tPageY, tDepth, tSemi;
    static ushort Texel(int u, int v) {
        u = (u & ~(twMaskX * 8)) | ((twOffX & twMaskX) * 8); v = (v & ~(twMaskY * 8)) | ((twOffY & twMaskY) * 8);
        u &= 255; v &= 255;
        int row = ((tPageY + v) & 511) * 1024;
        if (tDepth == 0) { int t = V[row + ((tPageX + u / 4) & 1023)] >> ((u & 3) * 4) & 15; return V[(clutY & 511) * 1024 + ((clutX + t) & 1023)]; }
        if (tDepth == 1) { int t = V[row + ((tPageX + u / 2) & 1023)] >> ((u & 1) * 8) & 255; return V[(clutY & 511) * 1024 + ((clutX + t) & 1023)]; }
        return V[row + ((tPageX + u) & 1023)];
    }
    static void Plot(int x, int y, int r, int g, int b, bool textured, bool raw, bool trans, int u, int v) {
        if (x < clipX1 || x > clipX2 || y < clipY1 || y > clipY2) return;
        int i = (y & 511) * 1024 + (x & 1023);
        if (checkMask && (V[i] & 0x8000) != 0) return;
        int pr, pg, pb; bool blend = trans; ushort mask = 0;
        if (textured) {
            ushort t = Texel(u, v);
            if (t == 0) return;
            int tr = t & 31, tg = t >> 5 & 31, tb = t >> 10 & 31;
            if (raw) { pr = tr; pg = tg; pb = tb; }
            else { pr = Math.Min(31, tr * r >> 7); pg = Math.Min(31, tg * g >> 7); pb = Math.Min(31, tb * b >> 7); }
            blend = trans && (t & 0x8000) != 0; mask = (ushort)(t & 0x8000);
        } else { pr = r >> 3; pg = g >> 3; pb = b >> 3; }
        if (blend) {
            ushort d = V[i]; int dr = d & 31, dg = d >> 5 & 31, db = d >> 10 & 31;
            switch (tSemi) {
                case 0: pr = (dr + pr) >> 1; pg = (dg + pg) >> 1; pb = (db + pb) >> 1; break;
                case 1: pr = Math.Min(31, dr + pr); pg = Math.Min(31, dg + pg); pb = Math.Min(31, db + pb); break;
                case 2: pr = Math.Max(0, dr - pr); pg = Math.Max(0, dg - pg); pb = Math.Max(0, db - pb); break;
                default: pr = Math.Min(31, dr + pr / 4); pg = Math.Min(31, dg + pg / 4); pb = Math.Min(31, db + pb / 4); break;
            }
        }
        V[i] = (ushort)(pr | pg << 5 | pb << 10 | mask | (setMask ? 0x8000 : 0));
    }

    // ---- polygons
    struct Vx { public int X, Y, R, G, B, U, V; }
    static void Polygon(uint[] w, uint c) {
        bool quad = (c & 8) != 0, tex = (c & 4) != 0, shade = (c & 0x10) != 0, trans = (c & 2) != 0, raw = (c & 1) != 0;
        int n = quad ? 4 : 3; var vs = new Vx[n]; int k = 1; uint col = w[0];
        for (int i = 0; i < n; i++) {
            if (shade && i > 0) col = w[k++];
            uint xy = w[k++];
            vs[i].X = S11(xy) + offX; vs[i].Y = S11(xy >> 16) + offY;
            vs[i].R = (int)(col & 255); vs[i].G = (int)(col >> 8 & 255); vs[i].B = (int)(col >> 16 & 255);
            if (tex) {
                uint uv = w[k++]; vs[i].U = (int)(uv & 255); vs[i].V = (int)(uv >> 8 & 255);
                if (i == 0) { clutX = (int)(uv >> 16 & 63) * 16; clutY = (int)(uv >> 22 & 511); }
                if (i == 1) { uint tp = uv >> 16; tPageX = (int)(tp & 15) * 64; tPageY = (int)(tp >> 4 & 1) * 256; tSemi = (int)(tp >> 5 & 3); tDepth = (int)(tp >> 7 & 3); SetPage((uint)((w[0] & 0) | tp) | (texOff ? 0x800u : 0)); }
            }
        }
        if (!tex) tSemi = semi;
        if (tex && texOff) tex = false;
        if (!shade) { /* flat: every vertex has the command's colour */ }
        Triangle(vs[0], vs[1], vs[2], tex, raw, trans);
        if (quad) Triangle(vs[1], vs[2], vs[3], tex, raw, trans);
    }
    static long Edge(Vx a, Vx b, int x, int y) { return (long)(b.X - a.X) * (y - a.Y) - (long)(b.Y - a.Y) * (x - a.X); }
    static void Triangle(Vx a, Vx b, Vx c, bool tex, bool raw, bool trans) {
        long area = Edge(a, b, c.X, c.Y);
        if (area == 0) return;
        if (area < 0) { var t = b; b = c; c = t; area = -area; }
        if (Math.Abs(a.X - b.X) > 1023 || Math.Abs(b.X - c.X) > 1023 || Math.Abs(a.X - c.X) > 1023 || Math.Abs(a.Y - b.Y) > 511 || Math.Abs(b.Y - c.Y) > 511 || Math.Abs(a.Y - c.Y) > 511) return;
        int minX = Math.Max(clipX1, Math.Min(a.X, Math.Min(b.X, c.X))), maxX = Math.Min(clipX2, Math.Max(a.X, Math.Max(b.X, c.X)) - 1);
        int minY = Math.Max(clipY1, Math.Min(a.Y, Math.Min(b.Y, c.Y))), maxY = Math.Min(clipY2, Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 1);
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++) {
                long w0 = Edge(b, c, x, y), w1 = Edge(c, a, x, y), w2 = Edge(a, b, x, y);
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                if ((w0 == 0 && !TopLeft(b, c)) || (w1 == 0 && !TopLeft(c, a)) || (w2 == 0 && !TopLeft(a, b))) continue;
                int r = (int)((w0 * a.R + w1 * b.R + w2 * c.R) / area), g = (int)((w0 * a.G + w1 * b.G + w2 * c.G) / area), bl = (int)((w0 * a.B + w1 * b.B + w2 * c.B) / area);
                int u = 0, v = 0;
                if (tex) { u = (int)((w0 * a.U + w1 * b.U + w2 * c.U) / area); v = (int)((w0 * a.V + w1 * b.V + w2 * c.V) / area); }
                Plot(x, y, r, g, bl, tex, raw, trans, u, v);
            }
    }
    static bool TopLeft(Vx a, Vx b) { return (a.Y == b.Y && b.X < a.X) || b.Y > a.Y; }

    // ---- rectangles and sprites
    static void Rect(uint[] w, uint c) {
        bool tex = (c & 4) != 0, trans = (c & 2) != 0, raw = (c & 1) != 0; int sz = (int)(c >> 3 & 3);
        int x0 = S11(w[1]) + offX, y0 = S11(w[1] >> 16) + offY; int k = 2, u0 = 0, v0 = 0;
        if (tex) { uint uv = w[k++]; u0 = (int)(uv & 255); v0 = (int)(uv >> 8 & 255); clutX = (int)(uv >> 16 & 63) * 16; clutY = (int)(uv >> 22 & 511); tPageX = pageX; tPageY = pageY; tDepth = depth; }
        tSemi = semi;
        int ww, hh;
        if (sz == 0) { ww = (int)(w[k] & 0x3ff); hh = (int)(w[k] >> 16 & 0x1ff); } else if (sz == 1) ww = hh = 1; else if (sz == 2) ww = hh = 8; else ww = hh = 16;
        int r = (int)(w[0] & 255), g = (int)(w[0] >> 8 & 255), b = (int)(w[0] >> 16 & 255);
        if (tex && texOff) tex = false;
        for (int y = 0; y < hh; y++) for (int x = 0; x < ww; x++) Plot(x0 + x, y0 + y, r, g, b, tex, raw, trans, u0 + x, v0 + y);
    }
    // ---- lines
    static void Line(uint[] w, uint c) {
        bool shade = (c & 0x10) != 0, trans = (c & 2) != 0; tSemi = semi;
        int k = 1; uint col = w[0]; int px = 0, py = 0, pr = 0, pg = 0, pb = 0; bool first = true;
        while (k < w.Length) {
            if (shade && !first) { if ((w[k] & 0xf000f000u) == 0x50005000u) break; col = w[k++]; }
            if (k >= w.Length || (w[k] & 0xf000f000u) == 0x50005000u && !first) break;
            int x = S11(w[k]) + offX, y = S11(w[k] >> 16) + offY; k++;
            int r = (int)(col & 255), g = (int)(col >> 8 & 255), b = (int)(col >> 16 & 255);
            if (!first) Segment(px, py, pr, pg, pb, x, y, r, g, b, trans);
            px = x; py = y; pr = r; pg = g; pb = b; first = false;
            if ((c & 8) == 0 && k >= (shade ? 4 : 3)) break;
        }
    }
    static void Segment(int x0, int y0, int r0, int g0, int b0, int x1, int y1, int r1, int g1, int b1, bool trans) {
        int n = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (n > 1023) return;
        for (int i = 0; i <= n; i++) {
            int x = n == 0 ? x0 : x0 + (x1 - x0) * i / n, y = n == 0 ? y0 : y0 + (y1 - y0) * i / n;
            Plot(x, y, n == 0 ? r0 : r0 + (r1 - r0) * i / n, n == 0 ? g0 : g0 + (g1 - g0) * i / n, n == 0 ? b0 : b0 + (b1 - b0) * i / n, false, false, trans, 0, 0);
        }
    }
}
