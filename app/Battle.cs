using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// ---------------------------------------------------------------------------------------------
// Battle data rebuilt from the player's disc 4 files by tools/export_battle.py (Battle.bin):
// the Prairie's battle stage, the four Prairie monsters (models, textures, animations, stats),
// the formations and encounter scenes of field maps 40/41/43, and the level tables of
// Dart (used for Zieg), Shana (used for Shirley) and Rose.
// ---------------------------------------------------------------------------------------------
internal sealed class MonsterStats { public int Id, Hp, At, Mat, Spd, Df, Mdf, AAv, MAv, Element; public string Name; }
internal sealed class FormationSlot { public int Monster, X, Y, Z; }
internal sealed class EncounterScene { public int Rate, Stage; public int[] Formations = new int[4]; }
internal sealed class LevelStats { public int Hp, Spd, At, Mat, Df, Mdf; }

internal sealed class BattleData {
    internal readonly Dictionary<string, CastModel> Models = new Dictionary<string, CastModel>();
    internal readonly Dictionary<int, MonsterStats> Monsters = new Dictionary<int, MonsterStats>();
    internal readonly Dictionary<string, int[][]> Additions = new Dictionary<string, int[][]>();   // name -> per hit { damage %, SP }
    // The game's timing for each Addition (Battle.bin ADD1; see tools/export_battle.py), in battle frames of 1/20 s.
    internal sealed class AdditionTiming { public int Lead; public int[] Frames, Land, Window; }
    internal readonly Dictionary<string, AdditionTiming> Timing = new Dictionary<string, AdditionTiming>();
    // Progression and rewards (S_ITEM / S_BTLD; see tools/export_battle.py)
    internal sealed class Progression { public int[] Exp = new int[61], DlvSp = new int[6], Mp = new int[6], DAt = new int[6], DMat = new int[6], DDf = new int[6], DMdf = new int[6]; }
    internal sealed class Reward { public int Exp, Gold, Chance, Item; }
    internal readonly Dictionary<string, Progression> Progress = new Dictionary<string, Progression>();
    internal readonly Dictionary<int, Reward> Rewards = new Dictionary<int, Reward>();
    internal readonly Dictionary<int, string> ItemNames = new Dictionary<int, string>();
    // The battle camera's data (Battle.bin CAM0, 4.22; see tools/export_battle.py): per stage, its two opening cameras
    // and its four camera presets (viewpoint, then the point looked at); per monster, the point the camera frames on
    // it (x100) and the class that picks the party's attack camera. Since 4.23.5 the camera script takes the stage's
    // openings and presets from S_BTLD's own records (BattleCode.bin); the per-monster data goes into the monsters'
    // records as stats 63-65, where the script reads it.
    internal sealed class StageCamera { public int Stage, IntroA, IntroB; public int[][] Presets = new int[4][]; }
    internal sealed class MonsterCamera { public int FocusX, FocusY, Class; }   // Class: stat 63, +0x80 for camera 82
    internal readonly Dictionary<int, StageCamera> StageCameras = new Dictionary<int, StageCamera>();
    internal readonly Dictionary<int, MonsterCamera> MonsterCameras = new Dictionary<int, MonsterCamera>();
    void ReadCameras(BinaryReader r) {
        if (r.BaseStream.Position + 4 > r.BaseStream.Length || Encoding.ASCII.GetString(r.ReadBytes(4)) != "CAM0") return;
        int ns = r.ReadByte();
        for (int i = 0; i < ns; i++) {
            var sc = new StageCamera(); sc.Stage = r.ReadByte(); sc.IntroA = r.ReadByte(); sc.IntroB = r.ReadByte();
            for (int k = 0; k < 4; k++) { sc.Presets[k] = new int[6]; for (int j = 0; j < 6; j++) sc.Presets[k][j] = r.ReadInt16(); }
            StageCameras[sc.Stage] = sc;
        }
        int nm = r.ReadUInt16();
        for (int i = 0; i < nm; i++) {
            int id = r.ReadUInt16(); var mc = new MonsterCamera(); mc.FocusX = r.ReadSByte(); mc.FocusY = r.ReadSByte(); mc.Class = r.ReadByte();
            MonsterCameras[id] = mc;
        }
        ReadJoints(r);
    }
    // Each battle model's part translations, idle key 0 (Battle.bin JNT0, 4.23.5): what the camera script's
    // height measure (script call 835) reads.
    internal readonly Dictionary<string, int[][]> Joints = new Dictionary<string, int[][]>();
    void ReadJoints(BinaryReader r) {
        if (r.BaseStream.Position + 4 > r.BaseStream.Length || Encoding.ASCII.GetString(r.ReadBytes(4)) != "JNT0") return;
        int n = r.ReadByte();
        for (int i = 0; i < n; i++) {
            string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
            var j = new int[r.ReadByte()][];
            for (int k = 0; k < j.Length; k++) j[k] = new int[] { r.ReadInt16(), r.ReadInt16(), r.ReadInt16() };
            Joints[name] = j;
        }
    }
    // The game's battle code and camera script (BattleCode.bin; tools/export_battle_code.py)
    internal BattleCode Code;
    void ReadProgress(BinaryReader r) {
        if (r.BaseStream.Position + 4 > r.BaseStream.Length || Encoding.ASCII.GetString(r.ReadBytes(4)) != "PRG0") return;
        int n = r.ReadByte();
        for (int i = 0; i < n; i++) {
            string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
            var g = new Progression();
            for (int l = 0; l < 61; l++) g.Exp[l] = r.ReadInt32();
            for (int d = 0; d < 6; d++) g.DlvSp[d] = r.ReadUInt16();
            for (int d = 0; d < 6; d++) { g.Mp[d] = r.ReadUInt16(); g.DAt[d] = r.ReadByte(); g.DMat[d] = r.ReadByte(); g.DDf[d] = r.ReadByte(); g.DMdf[d] = r.ReadByte(); }
            Progress[name] = g;
        }
        if (r.BaseStream.Position + 4 > r.BaseStream.Length || Encoding.ASCII.GetString(r.ReadBytes(4)) != "RWD0") return;
        int nr = r.ReadUInt16();
        for (int i = 0; i < nr; i++) {
            int id = r.ReadUInt16(); var w = new Reward(); w.Exp = r.ReadUInt16(); w.Gold = r.ReadUInt16(); w.Chance = r.ReadByte(); w.Item = r.ReadByte();
            Rewards[id] = w;
        }
        if (r.BaseStream.Position + 4 > r.BaseStream.Length || Encoding.ASCII.GetString(r.ReadBytes(4)) != "ITM0") return;
        int ni = r.ReadByte();
        for (int i = 0; i < ni; i++) { int id = r.ReadByte(); ItemNames[id] = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte())); }
        ReadCameras(r);
    }
    internal readonly Dictionary<int, FormationSlot[]> Formations = new Dictionary<int, FormationSlot[]>();
    internal readonly Dictionary<int, EncounterScene> Scenes = new Dictionary<int, EncounterScene>();   // by field map
    internal readonly Dictionary<string, LevelStats[]> Levels = new Dictionary<string, LevelStats[]>();
    internal readonly int[] Forest;
    internal BattleHud Hud;

    internal BattleData(string path) {
        Forest = ReadPrairieBackdrop(Path.Combine(Path.GetDirectoryName(path), "Prairie.mcq"));
        Code = BattleCode.Load(Path.Combine(Path.GetDirectoryName(path), "BattleCode.bin"));
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODB") throw new Exception("Battle.bin has the wrong header.");
            r.ReadUInt32();
            int count = (int)r.ReadUInt32();
            for (int i = 0; i < count; i++) { CastModel m = ReadModel(r); Models[m.Name] = m; }
            r.ReadBytes(6); // legacy gradient endpoints in the Battle.bin layout
            int nm = r.ReadUInt16();
            for (int i = 0; i < nm; i++) {
                var s = new MonsterStats();
                s.Id = r.ReadUInt16(); s.Name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                s.Hp = r.ReadUInt16(); s.At = r.ReadUInt16(); s.Mat = r.ReadUInt16();
                s.Spd = r.ReadByte(); s.Df = r.ReadByte(); s.Mdf = r.ReadByte(); s.AAv = r.ReadByte(); s.MAv = r.ReadByte(); s.Element = r.ReadByte();
                Monsters[s.Id] = s;
            }
            int nf = r.ReadUInt16();
            for (int i = 0; i < nf; i++) {
                int id = r.ReadUInt16(); int n = r.ReadByte();
                var slots = new FormationSlot[n];
                for (int k = 0; k < n; k++) slots[k] = new FormationSlot { Monster = r.ReadUInt16(), X = r.ReadInt16(), Y = r.ReadInt16(), Z = r.ReadInt16() };
                Formations[id] = slots;
            }
            int ns = r.ReadUInt16();
            for (int i = 0; i < ns; i++) {
                int map = r.ReadUInt16(); var sc = new EncounterScene(); sc.Rate = r.ReadByte(); sc.Stage = r.ReadByte();
                for (int k = 0; k < 4; k++) sc.Formations[k] = r.ReadUInt16();
                Scenes[map] = sc;
            }
            int nc = r.ReadByte();
            for (int i = 0; i < nc; i++) {
                string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                var t = new LevelStats[61];
                for (int l = 0; l < 61; l++) t[l] = new LevelStats { Hp = r.ReadUInt16(), Spd = r.ReadByte(), At = r.ReadByte(), Mat = r.ReadByte(), Df = r.ReadByte(), Mdf = r.ReadByte() };
                Levels[name] = t;
            }
            if (r.BaseStream.Position + 4 <= r.BaseStream.Length && Encoding.ASCII.GetString(r.ReadBytes(4)) == "HUD0") {
                int w = r.ReadUInt16(), h = r.ReadUInt16();
                byte[] idx = r.ReadBytes(w * h);
                int nClut = r.ReadByte(); var cluts = new ushort[nClut][];
                for (int c = 0; c < nClut; c++) { cluts[c] = new ushort[16]; for (int k = 0; k < 16; k++) cluts[c][k] = r.ReadUInt16(); }
                Hud = new BattleHud(w, h, idx, cluts);
                if (r.BaseStream.Position + 4 <= r.BaseStream.Length && Encoding.ASCII.GetString(r.ReadBytes(4)) == "PRT0") {
                    int np = r.ReadByte();
                    for (int i = 0; i < np; i++) {
                        string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                        var img = new int[24 * 32];
                        for (int k = 0; k < img.Length; k++) { int v = r.ReadUInt16(); img[k] = unchecked((int)0xff000000) | (((v & 31) * 255 / 31) << 16) | ((((v >> 5) & 31) * 255 / 31) << 8) | (((v >> 10) & 31) * 255 / 31); }
                        Hud.Portraits[name] = img;
                    }
                    // the game's Addition table: per hit, damage % and SP, and (ADD1) the hit's timing (S_BTLD; see
                    // tools/export_battle.py)
                    string tag = r.BaseStream.Position + 4 <= r.BaseStream.Length ? Encoding.ASCII.GetString(r.ReadBytes(4)) : "";
                    if (tag == "ADD0" || tag == "ADD1") {
                        bool timed = tag == "ADD1";
                        int na = r.ReadByte();
                        for (int i = 0; i < na; i++) {
                            string name = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                            int lead = timed ? r.ReadByte() : 0;
                            int nh = r.ReadByte(); var hits = new int[nh][];
                            var tm = new AdditionTiming { Lead = lead, Frames = new int[nh], Land = new int[nh], Window = new int[nh] };
                            for (int k = 0; k < nh; k++) {
                                hits[k] = new[] { (int)r.ReadByte(), (int)r.ReadByte() };
                                if (timed) { tm.Frames[k] = r.ReadByte(); tm.Land[k] = r.ReadByte(); tm.Window[k] = r.ReadByte(); }
                            }
                            Additions[name] = hits;
                            if (timed) Timing[name] = tm;
                        }
                        ReadProgress(r);
                    }
                }
            }
            if (Hud == null) throw new Exception("Battle.bin has no HUD page; rebuild it with tools/export_battle.py.");
        }
    }
    // Stage 10 MCQ2 uses a 128-word wide VRAM rectangle. A 16-colour palette
    // belongs to each 16x16 tile. Both tile and palette columns fill downwards.
    internal static int[] ReadPrairieBackdrop(string path) {
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (r.ReadUInt32()!=0x0251434d || r.ReadUInt32()!=44 || r.ReadUInt16()!=128 || r.ReadUInt16()!=256)
                throw new InvalidDataException("Invalid Prairie.mcq header.");
            r.BaseStream.Position=16;
            if (r.ReadUInt32()!=32 || r.ReadUInt16()!=256 || r.ReadUInt16()!=384 || r.BaseStream.Length!=44+65536)
                throw new InvalidDataException("Invalid Prairie.mcq dimensions.");
            r.BaseStream.Position=44;
            ushort[] words=new ushort[128*256];
            for (int i=0;i<words.Length;i++) words[i]=r.ReadUInt16();
            int[] image=new int[256*384];
            for (int y=0;y<384;y++) for (int x=0;x<256;x++) {
                int tile=(x/16)*24+y/16;
                int row=(tile%16)*16+y%16;
                int packed=words[row*128+32+(tile/16)*4+(x%16)/4];
                int index=(packed>>(4*(x%4)))&15;
                int colour=words[(tile%256)*128+(tile/256)*16+index];
                image[y*256+x]=Rgb((colour&31)*255/31,((colour>>5)&31)*255/31,((colour>>10)&31)*255/31);
            }
            return image;
        }
    }

    static int Rgb(int r, int g, int b) { return unchecked((int)0xff000000) | (r << 16) | (g << 8) | b; }

    // Same model block as Cast.bin (texture width is stored per model).
    internal static CastModel ReadModel(BinaryReader r) {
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
        return model;
    }
}

// ---------------------------------------------------------------------------------------------
// The game's battle HUD page (DRGN0 file 4113: VRAM 768,0, 256x256, 4-bit, 16 palettes).
// Positions below were measured on that page.
// ---------------------------------------------------------------------------------------------
internal sealed class BattleHud {
    readonly int w, h; readonly byte[] idx; readonly int[][] pal, rawClut;
    internal const int White = 10, Gold = 9, Blue = 13, Navy = 17, Green = 16;
    internal readonly Dictionary<string, int[]> Portraits = new Dictionary<string, int[]>();
    internal static readonly int[] MpLabel = { 0, 46, 16, 8 }, SpLabel = { 0, 56, 16, 8 }, Pointer = { 241, 8, 14, 16 };   // Pointer: the blue target arrow
    // command icons (16x16, first frame row y=64) and their name labels (8 px tall, white palette)
    // Command icons: three turning frames each (x, y, w, h on the page), drawn bottom-aligned; the chosen icon turns
    // through them. Palettes 18-23 are the icons' own colours (see export_battle.py). Order: Attack, Guard, Items,
    // Escape, Dragoon; then the Dragoon menu's D-Attack (the sword again) and Magic (the wand, palette 24).
    internal const int Attack = 0, Guard = 1, Items = 2, Escape = 3, Dragoon = 4, DAttack = 5, Magic = 6;
    internal static readonly int[][][] IconFrames = {
        new[] { new[] { 0, 64, 16, 16 }, new[] { 0, 84, 16, 20 }, new[] { 0, 106, 16, 22 } },          // sword
        new[] { new[] { 112, 64, 16, 16 }, new[] { 112, 80, 16, 16 }, new[] { 112, 96, 16, 16 } },     // shield
        new[] { new[] { 32, 64, 16, 16 }, new[] { 32, 86, 16, 18 }, new[] { 32, 110, 16, 18 } },       // chest
        new[] { new[] { 48, 64, 16, 16 }, new[] { 48, 87, 16, 17 }, new[] { 48, 111, 16, 17 } },       // boot
        new[] { new[] { 80, 64, 16, 16 }, new[] { 80, 80, 16, 16 }, new[] { 80, 96, 16, 16 } },        // Dragoon orb
        new[] { new[] { 0, 64, 16, 16 }, new[] { 0, 84, 16, 20 }, new[] { 0, 106, 16, 22 } },          // D-Attack: sword
        new[] { new[] { 64, 64, 16, 16 }, new[] { 64, 80, 16, 24 }, new[] { 64, 112, 16, 15 } } };     // Magic: wand
    internal static readonly int[] IconPal = { 18, 19, 20, 21, 22, 18, 24 };
    internal static readonly int[][] Label = { new[] { 17, 56, 32, 8 }, new[] { 50, 56, 30, 8 }, new[] { 146, 64, 30, 8 }, new[] { 144, 80, 31, 8 }, new[] { 145, 88, 39, 8 },
                                               new[] { 145, 96, 39, 8 }, new[] { 146, 72, 29, 8 } };   // D-ATTACK, MAGIC
    internal static readonly int[] HpLabel = { 0, 36, 16, 8 }, Miss = { 72, 128, 36, 16 };
    internal static readonly int[] ExpLabel = { 200, 56, 19, 8 }, DlvLabel = { 224, 56, 23, 8 }, GoldLabel = { 224, 192, 24, 8 },
                                   GLabel = { 248, 192, 7, 8 }, ItemsLabel = { 224, 200, 29, 8 }, LevUp = { 200, 68, 47, 18 },
                                   LvLabel = { 234, 56, 13, 8 };   // the LV half of D'LV
    // ---- the game's own battle-HUD drawing (BTTL), for the Addition's button, SP and name ----
    // CLUT n of the game's numbering is palette 25 + n here (export_battle.py). Its HUD sprite table (BTTL 0x800faaa0,
    // 6 bytes a sprite: flag, u, v, w, h, CLUT; flag 1 stores the corners u0 v0 u1 v1 instead, so a sprite can be
    // drawn flipped) gives these, as { flag, u, v, w/u1, h/v1, CLUT }:
    internal static readonly int[] XButton = { 0, 48, 208, 24, 24, 29 },          // 35: the X button, up
                                   XButtonDown = { 0, 0, 208, 24, 24, 29 },       // 33: pressed
                                   PressArrow = { 1, 239, 15, 224, 8, 18 },       // 36: the arrow over it (the page's triangle, flipped)
                                   PressGlow = { 0, 232, 120, 23, 24, 12 };       // 37: the glow on the pressed button
    internal const int GameClut = 25;
    // Every sprite the game draws here goes through one routine (SCUS 0x80018a5c) with semi-transparency mode 1: a
    // texel whose CLUT entry has its top bit set is added to the screen, the rest are drawn solid; both are tinted by
    // the brightness (128 = as stored). Colour 0 is see-through.
    internal void GameSprite(int[] px, int dx, int dy, int[] spr, int brightness) {
        int u0 = spr[1], v0 = spr[2], u1 = spr[0] == 1 ? spr[3] : spr[1] + spr[3], v1 = spr[0] == 1 ? spr[4] : spr[2] + spr[4];
        GameRect(px, dx, dy, u0, v0, u1, v1, GameClut + spr[5], brightness);
    }
    internal void GameRect(int[] px, int dx, int dy, int u0, int v0, int u1, int v1, int p, int brightness) {
        if (px == null || p >= pal.Length || brightness <= 0) return;
        int sw = Math.Abs(u1 - u0), sh = Math.Abs(v1 - v0), su = u1 > u0 ? 1 : -1, sv = v1 > v0 ? 1 : -1;
        for (int j = 0; j < sh; j++) {
            int yy = dy + j; if (yy < 0 || yy >= Field.H) continue;
            int v = sv > 0 ? v0 + j : v0 - j;
            for (int i = 0; i < sw; i++) {
                int xx = dx + i; if (xx < 0 || xx >= Field.W) continue;
                int u = su > 0 ? u0 + i : u0 - i;
                int k = idx[v * w + u], raw = rawClut[p][k];
                if (raw == 0) continue;
                int r = Math.Min(255, ((raw & 31) * 255 / 31) * brightness >> 7), g = Math.Min(255, (((raw >> 5) & 31) * 255 / 31) * brightness >> 7),
                    b = Math.Min(255, (((raw >> 10) & 31) * 255 / 31) * brightness >> 7);
                int o = yy * Field.W + xx;
                if ((raw & 0x8000) != 0) {
                    int d = px[o];
                    r = Math.Min(255, r + ((d >> 16) & 255)); g = Math.Min(255, g + ((d >> 8) & 255)); b = Math.Min(255, b + (d & 255));
                }
                px[o] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
    }
    // The 8 x 16 cells of the strip at y 40 (BTTL 0x800d3f98): 0-9 the digits, 10 "+", 11-12 "sp", 13-16 "points".
    internal void Cell(int[] px, int x, int y, int cell, int clut, int brightness) {
        int u = (cell * 8 + 16) & 0xf8; GameRect(px, x, y, u, 40, u + 8, 56, GameClut + clut, brightness);
    }
    // The bold alphabet as the battle draws it (BTTL 0x800d37dc): 12 x 12 cells, 21 to a row from y 144, in this
    // order; each character advances 10 less its entry in the game's width table (BTTL 0x800fa7cc).
    internal const string GameChars = "0123456789ABCDEFGHIJKLMNOPRQSTUVWXYZabcdefghijklmnopqrstuvwxyz'-& ";
    static readonly int[] GameCharTrim = { 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, -1, -1, 0, 1, -1, 0, 4, 2, -1, 1, -2, 0, -2, 0, -1, -2, 0, 1, -1, -1,
        -2, -1, 0, 0, 1, 1, 1, 1, 1, 3, 1, 1, 5, 4, 1, 5, -2, 1, 1, 1, 1, 3, 2, 3, 1, 1, -3, 1, 1, 2, 4, 2, -1, 6 };
    internal static int GameCharWidth(char c) { int i = GameChars.IndexOf(c); if (i < 0) i = GameChars.Length - 1; return 10 - GameCharTrim[i]; }
    internal void GameChar(int[] px, int x, int y, char c, int clut, int brightness) {
        int i = GameChars.IndexOf(c); if (i < 0 || c == ' ') return;
        int u = ((i % 21) * 12) & 0xfc, v = ((i / 21) * 12 + 144) & 0xfc;
        GameRect(px, x, y, u, v, u + 12, v + 12, GameClut + clut, brightness);
    }
    // The page's bold alphabet (names on the results screen): three rows of 12-pixel cells at y 144, 156 and 168:
    // 0-9 A-K / L-Z a-f (the page has R before Q) / g-z '. Each glyph's width is measured from its cell.
    const string Row0 = "0123456789ABCDEFGHIJK", Row1 = "LMNOPRQSTUVWXYZabcdef", Row2 = "ghijklmnopqrstuvwxyz'";
    int[] glyphX, glyphW;
    internal int Name(int[] px, int x, int y, string text, int p) {
        if (glyphX == null) {
            glyphX = new int[63]; glyphW = new int[63];
            for (int g = 0; g < 63; g++) {
                int band = 144 + 12 * (g / 21), cell = 12 * (g % 21), lo = -1, hi = -1;
                for (int cx = cell; cx < cell + 12 && cx < w; cx++)
                    for (int cy = band; cy < band + 12; cy++) if (idx[cy * w + cx] != 0) { if (lo < 0) lo = cx; hi = cx; break; }
                glyphX[g] = lo < 0 ? cell : lo; glyphW[g] = lo < 0 ? 0 : hi - lo + 1;
            }
        }
        foreach (char ch in text) {
            int g = Row0.IndexOf(ch); if (g < 0) { g = Row1.IndexOf(ch); if (g >= 0) g += 21; }
            if (g < 0) { g = Row2.IndexOf(ch); if (g >= 0) g += 42; }
            if (g < 0) { x += 4; continue; }   // a space
            Sprite(px, x, y, glyphX[g], 144 + 12 * (g / 21), glyphW[g], 12, p, 1f);
            x += glyphW[g];                     // glyph widths include their dark outline
        }
        return x;
    }
    internal BattleHud(int w, int h, byte[] idx, ushort[][] cluts) {
        this.w = w; this.h = h; this.idx = idx; pal = new int[cluts.Length][]; rawClut = new int[cluts.Length][];
        for (int c = 0; c < cluts.Length; c++) {
            pal[c] = new int[16]; rawClut[c] = new int[16];
            for (int k = 0; k < 16; k++) {
                rawClut[c][k] = cluts[c][k];
                int v = cluts[c][k];
                pal[c][k] = v == 0 ? 0 : unchecked((int)0xff000000) | (((v & 31) * 255 / 31) << 16) | ((((v >> 5) & 31) * 255 / 31) << 8) | (((v >> 10) & 31) * 255 / 31);
            }
        }
    }
    // Copy a rectangle of the page to the screen with one palette; dim < 1 darkens (unselected icons).
    internal void Sprite(int[] px, int dx, int dy, int sx, int sy, int sw, int sh, int p, float dim) { Sprite(px, dx, dy, sx, sy, sw, sh, p, dim, 1); }
    internal void Sprite(int[] px, int dx, int dy, int sx, int sy, int sw, int sh, int p, float dim, int scale) {
        if (px == null || p >= pal.Length) return;   // (null: only measuring, as NameWidth does)
        for (int j = 0; j < sh * scale; j++) {
            int yy = dy + j; if (yy < 0 || yy >= Field.H) continue;
            for (int i = 0; i < sw * scale; i++) {
                int xx = dx + i; if (xx < 0 || xx >= Field.W) continue;
                int c = pal[p][idx[(sy + j / scale) * w + sx + i / scale]];
                if (c == 0) continue;
                if (dim < 1f) c = Battle3D.Mix(unchecked((int)0xff000000), c, dim);
                px[yy * Field.W + xx] = c;
            }
        }
    }
    internal void Sprite(int[] px, int dx, int dy, int[] r, int p) { Sprite(px, dx, dy, r[0], r[1], r[2], r[3], p, 1f); }
    // 24x32 portrait drawn 1.5x (36x48), like the game's status window
    internal void Portrait1x(int[] px, int dx, int dy, string name, float dim) {   // 24x32 as stored
        int[] img; if (!Portraits.TryGetValue(name, out img)) return;
        for (int j = 0; j < 32; j++) for (int i = 0; i < 24; i++) {
            int xx = dx + i, yy = dy + j; if (xx < 0 || xx >= Field.W || yy < 0 || yy >= Field.H) continue;
            int c = img[j * 24 + i];
            px[yy * Field.W + xx] = dim < 1f ? Battle3D.Mix(unchecked((int)0xff000000), c, dim) : c;
        }
    }
    internal void Portrait(int[] px, int dx, int dy, string name, float dim) {
        int[] img; if (!Portraits.TryGetValue(name, out img)) return;
        for (int j = 0; j < 48; j++) for (int i = 0; i < 36; i++) {
            int xx = dx + i, yy = dy + j; if (xx < 0 || xx >= Field.W || yy < 0 || yy >= Field.H) continue;
            int c = img[(j * 2 / 3) * 24 + i * 2 / 3];
            px[yy * Field.W + xx] = dim < 1f ? Battle3D.Mix(unchecked((int)0xff000000), c, dim) : c;
        }
    }
    // Small status digits (8x8 cells at y=32: '1'..'9' from x=16, '0' at 88, '/' at 96).
    internal int Small(int[] px, int x, int y, string text, int p) {
        foreach (char ch in text) {
            int sx = ch == '/' ? 96 : ch == '0' ? 88 : ch >= '1' && ch <= '9' ? 16 + 8 * (ch - '1') : -1;
            if (sx >= 0) Sprite(px, x, y, sx, 32, 8, 8, p, 1f);
            x += ch == '1' ? 5 : 6;
        }
        return x;
    }
    internal static int SmallWidth(string text) { int n = 0; foreach (char ch in text) n += ch == '1' ? 5 : 6; return n; }
    // Big damage digits (8x12 cells at y=43: '0'..'9' from x=16).
    internal void Big(int[] px, int cx, int y, string text, int p) {
        int width = text.Length * 8, x = cx - width / 2;
        foreach (char ch in text) {
            if (ch >= '0' && ch <= '9') Sprite(px, x, y, 16 + 8 * (ch - '0'), 43, 8, 12, p, 1f);
            else if (ch == '+') Sprite(px, x, y, 96, 43, 8, 12, p, 1f);   // the page's '+', right after the 9
            x += 8;
        }
    }
}

// ---------------------------------------------------------------------------------------------
// A small perspective renderer for the 3D battle stage: free camera, near-plane clipping,
// perspective-correct texturing, PS1-style texture modulation (128 = unchanged).
// ---------------------------------------------------------------------------------------------
internal sealed class Battle3D {
    internal const int W = Field.W, H = Field.H;
    internal readonly int Scale, Width, Height;
    internal readonly int[] Pixels;
    readonly float[] zbuf;
    internal Battle3D(int scale = 1) {
        Scale = scale; Width = W*scale; Height = H*scale;
        Pixels = new int[Width*Height]; zbuf = new float[Pixels.Length];
        backdropX = new int[Width];
    }
    float ex, ey, ez, rx, ry, rz, dx, dy, dz, fx, fy, fz, focal = 320f;
    const float Near = 60f;
    float[] cx = new float[4096], cy = new float[4096], cz = new float[4096];

    readonly int[] backdropX;
    const float BackdropHeading = 0.94f;
    internal void Clear(int[] forest) {
        // The painting's centre faces the way the Prairie's four camera presets look (headings -0.56 to -1.27,
        // average -0.94; 4.22). Mirror at the two edges because this forest painting is a single view, not a
        // seamless panorama.
        float heading=(float)Math.Atan2(fx,fz);
        float pitch=(float)Math.Asin(Math.Max(-1f,Math.Min(1f,fy)));
        int centreX=128+(int)Math.Round((heading+BackdropHeading)*512/Math.PI);
        int centreY=252+(int)Math.Round(pitch*focal*2/3);
        for(int x=0;x<Width;x++) {
            int u=(centreX+(int)Math.Floor(((x+.5)/Scale-.5-W/2)*2/3.0))&511;
            backdropX[x]=u<256 ? u : 511-u;
        }
        for(int y=0;y<Height;y++) {
            int row=Clamp(centreY+(int)Math.Floor(((y+.5)/Scale-.5-H/2)*2/3.0),0,383)*256;
            for(int x=0;x<Width;x++) Pixels[y*Width+x]=forest[row+backdropX[x]];
        }
        for(int i=0;i<zbuf.Length;i++) zbuf[i]=float.MaxValue;
    }
    // Keep the static scenery and its depth together. The first frame at a new
    // camera is drawn directly; only save a copy once that camera repeats.
    int[] stageColour;
    float[] stageDepth;
    float lastX,lastY,lastZ,lastFx,lastFy,lastFz,lastFocal,lastBrightness;
    CastModel lastStage;
    int[] lastForest;
    bool stageSaved;
    internal void DrawStage(CastModel stage, int[] forest, float brightness) {
        bool same = stage==lastStage && forest==lastForest && brightness==lastBrightness &&
            ex==lastX && ey==lastY && ez==lastZ && fx==lastFx && fy==lastFy && fz==lastFz && focal==lastFocal;
        if (same && stageSaved) {
            Array.Copy(stageColour,Pixels,Pixels.Length);
            Array.Copy(stageDepth,zbuf,zbuf.Length);
            return;
        }
        Clear(forest);
        Draw(stage,stage.Clips[0].Frames[0],0,0,0,0,1,0,1,false,brightness,true);
        stageSaved=same;
        if (same) {
            if (stageColour==null) { stageColour=new int[Pixels.Length]; stageDepth=new float[zbuf.Length]; }
            Array.Copy(Pixels,stageColour,Pixels.Length);
            Array.Copy(zbuf,stageDepth,zbuf.Length);
        }
        lastStage=stage; lastForest=forest; lastBrightness=brightness; lastFocal=focal;
        lastX=ex; lastY=ey; lastZ=ez; lastFx=fx; lastFy=fy; lastFz=fz;
    }
    internal static int Mix(int a, int b, float t) {
        int r = (int)(((a >> 16) & 255) * (1 - t) + ((b >> 16) & 255) * t);
        int g = (int)(((a >> 8) & 255) * (1 - t) + ((b >> 8) & 255) * t);
        int bl = (int)((a & 255) * (1 - t) + (b & 255) * t);
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
    }

    // Look from the eye at the reference point; world y points down (as on the PlayStation).
    internal void Camera(float[] eye, float[] at, float f) {
        ex = eye[0]; ey = eye[1]; ez = eye[2]; focal = f;
        fx = at[0] - ex; fy = at[1] - ey; fz = at[2] - ez;
        float n = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz); fx /= n; fy /= n; fz /= n;
        dx = -fx * fy; dy = 1f - fy * fy; dz = -fz * fy;
        n = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz); dx /= n; dy /= n; dz /= n;
        rx = dy * fz - dz * fy; ry = dz * fx - dx * fz; rz = dx * fy - dy * fx;   // right = down x forward
    }
    internal bool Project(float x, float y, float z, out float sx, out float sy) {
        float qx = x - ex, qy = y - ey, qz = z - ez;
        float d = qx * fx + qy * fy + qz * fz;
        sx = 0; sy = 0; if (d < Near) return false;
        sx = (qx * rx + qy * ry + qz * rz) * focal / d + W / 2f;
        sy = (qx * dx + qy * dy + qz * dz) * focal / d + H / 2f;
        return true;
    }

    // Draw one model frame. tint: 0 none; >0 blends towards white (hit flash); fade: 1 opaque .. 0 gone.
    // lie: tip the model over backwards (a fallen party member). bright: texture modulation scale.
    internal void Draw(CastModel m, float[] frame, float x, float y, float z, float yaw, float scale, float tint, float fade, bool lie, float bright, bool stage = false) {
        int n = m.VertexCount;
        if (cx.Length < n) { cx = new float[n]; cy = new float[n]; cz = new float[n]; }
        float sn = (float)Math.Sin(yaw), cs = (float)Math.Cos(yaw);
        for (int i = 0; i < n; i++) {
            float vx = frame[i * 3] * scale, vy = frame[i * 3 + 1] * scale, vz = frame[i * 3 + 2] * scale;
            if (lie) { float t = vy; vy = -vz * 0.15f - 40f; vz = t; }   // rotate 90 degrees about x: lying on the ground
            float wx = vx * cs + vz * sn + x, wy = vy + y, wz = vz * cs - vx * sn + z;
            float qx = wx - ex, qy = wy - ey, qz = wz - ez;
            cx[i] = qx * rx + qy * ry + qz * rz; cy[i] = qx * dx + qy * dy + qz * dz; cz[i] = qx * fx + qy * fy + qz * fz;
        }
        if (stage && Scale>1 && stageParallelism>1) DrawStageBands(m,bright);
        else DrawTriangles(m,tint,fade,bright,serialScratch,0,Height);
    }

    sealed class ClipScratch {
        internal readonly float[][] Input = { new float[8], new float[8], new float[8], new float[8] };
        internal readonly float[][] Output = { new float[8], new float[8], new float[8], new float[8] };
    }
    readonly ClipScratch serialScratch = new ClipScratch();
    const int BandCount=8;
    readonly ClipScratch[] bands = new ClipScratch[BandCount];
    readonly int stageParallelism=Math.Min(4,Environment.ProcessorCount);
    void DrawStageBands(CastModel model,float bright) {
        // Each band owns its pixel rows and clipping scratch, and visits
        // triangles in the original order (including translucent surfaces).
        System.Threading.Tasks.Parallel.For(0,BandCount,
            new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism=stageParallelism }, band => {
                if (bands[band]==null) bands[band]=new ClipScratch();
                DrawTriangles(model,0,1,bright,bands[band],band*Height/BandCount,(band+1)*Height/BandCount);
            });
    }
    void DrawTriangles(CastModel m,float tint,float fade,float bright,ClipScratch scratch,int firstRow,int endRow) {
        ushort[] tris=m.Tris;
        for(int k=0;k<tris.Length;k+=13) Triangle(m,tris,k,tint,fade,bright,scratch,firstRow,endRow);
    }
    void Triangle(CastModel m, ushort[] T, int k, float tint, float fade, float bright,ClipScratch scratch,int firstRow,int endRow) {
        float[][] poly=scratch.Input, outp=scratch.Output;
        int inside = 0;
        for (int j = 0; j < 3; j++) if (cz[T[k+j]] >= Near) inside++;
        if (inside == 0) return;
        int flags = T[k + 3];
        for (int j = 0; j < 3; j++) {
            float[] p = poly[j]; int v = T[k+j], c = T[k + 10 + j];
            p[0] = cx[v]; p[1] = cy[v]; p[2] = cz[v]; p[3] = T[k + 4 + 2 * j]; p[4] = T[k + 5 + 2 * j];
            p[5] = (c & 31) * 8.226f; p[6] = ((c >> 5) & 31) * 8.226f; p[7] = ((c >> 10) & 31) * 8.226f;
        }
        int count = 3; float[][] src = poly;
        if (inside < 3) {   // Sutherland-Hodgman against the near plane
            int o = 0;
            for (int i = 0; i < 3; i++) {
                float[] a = poly[i], b = poly[(i + 1) % 3];
                bool ia = a[2] >= Near, ib = b[2] >= Near;
                if (ia) Array.Copy(a, outp[o++], 8);
                if (ia != ib) {
                    float t = (Near - a[2]) / (b[2] - a[2]); float[] q = outp[o++];
                    for (int c = 0; c < 8; c++) q[c] = a[c] + (b[c] - a[c]) * t;
                }
            }
            count = o; src = outp;
        }
        for (int i = 1; i < count - 1; i++) Raster(m, flags, src[0], src[i], src[i + 1], tint, fade, bright,firstRow,endRow);
    }

    // Filter colour within one material. Coverage and the PS1 blend flag come
    // from the original sample so key-colour holes and translucent edges survive.
    static int Compatible(int centre,int other) {
        return other!=0 && ((centre^other)&0x8000)==0 ? other : centre;
    }
    static float FilteredChannel(int a,int b,int c,int d,int shift,float u,float v) {
        a=(a>>shift)&31; b=(b>>shift)&31; c=(c>>shift)&31; d=(d>>shift)&31;
        float top=a+(b-a)*u, bottom=c+(d-c)*u;
        return (top+(bottom-top)*v)*8.226f;
    }

    void Raster(CastModel m, int flags, float[] A, float[] B, float[] C, float tint, float fade, float bright,int firstRow,int endRow) {
        float x0 = A[0] * (focal*Scale) / A[2] + Width / 2f, y0 = A[1] * (focal*Scale) / A[2] + Height / 2f;
        float x1 = B[0] * (focal*Scale) / B[2] + Width / 2f, y1 = B[1] * (focal*Scale) / B[2] + Height / 2f;
        float x2 = C[0] * (focal*Scale) / C[2] + Width / 2f, y2 = C[1] * (focal*Scale) / C[2] + Height / 2f;
        float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
        if (area > -0.01f && area < 0.01f) return;
        int minx = Clamp((int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))), 0, Width - 1), maxx = Clamp((int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))), 0, Width - 1);
        int miny = Clamp((int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))), 0, Height - 1), maxy = Clamp((int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))), 0, Height - 1);
        miny=Math.Max(miny,firstRow); maxy=Math.Min(maxy,endRow-1);
        if (minx > maxx || miny > maxy) return;
        float iz0 = 1f / A[2], iz1 = 1f / B[2], iz2 = 1f / C[2];
        bool textured = (flags & 1) != 0, modulate = (flags & 2) != 0, semi = (flags & 4) != 0; int blend = (flags >> 3) & 3;
        int maxU=(int)Math.Max(A[3],Math.Max(B[3],C[3]));
        int maxV=(int)Math.Max(A[4],Math.Max(B[4],C[4]));
        float inv = 1f / area;
        for (int py = miny; py <= maxy; py++) {
            float gy = py + 0.5f;
            for (int px = minx; px <= maxx; px++) {
                float gx = px + 0.5f;
                float w1 = ((gx - x0) * (y2 - y0) - (x2 - x0) * (gy - y0)) * inv; if (w1 < 0) continue;
                float w2 = ((x1 - x0) * (gy - y0) - (gx - x0) * (y1 - y0)) * inv; if (w2 < 0) continue;
                float w0 = 1f - w1 - w2; if (w0 < 0) continue;
                float iz = w0 * iz0 + w1 * iz1 + w2 * iz2, z = 1f / iz;
                int o = py * Width + px;
                if (z >= zbuf[o]) continue;
                float a0 = w0 * iz0 * z, a1 = w1 * iz1 * z, a2 = w2 * iz2 * z;   // perspective-correct weights
                float r = a0 * A[5] + a1 * B[5] + a2 * C[5], g = a0 * A[6] + a1 * B[6] + a2 * C[6], b = a0 * A[7] + a1 * B[7] + a2 * C[7];
                int tv = 0;
                if (textured) {
                    float uf=a0*A[3]+a1*B[3]+a2*C[3];
                    int u=Clamp((int)uf,0,m.TexW-1);
                    float vf=a0*A[4]+a1*B[4]+a2*C[4];
                    int v=Clamp((int)vf,0,m.TexH-1);
                    tv = m.Tex[v * m.TexW + u];
                    if (tv == 0) continue;
                    float tr = (tv & 31) * 8.226f, tg = ((tv >> 5) & 31) * 8.226f, tb = ((tv >> 10) & 31) * 8.226f;
                    if (Scale > 1) {
                        int nextU=u<maxU && u+1<m.TexW ? u+1 : u;
                        int nextV=v<maxV && v+1<m.TexH ? v+1 : v;
                        int right=Compatible(tv,m.Tex[v*m.TexW+nextU]);
                        int below=Compatible(tv,m.Tex[nextV*m.TexW+u]);
                        int diagonal=Compatible(tv,m.Tex[nextV*m.TexW+nextU]);
                        float du=uf-u, dv=vf-v;
                        tr=FilteredChannel(tv,right,below,diagonal,0,du,dv);
                        tg=FilteredChannel(tv,right,below,diagonal,5,du,dv);
                        tb=FilteredChannel(tv,right,below,diagonal,10,du,dv);
                    }
                    if (modulate) { float k = bright / (128f * 128f); tr *= r * k; tg *= g * k; tb *= b * k; }
                    r = tr; g = tg; b = tb;
                }
                if (tint > 0) { r += (255 - r) * tint; g += (255 - g) * tint; b += (255 - b) * tint; }
                int ir = Math.Min(255, (int)r), ig = Math.Min(255, (int)g), ib = Math.Min(255, (int)b);
                // PS1 semi-transparency: untextured polygons always blend, textured ones only where the texel's STP bit is set
                if (semi && (!textured || (tv & 0x8000) != 0)) {
                    int d = Pixels[o], dr = (d >> 16) & 255, dg = (d >> 8) & 255, db = d & 255;
                    switch (blend) {
                        case 0: ir = (dr + ir) >> 1; ig = (dg + ig) >> 1; ib = (db + ib) >> 1; break;
                        case 1: ir = Math.Min(255, dr + ir); ig = Math.Min(255, dg + ig); ib = Math.Min(255, db + ib); break;
                        case 2: ir = Math.Max(0, dr - ir); ig = Math.Max(0, dg - ig); ib = Math.Max(0, db - ib); break;
                        default: ir = Math.Min(255, dr + ir / 4); ig = Math.Min(255, dg + ig / 4); ib = Math.Min(255, db + ib / 4); break;
                    }
                    Pixels[o] = unchecked((int)0xff000000) | (ir << 16) | (ig << 8) | ib;
                    continue;
                }
                if (fade < 1f) {
                    int d = Pixels[o];
                    ir = (int)(((d >> 16) & 255) * (1 - fade) + ir * fade); ig = (int)(((d >> 8) & 255) * (1 - fade) + ig * fade); ib = (int)((d & 255) * (1 - fade) + ib * fade);
                } else zbuf[o] = z;
                Pixels[o] = unchecked((int)0xff000000) | (ir << 16) | (ig << 8) | ib;
            }
        }
    }
    static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }

    float[] actorPose = new float[0];
    internal float[] ActorPose(CastModel m,int role,double time,bool hold) {
        int count=m.VertexCount*3;
        if (actorPose.Length<count) actorPose=new float[count];
        return Pose(m,role,time,hold,actorPose);
    }
    internal static float[] Pose(CastModel m, int role, double time, bool hold, float[] output = null) {
        CastClip clip;
        if (!m.Clips.TryGetValue(role, out clip)) clip = m.Clips[0];
        int n = clip.Frames.Length;
        double phase = time * clip.Fps;
        int f0, f1; float t;
        if (hold) { phase = Math.Max(0, Math.Min(phase, n - 1.001)); f0 = (int)phase; f1 = Math.Min(f0 + 1, n - 1); t = (float)(phase - f0); }
        else { f0 = (int)(Math.Floor(phase) % n); if (f0 < 0) f0 += n; f1 = (f0 + 1) % n; t = (float)(phase - Math.Floor(phase)); }
        float[] A = clip.Frames[f0], B = clip.Frames[f1], R = output ?? new float[A.Length];
        for (int i = 0; i < A.Length; i++) R[i] = A[i] + (B[i] - A[i]) * t;
        return R;
    }
}

// ---------------------------------------------------------------------------------------------
// The battle itself: turn order by SPD, Attack (Additions with timed presses), Guard, Items, Escape.
// ---------------------------------------------------------------------------------------------
internal sealed class Combatant {
    public string Name, ModelName; public bool Enemy;
    public int Hp, MaxHp, At, Mat, Df, Mdf, Spd, AAv, Level;
    public float X, Y, Z, HomeX, HomeZ, Yaw;
    public double Gauge, Flash, HurtStart = -100, DeathStart = -100;
    public bool Guarding, Dead;
    public int[] Hits, HitSp; public string Addition;   // party: per-hit damage % and SP of the chosen Addition
    public int Element;   // the game's element bits: 1 water, 2 earth, 4 dark, 8 none, 16 thunder, 32 light, 64 wind, 128 fire
    public float Scale = 1f;
    public int Sp, Mp, MaxMp;   // Dragoon spirit (fills from Additions; 100 per bar) and MP (from the Dragoon table)
    public int MaxSp = 100, Dlv = 1, SpTotal, Exp;   // gauge size (100 per Dragoon level), Dragoon level, lifetime SP, EXP
    public string Table;                            // whose level, EXP and Dragoon tables this member uses
    public int ExpStart, LevelStart, DlvStart, SpStart;   // as the battle began, for the results screen
    public int MonsterId;
    public int[] GearBonus;   // party: what equipment adds (Gear.Total), kept for level-ups
    public bool Dragoon; public string HumanModel; public double FormStart = -100;   // Dragoon form (Zieg: the real Zieg Feld)
}

internal enum BattleResult { None, Won, Escaped, Lost }

internal sealed class Battle {
    readonly BattleData data; readonly UiArt ui; readonly Dictionary<string, CastModel> cast;
    Battle3D view = new Battle3D(2);
    readonly int[] hudLayer = new int[Field.W*Field.H], whiteLayer = new int[Field.W*Field.H];
    internal bool Enhanced {
        get { return view.Scale==2; }
        set { if(value!=Enhanced) view=new Battle3D(value ? 2 : 1); }
    }
    readonly Random rng;
    internal readonly List<Combatant> Party = new List<Combatant>(), Enemies = new List<Combatant>();
    internal BattleResult Result = BattleResult.None;
    internal bool Finished;
    // A sparring match (Arthur, at the end of the prairie): the party wins by standing their ground for this many
    // rounds. A round ends each time the opponent finishes a turn. He can't be brought down (he stops at 1 HP),
    // and there's no running from it. 0 = an ordinary battle.
    internal int SurviveRounds; int roundsDone;
    internal int[] Pixels { get { return view.Pixels; } }
    readonly Dictionary<string, int> items;
    readonly BattleHud hud;
    const int HealColour = unchecked((int)0xff80ff80), SpColour = unchecked((int)0xff60e060), DamageColour = unchecked((int)0xfff8e080);

    // ---- the camera: the game's own (4.23.5). The camera script (DRGN1 401) runs on the ported script interpreter and
    // drives BTTL's camera code, recompiled (BattleScripts.cs). The battle asks for camera work the way the game's
    // party script does, by writing a camera number to var[44] and the combatants concerned to var[59], var[80] and
    // var[81]; everything else (openings, presets, attack shots, victory and defeat shots) is the script's own.
    // Both run once a battle frame (1/20 s); the view drawn between two frames is blended from them.
    const double FrameTime = 1.0 / 20;
    BattleScripts scripts;
    readonly Dictionary<Combatant, int> slotOf = new Dictionary<Combatant, int>();
    double cameraClock = -1; int cameraFrames;
    float[] eyeWas, atWas, eyeIs, atIs; float planeWas, planeIs;
    int attackShot;   // the shot the party script picked for this attack (67, 68 or 69: player script 0x8d0c)
    bool heroHome;    // the camera's part of the hero's return (player script 0x8584) has been asked for
    const int HomeCameraDelay = 18;   // battle frames from the jump home to 0x8584: after the jump's 17-frame camera move
    BattleData.MonsterCamera noFocus = new BattleData.MonsterCamera();
    BattleData.MonsterCamera FocusOf(Combatant c) {
        BattleData.MonsterCamera m; return c != null && c.Enemy && data.MonsterCameras.TryGetValue(c.MonsterId, out m) ? m : noFocus;
    }
    // Transitions. In: the swirl ends on white; the battle holds it a moment, then fades in (eased) as the camera
    // sweeps. Victory -> results: a fade to black, then the results fade in. Out: an eased fade to black; the field
    // then fades back in (Shack.cs).
    const double IntroHold = 0.15, IntroFade = 0.6, FadeOut = 0.4, ResultsFadeIn = 0.35, LeaveFade = 0.55;
    double toResults = -1;
    static float Ease(double t) { t = Math.Max(0, Math.Min(1, t)); return (float)(t * t * (3 - 2 * t)); }
    const float StageBright = 175f;   // the stage's own vertex shading is dark (74/128); lift it to the game's daylight look

    // flow
    enum Phase { Intro, Pick, Command, Target, Items, ItemTarget, ItemRecovery, Attack, EnemyAttack, Message, Victory, Defeat, Leaving, Transform, Revert, Results }
    Phase phase = Phase.Intro; double phaseStart, now;
    Combatant actor;
    int menu, targetIndex, itemIndex, additionChoice; double menuMoved, additionShown = -100;
    string message = ""; Phase afterMessage;
    readonly List<Popup> popups = new List<Popup>();
    sealed class Popup { public string Text; public float X, Y, Z; public double Start; public int Colour; }

    // an attack in progress
    Combatant target; double attackStart; int hitIndex; bool comboBroken, missed, pressedThisHit; double[] hitTimes;
    string attackBanner = ""; double bannerUntil;
    double cueFlash = -100, cueFail = -100; bool cueFailEarly;   // the Addition square's white flash / grey-or-blue miss
    // Addition timing. A press counts from EarlyWindow before a hit to LateWindow after it. The late side is wider
    // because the square you react to was drawn up to a frame ago. Presses before the square appears (CueLead) are
    // ignored; a press while it is showing but outside the window ends the chain.
    const double EarlyWindow = 0.10, LateWindow = 0.15, CueLead = 0.42, FallbackJumpTime = 0.55, RunSpeed = 7000;
    // The game's own rules (S_EFFE; tools/export_battle.py has the detail), used whenever Battle.bin has the timing:
    // frames are 1/20 s (the battle's frame rate) from the moment the Addition starts. Hit i lands at frame Land[i] of its span; every hit but the
    // last has a square that closes then, and a press in its window (Window[i] frames from there) carries the chain on.
    // From frame JudgeFrom on, any press while a square is pending is judged: in the window it succeeds, anywhere else
    // (early, even before the square shows, or late) it ends the chain, and so does no press by the window's end.
    // LateGrace: one extra frame at the late end of each window, for the time this PC takes to show the frame (the
    // game had a CRT); set it to 0 for the game's exact windows.
    const double SecondsPerBattleFrame = FrameTime; const int JudgeFrom = 9, LateGrace = 1;
    bool gameTiming; double effectStart; int[] hitTick, winLo, winHi; double[] spanEnd; int passed, squares; double cueSquareStart = -100;
    // Key presses are timed against the real clock, not the last frame's 'now' (display frames can be far apart).
    readonly System.Diagnostics.Stopwatch wall = System.Diagnostics.Stopwatch.StartNew(); double tickWall;
    double Now() { return now + (wall.Elapsed.TotalSeconds - tickWall); }
    // Battle animation roles in Battle.bin (export_battle.py): party
    const int R_Idle = 0, R_Hit = 1, R_Run = 2, R_Guard = 3, R_Fall = 4, R_Weak = 5, R_Jump = 6, R_Win = 7, R_Dash = 8, R_Rise = 9;
    // Dragoon forms. Zieg's is DZieg: the game's own Zieg Feld (monster 387) on the Red-Eye Dragoon rig, moved by
    // Dart's Dragoon clips. Dragoon stats are S_ITEM's Dragoon table (0x163d4), Dart's row at Dragoon level 1:
    // MP 20, D-AT 150%, D-MAT 200%, D-DF 200%, D-MDF 200%. One Dragoon turn costs 100 SP.
    const int DragoonAt = 150, DragoonDf = 200;   // Dragoon level 1; DragoonStat reads the member's own level
    int DragoonStat(Combatant c, bool attack) {
        BattleData.Progression g;
        if (c.Table == null || !data.Progress.TryGetValue(c.Table, out g)) return attack ? DragoonAt : DragoonDf;
        return attack ? g.DAt[c.Dlv] : g.DDf[c.Dlv];
    }
    const double TransformTime = 1.7, RevertTime = 1.0, SwapAt = 0.55, RevertSwap = 0.45;
    static string DragoonModel(string who) { return who == "Zieg" ? "DZieg" : null; }
    // An Addition is a run of animation clips from the hero's Addition file; 'start' clips carry no hit.
    // Lead: with the game's timing (Battle.bin ADD1), the frames between the start of the Addition (when the hero sets
    // off) and the first of these clips. Dart's first clip is his leap in, so it starts at once; Rose's begins already
    // at the target, so she runs for half a second first. Both were found by lining the table's hit frames up with
    // the clips: Double Slash lands on frames 22 (the overhead cut) and 39 (the thrust), Volcano on 22, 55, 76 and 96,
    // Whip Smack on 18 (the lunge) and 35 (the slash).
    sealed class AdditionDef { public string Name; public int FirstRole, Clips, Lead; public bool StartClip; public int[] Hits; }
    static readonly AdditionDef[] AdditionDefs = {
        new AdditionDef { Name = "Double Slash", FirstRole = 10, Clips = 3, StartClip = true, Hits = new[] { 100, 50 } },        // Dart's file 4033
        new AdditionDef { Name = "Volcano", FirstRole = 20, Clips = 5, StartClip = true, Hits = new[] { 50, 50, 50, 50 } },      // Dart's file 4034
        new AdditionDef { Name = "Whip Smack", FirstRole = 10, Clips = 2, Lead = 15, StartClip = false, Hits = new[] { 75, 25 } },   // Rose's file 4055
        // Dragoon Addition: five strokes (Dart's Dragoon file 4103, slot 16), each one timed. Damage 100/10/20/30/40%
        // from the game's table (Battle.bin ADD0); these numbers are only the fallback if that block is missing.
        new AdditionDef { Name = "Dragoon Addition", FirstRole = 10, Clips = 5, StartClip = false, Hits = new[] { 100, 10, 20, 30, 40 } },
        new AdditionDef { Name = "", FirstRole = 10, Clips = 1, StartClip = false, Hits = new[] { 100 } } };                     // Shirley's bow (Miranda's 4095)
    static AdditionDef DefFor(string name) { foreach (var d in AdditionDefs) if (d.Name == name) return d; return AdditionDefs[AdditionDefs.Length - 1]; }
    // the attack in progress
    int[] clipRole; double[] clipStart, clipLen; int[] hitClip; double runTime, jumpStart; float anchorX, runToX, jumpFromX; bool melee;
    static float CenterZ(CastModel m, int role, bool last) {
        float[] f = m.Clips[role].Frames[last ? m.Clips[role].Frames.Length - 1 : 0]; double z = 0;
        for (int i = 2; i < f.Length; i += 3) z += f[i];
        return (float)(z / (f.Length / 3));
    }

    readonly Dictionary<string, int> progress;   // the field's: EXP, SP, gold, equipment ("<name>#eq<slot>"), chosen Addition
    internal Battle(BattleData data, UiArt ui, Dictionary<string, CastModel> cast, int formationId, IList<string> party, Dictionary<string, int> hp, Dictionary<string, int> items, int seed)
        : this(data, ui, cast, formationId, party, hp, items, seed, new Dictionary<string, int>()) { }
    // progress: "<name>#exp", "<name>#sptotal" and "#gold", kept by the field between battles
    internal Battle(BattleData data, UiArt ui, Dictionary<string, CastModel> cast, int formationId, IList<string> party, Dictionary<string, int> hp, Dictionary<string, int> items, int seed, Dictionary<string, int> progress) {
        this.data = data; this.ui = ui; this.cast = cast; this.items = items; this.progress = progress; rng = new Random(seed); hud = data.Hud;
        // Party: Rose in the middle, the others either side (Zieg nearer the camera, Shirley farther).
        float[] lanes = { 128f, -1536f, 1792f };
        for (int i = 0; i < party.Count; i++) {
            string who = party[i];
            string table = who == "Zieg" ? "Dart" : who == "Shirley" ? "Shana" : "Rose";   // borrowed stats (see README)
            int exp = StartExp(data, table, progress, who), level = LevelFor(data, table, exp);
            LevelStats s = data.Levels[table][level];
            // the heroes' own battle models (DRGN0): Rose's, Miranda's recoloured as Shirley, Dart's recoloured as Zieg
            // equipment (the field menu's Armed; Gear in Menu.cs): AT, DF, MAT, MDF and SPEED add to the level's own
            int[] gb = Gear.Total(progress, who, -1, -1);
            var c = new Combatant { Name = who, ModelName = "B" + who, Level = level, MaxHp = s.Hp, At = s.At + gb[Gear.At], Mat = s.Mat + gb[Gear.Mat], Df = s.Df + gb[Gear.Df], Mdf = s.Mdf + gb[Gear.Mdf], Spd = s.Spd + gb[Gear.Spd], Scale = 1f, Table = table, Exp = exp };
            c.AAv = gb[Gear.AAv]; c.GearBonus = gb;
            c.Hp = hp.ContainsKey(who) ? Math.Min(hp[who], s.Hp) : s.Hp; c.Dead = c.Hp <= 0;
            c.SpTotal = progress.ContainsKey(who + "#sptotal") ? progress[who + "#sptotal"] : 0;
            c.Dlv = DlvFor(data, table, c.SpTotal); c.MaxSp = 100 * c.Dlv;                       // one bar per Dragoon level
            BattleData.Progression g; c.MaxMp = data.Progress.TryGetValue(table, out g) ? g.Mp[c.Dlv] : 20 * c.Dlv;
            c.Mp = c.MaxMp; c.Sp = Math.Min(c.MaxSp, hp.ContainsKey(who + "#sp") ? hp[who + "#sp"] : 0);
            c.ExpStart = c.Exp; c.LevelStart = c.Level; c.DlvStart = c.Dlv; c.SpStart = c.SpTotal;
            c.Element = who == "Zieg" ? 128 : who == "Rose" ? 4 : 32;   // Red-Eye fire, Dark, White-Silver light
            c.X = c.HomeX = 3000f; c.Z = c.HomeZ = lanes[i]; c.Yaw = (float)(Math.PI / 2);
            Party.Add(c);
        }
        Gold = progress.ContainsKey("#gold") ? progress["#gold"] : 0;
        foreach (FormationSlot slot in data.Formations[formationId]) {
            MonsterStats s = data.Monsters[slot.Monster];
            var c = new Combatant { Name = s.Name, ModelName = "Mon" + slot.Monster, Enemy = true, MonsterId = slot.Monster, Hp = s.Hp, MaxHp = s.Hp, At = s.At, Mat = s.Mat, Df = s.Df, Mdf = s.Mdf, Spd = s.Spd, AAv = s.AAv, Element = s.Element };
            c.X = c.HomeX = slot.X; c.Y = slot.Y; c.Z = c.HomeZ = slot.Z; c.Yaw = (float)(-Math.PI / 2);   // models face -z in their files: party turned to -x, monsters to +x (towards the party)
            Enemies.Add(c);
        }
        // Different monsters of the same kind get letters, as in the game's target window.
        var seen = new Dictionary<string, int>();
        foreach (var e in Enemies) { int n; seen.TryGetValue(e.Name, out n); seen[e.Name] = n + 1; }
        var tag = new Dictionary<string, int>();
        foreach (var e in Enemies) if (seen[e.Name] > 1) { int n; tag.TryGetValue(e.Name, out n); tag[e.Name] = n + 1; e.Name = e.Name + " " + (char)('A' + n); }
        foreach (var c in Party) c.Gauge = rng.Next(0, 60);
        foreach (var c in Enemies) c.Gauge = rng.Next(0, 60);
        StartCamera();
    }

    // ------------------------------------------------------------------ the camera (the game's script and code)
    // As the game sets a battle up: each combatant gets a script slot and a battle record (S_BTLD 0x80109600 for
    // monsters: position from the formation, flag 4 in its state's stor[7], its slot added to the monster lists, vars
    // 50-53); the battle flags the loader has set by then (var[58] = 0x4f); then the stage's camera record, the
    // opening and the preset, from the game's random numbers (S_BTLD 0x80109050 / 0x80109170).
    void StartCamera() {
        scripts = new BattleScripts(data.Code);
        scripts.Vm.Seed = rng.Next(1, 0x10000);   // the game's seed has moved on by any battle; start each one somewhere new
        var monsters = new List<int>();
        foreach (var c in Party) {
            var b = new ScriptBent { Who = c, Id = (short)(c.Name == "Rose" ? 3 : c.Name == "Shirley" ? 8 : 0) };   // Dart's, Rose's and Miranda's ids, as their models
            int[][] j; if (data.Joints.TryGetValue(c.ModelName, out j)) b.Joints = j;
            slotOf[c] = scripts.AddBent(b);
        }
        foreach (var c in Enemies) {
            var b = new ScriptBent { Who = c, Id = (short)c.MonsterId };
            BattleData.MonsterCamera mc = FocusOf(c);
            b.Stats[63] = (short)(mc.Class & 0x7f); b.Stats[64] = (short)mc.FocusX; b.Stats[65] = (short)mc.FocusY;
            int[][] j; if (data.Joints.TryGetValue(c.ModelName, out j)) b.Joints = j;
            int slot = scripts.AddBent(b); slotOf[c] = slot;
            scripts.Vm.State(slot).Flags |= 4;
            monsters.Add(slot);
        }
        var all = scripts.Vm.Var(BattleScripts.VarMonsters);
        for (int i = 0; i < monsters.Count; i++) all[i] = monsters[i];
        scripts.Vm.Var(BattleScripts.VarMonsterCount)[0] = monsters.Count;
        scripts.Vm[BattleScripts.VarBattleFlags] = 0x4f;
        scripts.Start(10);   // the Prairie
        SyncCamera();
        CameraStep();
    }
    int Slot(Combatant c) { int s; return c != null && slotOf.TryGetValue(c, out s) ? s : -1; }
    void AskCamera(int shot) { scripts.Vm[BattleScripts.VarCameraRequest] = shot; }
    // the combatants as the game's records hold them: where they stand; the living monsters (vars 52/53)
    void SyncCamera() {
        foreach (var kv in slotOf) {
            var b = scripts.Bent(kv.Value); Combatant c = kv.Key;
            b.Position[0] = (int)Math.Round(c.X); b.Position[1] = (int)Math.Round(c.Y); b.Position[2] = (int)Math.Round(c.Z);
            if (c.ModelName != null) { int[][] j; if (data.Joints.TryGetValue(c.ModelName, out j)) b.Joints = j; }
        }
        var live = scripts.Vm.Var(52); int n = 0;
        foreach (var e in Enemies) if (!e.Dead) live[n++] = Slot(e);
        if (n == 0) foreach (var e in Enemies) live[n++] = Slot(e);
        scripts.Vm.Var(53)[0] = n;
        Combatant turn = phase == Phase.Victory || phase == Phase.Results ? victor : actor;
        if (turn != null) scripts.Vm[BattleScripts.VarTurn] = Slot(turn);
    }
    // one battle frame of the camera script and the camera
    void CameraStep() {
        SyncCamera();
        scripts.Frame();
        eyeWas = eyeIs; atWas = atIs; planeWas = planeIs;
        int[] v = scripts.Viewpoint, r = scripts.Refpoint;
        eyeIs = new float[] { v[0], v[1], v[2] }; atIs = new float[] { r[0], r[1], r[2] }; planeIs = scripts.ProjectionPlane;
        if (eyeWas == null) { eyeWas = eyeIs; atWas = atIs; planeWas = planeIs; }
    }
    void RunCamera() {
        if (cameraClock < 0) cameraClock = now;
        int due = (int)((now - cameraClock) / FrameTime);
        for (int k = 0; k < 6 && cameraFrames < due; k++) { CameraStep(); cameraFrames++; }
        if (cameraFrames < due) cameraFrames = due;   // after a stall the camera carries on from here, as the game drops frames
    }
    // the camera script has nothing left to do: no request waiting, its routine 0 (stor[8]) and the camera at rest
    bool CameraBusy { get { return scripts.Vm[BattleScripts.VarCameraRequest] != -1 || scripts.Vm.State(BattleScripts.CameraSlot).Stor[8] != 0 || scripts.Moving; } }
    // the view between two battle frames: blended, except across a cut
    void CameraView(out float[] eye, out float[] at, out float plane) {
        double u = Math.Max(0, Math.Min(1, (now - cameraClock) / FrameTime - cameraFrames + 1));
        bool cut = false;
        for (int i = 0; i < 3; i++) if (Math.Abs(eyeIs[i] - eyeWas[i]) > 1500 || Math.Abs(atIs[i] - atWas[i]) > 1500) cut = true;
        if (cut) u = 1;
        eye = new float[3]; at = new float[3];
        for (int i = 0; i < 3; i++) { eye[i] = (float)(eyeWas[i] + (eyeIs[i] - eyeWas[i]) * u); at[i] = (float)(atWas[i] + (atIs[i] - atWas[i]) * u); }
        // the lens: the game's projection plane is for its 320 x 240 screen; scaled to this screen's height, the
        // picture is framed top to bottom as the game's, with a little more at the sides
        plane = (float)(planeWas + (planeIs - planeWas) * u) * Battle3D.H / 240f;
    }
    // The party's attack shot, as the party script picks it (0x8d0c, "jmp_cmp > 4, stat"): for a target of size class
    // (stat 63) under 4, one of cameras 67, 68 and 69; for a bigger one, 67 or 69 (69 leaves the camera be). The pick
    // is kept in var[45][178].
    void AskAttackCamera(Combatant a, Combatant t) {
        scripts.Vm[BattleScripts.VarFocus] = Slot(a); scripts.Vm[BattleScripts.VarTarget] = Slot(t);
        scripts.Vm[BattleScripts.VarTurn] = Slot(a);
        int cls = scripts.Bent(Slot(t)) != null ? scripts.Bent(Slot(t)).Stats[63] : 0;
        attackShot = 4 > cls ? new[] { 67, 68, 69 }[Pick(3)] : new[] { 67, 69 }[Pick(2)];
        AskCamera(attackShot); scripts.Vm.Var(BattleScripts.VarBattleState)[178] = attackShot;
        heroHome = false;
    }
    int Pick(int n) { return (int)((uint)(n * scripts.Vm.RandomNumber()) >> 16); }   // the script's rand (op 49)
    // The hero heads back (player script 0x7938): camera 226 over 17 frames (var[54]) and the lens out to 338.
    void AskJumpBackCamera() {
        scripts.Vm[BattleScripts.VarJumpBackFrames] = 17; AskCamera(226);
        scripts.CameraCall(50, new[] { 2, 338, 17, 0 });
    }
    // The hero is home (0x8584): after camera 68, camera 227; otherwise 226 over 16 frames and the lens back to 320.
    void AskHomeCamera() {
        if (heroHome) return;
        heroHome = true;
        if (attackShot == 68) { AskCamera(227); return; }
        scripts.Vm[BattleScripts.VarJumpBackFrames] = 16; AskCamera(226);
        scripts.CameraCall(50, new[] { 2, 320, 16, 0 });
    }
    // A view the camera script has no routine for here (the Dragoon transformation): the game's camera calls 39 and
    // 40, speeding up from rest to a world position, as the script's own 0x4ed0 does.
    void CameraTo(float[] eye, float[] at, int frames) {
        AskCamera(0);
        scripts.CameraCall(39, new[] { 0, (int)eye[0] << 8, (int)eye[1] << 8, (int)eye[2] << 8, frames, 1, 0, 0, 0 });
        scripts.CameraCall(40, new[] { 0, (int)at[0] << 8, (int)at[1] << 8, (int)at[2] << 8, frames, 1, 0, 0, 0 });
    }
    internal const int PartyLevel = 7;   // a new party starts here: about where the original party crosses the Prairie
    // A member's EXP: saved progress, or the EXP that reaches level 7 in their own table.
    internal static int StartExp(BattleData data, string table, Dictionary<string, int> progress, string who) {
        int e; if (progress.TryGetValue(who + "#exp", out e)) return e;
        BattleData.Progression g; return data.Progress.TryGetValue(table, out g) ? g.Exp[PartyLevel] : 0;
    }
    internal static int LevelFor(BattleData data, string table, int exp) {
        BattleData.Progression g; if (!data.Progress.TryGetValue(table, out g)) return PartyLevel;
        int level = 1; for (int l = 1; l <= 60; l++) if (g.Exp[l] > 0 && exp >= g.Exp[l]) level = l;
        return level;
    }
    // Dragoon level from lifetime SP: level 1 from the start, then the table's totals (Dart and Rose 1200 for level 2).
    internal static int DlvFor(BattleData data, string table, int spTotal) {
        BattleData.Progression g; if (!data.Progress.TryGetValue(table, out g)) return 1;
        int d = 1; for (int k = 2; k <= 5; k++) if (g.DlvSp[k] > 0 && spTotal >= g.DlvSp[k]) d = k;
        return d;
    }
    internal int Gold;   // the party's gold, carried between battles

    // ---------------------------------------------------------------- winning: the game's rewards
    // EXP, gold and drops are each monster's own (S_BTLD's reward table). The EXP is divided equally among the members
    // still standing; knocked-out members get none. Each defeated monster rolls its item once, using its reward-table chance.
    internal int ExpWon, GoldWon; internal readonly List<string> Drops = new List<string>();
    double victoryStart;
    bool rewardsGranted;
    void TallyRewards() {
        if (rewardsGranted) return;
        rewardsGranted = true;
        victoryStart = now; ExpWon = 0; GoldWon = 0; Drops.Clear();
        foreach (var e in Enemies) {
            BattleData.Reward w; if (!data.Rewards.TryGetValue(e.MonsterId, out w)) continue;
            ExpWon += w.Exp; GoldWon += w.Gold;
            if (e.Dead && w.Chance > 0 && w.Item != 0xff && rng.Next(100) < w.Chance) {
                string nm; Drops.Add(data.ItemNames.TryGetValue(w.Item, out nm) ? nm : "Item " + w.Item);
            }
        }
        int living = Party.FindAll(p => !p.Dead).Count, share = living > 0 ? ExpWon / living : 0;
        foreach (var c in Party) {
            c.Dlv = Math.Max(c.Dlv, DlvFor(data, c.Table, c.SpTotal));   // SP earned this battle can raise the Dragoon level
            if (c.Dead) continue;
            c.Exp += share;
            int level = LevelFor(data, c.Table, c.Exp);
            if (level > c.Level) {   // new stats; the extra max HP is added to current HP too
                LevelStats s = data.Levels[c.Table][level];
                int[] gb = c.GearBonus ?? new int[Gear.Stats];   // the new level's stats, plus equipment as before
                c.Hp += s.Hp - c.MaxHp; c.MaxHp = s.Hp; c.At = s.At + gb[Gear.At]; c.Mat = s.Mat + gb[Gear.Mat]; c.Df = s.Df + gb[Gear.Df]; c.Mdf = s.Mdf + gb[Gear.Mdf]; c.Spd = s.Spd + gb[Gear.Spd]; c.Level = level;
            }
        }
        Gold += GoldWon;
        foreach (string d in Drops) { int n; items[d] = (items.TryGetValue(d, out n) ? n : 0) + 1; }
    }
    const double ResultsDelay = 0.4, ResultsCount = 1.6;   // numbers count up, as the game's results do
    double ResultsK() { return Math.Max(0, Math.Min(1, (now - phaseStart - ResultsDelay) / ResultsCount)); }

    // The results screen, laid out as the game's (measured from 320x240 captures and centred on our 384x256): black
    // behind three windows. Top left, the gold, EXP and items won, which count down to 0 as they're handed over; below
    // it, the party's gold, counting up; on the right, one block per member: portrait, name, LV, D'LV and EXP / next.
    // Windows have the game's diagonal Gouraud fill (grey-blue top left, navy on the diagonal, black bottom right)
    // inside the bronze frame. Labels, digits and names are the battle HUD page's own art.
    const int ResX = (Battle3D.W - 320) / 2, ResY = (Battle3D.H - 240) / 2;
    void DrawResults(int[] px) {
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xff000000);
        double k = ResultsK();
        int ox = ResX, oy = ResY;
        ResultWindow(px, ox + 5, oy + 22, 149, 123);
        ResultWindow(px, ox + 5, oy + 150, 149, 68);
        ResultWindow(px, ox + 157, oy + 22, 142, 196);
        // what was won
        hud.Sprite(px, ox + 17, oy + 28, BattleHud.GoldLabel, BattleHud.White);
        RightDigits(px, ox + 135, oy + 28, ((int)Math.Round(GoldWon * (1 - k))).ToString());
        hud.Sprite(px, ox + 136, oy + 28, BattleHud.GLabel, BattleHud.White);
        hud.Sprite(px, ox + 18, oy + 40, BattleHud.ExpLabel, BattleHud.White);
        RightDigits(px, ox + 135, oy + 40, ((int)Math.Round(ExpWon * (1 - k))).ToString());
        hud.Sprite(px, ox + 17, oy + 52, BattleHud.ItemsLabel, BattleHud.White);
        for (int i = 0; i < Drops.Count && i < 5; i++) ui.Text(px, ox + 28, oy + 61 + 15 * i, ui.Normalize(Drops[i]), unchecked((int)0xfff8f8f8));
        // the party's gold
        RightDigits(px, ox + 135, oy + 156, (Gold - GoldWon + (int)Math.Round(GoldWon * k)).ToString());
        hud.Sprite(px, ox + 136, oy + 156, BattleHud.GLabel, BattleHud.White);
        // the party
        for (int i = 0; i < Party.Count; i++) {
            Combatant c = Party[i]; int top = oy + 28 + 64 * i;
            int exp = c.ExpStart + (int)Math.Round((c.Exp - c.ExpStart) * k), level = LevelFor(data, c.Table, exp);
            BattleData.Progression pr; data.Progress.TryGetValue(c.Table, out pr);
            hud.Portrait1x(px, ox + 167, top + 4, c.Name, c.Dead ? 0.35f : 1f);
            hud.Name(px, ox + 200, top - 1, c.Name, BattleHud.White);
            hud.Sprite(px, ox + 199, top + 16, BattleHud.LvLabel, BattleHud.White);
            RightDigits(px, ox + 287, top + 16, level.ToString());
            hud.Sprite(px, ox + 199, top + 28, BattleHud.DlvLabel, BattleHud.White);
            RightDigits(px, ox + 287, top + 28, c.Dlv.ToString());
            hud.Sprite(px, ox + 170, top + 44, BattleHud.ExpLabel, BattleHud.White);
            string next = pr != null && level < 60 ? pr.Exp[level + 1].ToString() : "-";
            int nx = ox + 288 - BattleHud.SmallWidth(next);
            hud.Small(px, nx, top + 44, next, BattleHud.White);
            hud.Small(px, nx - 7, top + 44, "/", BattleHud.White);
            RightDigits(px, nx - 9, top + 44, exp.ToString());
            if (level > c.LevelStart || c.Dlv > c.DlvStart) {   // LEVUP! pops in with a hop as the count crosses the line
                double since = now - phaseStart - ResultsDelay - ResultsCount * LevelCrossing(c, pr);
                if (since >= 0 || c.Dlv > c.DlvStart) {
                    int hop = since >= 0 && since < 0.25 ? (int)(-6 * Math.Sin(since / 0.25 * Math.PI)) : 0;
                    hud.Sprite(px, ox + 228, top + 12 + hop, BattleHud.LevUp, BattleHud.Gold);
                }
            }
        }
    }
    void RightDigits(int[] px, int right, int y, string text) { hud.Small(px, right - BattleHud.SmallWidth(text), y, text, BattleHud.White); }
    // The game's results window: a quad shaded corner to corner in two triangles (split along the top-right /
    // bottom-left diagonal): grey-blue at the top left, navy along that diagonal, black at the bottom right; then the
    // bronze frame (the same frame art as the dialogue boxes).
    static readonly int[] WinTopLeft = { 70, 69, 68 }, WinDiagonal = { 0, 10, 40 }, WinBottomRight = { 0, 0, 0 };
    void ResultWindow(int[] px, int x, int y, int w, int h) {
        for (int j = 2; j < h - 2; j++) {
            int yy = y + j; if (yy < 0 || yy >= Battle3D.H) continue;
            for (int i = 2; i < w - 2; i++) {
                int xx = x + i; if (xx < 0 || xx >= Battle3D.W) continue;
                float t = (float)i / (w - 1) + (float)j / (h - 1);   // 0 at the top left, 1 on the diagonal, 2 at the bottom right
                int[] a = t < 1 ? WinTopLeft : WinDiagonal, b = t < 1 ? WinDiagonal : WinBottomRight; float f = t < 1 ? t : t - 1;
                int r = (int)(a[0] + (b[0] - a[0]) * f), g = (int)(a[1] + (b[1] - a[1]) * f), bl = (int)(a[2] + (b[2] - a[2]) * f);
                px[yy * Battle3D.W + xx] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
            }
        }
        float keep = ui.BackgroundKeep; ui.BackgroundKeep = 1f;   // the frame only: the fill above stays
        ui.Box(px, x, y, w, h);
        ui.BackgroundKeep = keep;
    }
    // how far through the count (0..1) this member's EXP crosses into a new level
    static double LevelCrossing(Combatant c, BattleData.Progression pr) {
        if (pr == null || c.Exp == c.ExpStart || c.LevelStart >= 60) return 0;
        return Math.Max(0, Math.Min(1, (pr.Exp[c.LevelStart + 1] - c.ExpStart) / (double)(c.Exp - c.ExpStart)));
    }

    static int[] HitsFor(string addition) {
        switch (addition) {
            case "Double Slash": return new[] { 100, 50 };          // Dart's Additions (lv 1 multiplier 100%)
            case "Volcano": return new[] { 50, 50, 50, 50 };
            case "Whip Smack": return new[] { 75, 25 };              // Rose
            default: return new int[] { 100 };                        // Shana's bow: one shot, no Addition
        }
    }
    string[] AdditionsOf(Combatant c) {
        if (c.Dragoon) return new[] { "Dragoon Addition" };
        return AdditionList(c.Name);
    }
    // A member's Additions (those with animations here); the field menu's Addition screen picks one.
    internal static string[] AdditionList(string who) {
        if (who == "Zieg") return new[] { "Double Slash", "Volcano" };   // Dart's first two (Volcano from level 2)
        if (who == "Rose") return new[] { "Whip Smack" };
        return new string[0];
    }
    // The Addition chosen in the field menu (progress "<name>#addition"); Up / Down in battle still switch.
    int PreferredAddition(Combatant c) {
        int k; if (c == null || c.Dragoon || !progress.TryGetValue(c.Name + "#addition", out k)) return 0;
        return k >= 0 && k < AdditionList(c.Name).Length ? k : 0;
    }

    // ------------------------------------------------------------------ input
    internal void Key(System.Windows.Forms.Keys k) { Key(k, false); }
    // repeat: the key is being held (Windows auto-repeat). Held keys never confirm or press, so a held confirm
    // from the target window can't fire into the Addition.
    internal void Key(System.Windows.Forms.Keys k, bool repeat) {
        // keys follow the bindings (Bindings.cs): Confirm presses the Addition and picks; Back cancels
        int act = Bindings.Action(k);
        bool ok = !repeat && act == Bindings.Confirm;
        bool back = act == Bindings.Back;
        bool up = act == Bindings.Up, down = act == Bindings.Down;
        bool left = act == Bindings.Left, right = act == Bindings.Right;
        switch (phase) {
            case Phase.Command:   // the icon row: Left/Right picks a command, Up/Down picks the Addition on Attack
                int count = Commands().Length;
                if (left) { menu = (menu + count - 1) % count; menuMoved = now; } else if (right) { menu = (menu + 1) % count; menuMoved = now; }
                else if ((up || down) && menu == 0) { string[] a = AdditionsOf(actor); if (a.Length > 1) { additionChoice = (additionChoice + (down ? 1 : a.Length - 1)) % a.Length; additionShown = now; } }
                else if (ok) Choose();
                break;
            case Phase.Target:
                if (left || up) targetIndex = NextAlive(Enemies, targetIndex, -1); else if (right || down) targetIndex = NextAlive(Enemies, targetIndex, 1);
                else if (ok) StartAttack(actor, Enemies[targetIndex]);
                else if (back) Enter(Phase.Command);
                break;
            case Phase.Items:
                if (back) Enter(Phase.Command);
                else if (battleItems.Count>0 && (up || down))
                    itemIndex=(itemIndex+(down ? 1 : battleItems.Count-1))%battleItems.Count;
                else if (ok && battleItems.Count>0) {
                    targetIndex=AttackItem(SelectedItem) ? NextAlive(Enemies,Enemies.Count-1,1) : Party.IndexOf(actor);
                    Enter(Phase.ItemTarget);
                } else if (ok) Enter(Phase.Command);
                break;
            case Phase.ItemTarget:
                if (back) Enter(Phase.Items);
                else if (left || up || right || down) {
                    int step=(left || up) ? -1 : 1;
                    targetIndex=AttackItem(SelectedItem) ? NextAlive(Enemies,targetIndex,step) : (targetIndex+step+Party.Count)%Party.Count;
                } else if (ok) UseBattleItem(ItemTarget);
                break;
            case Phase.Attack:
                if (ok) Press();
                break;
            case Phase.Message:
                if (ok && now - phaseStart > 0.25) Enter(afterMessage);
                break;
            case Phase.Victory:
                if (ok && now - phaseStart > 1.0 && toResults < 0) {
                    toResults = now;
                    foreach (var member in Party) if (!member.Dead)
                        toResults = Math.Max(toResults, victoryStart + data.Models[member.ModelName].Duration(R_Win));
                }
                break;
            case Phase.Results:   // the first press finishes the count; the next one leaves
                if (ok && now - phaseStart > 0.3) { if (ResultsK() < 1) phaseStart = now - ResultsDelay - ResultsCount; else Leave(); }
                break;
            case Phase.Defeat:
                if (ok && now - phaseStart > 1.0) Leave();
                break;
        }
    }
    static int NextAlive(List<Combatant> list, int from, int step) {
        for (int i = 1; i <= list.Count; i++) { int j = ((from + step * i) % list.Count + list.Count) % list.Count; if (!list[j].Dead) return j; }
        return from;
    }
    // Consumables obtainable from this demo's shop, starting bag and enemy drops.
    static readonly string[] BattleSupplies = { "Healing Potion", "Burn Out", "Pellet", "Spinning Gale", "Angel's Prayer" };
    readonly List<string> battleItems = new List<string>();
    int Owned(string item) { int n; return items.TryGetValue(item,out n) ? n : 0; }
    bool HasBattleItems() { foreach(string item in BattleSupplies) if(Owned(item)>0) return true; return false; }
    string SelectedItem { get { return battleItems[itemIndex]; } }
    static bool AttackItem(string item) { return item=="Burn Out" || item=="Pellet" || item=="Spinning Gale"; }
    Combatant ItemTarget { get { return (AttackItem(SelectedItem) ? Enemies : Party)[targetIndex]; } }
    void OpenBattleItems() {
        battleItems.Clear();
        foreach(string item in BattleSupplies) if(Owned(item)>0) battleItems.Add(item);
        itemIndex=0; Enter(Phase.Items);
    }

    void Enter(Phase p) {
        if (p == Phase.Victory && phase != Phase.Victory) VictoryCamera();
        phase = p; phaseStart = now;
    }
    // Victory: camera 195 on the combatant whose turn it was (var[59]); for a party member the script picks one of
    // its three victory shots round them, for a monster one of two. Here var[59] is the member who acted last, or
    // the first still standing.
    void VictoryCamera() {
        Combatant who = actor != null && !actor.Enemy && !actor.Dead ? actor : Party.Find(c => !c.Dead) ?? actor;
        if (who != null) scripts.Vm[BattleScripts.VarTurn] = Slot(who);
        AskCamera(195);
        victor = who;
    }
    Combatant victor;
    void Say(string text, Phase next) { message = text; afterMessage = next; messageAuto = -1; Enter(Phase.Message); }
    // A message that moves on by itself after 'seconds' (a key press still skips it), for things that need no answer.
    void SayBriefly(string text, Phase next, double seconds) { Say(text, next); messageAuto = seconds; }
    double messageAuto = -1;

    void Choose() {
        switch (Commands()[menu]) {
            case BattleHud.Attack: targetIndex = NextAlive(Enemies, Enemies.Count - 1, 1); Enter(Phase.Target); break;
            case BattleHud.Guard:   // Guard: halves damage until the next turn and restores 10% of max HP (as in the game)
                actor.Guarding = true;
                int heal = Math.Max(1, actor.MaxHp / 10); actor.Hp = Math.Min(actor.MaxHp, actor.Hp + heal);
                Pop(actor, heal.ToString(), HealColour);
                SayBriefly(actor.Name + " guards.", Phase.Pick, 0.8); break;   // no answer needed: on to the next turn
            case BattleHud.Items: OpenBattleItems(); break;
            case BattleHud.Escape:   // Escape: 80% on every Prairie map (legendofdragoon.org's map tables)
                if (SurviveRounds > 0) { Say(Enemies[0].Name + " won't let you walk away from this one.", Phase.Command); break; }
                if (rng.Next(100) < 80) { Result = BattleResult.Escaped; Say("The party escaped.", Phase.Leaving); }
                else Say("Couldn't escape!", Phase.Pick);
                break;
            case BattleHud.Dragoon:   // shown once SP is full, as in the game
                if (DragoonModel(actor.Name) == null || !data.Models.ContainsKey(DragoonModel(actor.Name))) { Say(actor.Name + "'s Dragoon form isn't in this build yet.", Phase.Command); break; }
                actor.FormStart = now; menu = 0; Enter(Phase.Transform); break;
            case BattleHud.DAttack: targetIndex = NextAlive(Enemies, Enemies.Count - 1, 1); Enter(Phase.Target); break;
            case BattleHud.Magic: Say("Dragoon magic isn't in this build yet.", Phase.Command); break;
        }
    }
    // Transformation: a white glow takes the hero, the Dragoon rises out of it, and the turn goes on in the Dragoon menu.
    void UpdateTransform() {
        double t = now - actor.FormStart;
        Watch(actor, -0.8f);
        if (!actor.Dragoon && t >= SwapAt) { actor.HumanModel = actor.ModelName; actor.ModelName = DragoonModel(actor.Name); actor.Dragoon = true; }
        if (t >= Math.Max(TransformTime, SwapAt+data.Models[actor.ModelName].Duration(R_Rise))) { menu = 0; menuMoved = now; AskCamera(33); Enter(Phase.Command); }
    }
    // SP spent: at the start of the next turn the Dragoon returns to human form, and that turn is an ordinary one.
    void UpdateRevert() {
        double t = now - actor.FormStart;
        Watch(actor, -0.8f);
        if (actor.Dragoon && t >= RevertSwap) { actor.ModelName = actor.HumanModel; actor.Dragoon = false; }
        if (t >= RevertTime) { menu = 0; additionChoice = PreferredAddition(actor); menuMoved = now; additionShown = -100; AskCamera(33); Enter(Phase.Command); }
    }
    // The command row: Dragoon joins once the gauge holds a full Dragoon level (100 SP).
    int[] Commands() {
        if (actor != null && actor.Dragoon) return new[] { BattleHud.DAttack, BattleHud.Magic };   // the Dragoon menu
        return actor != null && actor.Sp >= 100
            ? new[] { BattleHud.Attack, BattleHud.Guard, BattleHud.Items, BattleHud.Escape, BattleHud.Dragoon }
            : new[] { BattleHud.Attack, BattleHud.Guard, BattleHud.Items, BattleHud.Escape };
    }
    void UseBattleItem(Combatant who) {
        string item=SelectedItem;
        int count=Owned(item);
        if (count<=0) { OpenBattleItems(); return; }
        bool damage=AttackItem(item), revive=item=="Angel's Prayer";
        if (damage ? who.Dead : revive ? !who.Dead : who.Dead || who.Hp>=who.MaxHp) {
            Say("It would have no effect.",Phase.Items);
            return;
        }
        if (count==1) items.Remove(item); else items[item]=count-1;
        if (damage) Hurt(who,12);
        else {
            int hp=Math.Min(who.MaxHp,who.Hp+Math.Max(1,who.MaxHp/2));
            Pop(who,(hp-who.Hp).ToString(),HealColour);
            who.Hp=hp;
            if (revive) { who.Dead=false; who.HurtStart=-100; who.DeathStart=-100; }
        }
        if (damage) target=who;
        Say(actor.Name+" uses "+item+".",damage ? Phase.ItemRecovery : Phase.Pick);
    }

    // ------------------------------------------------------------------ attacks
    // The hero dashes in (run loop), plays the Addition's clips where they end beside the target (the clips carry their
    // own forward motion), then jumps back home. Shirley shoots from where she stands.
    double jumpDuration; int lastMotionClip; bool cameraBack;
    void StartAttack(Combatant a, Combatant t) {
        actor = a; target = t; attackStart = now; hitIndex = 0; comboBroken = false; pressedThisHit = false; cueFlash = -100; cueFail = -100;
        string[] adds = AdditionsOf(a);
        a.Addition = adds.Length > 0 ? adds[Math.Min(additionChoice, adds.Length - 1)] : "";
        AdditionDef def = DefFor(a.Addition);
        a.Hits = def.Hits; a.HitSp = null; spGained = 0;
        int[][] table;   // the game's own per-hit damage and SP, when the Addition's hit count fits its clips
        if (data.Additions.TryGetValue(def.Name, out table) && table.Length == def.Hits.Length) {
            a.Hits = new int[table.Length]; a.HitSp = new int[table.Length];
            for (int i = 0; i < table.Length; i++) { a.Hits[i] = table[i][0]; a.HitSp[i] = table[i][1]; }
        }
        CastModel m = data.Models[a.ModelName];
        melee = a.Name != "Shirley";
        jumpDuration = m.Clips.ContainsKey(R_Jump) ? m.Duration(R_Jump) : FallbackJumpTime;
        lastMotionClip = def.Clips-1;
        clipRole = new int[def.Clips]; clipStart = new double[def.Clips]; clipLen = new double[def.Clips];
        for (int i = 0; i < def.Clips; i++) { clipRole[i] = def.FirstRole + i; clipLen[i] = m.Duration(clipRole[i]); }
        float zStart = CenterZ(m, clipRole[0], false), zEnd = CenterZ(m, clipRole[def.Clips - 1], true);
        anchorX = melee ? target.X + 1300f - zEnd : a.HomeX;   // world x = anchor + model z (the model faces -x)
        runToX = anchorX + zStart;
        runTime = melee ? Math.Max(0.25, (a.HomeX - runToX) / RunSpeed) : 0.15;
        // the game's timing for this Addition, when Battle.bin has it (the Dragoon Addition works differently in the
        // game, so it keeps the older timing here, as does Shirley's single shot)
        BattleData.AdditionTiming tm = null;
        gameTiming = !a.Dragoon && data.Timing.TryGetValue(def.Name, out tm) && tm.Frames.Length == a.Hits.Length && a.Hits.Length >= 2;
        if (gameTiming) for (int i = 0; i + 1 < tm.Frames.Length; i++) if (tm.Window[i] <= 0) gameTiming = false;
        if (gameTiming) runTime = Math.Max(runTime, def.Lead * SecondsPerBattleFrame);
        double clock = runTime;
        for (int i = 0; i < def.Clips; i++) { clipStart[i] = clock; clock += clipLen[i]; }
        int nh = a.Hits.Length;
        hitClip = new int[nh]; hitTimes = new double[nh];
        if (gameTiming) {
            effectStart = clipStart[0] - def.Lead * SecondsPerBattleFrame;
            hitTick = new int[nh]; winLo = new int[nh]; winHi = new int[nh]; spanEnd = new double[nh];
            int span = 2 + tm.Lead;                                   // hit i's span starts here (frames)
            for (int i = 0; i < nh; i++) {
                int w = tm.Window[i];
                hitTick[i] = span + tm.Land[i];
                winLo[i] = hitTick[i] - w / 2 + 1; winHi[i] = hitTick[i] + w - w / 2;   // as the game works them out
                hitTimes[i] = effectStart + hitTick[i] * SecondsPerBattleFrame;
                span += tm.Frames[i]; spanEnd[i] = effectStart + span * SecondsPerBattleFrame;
            }
            squares = nh - 1; passed = 0;
        } else {
            for (int i = 0; i < nh; i++) {
                hitClip[i] = def.StartClip ? i + 1 : i;
                hitTimes[i] = clipStart[hitClip[i]] + clipLen[hitClip[i]] * 0.55 + (melee ? 0 : 0.3);   // a bow shot lands after its flight
            }
        }
        jumpStart = gameTiming ? Math.Max(clock, spanEnd[nh - 1]) : clock; jumpFromX = anchorX + zEnd;
        missed = rng.Next(100) < t.AAv;   // the target's A-AV (Crescent Bee 20%)
        attackBanner = gameTiming ? "" : a.Addition; bannerUntil = now + 1.2;   // with the game's timing, the name comes at the end
        spTally = 0; nameBorn = -1; if (spFlies.Count > 0 && spReleased < 0) spReleased = now;
        if (a.Dragoon) a.Sp = Math.Max(0, a.Sp - 100);   // one Dragoon turn
        AskAttackCamera(a, t); cameraBack = false;
        Enter(Phase.Attack);
    }
    // A press lands the next hit if it falls inside the window around that hit; early or late breaks the combo.
    void Press() {
        if (actor == null || actor.Enemy || comboBroken || actor.Hits.Length < 2) return;
        if (gameTiming) {
            int frame = (int)Math.Floor((Now() - attackStart - effectStart) / SecondsPerBattleFrame);
            if (frame < JudgeFrom || passed >= squares) return;      // too soon to count, or nothing left to press for
            if (frame >= winLo[passed] && frame <= winHi[passed] + LateGrace) { passed++; cueFlash = now; return; }
            BreakChain(true);                                         // a press outside the window ends the chain
            return;
        }
        int next = hitIndex;   // hits[0] lands on its own; presses are for hits 1..n-1
        if (next <= 0 || next >= actor.Hits.Length || pressedThisHit) return;
        double dt = (Now() - attackStart) - hitTimes[next];
        if (dt < -CueLead) return;                                    // the square isn't up yet: not a guess at this hit
        if (dt >= -EarlyWindow && dt <= LateWindow) { pressedThisHit = true; cueFlash = now; return; }
        BreakChain(dt < 0);
    }
    // As in the game, a broken chain shows on the square itself: its centre turns grey (too early) or blue (too late).
    void BreakChain(bool early) {
        comboBroken = true; cueFail = now; cueFailEarly = early;
    }
    void LandHit(int i) {
        if (missed) { if (i == 0) Pop(target, "Miss", unchecked((int)0xffd0d0d0)); return; }
        int pct = actor.Hits[i];
        // Character Addition damage: floor(hit% * AT / 100) * (LV + 5) * 5 / DF
        int at = actor.Dragoon ? actor.At * DragoonStat(actor, true) / 100 : actor.At;   // a Dragoon strikes with D-AT
        int dmg = (int)Math.Round(Math.Floor(pct * at / 100.0) * (actor.Level + 5) * 5 / Math.Max(1, target.Df));
        dmg = Math.Max(1, dmg);
        Hurt(target, dmg);
        if (actor.Dragoon) return;   // no SP is gained in Dragoon form
        // SP for each landed hit, from the game's table (Double Slash 30 + 5, Volcano 4 x 5, Whip Smack 30 + 5).
        // Shirley's bow has no Addition: 20 SP is my estimate.
        int gain = actor.HitSp != null ? actor.HitSp[i] : 20;
        int before = actor.Sp; actor.Sp = Math.Min(actor.MaxSp, actor.Sp + gain); spGained += actor.Sp - before;
        actor.SpTotal += gain;   // Dragoon levels count every SP earned, even with a full gauge
        if (spTally == 0) { spFlies.Clear(); spReleased = -1; }
        AddSpFly(gain); spTally += gain;
        if (gameTiming && i == actor.Hits.Length - 1) { nameBorn = now; pointsValue = spTally; }   // every hit landed: complete
    }
    int spGained, spTally;
    void Hurt(Combatant c, int dmg) {
        if (c.Dead) return;
        c.Hp = Math.Max(0, c.Hp - dmg); c.Flash = now; c.HurtStart = now;
        if (c.Enemy && SurviveRounds > 0 && c.Hp == 0) c.Hp = 1;   // a sparring partner stays on his feet
        Pop(c, dmg.ToString(), DamageColour);
        if (c.Hp == 0) { c.Dead = true; c.DeathStart = now; }
    }
    void Pop(Combatant c, string text, int colour) {
        float h = c.Enemy ? -900f : -1350f;
        popups.Add(new Popup { Text = text, X = c.X, Y = c.Y + h, Z = c.Z, Start = now, Colour = colour });
    }

    const double EnemyTravel = 0.5;
    double enemyClipDuration;
    int EnemyAttackRole { get { return actor.Addition=="a" ? 3 : 4; } }

    bool ReactionFinished(Combatant c) {
        CastModel model=data.Models[c.ModelName];
        if (c.Dead) return now-c.DeathStart >= (c.Enemy ? 0.9 : model.Duration(R_Fall));
        return now-c.HurtStart >= model.Duration(R_Hit);
    }

    void EnemyTurn(Combatant e) {
        var alive = Party.FindAll(p => !p.Dead);
        if (alive.Count == 0) return;
        actor = e; target = alive[rng.Next(alive.Count)]; attackStart = now; hitIndex = 0;
        actor.Addition = rng.Next(2) == 0 ? "a" : "b";
        enemyClipDuration = data.Models[e.ModelName].Duration(EnemyAttackRole);
        // Per-move retail impact events are not decoded. Place contact within
        // the selected motion, after arrival and before withdrawal.
        hitTimes = new[] { EnemyTravel + enemyClipDuration*0.45 };
        // A monster's second attack, where its script asks for camera 82 (the Mantis's and the Crescent Bee's): the
        // camera script picks camera 83 (a slow swing round it) or no change. Plain charges set no camera.
        if (actor.Addition == "b" && (FocusOf(e).Class & 0x80) != 0) { scripts.Vm[BattleScripts.VarFocus] = Slot(e); scripts.Vm[BattleScripts.VarTarget] = Slot(target); AskCamera(82); }
        Enter(Phase.EnemyAttack);
    }

    // ------------------------------------------------------------------ update
    bool started;
    internal void Tick(double t) {
        now = t; tickWall = wall.Elapsed.TotalSeconds;
        if (!started) { started = true; phaseStart = t; }
        switch (phase) {
            case Phase.Intro: if (now - phaseStart > 1.4 && !CameraBusy) Enter(Phase.Pick); break;   // the opening runs its course
            case Phase.Pick: PickNext(); break;
            case Phase.Message: if (messageAuto > 0 && now - phaseStart >= messageAuto) Enter(afterMessage); break;   // SayBriefly
            case Phase.ItemRecovery: if (ReactionFinished(target)) Enter(Phase.Pick); break;
            case Phase.Attack: UpdateAttack(); break;
            case Phase.Victory:
                if (toResults >= 0 && now - toResults >= FadeOut) { toResults = -1; Enter(Phase.Results); }
                break;
            case Phase.EnemyAttack: UpdateEnemyAttack(); break;
            case Phase.Transform: UpdateTransform(); break;
            case Phase.Revert: UpdateRevert(); break;
            case Phase.Leaving: if (now - phaseStart > LeaveFade + 0.05) Finished = true; break;
        }
        RunCamera();
        popups.RemoveAll(p => now - p.Start > 1.1);
    }
    void PickNext() {
        if (Enemies.TrueForAll(e => e.Dead)) { if (now - LastDeath() > 0.9) { Result = BattleResult.Won; TallyRewards(); Enter(Phase.Victory); } return; }
        if (Party.TrueForAll(p => p.Dead)) { Result = BattleResult.Lost; AskCamera(211); Enter(Phase.Defeat); return; }   // camera 211: one of the defeat shots
        // turn order: everyone's gauge fills by SPD; the first to 100 acts (ties: party first)
        Combatant next = null;
        while (next == null) {
            foreach (var c in Party) if (!c.Dead && c.Gauge >= 100 && (next == null || c.Gauge > next.Gauge)) next = c;
            if (next == null) foreach (var c in Enemies) if (!c.Dead && c.Gauge >= 100 && (next == null || c.Gauge > next.Gauge)) next = c;
            if (next == null) { foreach (var c in Party) if (!c.Dead) c.Gauge += c.Spd / 10.0; foreach (var c in Enemies) if (!c.Dead) c.Gauge += c.Spd / 10.0; }
        }
        next.Gauge -= 100;
        actor = next;
        if (next.Enemy) EnemyTurn(next);
        else if (next.Dragoon && next.Sp < 100) { next.FormStart = now; Enter(Phase.Revert); }
        else { AskCamera(33); next.Guarding = false; menu = 0; additionChoice = PreferredAddition(next); menuMoved = now; additionShown = -100; Enter(Phase.Command); }
    }
    double LastDeath() { double d = -100; foreach (var e in Enemies) d = Math.Max(d, e.DeathStart); return d; }
    // The Dragoon transformation's view (not from the game's script, whose transformation shots aren't ported): the hero
    // from in front, on the presets' side, through the game's camera calls. Once per transformation.
    Combatant watched; double watchedAt = -100;
    void Watch(Combatant c, float side) {
        if (watched == c && watchedAt == c.FormStart) return;
        watched = c; watchedAt = c.FormStart;
        CameraTo(new[] { c.X + 3600f * side, -2200f, c.Z - 4200f }, new[] { c.X, -700f, c.Z }, 15);
    }

    void UpdateAttack() {
        double t = now - attackStart;
        if (!cameraBack && t >= jumpStart) { cameraBack = true; AskJumpBackCamera(); }   // the party script's 0x7938
        // ... and its 0x8584 once the hero is home and that 17-frame move is done (it waits for the hero first)
        if (cameraBack && !heroHome && t >= jumpStart + Math.Max(melee ? jumpDuration : 0.3, HomeCameraDelay * FrameTime)) AskHomeCamera();
        // position: run in, hold at the anchor while the clips play (their own motion carries the hero), jump back
        if (melee) {
            if (t < runTime) { float p = (float)(t / runTime); actor.X = actor.HomeX + (runToX - actor.HomeX) * p; actor.Z = actor.HomeZ + (target.Z - actor.HomeZ) * p; }
            else if (t < jumpStart) { actor.X = anchorX; actor.Z = target.Z; }
            else { float p = (float)Math.Min(1, (t - jumpStart) / jumpDuration); actor.X = jumpFromX + (actor.HomeX - jumpFromX) * p; actor.Z = target.Z + (actor.HomeZ - target.Z) * p; }
        }
        if (gameTiming) { UpdateGameTimedHits(t); }
        // hits: the first lands on its own; each later one needs a timed press
        // a pressed hit lands on its beat (or on the late press); an unpressed one waits out the late window first
        else while (hitIndex < hitTimes.Length) {
            double beat = hitTimes[hitIndex];
            if (hitIndex == 0 || (!comboBroken && pressedThisHit)) { if (t < beat) break; LandHit(hitIndex); }
            else if (comboBroken) { }
            else if (t < beat + LateWindow) break;
            else BreakChain(false);
            if (comboBroken) {   // the chain stops: finish the clip of the last landed hit, then jump back from there
                int lastClip = hitClip[Math.Max(0, hitIndex - 1)];
                lastMotionClip=lastClip;
                double end = clipStart[lastClip] + clipLen[lastClip];
                if (end < jumpStart) { jumpStart = Math.Max(t, end); jumpFromX = anchorX + CenterZ(data.Models[actor.ModelName], clipRole[lastClip], true); }
                hitIndex = hitTimes.Length; break;
            }
            hitIndex++; pressedThisHit = false;
        }
        if (t > jumpStart + (melee ? jumpDuration : 0.3) + 0.15) {
            actor.X = actor.HomeX; actor.Z = actor.HomeZ;
            if (!heroHome) return;
            spGained = 0;   // (the tally at the bottom of the screen showed what was earned)
            if (nameBorn >= 0 && now-nameBorn < 25*SecondsPerBattleFrame) return;
            nameBorn = -1;
            if (spFlies.Count > 0) {
                if (spReleased < 0) spReleased = now;
                SpFly last = spFlies[spFlies.Count-1];
                int x,y,stop;
                int frame = (int)((now-last.Born)/SecondsPerBattleFrame)+1;
                SpFlyAt(last,frame,out x,out y,out stop);
                int released = (int)((spReleased-last.Born)/SecondsPerBattleFrame)+1;
                if (stop < 0 || frame < Math.Max(stop,released)+8) return;
                spFlies.Clear();
            }
            if (!ReactionFinished(target)) return;
            Enter(Phase.Pick);
        }
    }
    // With the game's timing: hit i lands on its frame once the squares before it have all been passed. A square whose
    // window goes by unpressed ends the chain (shown in the square's own colour). Once the chain has ended, the hero
    // finishes the span of the last hit that landed and jumps back from wherever that leaves him.
    void UpdateGameTimedHits(double t) {
        int frame = (int)Math.Floor((t - effectStart) / SecondsPerBattleFrame);
        if (!comboBroken && passed < squares && frame > winHi[passed] + LateGrace) BreakChain(false);
        while (hitIndex < hitTimes.Length && hitIndex <= passed && t >= hitTimes[hitIndex]) { LandHit(hitIndex); hitIndex++; }
        if (comboBroken && hitIndex > passed && hitIndex < hitTimes.Length) {
            int last = passed;                                         // the last hit that lands
            int lastClip = Math.Min(clipStart.Length-1, last + (DefFor(actor.Addition).StartClip ? 1 : 0));
            lastMotionClip=lastClip;
            double end = Math.Max(spanEnd[last], clipStart[lastClip]+clipLen[lastClip]);
            if (end < jumpStart) {
                jumpStart = Math.Max(t, end);
                jumpFromX = anchorX + ClipCenterZAt(jumpStart);
            }
            hitIndex = hitTimes.Length;
        }
    }
    // Where the hero's body is (model z) at a moment of the attack's clips, so a cut-short chain jumps back from there.
    float ClipCenterZAt(double at) {
        CastModel m = data.Models[actor.ModelName];
        int k = 0; while (k < lastMotionClip && at >= clipStart[k + 1]) k++;
        float[] f = Battle3D.Pose(m, clipRole[k], Math.Max(0, at - clipStart[k]), true); double z = 0;
        for (int i = 2; i < f.Length; i += 3) z += f[i];
        return (float)(z / (f.Length / 3));
    }
    void UpdateEnemyAttack() {
        double t = now - attackStart;
        float sx = actor.HomeX, sz = actor.HomeZ, ex = target.X - 1500f, ez = target.Z;
        double retreat = EnemyTravel + enemyClipDuration;
        float p = (float)Math.Min(1, t / EnemyTravel);
        if (t > retreat) p = (float)Math.Max(0, 1 - (t-retreat)/EnemyTravel);
        actor.X = sx + (ex - sx) * p; actor.Z = sz + (ez - sz) * p;
        if (hitIndex == 0 && t >= hitTimes[0]) {
            hitIndex = 1;
            // Enemy physical: floor(AT^2 * 5 / DF), halved by Guard
            int df = target.Dragoon ? target.Df * DragoonStat(target, false) / 100 : target.Df;   // a Dragoon defends with D-DF
            int dmg = (int)Math.Floor(actor.At * actor.At * 5.0 / Math.Max(1, df));
            if (target.Guarding) dmg /= 2;
            Hurt(target, Math.Max(1, dmg));
        }
        if (t >= retreat + EnemyTravel && ReactionFinished(target)) {
            actor.X = sx; actor.Z = sz; hitIndex = 0;
            if (actor.Addition == "b" && (FocusOf(actor).Class & 0x80) != 0) AskCamera(33);   // the script's camera 33 after 82
            if (SurviveRounds > 0 && ++roundsDone >= SurviveRounds && !Party.TrueForAll(who => who.Dead)) {
                Result = BattleResult.Won; TallyRewards(); Enter(Phase.Victory); return;   // they held their ground
            }
            Enter(Phase.Pick);
        }
    }
    void Leave() { if (phase != Phase.Leaving) Enter(Phase.Leaving); }

    // ------------------------------------------------------------------ drawing
    internal void Draw() {
        if (phase == Phase.Results && Enhanced) {
            DrawResults(hudLayer);
            InterfaceScaler.Draw2x(hudLayer,view.Pixels);
            DrawTransitions(view.Pixels);
            return;
        }
        float[] eye, at; float plane; CameraView(out eye, out at, out plane);
        view.Camera(eye, at, plane);
        view.DrawStage(data.Models["Stage10"],data.Forest,StageBright);
        foreach (var e in Enemies) DrawEnemy(e);
        foreach (var c in Party) DrawMember(c);
        if (Enhanced) DrawEnhancedOverlay();
        else DrawOverlay(view.Pixels);
        DrawTransitions(view.Pixels);
    }

    void DrawEnhancedOverlay() {
        // The HUD painter mixes the scene under its transparent panels.
        // Painting over black and white recovers its colour and coverage
        // without resampling any of the underlying high-resolution geometry.
        for (int i=0;i<hudLayer.Length;i++) {
            hudLayer[i]=unchecked((int)0xff000000); whiteLayer[i]=-1;
        }
        DrawOverlay(hudLayer);
        DrawOverlay(whiteLayer);
        for (int i=0;i<hudLayer.Length;i++) {
            int black=hudLayer[i], white=whiteLayer[i];
            int keep=(white&255)-(black&255);
            int alpha=255-keep;
            // Integer rounding in the legacy compositors can vary by one channel.
            alpha=Math.Max(alpha,Math.Max((black>>16)&255,Math.Max((black>>8)&255,black&255)));
            hudLayer[i]=(alpha<<24)|(black&0xffffff);
        }
        InterfaceScaler.Draw2x(hudLayer,view.Pixels);
    }

    void DrawOverlay(int[] px) {
        if (phase==Phase.Attack && actor!=null && !actor.Enemy && !melee) DrawArrowShot(px,actor,now-attackStart);
        // popups: damage / heal numbers drift up and fade
        foreach (var p in popups) {
            float sx, sy;
            if (!view.Project(p.X, p.Y, p.Z, out sx, out sy)) continue;
            double a = now - p.Start;
            int py = (int)(sy - 10 * Math.Sin(Math.Min(1.0, a * 4) * Math.PI) - a * 8);   // a little hop, then drift, like the game
            if (p.Text == "Miss") hud.Sprite(px, (int)sx - 18, py, BattleHud.Miss, BattleHud.White);
            // the game's number colours: damage yellow-gold, healing blue, SP green
            else hud.Big(px, (int)sx, py, p.Text, p.Colour == HealColour ? BattleHud.Blue : p.Colour == SpColour ? BattleHud.Green : p.Colour == DamageColour ? BattleHud.Gold : BattleHud.White);
        }
        ui.BackgroundKeep = 0.35f;
        // the party's status windows step aside while one of them attacks, as in the game (the Addition's button, SP
        // tally and name use the bottom of the screen)
        if (!(phase == Phase.Attack && actor != null && !actor.Enemy)) DrawStatus(px);
        DrawTally(px);   // the SP row (and, once an Addition completes, its name and total); the row fades after
        if (SurviveRounds > 0 && phase != Phase.Results && phase != Phase.Leaving) {   // "Round 2 / 5", top left
            string r = ui.Normalize("Round " + Math.Min(SurviveRounds, roundsDone + 1) + " / " + SurviveRounds);
            int w = ui.Width(r) + 24; ui.Box(px, 8, 8, w, 24); ui.Text(px, 20, 14, r, UiArt.TextColour);
        }
        switch (phase) {
            case Phase.Command: DrawCommands(px); break;
            case Phase.Target: DrawTarget(px, Enemies[targetIndex]); break;
            case Phase.Items: DrawCommands(px); DrawItems(px); break;
            case Phase.ItemTarget: DrawItems(px); DrawTarget(px, ItemTarget); break;
            case Phase.Attack: DrawAddition(px); break;
            case Phase.EnemyAttack: Banner(px, actor.Name); break;
            case Phase.Transform: if (now - actor.FormStart > SwapAt + 0.3) Banner(px, actor.Name == "Zieg" ? "Red-Eye Dragoon" : "Dragoon"); break;
            case Phase.Message: Banner(px, message); break;
            case Phase.Victory: if (toResults < 0) { Banner(px, SurviveRounds > 0 ? "You held your ground!" : "Victory!"); Hint(px, Bindings.Label(Bindings.Confirm) + "   Continue"); } break;
            case Phase.Results: DrawResults(px); break;
            case Phase.Defeat:
                if (SurviveRounds > 0) { Banner(px, Enemies[0].Name + " lowers his sword."); Hint(px, Bindings.Label(Bindings.Confirm) + "   Continue"); }
                else { Banner(px, "The party has fallen."); Hint(px, Bindings.Label(Bindings.Confirm) + "   Wake in the shack"); }
                break;
        }
        if (now < bannerUntil && phase == Phase.Attack && attackBanner.Length > 0) Banner(px, attackBanner);
    }
    void DrawTransitions(int[] px) {
        // transitions: in from white, out to black
        if (phase == Phase.Intro) Fade(px, unchecked((int)0xffffffff), 1f - Ease((now - phaseStart - IntroHold) / IntroFade));
        if (phase == Phase.Victory && toResults >= 0) Fade(px, unchecked((int)0xff000000), Ease((now - toResults) / FadeOut));
        if (phase == Phase.Results) Fade(px, unchecked((int)0xff000000), 1f - Ease((now - phaseStart) / ResultsFadeIn));
        if (phase == Phase.Leaving) Fade(px, unchecked((int)0xff000000), Ease((now - phaseStart) / LeaveFade));
        if (phase == Phase.Transform) {   // the screen whites out as the Dragoon appears
            double ft = now - actor.FormStart;
            float a = (float)(ft < SwapAt ? Math.Max(0, (ft - SwapAt + 0.2) / 0.2) : Math.Max(0, 1 - (ft - SwapAt) / 0.35));
            Fade(px, unchecked((int)0xffffffff), a * 0.9f);
        }
    }
    void DrawEnemy(Combatant e) {
        CastModel m = data.Models[e.ModelName];
        float fade = 1f, tint = 0;
        int role = 0; double t = now; bool hold = false;
        if (e.Dead) {   // monsters flash white and dissolve
            double d = now - e.DeathStart; if (d > 0.9) return;
            tint = (float)Math.Min(1, d * 3); fade = (float)Math.Max(0, 1 - d / 0.9); role = 1; t = d; hold = true;
        } else if (phase == Phase.EnemyAttack && actor == e) {
            double actionTime=now-attackStart-EnemyTravel;
            if (actionTime>=0 && actionTime<enemyClipDuration) { role=EnemyAttackRole; t=actionTime; hold=true; }
        } else if (now - e.HurtStart < m.Duration(R_Hit)) { role = 1; t = now - e.HurtStart; hold = true; }
        if (!e.Dead && now - e.Flash < 0.12) tint = 0.7f;
        view.Draw(m, view.ActorPose(m, role, t, hold), e.X, e.Y, e.Z, e.Yaw, 1f, tint, fade, false, 128f);
    }
    void DrawMember(Combatant c) {
        CastModel m = data.Models[c.ModelName];
        int role = R_Idle; double t = now + c.HomeZ * 0.0003; bool hold = false; float glow = 0f;
        if (phase == Phase.Attack && actor == c) {
            double at = now - attackStart;
            if (at < runTime) { if (melee && at < 0.12 && m.Clips.ContainsKey(R_Dash)) { role = R_Dash; t = at; hold = true; } else { role = melee ? R_Run : R_Idle; t = at; } }
            else if (at < jumpStart) {
                int k = 0; while (k < lastMotionClip && at >= clipStart[k + 1]) k++;
                role = clipRole[k]; t = at - clipStart[k]; hold = true;
            }
            else if (melee && at < jumpStart+jumpDuration && m.Clips.ContainsKey(R_Jump)) { role = R_Jump; t = at - jumpStart; hold = true; }
            else if (!melee) { role = clipRole[clipRole.Length - 1]; t = at - clipStart[clipRole.Length - 1]; hold = true; }
        }
        else if ((phase == Phase.Transform || phase == Phase.Revert) && actor == c) {
            double ft = now - c.FormStart, swap = phase == Phase.Transform ? SwapAt : RevertSwap;
            if (ft < swap) glow = (float)(ft / swap) * 0.95f;                         // the glow builds on the old form
            else {
                glow = (float)Math.Max(0, 1 - (ft - swap) / 0.45) * 0.95f;              // and clears from the new one
                if (phase == Phase.Transform && m.Clips.ContainsKey(R_Rise)) { role = R_Rise; t = ft - swap; hold = true; }
            }
        }
        else if (c.Dead) { role = R_Fall; t = now - c.DeathStart; hold = true; }
        else if (now - c.HurtStart < m.Duration(R_Hit)) { role = R_Hit; t = now - c.HurtStart; hold = true; }
        else if (phase == Phase.Victory || phase == Phase.Results) { role = R_Win; t = now - victoryStart; hold = true; }
        else if (c.Guarding) { role = R_Guard; t = 10; hold = true; }
        else if (c.Hp * 4 < c.MaxHp) role = R_Weak;
        if (!m.Clips.ContainsKey(role)) { role = R_Idle; hold = false; }
        float tint = Math.Max(glow, now - c.Flash < 0.12 ? 0.6f : 0f);
        view.Draw(m, view.ActorPose(m, role, t, hold), c.X, c.Y, c.Z, c.Yaw, 1f, tint, 1f, false, 128f);
    }
    // Shirley (Shana's stats): Miranda's bow animation, and the arrow drawn as a bright streak to the target.
    void DrawArrowShot(int[] px, Combatant c, double at) {
        double fly = (at - (hitTimes[0] - 0.3)) / 0.3;
        if (fly < 0 || fly > 1) return;
        float x0 = c.X - 400f, y0 = -950f, z0 = c.Z, x1 = target.X, y1 = target.Y - 500f, z1 = target.Z;
        float f = (float)fly, g = Math.Max(0, f - 0.12f);
        float ax, ay, bx, by;
        if (!view.Project(x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, z0 + (z1 - z0) * f, out ax, out ay)) return;
        if (!view.Project(x0 + (x1 - x0) * g, y0 + (y1 - y0) * g, z0 + (z1 - z0) * g, out bx, out by)) return;
        Line(px, bx, by, ax, ay, unchecked((int)0xffffffd0));
    }

    // The game's status window: one wide blue window across the bottom; each member has a portrait, name,
    // HP, MP and an SP gauge with the Dragoon level. The acting member's portrait is framed in white.
    internal const int PanelY = Battle3D.H - 60, PanelH = 56, SectionW = 124;
    void DrawStatus(int[] px) {
        int oldTop = UiArt.FillTopR, ot2 = UiArt.FillTopG, ot3 = UiArt.FillTopB, ob1 = UiArt.FillBottomR, ob2 = UiArt.FillBottomG, ob3 = UiArt.FillBottomB;
        UiArt.FillTopR = 52; UiArt.FillTopG = 70; UiArt.FillTopB = 150; UiArt.FillBottomR = 22; UiArt.FillBottomG = 30; UiArt.FillBottomB = 104;
        float keep = ui.BackgroundKeep; ui.BackgroundKeep = 0.12f;
        ui.Box(px, 4, PanelY, Battle3D.W - 8, PanelH);
        UiArt.FillTopR = oldTop; UiArt.FillTopG = ot2; UiArt.FillTopB = ot3; UiArt.FillBottomR = ob1; UiArt.FillBottomG = ob2; UiArt.FillBottomB = ob3; ui.BackgroundKeep = keep;
        int x0 = (Battle3D.W - 3 * SectionW) / 2;
        for (int i = 0; i < Party.Count; i++) {
            Combatant c = Party[i]; int x = x0 + i * SectionW, y = PanelY;
            bool acting = actor == c && (phase == Phase.Command || phase == Phase.Target || phase == Phase.Items || phase == Phase.ItemTarget || phase == Phase.Attack || phase == Phase.Transform || phase == Phase.Revert);
            // portrait with its frame
            Rect(px, x + 5, y + 3, 38, 50, acting ? unchecked((int)0xfff8f8f8) : unchecked((int)0xff101830));
            hud.Portrait(px, x + 6, y + 4, c.Name, c.Dead ? 0.35f : 1f);
            int tx = x + 48, right = x + SectionW - 6;
            string nm = ui.Normalize(c.Name);
            ui.Text(px, tx + (right - tx - ui.Width(nm)) / 2, y + 2, nm, c.Dead ? unchecked((int)0xff8a8a8a) : UiArt.TextColour);
            int digits = c.Dead ? BattleHud.White : (c.Hp * 4 < c.MaxHp ? BattleHud.Gold : BattleHud.White);
            Stat(px, tx, right, y + 16, BattleHud.HpLabel, c.Hp, c.MaxHp, digits);
            Stat(px, tx, right, y + 27, BattleHud.MpLabel, c.Mp, c.MaxMp, BattleHud.White);
            // SP gauge, as the game colours it: one bar per 100 SP, the first blue, then turquoise over blue, yellow over
            // turquoise, orange over yellow, red over orange. The digit counts full bars (Dragoon turns ready); a full
            // gauge blinks.
            hud.Sprite(px, tx, y + 39, BattleHud.SpLabel, BattleHud.White);
            int bx = tx + 16, bw = right - bx - 9;
            Rect(px, bx - 1, y + 39, bw + 2, 7, unchecked((int)0xff0c1020));
            int full = c.Sp / 100, part = c.Sp % 100;
            bool blink = c.Sp >= c.MaxSp && !c.Dead && (int)(now * 4) % 2 == 1;
            if (full > 0) SpBar(px, bx, y + 40, bw, SpColours[Math.Min(4, full - 1)], blink ? 0.55f : 1f);
            if (part > 0) SpBar(px, bx, y + 40, bw * part / 100, SpColours[Math.Min(4, full)], 1f);
            hud.Small(px, right - 6, y + 38, full.ToString(), BattleHud.White);
        }
    }
    // Gauge colours per 100 SP. The order is the game's (per the game's own guides); the exact shades are mine.
    static readonly int[] SpColours = { 0x2860ff, 0x20d0d8, 0xf0e040, 0xf09020, 0xe82020 };
    static void SpBar(int[] px, int x, int y, int w, int rgb, float k) {
        for (int j = 0; j < 5; j++) {
            float shade = k * (1f - Math.Abs(j - 1) * 0.16f);   // brightest just below the top, like a rounded bar
            int c = unchecked((int)0xff000000) | ((int)(((rgb >> 16) & 255) * shade) << 16) | ((int)(((rgb >> 8) & 255) * shade) << 8) | (int)((rgb & 255) * shade);
            for (int i = 0; i < w; i++) px[(y + j) * Battle3D.W + x + i] = c;
        }
    }
    void Stat(int[] px, int tx, int right, int y, int[] label, int cur, int max, int pal) {
        hud.Sprite(px, tx, y, label, BattleHud.White);
        string m = max.ToString(), c = cur.ToString();
        int mx = right - BattleHud.SmallWidth(m);
        hud.Small(px, mx, y, m, BattleHud.White);
        hud.Small(px, mx - 7, y, "/", BattleHud.White);
        hud.Small(px, mx - 8 - BattleHud.SmallWidth(c), y, c, pal);
    }
    static void Rect(int[] px, int x, int y, int w, int h, int col) {
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) { int xx = x + i, yy = y + j; if (xx >= 0 && xx < Battle3D.W && yy >= 0 && yy < Battle3D.H) px[yy * Battle3D.W + xx] = col; }
    }
    // The game's command row, measured from the original (native 320x240 screenshot): icons at their own size on a
    // translucent blue band, 20 px apart, in a fixed place left of centre just above the status window. The chosen
    // icon sits on a pink glow, keeps turning through its three frames, and has its name (game lettering) above-left.
    void DrawCommands(int[] px) {
        int[] cmds = Commands();
        if (menu >= cmds.Length) menu = 0;
        int pitch = 20, left = 136, top = PanelY - 30, baseline = top + 16;
        Band(px, left - 30, top + 1, pitch * cmds.Length + 38, 15);
        // turning: 0,1,2,1,0,... at about 8 frames a second
        int step = (int)((now - menuMoved) * 8) % 4, frame = step == 3 ? 1 : step;
        for (int i = 0; i < cmds.Length; i++) {
            int c = cmds[i], ix = left + i * pitch;
            if (i == menu) Glow(px, ix + 5, top + 7, 12, 0xec7096);
            int[] f = BattleHud.IconFrames[c][i == menu ? frame : 0];
            float dim = ((c == BattleHud.Items && !HasBattleItems()) || c == BattleHud.Magic) ? 0.45f : 1f;
            hud.Sprite(px, ix + (16 - f[2]) / 2, baseline - f[3], f[0], f[1], f[2], f[3], BattleHud.IconPal[c], dim);
        }
        int sel = cmds[menu];
        hud.Sprite(px, left + menu * pitch - 7, top - 9, BattleHud.Label[sel], BattleHud.White);
        // Additions: the game picks them in the menu; here Up/Down switches, and the new one shows for a moment
        if (sel == BattleHud.Attack && now - additionShown < 1.5) {
            string[] adds = AdditionsOf(actor);
            if (adds.Length > 0) {
                string n = ui.Normalize(adds[Math.Min(additionChoice, adds.Length - 1)]);
                ui.Text(px, left + menu * pitch + 30, top - 11, n, unchecked((int)0xfff8e080));
            }
        }
    }
    // the translucent band behind the icons: pale blue, fading in from the left and out at the right
    static void Band(int[] px, int x, int y, int w, int h) {
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) {
            int xx = x + i, yy = y + j; if (xx < 0 || xx >= Battle3D.W || yy < 0 || yy >= Battle3D.H) continue;
            float t = Math.Min(1f, Math.Min(i / 24f, (w - 1 - i) / 12f));
            int o = yy * Battle3D.W + xx;
            px[o] = Battle3D.Mix(px[o], unchecked((int)0xffaac0ee), 0.45f * Math.Max(0f, t));
        }
    }
    // the pink glow behind the chosen icon
    static void Glow(int[] px, int cx, int cy, int r, int rgb) {
        for (int j = -r; j <= r; j++) for (int i = -r; i <= r; i++) {
            float d = (float)Math.Sqrt(i * i + j * j) / r; if (d >= 1f) continue;
            int xx = cx + i, yy = cy + j; if (xx < 0 || xx >= Battle3D.W || yy < 0 || yy >= Battle3D.H) continue;
            int o = yy * Battle3D.W + xx;
            px[o] = Battle3D.Mix(px[o], unchecked((int)0xff000000) | rgb, Math.Min(1f, (1f - d) * 2f) * 0.95f);
        }
    }
    void DrawItems(int[] px) {
        int w=220, x=(Battle3D.W-w)/2, y=40, h=12+14*Math.Max(1,battleItems.Count);
        ui.Box(px,x,y,w,h);
        if (battleItems.Count==0) { ui.Text(px,x+12,y+6,"No battle items.",UiArt.TextColour); return; }
        for(int i=0;i<battleItems.Count;i++) {
            string name=battleItems[i], count=Owned(name).ToString();
            int row=y+6+i*14;
            ui.Text(px,x+20,row,name,UiArt.TextColour);
            hud.Small(px,x+w-12-BattleHud.SmallWidth(count),row+2,count,BattleHud.White);
            if(i==itemIndex) Cursor(px,x+8,row+5);
        }
        string info=AttackItem(SelectedItem) ? "Deals 12 damage to one enemy." :
            SelectedItem=="Angel's Prayer" ? "Revives one ally with half HP." : "Restores half of one ally's HP.";
        ui.Box(px,x,y+h+2,w,22);
        ui.Text(px,x+8,y+h+7,ui.Normalize(info),UiArt.TextColour);
    }
    // Element tags, as the game draws them behind a name: one shading pattern (darker to the left and top, brightest
    // right of centre, with a diagonal sheen) times the element's colour. Colours and shading are measured from the
    // reference bands (fire, water, wind, earth, light, darkness, thunder, non-elemental); the shading is a 48x8
    // table where 128 is the band's average, read with smooth interpolation.
    static readonly byte[] TagShade = {
        78, 79, 81, 83, 84, 85, 87, 89, 91, 93, 94, 96, 97, 99, 101, 103, 104, 106, 108, 109, 111, 112, 114, 116, 117, 119, 121, 123, 125, 127, 128, 130, 131, 132, 134, 136, 137, 139, 140, 142, 144, 146, 147, 149, 150, 150, 151, 150,
        84, 86, 88, 89, 91, 93, 95, 96, 98, 100, 101, 103, 105, 106, 108, 110, 111, 113, 114, 116, 118, 120, 122, 123, 125, 126, 127, 130, 131, 133, 135, 136, 138, 139, 141, 143, 145, 146, 148, 150, 151, 151, 151, 150, 148, 147, 145, 144,
        92, 93, 96, 97, 99, 101, 102, 104, 105, 107, 109, 110, 112, 113, 115, 117, 119, 120, 122, 124, 126, 127, 129, 130, 132, 134, 135, 137, 139, 140, 142, 144, 146, 147, 149, 150, 151, 151, 151, 149, 148, 146, 144, 142, 140, 138, 137, 135,
        100, 102, 103, 105, 107, 108, 110, 111, 113, 115, 116, 118, 120, 121, 123, 125, 126, 128, 130, 131, 133, 135, 136, 138, 140, 142, 143, 145, 147, 148, 150, 151, 151, 151, 150, 148, 146, 145, 143, 141, 139, 138, 136, 134, 132, 131, 129, 128,
        107, 109, 110, 112, 113, 115, 117, 119, 120, 122, 124, 125, 127, 129, 130, 132, 133, 135, 137, 139, 140, 142, 144, 145, 147, 149, 150, 151, 151, 150, 149, 148, 146, 144, 143, 141, 139, 137, 135, 134, 132, 130, 128, 127, 126, 124, 122, 120,
        114, 116, 117, 119, 121, 122, 124, 126, 127, 129, 131, 132, 133, 136, 137, 139, 140, 142, 144, 146, 147, 149, 150, 151, 151, 150, 149, 147, 145, 144, 142, 140, 138, 137, 135, 134, 132, 130, 128, 127, 125, 123, 122, 120, 118, 117, 115, 114,
        122, 124, 125, 127, 128, 130, 132, 133, 135, 137, 138, 140, 142, 144, 145, 147, 149, 150, 151, 151, 151, 149, 148, 146, 144, 142, 141, 139, 137, 135, 134, 132, 131, 129, 127, 126, 124, 122, 121, 119, 117, 115, 114, 112, 111, 109, 107, 106,
        129, 131, 132, 134, 136, 137, 139, 141, 143, 144, 146, 148, 150, 151, 151, 151, 150, 149, 147, 145, 143, 142, 140, 138, 136, 135, 134, 132, 130, 128, 127, 125, 123, 122, 120, 118, 116, 115, 113, 112, 110, 109, 107, 105, 103, 101, 100, 98
    };
    static int ElementBase(int e) {
        if ((e & 128) != 0) return 0x630303;   // fire
        if ((e & 1) != 0) return 0x1f4d5e;     // water
        if ((e & 64) != 0) return 0x1e6b42;    // wind
        if ((e & 2) != 0) return 0x4c2e00;     // earth
        if ((e & 32) != 0) return 0x595218;    // light
        if ((e & 4) != 0) return 0x0a0635;     // darkness
        if ((e & 16) != 0) return 0x360363;    // thunder
        return 0x353535;                        // non-elemental
    }
    static void ElementTag(int[] px, int x0, int y0, int w, int h, int element) {
        int rgb = ElementBase(element);
        for (int y = 0; y < h; y++) {
            float v = (y + 0.5f) / h * 8 - 0.5f; int v0 = Math.Max(0, Math.Min(7, (int)Math.Floor(v))), v1 = Math.Min(7, v0 + 1); float fv = Math.Max(0, Math.Min(1, v - v0));
            for (int x = 0; x < w; x++) {
                float u = (x + 0.5f) / w * 48 - 0.5f; int u0 = Math.Max(0, Math.Min(47, (int)Math.Floor(u))), u1 = Math.Min(47, u0 + 1); float fu = Math.Max(0, Math.Min(1, u - u0));
                float sh = ((TagShade[v0 * 48 + u0] * (1 - fu) + TagShade[v0 * 48 + u1] * fu) * (1 - fv) + (TagShade[v1 * 48 + u0] * (1 - fu) + TagShade[v1 * 48 + u1] * fu) * fv) / 128f;
                int r = Math.Min(255, (int)(((rgb >> 16) & 255) * sh)), g = Math.Min(255, (int)(((rgb >> 8) & 255) * sh)), b = Math.Min(255, (int)((rgb & 255) * sh));
                int xx = x0 + x, yy = y0 + y;
                if (xx >= 0 && xx < Battle3D.W && yy >= 0 && yy < Battle3D.H) px[yy * Battle3D.W + xx] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
    }
    void DrawTarget(int[] px, Combatant c) {
        float sx, sy;
        int bob = (int)Math.Round(Math.Sin(now * 8) * 2);
        if (view.Project(c.X, c.Y + (c.Enemy ? -1100f : -1500f), c.Z, out sx, out sy)) hud.Sprite(px, (int)sx - 7, (int)sy - 16 + bob, BattleHud.Pointer, BattleHud.Navy);
        string label = ui.Normalize(c.Name);
        int w = 250, x = (Battle3D.W - w) / 2;
        float keep = ui.BackgroundKeep; ui.BackgroundKeep = 0.45f;
        ui.Box(px, x, 8, w, 24);
        ui.BackgroundKeep = keep;
        ElementTag(px, x + 4, 12, w - 8, 16, c.Element);   // the element tag fills the window; the name sits on it in white
        ui.Text(px, x + (w - ui.Width(label)) / 2, 14, label, unchecked((int)0xfff8f8f8));
    }
    // The Addition square, drawn as the game draws it: a blue square sits in the middle of the screen and an outer
    // square spirals in onto it, rotating as it shrinks, trailing fainter copies of itself. Pressed in time, the
    // two flash white together; pressed early the centre turns grey, too late it turns blue, and the chain ends.
    // Where the game puts the squares: across the middle, 5/8 of the way down. At this screen's scale (384 wide to the
    // game's 320) the target square, the game's size 20 (a corner radius), is 17 px from centre to edge.
    const float CueHalf = 17f, CueY = 160f, CueScale = 0.85f;
    void DrawAddition(int[] px) {
        if (actor.Enemy || actor.Hits == null || actor.Hits.Length < 2) return;
        float cx = Battle3D.W / 2f, cy = CueY;
        double ft = now - cueFail;
        if (ft < 0.55) {
            float a = (float)Math.Min(1, (0.55 - ft) / 0.25);
            int fill = cueFailEarly ? unchecked((int)0xff8c8c94) : unchecked((int)0xff2850e8);
            FillSquare(px, cx, cy, CueHalf, fill, 0.8f * a);
            BlendSquare(px, cx, cy, CueHalf, 0, unchecked((int)0xffc8d8ff), a);
            return;
        }
        if (comboBroken) return;
        double fl = now - cueFlash;
        if (fl < 0.22) {
            float a = (float)(1 - fl / 0.22);
            FillSquare(px, cx, cy, CueHalf + 2, unchecked((int)0xffffffff), 0.85f * a);
            BlendSquare(px, cx, cy, CueHalf + 2, 0, unchecked((int)0xffffffff), a);
        }
        if (gameTiming) { DrawGameSquare(px, cx, cy); return; }
        if (hitIndex <= 0 || hitIndex >= hitTimes.Length || pressedThisHit) return;
        double t = now - attackStart, until = hitTimes[hitIndex] - t;
        if (until > CueLead || until < -LateWindow) return;
        float appear = (float)Math.Min(1, (CueLead - until) / 0.08);                     // a quick fade-in
        FillSquare(px, cx, cy, CueHalf, unchecked((int)0xff1838a0), 0.45f * appear);   // the centre: translucent blue
        BlendSquare(px, cx, cy, CueHalf, 0, unchecked((int)0xff58a0ff), appear);
        float k = (float)Math.Max(0, until / CueLead);
        for (int j = 4; j >= 0; j--) {                                                 // the spiral: trail first, head last
            float kk = k + j * 0.06f; if (kk > 1f) continue;
            float half = CueHalf * (1f + 3f * kk), ang = (float)(kk * Math.PI);
            BlendSquare(px, cx, cy, half, ang, unchecked((int)0xffa8d0ff), appear * (j == 0 ? 1f : 0.42f - 0.08f * j));
        }
    }
    // The game's square (S_EFFE): the target square fades in over the 17 frames before it's due; the outer square comes
    // in as 17 copies, one a frame over the 16 frames before it closes, each 10 smaller than the last (180 down to 20,
    // the target's size) and turned 1/32 of a turn less, so it spirals in through half a turn. Each copy lasts 5
    // frames, fading, so a short trail follows the newest. Colours as on the game's screen: the outer square a strong
    // blue; the target a dark see-through square ringed in blue with a pale inner line.
    // The button the game shows at the bottom right while a square is waiting: the X button with a yellow arrow over
    // it. From the frame before the square closes until its window ends, the arrow pushes the button down.
    // OuterBlue: the game's colour for these squares (S_EFFE's colour table, type 3: 72, 96, 255)
    const int OuterBlue = unchecked((int)0xff4860ff), RingBlue = unchecked((int)0xff4850e0), RingPale = unchecked((int)0xffc4c6dc);
    void DrawGameSquare(int[] px, float cx, float cy) {
        if (comboBroken || passed >= squares) return;
        double f = (now - attackStart - effectStart) / SecondsPerBattleFrame;           // frames, with the fraction for smooth motion
        if (f < 0) return;
        int due = hitTick[passed], mid = winLo[passed] + (winHi[passed] - winLo[passed]) / 2;
        bool pressing = f >= mid - 2 && f < mid + 1;
        DrawButton(px, pressing);
        if (f > winHi[passed] + LateGrace + 1) return;
        double sinceAppear = f - (due - 17);
        if (sinceAppear < 0) return;
        float appear = (float)Math.Min(1, sinceAppear / 13);
        FillSquare(px, cx, cy, CueHalf, unchecked((int)0xff000008), 0.4f * appear);
        BlendSquare(px, cx, cy, CueHalf, 0, RingBlue, appear);
        BlendSquare(px, cx, cy, CueHalf - 3, 0, RingPale, 0.8f * appear);
        for (int k = 16; k >= 0; k--) {                                // oldest (largest) first, newest on top
            double age = f - (due - 16 + k);
            if (age < 0 || age >= 5) continue;
            float half = CueScale * (180 - 10 * k), ang = (float)((16 - k) * Math.PI / 16);
            float fade = (float)Math.Max(0, 1 - age * 78 / 255.0);
            BlendSquare(px, cx, cy, half, ang, OuterBlue, fade);
        }
    }
    // The button (S_EFFE 0x80106050, each frame while a square is waiting): the arrow (sprite 36) at (119, 43) over the
    // X button (sprite 35) at (115, 48); from the frame before the square closes to the end of its window, the arrow at
    // (119, 51) presses the button (sprite 33) at (115, 50) and the glow (sprite 37) lights it. The game's coordinates are
    // from the middle of its 320 x 240 screen; this keeps them the same distance from the bottom-right corner.
    void DrawButton(int[] px, bool pressing) {
        int ox = Battle3D.W - 160, oy = Battle3D.H - 120;
        if (pressing) {
            hud.GameSprite(px, ox + 119, oy + 51, BattleHud.PressArrow, 128);
            hud.GameSprite(px, ox + 115, oy + 50, BattleHud.XButtonDown, 128);
            hud.GameSprite(px, ox + 115, oy + 50, BattleHud.PressGlow, 128);
        } else {
            hud.GameSprite(px, ox + 119, oy + 43, BattleHud.PressArrow, 128);
            hud.GameSprite(px, ox + 115, oy + 48, BattleHud.XButton, 128);
        }
    }
    // ---- the SP each hit earns, as the game shows it (BTTL 0x800d4338 makes one, 0x800d4018 moves and draws it) ----
    // Each number starts in the middle of the screen, rises 8 a frame slowing by 2 (gravity) and falls into the row
    // at y 80, while it slides to its place in a row from x -146 over 7 frames. The 8 frames before trail behind it,
    // each an eighth fainter. After the first hit there's a "+" in front; each hit's number is the next of the CLUTs
    // 33-40 (white, then yellow towards green). When the script lets them go they fade out, 16 a frame.
    sealed class SpFly { public int Value, Hit, TargetX; public double Born; }
    readonly List<SpFly> spFlies = new List<SpFly>(); int spCursor = -146; double spReleased = -1;
    void AddSpFly(int value) {
        if (spFlies.Count == 0 || spReleased >= 0) { spFlies.Clear(); spCursor = -146; spReleased = -1; }
        var f = new SpFly { Value = value, Hit = spFlies.Count, TargetX = spCursor, Born = now };
        spCursor = f.TargetX + (value.ToString().Length + (f.Hit > 0 ? 3 : 2)) * 8 - 3;
        spFlies.Add(f);
    }
    static void SpFlyAt(SpFly s, int frames, out int x, out int y, out int stoppedAt) {
        int x8 = 0, y8 = 30, vy = -2048, tx = s.TargetX << 8, vx = tx / 7; stoppedAt = -1;
        for (int f = 1; f <= frames; f++) {
            y8 += vy; vy += 512; if (y8 > 20480) { y8 = 20480; if (stoppedAt < 0) stoppedAt = f; }
            x8 += vx; if (Math.Abs(tx) < Math.Abs(x8)) x8 = tx;
        }
        x = x8 >> 8; y = y8 >> 8;
    }
    // ---- the Addition's name and the SP total (BTTL 0x800d3d74 and 0x800d4580; both moved by 0x800d3bb8) ----
    // The name's letters fly in from the left, 120 a frame, the n-th starting from x -160 - 80n, to sit right-aligned
    // at x 144, y 64; the total ("35 points") flies in the same way at 40 a frame to y 96, and flashes (drawn twice on
    // every other frame) for its first 25 frames. Each piece trails 8 copies 10 apart behind it, fainter by 16 each,
    // and once it arrives the trail shrinks by one a frame. The name is CLUT 10, the total CLUT 41 (pink).
    double nameBorn = -1; int pointsValue;
    struct Flyer { public int X, Trail; }
    static Flyer FlyerAt(int start, int target, int speed, int frames) {
        int x = start, trail = 8, arrived = -1;
        for (int f = 1; f <= frames; f++) {
            if (arrived < 0) { x += speed; if (x >= target) { x = target; arrived = f; } }
            else if (trail > 0) trail--;
        }
        return new Flyer { X = x, Trail = trail };
    }
    // Where the game's coordinates land here: the name and total keep their distance from the right edge, the SP row
    // its distance from the left; heights scale from the game's 240 lines to this screen's 256.
    static int GameY(int y) { return Battle3D.H / 2 + y * Battle3D.H / 240; }
    void DrawTally(int[] px) {
        int frames;
        for (int i = 0; i < spFlies.Count; i++) {
            SpFly s = spFlies[i];
            frames = (int)((now - s.Born) / SecondsPerBattleFrame) + 1;
            int cx, cy, stop; SpFlyAt(s, frames, out cx, out cy, out stop);
            int bright = 128;
            if (spReleased >= 0 && stop >= 0) {
                int from = Math.Max((int)((spReleased - s.Born) / SecondsPerBattleFrame) + 1, stop);
                bright = 128 - 16 * Math.Max(0, frames - from);
            }
            if (bright <= 0) continue;
            int step = bright >> 3, clut = 33 + Math.Min(7, s.Hit);
            string digits = s.Value.ToString();
            for (int k = 7; k >= 0; k--) {
                int hx, hy, hs; SpFlyAt(s, Math.Max(0, frames - k), out hx, out hy, out hs);
                if (k > 0 && hx == cx && hy == cy) continue;
                int b = bright - k * step, x = Battle3D.W / 2 + hx * Battle3D.W / 320, y = GameY(hy);
                if (s.Hit > 0) { hud.Cell(px, x, y, 10, clut, b); x += 8; }
                foreach (char c in digits) { hud.Cell(px, x, y, c - '0', clut, b); x += 8; }
                x -= 2; hud.Cell(px, x, y, 11, clut, b); hud.Cell(px, x + 6, y, 12, clut, b);
            }
        }
        if (nameBorn < 0 || actor == null) return;
        frames = (int)((now - nameBorn) / SecondsPerBattleFrame) + 1;
        int ox = Battle3D.W - 160;
        string name = actor.Addition; int left = 144;
        foreach (char c in name) left -= BattleHud.GameCharWidth(c);
        for (int i = 0, tx = left; i < name.Length; tx += BattleHud.GameCharWidth(name[i]), i++) {
            Flyer f = FlyerAt(-160 - 80 * i, tx, 120, frames);
            for (int k = f.Trail - 1; k >= 1; k--) hud.GameChar(px, ox + f.X - 10 * k, GameY(64), name[i], 10, 16 * (f.Trail - k));
            hud.GameChar(px, ox + f.X, GameY(64), name[i], 10, 128);
        }
        string sum = pointsValue.ToString();
        Flyer p = FlyerAt(-160, 144 - 8 * (sum.Length + 4), 40, frames);
        int passes = frames < 25 ? 1 + (frames & 1) : 1;
        for (int pass = 0; pass < passes; pass++)
            for (int k = Math.Max(0, p.Trail - 1); k >= 0; k--) {
                int b = k == 0 ? 128 : 16 * (p.Trail - k), x = ox + p.X - 10 * k, y = GameY(96);
                foreach (char c in sum) { hud.Cell(px, x, y, c - '0', 41, b); x += 8; }
                for (int w = 13; w <= 16; w++) { hud.Cell(px, x, y, w, 41, b); x += 8; }
            }
    }
    static void FillSquare(int[] px, float cx, float cy, float half, int col, float a) {
        int x0 = Math.Max(0, (int)(cx - half)), x1 = Math.Min(Battle3D.W - 1, (int)(cx + half)), y0 = Math.Max(0, (int)(cy - half)), y1 = Math.Min(Battle3D.H - 1, (int)(cy + half));
        for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) px[y * Battle3D.W + x] = Battle3D.Mix(px[y * Battle3D.W + x], col, a);
    }
    static void BlendSquare(int[] px, float cx, float cy, float half, float ang, int col, float a) {
        float cs = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
        float[] xs = new float[4], ys = new float[4];
        for (int i = 0; i < 4; i++) {
            float ux = (i == 0 || i == 3) ? -half : half, uy = i < 2 ? -half : half;
            xs[i] = cx + ux * cs - uy * sn; ys[i] = cy + ux * sn + uy * cs;
        }
        for (int i = 0; i < 4; i++) {
            BlendLine(px, xs[i], ys[i], xs[(i + 1) % 4], ys[(i + 1) % 4], col, a);
            BlendLine(px, xs[i] + 1, ys[i], xs[(i + 1) % 4] + 1, ys[(i + 1) % 4], col, a);
            BlendLine(px, xs[i], ys[i] + 1, xs[(i + 1) % 4], ys[(i + 1) % 4] + 1, col, a);
        }
    }
    static void BlendLine(int[] px, float x0, float y0, float x1, float y1, int col, float a) {
        int steps = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
        for (int i = 0; i <= steps; i++) {
            int x = (int)(x0 + (x1 - x0) * i / steps), y = (int)(y0 + (y1 - y0) * i / steps);
            if (x >= 0 && x < Battle3D.W && y >= 0 && y < Battle3D.H) px[y * Battle3D.W + x] = Battle3D.Mix(px[y * Battle3D.W + x], col, a);
        }
    }
    static void Line(int[] px, float x0, float y0, float x1, float y1, int col) {
        int steps = (int)Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
        for (int i = 0; i <= steps; i++) {
            int x = (int)(x0 + (x1 - x0) * i / steps), y = (int)(y0 + (y1 - y0) * i / steps);
            if (x >= 0 && x < Battle3D.W && y >= 0 && y < Battle3D.H) px[y * Battle3D.W + x] = col;
        }
    }
    void Cursor(int[] px, int x, int y) {   // small pointing triangle
        for (int j = 0; j < 7; j++) for (int i = 0; i <= 3 - Math.Abs(j - 3); i++) { int xx = x + i, yy = y + j - 3; if (xx >= 0 && xx < Battle3D.W && yy >= 0 && yy < Battle3D.H) px[yy * Battle3D.W + xx] = unchecked((int)0xfff8f8f8); }
    }
    void Banner(int[] px, string text) {
        string s = ui.Normalize(text); int w = ui.Width(s) + 24;
        ui.Box(px, (Battle3D.W - w) / 2, 8, w, 24);
        ui.Text(px, (Battle3D.W - w) / 2 + 12, 14, s, UiArt.TextColour);
    }
    void Hint(int[] px, string text) {
        string s = ui.Normalize(text); int w = ui.Width(s);
        ui.Text(px, (Battle3D.W - w) / 2, 36, s, unchecked((int)0xffd0d0d0));
    }
    static void Fade(int[] px, int col, float a) {
        if (a <= 0) return; a = Math.Min(1, a);
        for (int i = 0; i < px.Length; i++) px[i] = Battle3D.Mix(px[i], col, a);
    }
}
