using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;

// One field map rebuilt from the player's disc (Maps.bin, tools/export_maps.py): painted background with
// foreground cut-outs, a per-pixel depth buffer, the game's camera, and the walkable floor polygons.
internal sealed class MapData {
    public int Id, Width, Height; public float Cx, Cy, F;
    public float[] Eye = new float[3], Right = new float[3], Down = new float[3], Fwd = new float[3];
    public int[] Colour; public float[] Depth;
    public float[] Verts; public int[][] Polys;
    public float Shade = 1f;
    // Enhanced (MapsHD.bin, tools/export_maps_hd.py): the painting at twice the size, upscaled layer by layer, and
    // the anti-aliased edges of its cut-outs (front colour, coverage, and the depth of what lies behind them).
    public int HdW, HdH; public int[] HdColour; public float[] HdDepth;
    public int[] EdgeIndex, EdgeFront; public byte[] EdgeA; public float[] EdgeBack;
}

// Software renderer for the field. Characters and props come from Cast.bin (tools/export_cast.py).
internal sealed class Field {
    internal const int W = 384, H = 256;
    internal readonly Dictionary<int, MapData> Maps = new Dictionary<int, MapData>();
    internal readonly Dictionary<string, CastModel> Cast = new Dictionary<string, CastModel>();
    internal readonly int[] Pixels = new int[W * H];
    readonly float[] zbuf = new float[W * H];
    readonly float[] sx = new float[2048], sy = new float[2048], sz = new float[2048];
    // The animated triangle frame carries each TMD corner normal through the pose.
    struct Vec {
        public float X, Y, Z;
        public Vec(float x, float y, float z) { X=x; Y=y; Z=z; }
        public static Vec operator -(Vec a, Vec b) { return new Vec(a.X-b.X,a.Y-b.Y,a.Z-b.Z); }
        public Vec Cross(Vec b) { return new Vec(Y*b.Z-Z*b.Y,Z*b.X-X*b.Z,X*b.Y-Y*b.X); }
        public float Dot(Vec b) { return X*b.X+Y*b.Y+Z*b.Z; }
        public Vec Unit() {
            float length=(float)Math.Sqrt(Dot(this));
            return length>1e-6f ? new Vec(X/length,Y/length,Z/length) : new Vec();
        }
    }
    readonly Vec[] posed = new Vec[2048];
    // Demo light in map coordinates (Y points down). Strength is an artistic setting.
    static readonly Vec KeyLight = new Vec(-.40f,-.75f,-.52f).Unit();
    MapData map;
    internal MapData Current { get { return map; } }

    internal Field(string mapsPath, string castPath) {
        LoadMaps(mapsPath); LoadCast(castPath); LoadLight(Path.Combine(Path.GetDirectoryName(castPath), "FieldLight.bin"));
        string hd = Path.Combine(Path.GetDirectoryName(mapsPath), "MapsHD.bin");
        if (File.Exists(hd)) LoadMapsHd(hd);
    }

    // ---- Enhanced: 768 x 512 ----
    // The background comes from MapsHD.bin (or, without it, each pixel doubled); models are rasterised at twice the
    // size with filtered textures. Overlays (speech, markers, captions) are drawn at 384 x 256 and scaled up over the
    // frame by Shack, as the battle HUD is. Classic keeps the original 384 x 256 frame in Pixels.
    internal bool Enhanced;
    internal int Scale { get { return Enhanced ? 2 : 1; } }
    readonly int[] hdPixels = new int[W * H * 4];
    readonly float[] hdZ = new float[W * H * 4], hdBehind = new float[W * H * 4];
    readonly byte[] hdEdgeA = new byte[W * H * 4]; readonly int[] hdEdgeFront = new int[W * H * 4];
    internal int[] Frame { get { return Enhanced ? hdPixels : Pixels; } }
    internal int[] Buffer(int scale) { return scale > 1 ? hdPixels : Pixels; }
    // A 384 x 256 copy of what's on screen (the field menu's backdrop).
    internal int[] ClassicFrame() {
        if (!Enhanced) return Pixels;
        int w2 = W * 2;
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) {
            int o = y * 2 * w2 + x * 2, a = hdPixels[o], b = hdPixels[o + 1], c = hdPixels[o + w2], d = hdPixels[o + w2 + 1];
            int r = (((a >> 16) & 255) + ((b >> 16) & 255) + ((c >> 16) & 255) + ((d >> 16) & 255) + 2) >> 2;
            int g = (((a >> 8) & 255) + ((b >> 8) & 255) + ((c >> 8) & 255) + ((d >> 8) & 255) + 2) >> 2;
            int bl = ((a & 255) + (b & 255) + (c & 255) + (d & 255) + 2) >> 2;
            Pixels[y * W + x] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
        }
        return Pixels;
    }
    void LoadMapsHd(string path) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LOMH") throw new Exception("MapsHD.bin has the wrong header.");
            r.ReadUInt32(); int count = (int)r.ReadUInt32();
            for (int k = 0; k < count; k++) {
                int id = r.ReadUInt16(), w = r.ReadUInt16(), h = r.ReadUInt16();
                MapData m; if (!Maps.TryGetValue(id, out m) || w != m.Width * 2 || h != m.Height * 2) throw new Exception("MapsHD.bin does not match Maps.bin (map " + id + ").");
                m.HdW = w; m.HdH = h; m.HdColour = new int[w * h]; m.HdDepth = new float[w * h];
                byte[] rgb = r.ReadBytes(w * h * 3);
                for (int i = 0; i < m.HdColour.Length; i++) m.HdColour[i] = unchecked((int)0xff000000) | (rgb[i * 3] << 16) | (rgb[i * 3 + 1] << 8) | rgb[i * 3 + 2];
                for (int i = 0; i < m.HdDepth.Length; i++) m.HdDepth[i] = r.ReadUInt16() * 0.5f;
                int edges = (int)r.ReadUInt32();
                m.EdgeIndex = new int[edges]; m.EdgeA = new byte[edges]; m.EdgeFront = new int[edges]; m.EdgeBack = new float[edges];
                for (int e = 0; e < edges; e++) {
                    m.EdgeIndex[e] = (int)r.ReadUInt32(); m.EdgeA[e] = r.ReadByte();
                    int cr = r.ReadByte(), cg = r.ReadByte(), cb = r.ReadByte();
                    m.EdgeFront[e] = unchecked((int)0xff000000) | (cr << 16) | (cg << 8) | cb;
                    m.EdgeBack[e] = r.ReadUInt16() * 0.5f;
                }
            }
        }
    }
    // Without MapsHD.bin: the original pixels, each doubled (and no edge list).
    static void DoubleUp(MapData m) {
        m.HdW = m.Width * 2; m.HdH = m.Height * 2; m.HdColour = new int[m.HdW * m.HdH]; m.HdDepth = new float[m.HdW * m.HdH];
        for (int y = 0; y < m.HdH; y++) for (int x = 0; x < m.HdW; x++) {
            int s = (y >> 1) * m.Width + (x >> 1);
            m.HdColour[y * m.HdW + x] = m.Colour[s]; m.HdDepth[y * m.HdW + x] = m.Depth[s];
        }
        m.EdgeIndex = new int[0]; m.EdgeA = new byte[0]; m.EdgeFront = new int[0]; m.EdgeBack = new float[0];
    }

    void LoadMaps(string path) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODM") throw new Exception("Maps.bin has the wrong header.");
            uint version = r.ReadUInt32(); int count = (int)r.ReadUInt32();
            for (int k = 0; k < count; k++) {
                var m = new MapData();
                m.Id = r.ReadUInt16(); m.Cx = r.ReadSingle(); m.Cy = r.ReadSingle(); m.F = r.ReadSingle();
                foreach (float[] v in new[] { m.Eye, m.Right, m.Down, m.Fwd }) for (int i = 0; i < 3; i++) v[i] = r.ReadSingle();
                m.Width = version == 2 ? r.ReadUInt16() : W; m.Height = version == 2 ? r.ReadUInt16() : H;
                m.Colour = new int[m.Width * m.Height];
                for (int i = 0; i < m.Colour.Length; i++) {
                    int c = r.ReadUInt16();
                    m.Colour[i] = unchecked((int)0xff000000) | (((c & 31) * 255 / 31) << 16) | ((((c >> 5) & 31) * 255 / 31) << 8) | (((c >> 10) & 31) * 255 / 31);
                }
                m.Depth = new float[m.Colour.Length];
                for (int i = 0; i < m.Colour.Length; i++) m.Depth[i] = r.ReadUInt16() * 0.5f;
                int nv = r.ReadUInt16(); m.Verts = new float[nv * 3];
                for (int i = 0; i < m.Verts.Length; i++) m.Verts[i] = r.ReadSingle();
                int np = r.ReadUInt16(); m.Polys = new int[np][];
                for (int i = 0; i < np; i++) {
                    int c = r.ReadByte(); m.Polys[i] = new int[c];
                    for (int j = 0; j < c; j++) m.Polys[i][j] = r.ReadUInt16();
                }
                Maps[m.Id] = m;
            }
        }
    }

    void LoadCast(string path) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODC") throw new Exception("Cast.bin has the wrong header.");
            r.ReadUInt32();
            int count = (int)r.ReadUInt32();
            for (int m = 0; m < count; m++) {
                var model = new CastModel();
                model.Name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                model.VertexCount = r.ReadUInt16(); int tris = r.ReadUInt16();
                model.TexW = r.ReadUInt16(); model.TexH = r.ReadUInt16();
                model.Tex = new ushort[model.TexW * model.TexH];
                for (int i = 0; i < model.Tex.Length; i++) model.Tex[i] = r.ReadUInt16();
                model.Tris = new ushort[tris * 13];
                for (int i = 0; i < model.Tris.Length; i++) model.Tris[i] = r.ReadUInt16();
                int anims = r.ReadByte();
                for (int a = 0; a < anims; a++) {
                    var clip = new CastClip();
                    int role = r.ReadByte(); int frames = r.ReadUInt16(); clip.Fps = r.ReadSingle();
                    clip.Frames = new float[frames][];
                    for (int f = 0; f < frames; f++) {
                        var v = new float[model.VertexCount * 3];
                        for (int i = 0; i < v.Length; i++) v[i] = r.ReadSingle();
                        clip.Frames[f] = v;
                    }
                    model.Clips[role] = clip;
                }
                float[] idle = model.Clips[0].Frames[0];
                for (int j=1; j<idle.Length; j+=3) model.HeadHeight = Math.Max(model.HeadHeight,-idle[j]);
                Cast[model.Name] = model;
            }
        }
    }

    void LoadLight(string path) {
        using (var reader = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "FLN1" || reader.ReadUInt16() != Cast.Count)
                throw new InvalidDataException("FieldLight.bin has the wrong header or cast size.");
            for (int i=0; i<Cast.Count; i++) {
                var name=Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
                CastModel model;
                int count=reader.ReadUInt16();
                if (!Cast.TryGetValue(name,out model) || model.Normals!=null || count!=model.Tris.Length/13)
                    throw new InvalidDataException("FieldLight.bin does not match Cast.bin: " + name);
                model.Normals=new float[count*9];
                for(int j=0;j<model.Normals.Length;j++) model.Normals[j]=reader.ReadInt16()/32767f;
            }
        }
    }

    internal int ScrollX, ScrollY;
    internal void Select(int id) { map = Maps[id]; ScrollX = ScrollY = 0; }
    internal void Begin(int id, float x, float z) {
        Select(id);
        PointF foot = Project(x, Height(x,z), z);
        ScrollX = Clamp((int)Math.Round(foot.X-W/2f),0,map.Width-W);
        ScrollY = Clamp((int)Math.Round(foot.Y-H*0.65f),0,map.Height-H);
        if (!Enhanced) {
            for (int row=0; row<H; row++) {
                int source = (row+ScrollY)*map.Width+ScrollX;
                Array.Copy(map.Colour,source,Pixels,row*W,W);
                Array.Copy(map.Depth,source,zbuf,row*W,W);
            }
            return;
        }
        if (map.HdColour == null) DoubleUp(map);
        int w2 = W * 2, h2 = H * 2, ox = ScrollX * 2, oy = ScrollY * 2;
        for (int row = 0; row < h2; row++) {
            int source = (row + oy) * map.HdW + ox;
            Array.Copy(map.HdColour, source, hdPixels, row * w2, w2);
            Array.Copy(map.HdDepth, source, hdZ, row * w2, w2);
        }
        Array.Clear(hdEdgeA, 0, hdEdgeA.Length);
        for (int e = 0; e < map.EdgeIndex.Length; e++) {
            int i = map.EdgeIndex[e], ex = i % map.HdW - ox, ey = i / map.HdW - oy;
            if (ex < 0 || ey < 0 || ex >= w2 || ey >= h2) continue;
            int o = ey * w2 + ex; hdEdgeA[o] = map.EdgeA[e]; hdEdgeFront[o] = map.EdgeFront[e]; hdBehind[o] = map.EdgeBack[e];
        }
    }

    // ---- floor ----
    // Index of the floor polygon under (x, z) on the current map and its height there; -1 if off the floor.
    internal int PolyAt(float x, float z, out float y) { return PolyAt(map, x, z, out y); }
    internal static int PolyAt(MapData m, float x, float z, out float y) {
        y = 0;
        float[] V = m.Verts;
        for (int k = 0; k < m.Polys.Length; k++) {
            int[] p = m.Polys[k];
            for (int i = 1; i < p.Length - 1; i++) {
                int a = p[0] * 3, b = p[i] * 3, c = p[i + 1] * 3;
                float det = (V[b + 2] - V[c + 2]) * (V[a] - V[c]) + (V[c] - V[b]) * (V[a + 2] - V[c + 2]);
                if (Math.Abs(det) < 1e-9f) continue;
                float l0 = ((V[b + 2] - V[c + 2]) * (x - V[c]) + (V[c] - V[b]) * (z - V[c + 2])) / det;
                float l1 = ((V[c + 2] - V[a + 2]) * (x - V[c]) + (V[a] - V[c]) * (z - V[c + 2])) / det;
                float l2 = 1f - l0 - l1;
                if (l0 >= -1e-4f && l1 >= -1e-4f && l2 >= -1e-4f) { y = l0 * V[a + 1] + l1 * V[b + 1] + l2 * V[c + 1]; return k; }
            }
        }
        return -1;
    }
    internal float Height(float x, float z) { float y; return PolyAt(x, z, out y) >= 0 ? y : 0f; }

    // ---- camera ----
    internal PointF Project(float x, float y, float z) { float d; return Project(x, y, z, out d); }
    internal PointF Project(float x, float y, float z, out float depth) {
        float qx = x - map.Eye[0], qy = y - map.Eye[1], qz = z - map.Eye[2];
        float vx = qx * map.Right[0] + qy * map.Right[1] + qz * map.Right[2];
        float vy = qx * map.Down[0] + qy * map.Down[1] + qz * map.Down[2];
        depth = qx * map.Fwd[0] + qy * map.Fwd[1] + qz * map.Fwd[2];
        if (depth < 1f) depth = 1f;
        return new PointF(vx * map.F / depth + map.Cx - ScrollX, vy * map.F / depth + map.Cy - ScrollY);
    }
    // The camera's screen-right, laid flat on the ground (unit length): "across the screen" in world terms.
    internal void GroundRight(out float rx, out float rz) {
        float a = map.Right[0], b = map.Right[2], l = (float)Math.Sqrt(a * a + b * b);
        if (l < 1e-6f) { rx = 1f; rz = 0f; } else { rx = a / l; rz = b / l; }
    }
    internal bool OnScreen(float x, float z, float margin) {
        PointF p = Project(x, Height(x, z), z);
        return p.X+ScrollX >= margin && p.X+ScrollX < map.Width-margin && p.Y+ScrollY >= margin && p.Y+ScrollY < map.Height-margin;
    }

    // The source maps use a roughly 90-unit standing protagonist; the imported Rose stands 94.04 units.
    internal float ActorScale { get { return (map.Id == 43 ? 90.29f : 90.20f) / 94.04f; } }

    // ---- models ----
    // hold = play once and stay on the last frame (the felled tree). yOverride: NaN = stand on the floor.
    internal void Draw(CastModel m, float x, float z, float yaw, int role, double time, bool hold, float yOverride) {
        CastClip clip;
        if (!m.Clips.TryGetValue(role, out clip)) clip = m.Clips[0];
        int n = clip.Frames.Length;
        double phase = time * clip.Fps;
        int f0, f1; float t;
        if (hold) {
            phase = Math.Max(0, Math.Min(phase, n - 1.001));
            f0 = (int)phase; f1 = Math.Min(f0 + 1, n - 1); t = (float)(phase - f0);
        } else {
            f0 = (int)(Math.Floor(phase) % n); if (f0 < 0) f0 += n;
            f1 = (f0 + 1) % n; t = (float)(phase - Math.Floor(phase));
        }
        float[] A = clip.Frames[f0], B = clip.Frames[f1];
        float sn = (float)Math.Sin(yaw), cs = (float)Math.Cos(yaw);
        float floor = float.IsNaN(yOverride) ? Height(x, z) : yOverride;
        float scale = m.Name == "Tree" ? 1f : ActorScale;
        for (int i = 0; i < m.VertexCount; i++) {
            float vx = A[i * 3] + (B[i * 3] - A[i * 3]) * t;
            float vy = A[i * 3 + 1] + (B[i * 3 + 1] - A[i * 3 + 1]) * t;
            float vz = A[i * 3 + 2] + (B[i * 3 + 2] - A[i * 3 + 2]) * t;
            float d;
            posed[i] = new Vec(vx * cs + vz * sn, vy, vz * cs - vx * sn);
            PointF p = Project(posed[i].X*scale + x, vy*scale + floor, posed[i].Z*scale + z, out d);
            sx[i] = p.X; sy[i] = p.Y; sz[i] = d;
        }
        ushort[] T = m.Tris;
        int shade = (int)(map.Shade * 256);
        for (int k = 0; k < T.Length; k += 13) Raster(m, T, k, shade);
    }
    internal void Draw(CastModel m, float x, float z, float yaw, int role, double time) { Draw(m, x, z, yaw, role, time, false, float.NaN); }

    static float CornerGain(float[] normals, int offset, float along, float across, float outwards) {
        return 1f + .30f*(normals[offset]*along + normals[offset+1]*across + normals[offset+2]*outwards);
    }

    // Filtered texels (Enhanced): colour mixes only with neighbours that are drawn and share the PS1 blend flag, so
    // key-colour holes keep their edges (as in Battle3D).
    static int Compatible(int centre, int other) { return other != 0 && ((centre ^ other) & 0x8000) == 0 ? other : centre; }
    static int Filtered(int a, int b, int c, int d, int shift, float u, float v) {
        a = (a >> shift) & 31; b = (b >> shift) & 31; c = (c >> shift) & 31; d = (d >> shift) & 31;
        float top = a + (b - a) * u, bottom = c + (d - c) * u;
        return (int)((top + (bottom - top) * v) * 8.226f);
    }

    void Raster(CastModel m, ushort[] T, int k, int shade) {
        int a = T[k], b = T[k + 1], cc = T[k + 2]; bool textured = (T[k + 3] & 1) != 0;
        if (sz[a] <= 1f || sz[b] <= 1f || sz[cc] <= 1f) return;
        int S = Scale, OW = W * S, OH = H * S; int[] px = Frame; float[] zb = S > 1 ? hdZ : zbuf;
        float x0 = sx[a] * S, y0 = sy[a] * S, x1 = sx[b] * S, y1 = sy[b] * S, x2 = sx[cc] * S, y2 = sy[cc] * S;
        float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
        if (area > -0.005f && area < 0.005f) return;
        int minx = Clamp((int)Math.Min(x0, Math.Min(x1, x2)), 0, OW - 1), maxx = Clamp((int)Math.Max(x0, Math.Max(x1, x2)), 0, OW - 1);
        int miny = Clamp((int)Math.Min(y0, Math.Min(y1, y2)), 0, OH - 1), maxy = Clamp((int)Math.Max(y0, Math.Max(y1, y2)), 0, OH - 1);
        float u0 = T[k + 4], v0 = T[k + 5], u1 = T[k + 6], v1 = T[k + 7], u2 = T[k + 8], v2 = T[k + 9];
        int maxU = (int)Math.Max(u0, Math.Max(u1, u2)), maxV = (int)Math.Max(v0, Math.Max(v1, v2));
        int c0 = T[k + 10], c1 = T[k + 11], c2 = T[k + 12];
        Vec tangent=(posed[b]-posed[a]).Unit();
        Vec normal=tangent.Cross(posed[cc]-posed[a]).Unit();
        float along=tangent.Dot(KeyLight), across=normal.Cross(tangent).Dot(KeyLight), outwards=normal.Dot(KeyLight);
        int offset=(k/13)*9;
        float gain0=CornerGain(m.Normals,offset,along,across,outwards)*shade;
        float gain1=CornerGain(m.Normals,offset+3,along,across,outwards)*shade;
        float gain2=CornerGain(m.Normals,offset+6,along,across,outwards)*shade;
        float inv = 1f / area;
        for (int py = miny; py <= maxy; py++) {
            float gy = py + 0.5f;
            for (int qx = minx; qx <= maxx; qx++) {
                float gx = qx + 0.5f;
                float w1 = ((gx - x0) * (y2 - y0) - (x2 - x0) * (gy - y0)) * inv;
                if (w1 < 0) continue;
                float w2 = ((x1 - x0) * (gy - y0) - (gx - x0) * (y1 - y0)) * inv;
                if (w2 < 0) continue;
                float w0 = 1f - w1 - w2;
                if (w0 < 0) continue;
                int o = py * OW + qx;
                float z = 1f / (w0 / sz[a] + w1 / sz[b] + w2 / sz[cc]);
                // Behind a cut-out's anti-aliased edge but in front of what lies behind it: the edge blends over us.
                bool behindEdge = false;
                if (z >= zb[o]) { if (S == 1 || hdEdgeA[o] == 0 || z >= hdBehind[o]) continue; behindEdge = true; }
                int r, g, bl;
                if (textured) {
                    float uf = w0 * u0 + w1 * u1 + w2 * u2, vf = w0 * v0 + w1 * v1 + w2 * v2;
                    int u = Clamp((int)uf, 0, m.TexW - 1);
                    int v = Clamp((int)vf, 0, m.TexH - 1);
                    int tv = m.Tex[v * m.TexW + u];
                    if (tv == 0) continue;
                    if (S > 1) {
                        int nu = u < maxU && u + 1 < m.TexW ? u + 1 : u, nv = v < maxV && v + 1 < m.TexH ? v + 1 : v;
                        int right = Compatible(tv, m.Tex[v * m.TexW + nu]), below = Compatible(tv, m.Tex[nv * m.TexW + u]);
                        int diagonal = Compatible(tv, m.Tex[nv * m.TexW + nu]);
                        float du = uf - u, dv = vf - v;
                        r = Filtered(tv, right, below, diagonal, 0, du, dv); g = Filtered(tv, right, below, diagonal, 5, du, dv);
                        bl = Filtered(tv, right, below, diagonal, 10, du, dv);
                    }
                    else { r = (tv & 31) * 255 / 31; g = ((tv >> 5) & 31) * 255 / 31; bl = ((tv >> 10) & 31) * 255 / 31; }
                } else {
                    r = (int)(w0 * ((c0 & 31) * 255 / 31) + w1 * ((c1 & 31) * 255 / 31) + w2 * ((c2 & 31) * 255 / 31));
                    g = (int)(w0 * (((c0 >> 5) & 31) * 255 / 31) + w1 * (((c1 >> 5) & 31) * 255 / 31) + w2 * (((c2 >> 5) & 31) * 255 / 31));
                    bl = (int)(w0 * (((c0 >> 10) & 31) * 255 / 31) + w1 * (((c1 >> 10) & 31) * 255 / 31) + w2 * (((c2 >> 10) & 31) * 255 / 31));
                }
                int light = (int)(gain0 + w1*(gain1-gain0) + w2*(gain2-gain0));
                r = Math.Min(255, r * light >> 8); g = Math.Min(255, g * light >> 8); bl = Math.Min(255, bl * light >> 8);
                if (behindEdge) {
                    int ea = hdEdgeA[o], f = hdEdgeFront[o], keep = 255 - ea;
                    r = (((f >> 16) & 255) * ea + r * keep + 127) / 255; g = (((f >> 8) & 255) * ea + g * keep + 127) / 255;
                    bl = ((f & 255) * ea + bl * keep + 127) / 255;
                    px[o] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl; hdBehind[o] = z;
                    continue;
                }
                px[o] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
                zb[o] = z;
                if (S > 1) hdEdgeA[o] = 0;
            }
        }
    }
    static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
}

internal sealed class CastClip { public float Fps; public float[][] Frames; }
internal sealed class CastModel {
    public float[] Normals; public float HeadHeight; public string Name; public int VertexCount, TexW, TexH; public ushort[] Tex, Tris;
    public readonly Dictionary<int, CastClip> Clips = new Dictionary<int, CastClip>();
    public const int Idle = 0, Talk = 1, Walk = 2, Action = 3, Clasp = 4;   // Clasp: Rose and Shirley's forearm clasp
    // The opening (tools/bandage_anim.py): Tend = Zieg kneeling at his first aid / Rose seated; Rise = getting up;
    // SeatedTalk = Rose talking with her hands while seated.
    public const int Tend = 5, Rise = 6, SeatedTalk = 7;
    // Rose's hand on Zieg's cheek (tools/cheek_anim.py): Reach = reach and hold (both of them), Release = let go.
    public const int Reach = 8, Release = 9;
    // Length of one play of a clip in seconds (0 if the model doesn't have it).
    public double Duration(int role) { CastClip c; return Clips.TryGetValue(role, out c) ? c.Frames.Length / (double)c.Fps : 0; }
}
