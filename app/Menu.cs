using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

// The field menu, as the game's: Back (Esc by default, the game's Triangle) opens it when nothing else is open.
// Everything on it is the game's own art and data from your discs (Menu.bin, tools/export_menu.py): the menu page
// (parchment, panels with their printed labels, selection bars, digits, spirit orbs) and the menu's sprite table,
// which says how each panel is assembled from the page; item names and descriptions; the equipment table; the
// starting equipment. Screens: Status, Item, Armed, Addition, Replace, Config (the controls) and Save.

// ---------------------------------------------------------------- the art and data
internal sealed class MenuArt {
    readonly int w, h; readonly byte[] idx; readonly int[][] pal; readonly bool[][] stp;
    sealed class Part { public int U, V, X, Y, Pal, W, H, Sx, Sy; public bool Add; }
    readonly Part[][] sprites;
    internal readonly string[] Names = new string[256], Descriptions = new string[256];
    readonly byte[] equip; internal readonly int EquipCount;
    internal readonly int[][] StartGear; internal readonly int[] StartItems;
    // The menu's own 48x48 faces (Menu.bin v2): the game's, decoded from its three colour layers; Zieg's and
    // Shirley's recoloured from Dart's and Miranda's. 0 = clear.
    internal readonly Dictionary<string, int[]> Faces = new Dictionary<string, int[]>();
    internal const int FaceSize = 48;
    readonly int[] digitLo = new int[13], digitW = new int[13];
    internal const int Width = 384, Height = 240;   // the menu screen (its parchment is two 192-wide halves)

    // entries of the sprite table used here
    internal const int ParchmentLeft = 69, ParchmentRight = 70, LocationPanel = 71, MenuPanel = 72, GoldPanel = 73,
        MemberPanel = 74, EquipPanel = 84, StatsPanel = 86, ListPanel = 92, AdditionTable = 93, NotePanel = 98,
        Bar = 115, WideBar = 117, Cursor = 23, PickedCursor = 36, DontSelect = 113, FirstOrb = 13, ScrollUp = 22, ScrollDown = 21;

    readonly ushort[,] shopLayout = new ushort[8, 3];
    readonly int[][] supplyIcons = { new int[256], new int[256] };

    internal void ShopPanels(int[] px, int yOffset) {
        for (int i = 0; i < shopLayout.GetLength(0); i++)
            Draw(px, shopLayout[i, 0], shopLayout[i, 1], yOffset + shopLayout[i, 2]);
    }

    internal void SupplyIcon(int[] px, int stock, int x, int y) {
        int[] icon = supplyIcons[stock];
        for (int i = 0; i < icon.Length; i++)
            if (icon[i] != 0) px[(y + i / 16) * Field.W + x + i % 16] = icon[i];
    }

    internal MenuArt(string path) {
        using (var r = new BinaryReader(File.OpenRead(Path.Combine(Path.GetDirectoryName(path), "Shop.bin")))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "SHP1") throw new InvalidDataException("Invalid Shop.bin");
            for (int i = 0; i < 8; i++)
                for (int j = 0; j < 3; j++) shopLayout[i, j] = r.ReadUInt16();
            foreach (int[] icon in supplyIcons) for (int i = 0; i < icon.Length; i++) {
                int c = r.ReadUInt16();
                if (c != 0) icon[i] = unchecked((int)0xff000000) | ((c & 31) * 255 / 31 << 16)
                    | (((c >> 5) & 31) * 255 / 31 << 8) | ((c >> 10) & 31) * 255 / 31;
            }
        }
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODN") throw new Exception(path + " is not a menu file.");
            int version = r.ReadInt32();
            w = r.ReadUInt16(); h = r.ReadUInt16(); idx = r.ReadBytes(w * h);
            int np = r.ReadByte(); pal = new int[np][]; stp = new bool[np][];
            for (int p = 0; p < np; p++) {
                pal[p] = new int[16]; stp[p] = new bool[16];
                for (int k = 0; k < 16; k++) {
                    int v = r.ReadUInt16();
                    pal[p][k] = v == 0 ? 0 : unchecked((int)0xff000000) | (((v & 31) * 255 / 31) << 16) | ((((v >> 5) & 31) * 255 / 31) << 8) | (((v >> 10) & 31) * 255 / 31);
                    stp[p][k] = (v & 0x8000) != 0;
                }
            }
            int ns = r.ReadUInt16(); sprites = new Part[ns][];
            for (int e = 0; e < ns; e++) {
                int n = r.ReadByte(); sprites[e] = new Part[n];
                for (int k = 0; k < n; k++) {
                    var pt = new Part();
                    pt.U = r.ReadByte(); pt.V = r.ReadByte(); pt.X = r.ReadByte(); pt.Y = r.ReadByte(); pt.Pal = r.ReadByte();
                    pt.Add = (r.ReadByte() & 1) != 0; pt.W = r.ReadUInt16(); pt.H = r.ReadUInt16(); pt.Sx = r.ReadInt16(); pt.Sy = r.ReadInt16();
                    sprites[e][k] = pt;
                }
            }
            for (int i = 0; i < 256; i++) {
                Names[i] = Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()));
                Descriptions[i] = Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
            }
            EquipCount = r.ReadUInt16(); equip = r.ReadBytes(EquipCount * 28);
            int nc = r.ReadByte(); StartGear = new int[nc][];
            for (int c = 0; c < nc; c++) { StartGear[c] = new int[5]; for (int s = 0; s < 5; s++) StartGear[c][s] = r.ReadByte(); }
            int ni = r.ReadByte(); StartItems = new int[ni];
            for (int i = 0; i < ni; i++) StartItems[i] = r.ReadByte();
            if (version >= 2) {
                int nf = r.ReadByte();
                for (int f = 0; f < nf; f++) {
                    string who = Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
                    byte[] rgb = r.ReadBytes(FaceSize * FaceSize * 3); var face = new int[FaceSize * FaceSize];
                    for (int i = 0; i < face.Length; i++) {
                        int cr = rgb[i * 3], cg = rgb[i * 3 + 1], cb = rgb[i * 3 + 2];
                        face[i] = (cr | cg | cb) == 0 ? 0 : unchecked((int)0xff000000) | (cr << 16) | (cg << 8) | cb;
                    }
                    Faces[who] = face;
                }
            }
        }
        for (int d = 0; d < 13; d++) {   // digits 0-9, ':', '/', '%': 8x8 cells; measure each glyph's ink
            Part pt = sprites[d][0]; int lo = -1, hi = -1;
            for (int x = 0; x < pt.W; x++)
                for (int y = 0; y < pt.H; y++) if (idx[(pt.V + y) * w + pt.U + x] != 0) { if (lo < 0) lo = x; hi = x; break; }
            digitLo[d] = lo < 0 ? 0 : lo; digitW[d] = lo < 0 ? 3 : hi - lo + 1;
        }
    }

    internal int Equip(int item, int field) { return item >= 0 && item < EquipCount ? equip[item * 28 + field] : 0; }
    internal int ItemId(string name) {
        for (int i = 0; i < 256; i++) if (Names[i].Length > 0 && Names[i] == name) return i;
        return -1;
    }

    // An entry of the sprite table at (x0, y0). Parts are scaled (or mirrored, at -1.0) about their own centres;
    // colours with the top bit set in an additive part are added to what's beneath (the panels' interiors).
    internal void Draw(int[] px, int e, int x0, int y0) {
        foreach (Part pt in sprites[e]) {
            int dw = Math.Max(1, Math.Abs(pt.W * pt.Sx) / 4096), dh = Math.Max(1, Math.Abs(pt.H * pt.Sy) / 4096);
            int ox = x0 + pt.X + (pt.W - dw) / 2, oy = y0 + pt.Y + (pt.H - dh) / 2;
            int[] pl = pal[pt.Pal]; bool[] st = stp[pt.Pal];
            for (int j = 0; j < dh; j++) {
                int yy = oy + j; if (yy < 0 || yy >= Field.H) continue;
                int tj = j * pt.H / dh; if (pt.Sy < 0) tj = pt.H - 1 - tj;
                for (int i = 0; i < dw; i++) {
                    int xx = ox + i; if (xx < 0 || xx >= Field.W) continue;
                    int ti = i * pt.W / dw; if (pt.Sx < 0) ti = pt.W - 1 - ti;
                    int k = idx[(pt.V + tj) * w + pt.U + ti], c = pl[k];
                    if (c == 0) continue;
                    int o = yy * Field.W + xx;
                    if (pt.Add && st[k]) {
                        int d = px[o];
                        int r = Math.Min(255, ((d >> 16) & 255) + ((c >> 16) & 255)), g = Math.Min(255, ((d >> 8) & 255) + ((c >> 8) & 255)), b = Math.Min(255, (d & 255) + (c & 255));
                        px[o] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
                    } else px[o] = c;
                }
            }
        }
    }
    // The page's digits, right-aligned so the last one ends just before `right`. Returns the left edge.
    internal int Digits(int[] px, int right, int y, string text) {
        int total = 0;
        foreach (char ch in text) { int d = "0123456789:/%".IndexOf(ch); total += (d >= 0 ? digitW[d] : 3) + 1; }
        int x = right - total + 1, left = x;
        foreach (char ch in text) {
            int d = "0123456789:/%".IndexOf(ch);
            if (d >= 0) { Draw(px, d, x - digitLo[d], y); x += digitW[d] + 1; } else x += 4;
        }
        return left;
    }
}

// ---------------------------------------------------------------- equipment
// Each member's five pieces are kept in the field's progress as "<name>#eq<slot>" (item ids); unset slots hold the
// game's starting equipment for the character whose stats the member borrows (Zieg: Dart's; Shirley: Miranda's,
// the same as Shana's; Rose: her own).
internal static class Gear {
    internal static MenuArt Data;
    internal const int Slots = 5;
    static readonly int[] SlotBit = { 0x80, 0x40, 0x20, 0x10, 0x08 };
    internal static readonly string[] SlotNames = { "Weapon", "Helmet", "Armor", "Boots", "Accessory" };
    // record fields (see export_menu.py)
    const int FSlot = 0, FMask = 2, FAt = 9, FSpd = 14, FAtBonus = 15, FMat = 16, FDf = 17, FMdf = 18, FAHit = 19, FMHit = 20, FAAv = 21, FMAv = 22;
    // stat rows, in the Status table's order
    internal const int At = 0, Df = 1, Mat = 2, Mdf = 3, Spd = 4, AHit = 5, MHit = 6, AAv = 7, MAv = 8, Stats = 9;
    internal static readonly string[] StatNames = { "AT", "DF", "MAT", "MDF", "SPEED", "A-HIT", "M-HIT", "A-AV", "M-AV" };

    internal static string Table(string who) { return who == "Zieg" ? "Dart" : who == "Shirley" ? "Shana" : "Rose"; }
    static int StartRow(string who) { return who == "Zieg" ? 0 : who == "Shirley" ? 8 : 3; }   // the game's order
    static int Mask(string who) { return who == "Zieg" ? 0x80 : who == "Shirley" ? 0x02 : 0x04; }

    internal static int Equipped(Dictionary<string, int> progress, string who, int slot) {
        int id; if (progress.TryGetValue(who + "#eq" + slot, out id)) return id;
        return Data != null && StartRow(who) < Data.StartGear.Length ? Data.StartGear[StartRow(who)][slot] : -1;
    }
    internal static bool Fits(int item, string who, int slot) {
        if (Data == null || item < 0 || item >= Data.EquipCount) return false;
        return Data.Equip(item, FSlot) == SlotBit[slot] && (Data.Equip(item, FMask) & Mask(who)) != 0;
    }
    internal static bool IsEquipment(int item) { return Data != null && item >= 0 && item < Data.EquipCount && Data.Equip(item, FSlot) != 0; }
    internal static int[] Of(int item) {
        var b = new int[Stats];
        if (Data == null || item < 0) return b;
        b[At] = Data.Equip(item, FAt) + Data.Equip(item, FAtBonus); b[Df] = Data.Equip(item, FDf); b[Mat] = Data.Equip(item, FMat);
        b[Mdf] = Data.Equip(item, FMdf); b[Spd] = Data.Equip(item, FSpd); b[AHit] = Data.Equip(item, FAHit); b[MHit] = Data.Equip(item, FMHit);
        b[AAv] = Data.Equip(item, FAAv); b[MAv] = Data.Equip(item, FMAv);
        return b;
    }
    // All five pieces; with slot >= 0, as if `item` were in that slot instead.
    internal static int[] Total(Dictionary<string, int> progress, string who, int slot, int item) {
        var t = new int[Stats];
        for (int s = 0; s < Slots; s++) {
            int[] b = Of(s == slot ? item : Equipped(progress, who, s));
            for (int k = 0; k < Stats; k++) t[k] += b[k];
        }
        return t;
    }
    internal static string Name(int item) { return Data != null && item >= 0 && item < 256 ? Data.Names[item] : ""; }
}

// ---------------------------------------------------------------- save files
// Three slots, Saves\Slot1.txt ... beside the app: plain "key=value" lines, written by the field (Shack.cs).
internal static class SaveFiles {
    internal const int Slots = 3;
    static string Dir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Saves"); } }
    internal static string PathFor(int slot) { return Path.Combine(Dir, "Slot" + (slot + 1) + ".txt"); }
    internal static bool Exists(int slot) { return File.Exists(PathFor(slot)); }
    internal static bool Any() { for (int i = 0; i < Slots; i++) if (Exists(i)) return true; return false; }
    internal static void Write(int slot, List<KeyValuePair<string, string>> pairs) {
        Directory.CreateDirectory(Dir);
        var sb = new StringBuilder("# The Shack - Dragon Campaign save. One value per line.\r\n");
        foreach (var kv in pairs) sb.Append(kv.Key + "=" + kv.Value + "\r\n");
        File.WriteAllText(PathFor(slot), sb.ToString(), Encoding.UTF8);
    }
    internal static Dictionary<string, string> Read(int slot) {
        if (!Exists(slot)) return null;
        var d = new Dictionary<string, string>();
        foreach (string raw in File.ReadAllLines(PathFor(slot), Encoding.UTF8)) {
            if (raw.Length == 0 || raw[0] == '#') continue;
            int eq = raw.IndexOf('='); if (eq <= 0) continue;
            d[raw.Substring(0, eq)] = raw.Substring(eq + 1);
        }
        return d;
    }
    // Two lines for slot lists: where and how long; who. Null for an empty or unreadable slot.
    internal static string[] Summary(int slot) {
        try {
            var d = Read(slot); if (d == null) return null;
            string place, party, time, lv;
            if (!d.TryGetValue("place", out place)) place = "?";
            if (!d.TryGetValue("party", out party)) party = "";
            if (!d.TryGetValue("time", out time)) time = "0";
            if (!d.TryGetValue("lv:Rose", out lv)) lv = "?";
            string who = "Rose LV " + lv + (party.Length > 0 ? ", " + party.Replace(",", ", ") : "");
            return new[] { place + "   " + Clock(ParseInt(time)), who };
        } catch (Exception) { return null; }
    }
    internal static int ParseInt(string s) { int v; return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0; }
    internal static string Clock(int seconds) {   // the game's play time: hours:minutes:seconds, three-digit hours
        seconds = Math.Max(0, seconds);
        return (seconds / 3600).ToString("000") + ":" + (seconds / 60 % 60).ToString("00") + ":" + (seconds % 60).ToString("00");
    }
}

// ---------------------------------------------------------------- what the menu works on (filled by the field)
internal sealed class MenuParty {
    public List<string> Members;                 // Rose first, then the followers in marching order
    public Dictionary<string, int> Progress, Hp, Bag;
    public BattleData Data;
    public string Place;
    public Action<int, int> Swap;                // swap two followers (indices into Members, both >= 1)
    public Func<int, bool> SaveTo;               // write a save slot; false if it failed
}

// ---------------------------------------------------------------- the menu
internal sealed class FieldMenu {
    const int W = Field.W, H = Field.H, OY = (Field.H - MenuArt.Height) / 2;
    const int Ink = unchecked((int)0xff4d2f0a), Picked = unchecked((int)0xffc0341a), Faint = unchecked((int)0xff846231), Shadow = unchecked((int)0xffdcc090);
    internal readonly int[] Pixels = new int[W * H];
    readonly int[] enhancedFrame = new int[4 * W * H];
    readonly int[] lastScaled = new int[W*H];
    internal int[] DisplayPixels(bool enhanced) {
        if (!enhanced) return Pixels;
        // The clock, cursor, bindings, fades, and party state can all change
        // independently. Compare the composed pixels before reusing the result.
        for(int i=0;i<Pixels.Length;i++) {
            if (Pixels[i]==lastScaled[i]) continue;
            InterfaceScaler.Draw2x(Pixels,enhancedFrame);
            Array.Copy(Pixels,lastScaled,Pixels.Length);
            break;
        }
        return enhancedFrame;
    }
    readonly int[] backdrop = new int[W * H], frame = new int[W * H];
    readonly MenuArt art; readonly UiArt ui; readonly BattleHud hud; readonly MenuParty party;
    internal bool Done;

    const int MainScreen = 0, StatusScreen = 1, ItemScreen = 2, ArmedScreen = 3, AdditionScreen = 4, ReplaceScreen = 5, ConfigScreen = 6, SaveScreen = 7, ShopScreen = 8;
    static readonly string[] MainWords = { "Status", "Item", "Armed", "Addition", "Replace", "Config", "Save" };
    int screen = MainScreen, mainChoice, member;
    int itemRow, itemTop, itemTarget = -1;           // itemTarget: -1 choosing the item, else the member it's for
    int armedSlot, armedRow, armedTop; bool armedList;
    int additionRow, replaceRow, replacePick = -1, saveRow;
    readonly ControlsWindow controls = new ControlsWindow();
    string note = ""; double noteAt = -10, dontSelectAt = -10;
    double now, openedAt = -1, closingAt = -1;
    const double FadeOut = 0.18, FadeIn = 0.22;      // field to black, black to menu (and back on closing)
    const int ListRows = 7;

    internal FieldMenu(MenuArt art, UiArt ui, BattleHud hud, MenuParty party, int[] field) {
        this.art = art; this.ui = ui; this.hud = hud; this.party = party;
        Array.Copy(field, backdrop, backdrop.Length);
    }

    // ---- members
    sealed class Member {
        public string Name, Table; public int Level, Exp, Next, Hp, MaxHp, Mp, MaxMp, Sp, Dlv;
        public LevelStats Body; public BattleData.Progression Prog;
    }
    Member View(string who) {
        var m = new Member(); m.Name = who; m.Table = Gear.Table(who);
        BattleData data = party.Data;
        m.Exp = Battle.StartExp(data, m.Table, party.Progress, who); m.Level = Battle.LevelFor(data, m.Table, m.Exp);
        m.Body = data.Levels[m.Table][m.Level]; m.MaxHp = m.Body.Hp;
        int hp; m.Hp = party.Hp.TryGetValue(who, out hp) ? Math.Max(0, Math.Min(hp, m.MaxHp)) : m.MaxHp;
        int st; party.Progress.TryGetValue(who + "#sptotal", out st); m.Dlv = Battle.DlvFor(data, m.Table, st);
        BattleData.Progression g; data.Progress.TryGetValue(m.Table, out g); m.Prog = g;
        m.MaxMp = g != null ? g.Mp[m.Dlv] : 20 * m.Dlv; m.Mp = m.MaxMp;
        int sp; party.Hp.TryGetValue(who + "#sp", out sp); m.Sp = sp;
        m.Next = g != null && m.Level < 60 ? g.Exp[m.Level + 1] : m.Exp;
        return m;
    }
    int Count(string item) { int n; return party.Bag.TryGetValue(item, out n) ? n : 0; }
    void Take(string item) { int n = Count(item) - 1; if (n > 0) party.Bag[item] = n; else party.Bag.Remove(item); }
    void Give(string item) { party.Bag[item] = Count(item) + 1; }
    static readonly string[] Stock = { "Healing Potion", "Burn Out" };
    static readonly int[] Prices = { 5, 10 };
    int shopRow;
    internal void OpenShop() { Open(ShopScreen); shopRow = 0; }
    int GoldOnHand() { int gold; party.Progress.TryGetValue("#gold", out gold); return gold; }
    void BuySupply() {
        int price = Prices[shopRow], gold = GoldOnHand();
        if (gold < price) { Note("Not enough gold."); return; }
        string item = Stock[shopRow];
        if (Count(item) == int.MaxValue) { Note("Your bag is full."); return; }
        Give(item);
        party.Progress["#gold"] = gold - price;
        Note("Bought\n" + item + ".");
    }

    void DrawShop(int[] px) {
        art.ShopPanels(px, OY);
        art.Draw(px, 94, 16, OY + 16);
        art.Digits(px, 130, OY + 24, GoldOnHand().ToString());
        long total = 0;
        foreach (var entry in party.Bag) if (entry.Value > 0) total += entry.Value;
        art.Digits(px, 109, OY + 36, Count(Stock[shopRow]).ToString());
        art.Digits(px, 137, OY + 36, total.ToString());
        art.Draw(px, 122, 49, OY + 58);
        CentreText(px, 72, OY + 60, "Buy", Picked);
        CentreText(px, 72, OY + 76, "Sell", Faint);
        CentreText(px, 72, OY + 92, "Carried", Faint);
        CentreText(px, 72, OY + 108, "Leave", Faint);
        for (int i = 0; i < Stock.Length; i++) {
            int y = OY + 18 + 17 * i;
            if (i == shopRow) art.Draw(px, 123, 170, y);
            art.SupplyIcon(px, i, 151, y);
            Text(px, 168, y + 2, Stock[i], Ink);
            art.Digits(px, 351, y + 4, Prices[i].ToString());
        }
        string message = now - noteAt < 3 && note.Length > 0 ? note :
            shopRow == 0 ? "Recovers half of\nmaximum HP." : "Deals 12 damage to\none enemy.";
        int lineY = OY + 130;
        foreach (string line in message.Split('\n')) { Text(px, 22, lineY, line, Ink); lineY += 13; }
        Text(px, 202, OY + 135, "Carried: " + Count(Stock[shopRow]), Ink);
        Text(px, 23, OY + 183, "ITEM: selected / total carried", Ink);
        Text(px, 23, OY + 201, Bindings.Label(Bindings.Confirm) + "  Buy     " +
            Bindings.Label(Bindings.Back) + "  Leave", Ink);
    }
    void Note(string text) { note = text; noteAt = now; }

    // ---- items the party can use here: names of consumables in the bag (by item id), and equipment that fits
    List<string> Consumables() {
        var ids = new List<int>();
        foreach (var kv in party.Bag) { int id = art.ItemId(kv.Key); if (id >= 0xc0 && kv.Value > 0) ids.Add(id); }
        ids.Sort();
        var names = new List<string>(); foreach (int id in ids) names.Add(art.Names[id]);
        return names;
    }
    List<int> Candidates(string who, int slot) {
        var ids = new List<int>();
        foreach (var kv in party.Bag) { int id = art.ItemId(kv.Key); if (kv.Value > 0 && Gear.Fits(id, who, slot)) ids.Add(id); }
        ids.Sort(); return ids;
    }
    // Field-usable items and what they do (per their descriptions): heal fraction (out of 100) and whether for all.
    static bool Usable(string item, out int percent, out bool all, out bool revive) {
        percent = 0; all = false; revive = false;
        switch (item) {
            case "Healing Potion": percent = 50; return true;        // "Recovers half of maximum value of HP."
            case "Healing Fog": percent = 100; return true;          // "Completely recovers HP."
            case "Healing Rain": percent = 100; all = true; return true;   // "... for all."
            case "Healing Breeze": percent = 50; all = true; return true;  // "Recover half of HP for all."
            case "Angel's Prayer": percent = 50; revive = true; return true;   // "Revitalizes and recovers half of HP."
        }
        return false;
    }

    // ---------------------------------------------------------------- time and input
    internal void Tick(double t) {
        now = t; if (openedAt < 0) openedAt = t;
        if (closingAt >= 0 && now - closingAt >= FadeIn + FadeOut) Done = true;
    }
    void Close() { if (closingAt < 0) closingAt = now; }

    internal void Key(Keys k, bool repeat) {
        if (closingAt >= 0 || openedAt < 0 || now - openedAt < FadeOut) return;
        if (screen == ConfigScreen) { if (controls.Key(k, repeat, now)) screen = MainScreen; return; }
        int act = Bindings.Action(k);
        bool ok = act == Bindings.Confirm && !repeat, back = act == Bindings.Back && !repeat;
        bool up = act == Bindings.Up, down = act == Bindings.Down, left = act == Bindings.Left, right = act == Bindings.Right;
        int n = party.Members.Count;
        switch (screen) {
            case ShopScreen:
                if (back) Close();
                else if (up || down) { shopRow = (shopRow+1)%Stock.Length; note=""; }
                else if (ok) BuySupply();
                break;
            case MainScreen:
                if (up) mainChoice = (mainChoice + MainWords.Length - 1) % MainWords.Length;
                else if (down) mainChoice = (mainChoice + 1) % MainWords.Length;
                else if (back) Close();
                else if (ok) Open(mainChoice + 1);
                break;
            case StatusScreen:
                if (left || up) member = (member + n - 1) % n; else if (right || down) member = (member + 1) % n;
                else if (back || ok) screen = MainScreen;
                break;
            case ItemScreen: ItemKey(up, down, ok, back); break;
            case ArmedScreen: ArmedKey(up, down, left, right, ok, back); break;
            case AdditionScreen: {
                string[] adds = Battle.AdditionList(party.Members[member]);
                if (left || right) { member = (member + (left ? n - 1 : 1)) % n; additionRow = Preferred(party.Members[member]); }
                else if (up && adds.Length > 0) additionRow = (additionRow + adds.Length - 1) % adds.Length;
                else if (down && adds.Length > 0) additionRow = (additionRow + 1) % adds.Length;
                else if (ok && adds.Length > 0) { party.Progress[party.Members[member] + "#addition"] = additionRow; Note(party.Members[member] + " will use " + adds[additionRow] + "."); }
                else if (back) screen = MainScreen;
                break;
            }
            case ReplaceScreen:
                if (up) replaceRow = (replaceRow + n - 1) % n; else if (down) replaceRow = (replaceRow + 1) % n;
                else if (back) { if (replacePick >= 0) replacePick = -1; else screen = MainScreen; }
                else if (ok) {
                    if (replaceRow == 0) { dontSelectAt = now; Note("Rose leads the party."); }
                    else if (replacePick < 0) replacePick = replaceRow;
                    else { if (replacePick != replaceRow) party.Swap(replacePick, replaceRow); replacePick = -1; }
                }
                break;
            case SaveScreen:
                if (up) saveRow = (saveRow + SaveFiles.Slots - 1) % SaveFiles.Slots; else if (down) saveRow = (saveRow + 1) % SaveFiles.Slots;
                else if (back) screen = MainScreen;
                else if (ok) Note(party.SaveTo(saveRow) ? "Saved to slot " + (saveRow + 1) + "." : "Couldn't save: see Shack-Report.txt.");
                break;
        }
    }
    void Open(int s) {
        screen = s; note = ""; noteAt = -10; member = Math.Max(0, Math.Min(member, party.Members.Count - 1));
        if (s == ConfigScreen) controls.Open(now);
        if (s == ItemScreen) { itemRow = 0; itemTop = 0; itemTarget = -1; }
        if (s == ArmedScreen) { armedSlot = 0; armedList = false; }
        if (s == AdditionScreen) additionRow = Preferred(party.Members[member]);
        if (s == ReplaceScreen) { replaceRow = 0; replacePick = -1; }
        if (s == SaveScreen) saveRow = 0;
    }
    int Preferred(string who) {
        int k; string[] adds = Battle.AdditionList(who);
        return party.Progress.TryGetValue(who + "#addition", out k) && k >= 0 && k < adds.Length ? k : 0;
    }

    void ItemKey(bool up, bool down, bool ok, bool back) {
        List<string> items = Consumables(); int n = party.Members.Count;
        if (itemTarget < 0) {
            if (items.Count == 0) { if (back || ok) screen = MainScreen; return; }
            itemRow = Math.Min(itemRow, items.Count - 1);
            if (up) itemRow = (itemRow + items.Count - 1) % items.Count;
            else if (down) itemRow = (itemRow + 1) % items.Count;
            else if (back) screen = MainScreen;
            else if (ok) {
                int pct; bool all, revive;
                if (!Usable(items[itemRow], out pct, out all, out revive)) Note("That can't be used here.");
                else itemTarget = 0;
            }
            if (itemRow < itemTop) itemTop = itemRow; if (itemRow >= itemTop + ListRows) itemTop = itemRow - ListRows + 1;
            return;
        }
        if (up) itemTarget = (itemTarget + n - 1) % n;
        else if (down) itemTarget = (itemTarget + 1) % n;
        else if (back) itemTarget = -1;
        else if (ok) {
            string item = items[itemRow]; int pct; bool all, revive; Usable(item, out pct, out all, out revive);
            bool used = false;
            for (int i = 0; i < n; i++) {
                if (!all && i != itemTarget) continue;
                Member m = View(party.Members[i]);
                if (revive ? m.Hp > 0 : m.Hp >= m.MaxHp) continue;
                int hp = Math.Min(m.MaxHp, m.Hp + Math.Max(1, m.MaxHp * pct / 100));
                if (hp >= m.MaxHp) party.Hp.Remove(m.Name); else party.Hp[m.Name] = hp;
                used = true;
            }
            if (used) { Take(item); Note(all ? "The party recovers." : party.Members[itemTarget] + " recovers."); }
            else Note(revive ? "No one needs reviving." : "It would have no effect.");
            if (Count(item) == 0) itemTarget = -1;
        }
    }

    void ArmedKey(bool up, bool down, bool left, bool right, bool ok, bool back) {
        int n = party.Members.Count; string who = party.Members[member];
        if (!armedList) {
            if (left || right) member = (member + (left ? n - 1 : 1)) % n;
            else if (up) armedSlot = (armedSlot + Gear.Slots - 1) % Gear.Slots;
            else if (down) armedSlot = (armedSlot + 1) % Gear.Slots;
            else if (back) screen = MainScreen;
            else if (ok) {
                if (Candidates(who, armedSlot).Count == 0) Note("Nothing else in the bag fits there.");
                else { armedList = true; armedRow = 0; armedTop = 0; }
            }
            return;
        }
        List<int> cand = Candidates(who, armedSlot);
        if (cand.Count == 0) { armedList = false; return; }
        armedRow = Math.Min(armedRow, cand.Count - 1);
        if (up) armedRow = (armedRow + cand.Count - 1) % cand.Count;
        else if (down) armedRow = (armedRow + 1) % cand.Count;
        else if (back) armedList = false;
        else if (ok) {
            int old = Gear.Equipped(party.Progress, who, armedSlot), now2 = cand[armedRow];
            Take(art.Names[now2]); if (old >= 0) Give(art.Names[old]);
            party.Progress[who + "#eq" + armedSlot] = now2;
            Note(who + " equips the " + art.Names[now2] + ".");
            armedList = false;
        }
        if (armedRow < armedTop) armedTop = armedRow; if (armedRow >= armedTop + ListRows) armedTop = armedRow - ListRows + 1;
    }

    // ---------------------------------------------------------------- drawing
    // Opening: the field fades to black, then the menu fades in; closing is the same backwards.
    internal void Draw() {
        double t = closingAt >= 0 ? FadeOut + FadeIn - (now - closingAt) : now - openedAt;
        if (t < FadeOut) { Shade(backdrop, Pixels, 1 - Ease(t / FadeOut)); return; }
        if (t >= FadeOut+FadeIn) { Compose(Pixels); return; }
        Compose(frame);
        Shade(frame, Pixels, Ease((t - FadeOut) / FadeIn));
    }
    static float Ease(double t) { t = Math.Max(0, Math.Min(1, t)); return (float)(t * t * (3 - 2 * t)); }
    static void Shade(int[] src, int[] dst, float k) {
        int a = (int)(k * 256);
        for (int i = 0; i < src.Length; i++) {
            int c = src[i];
            dst[i] = unchecked((int)0xff000000) | (((c >> 16) & 255) * a >> 8 << 16) | (((c >> 8) & 255) * a >> 8 << 8) | ((c & 255) * a >> 8);
        }
    }

    void Compose(int[] px) {
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xff000000);
        if (screen == ShopScreen) { DrawShop(px); return; }
        art.Draw(px, MenuArt.ParchmentLeft, 0, OY); art.Draw(px, MenuArt.ParchmentRight, 192, OY);
        switch (screen) {
            case MainScreen: DrawMain(px); break;
            case StatusScreen: DrawStatus(px, false); break;
            case ArmedScreen: DrawStatus(px, true); break;
            case ItemScreen: DrawItems(px); break;
            case AdditionScreen: DrawAdditions(px); break;
            case ReplaceScreen: DrawReplace(px); break;
            case ConfigScreen: controls.Draw(px, ui, now); break;
            case SaveScreen: DrawSave(px); break;
        }
    }

    void Text(int[] px, int x, int y, string s, int colour) {
        s = ui.Normalize(s);
        ui.Text(px, x + 1, y + 1, s, Shadow); ui.Text(px, x, y, s, colour);
    }
    void CentreText(int[] px, int cx, int y, string s, int colour) { s = ui.Normalize(s); Text(px, cx - ui.Width(s) / 2, y, s, colour); }
    // the note line under a screen (what just happened), for a few seconds
    void DrawNote(int[] px, int x, int y) { if (now - noteAt < 3.0 && note.Length > 0) Text(px, x, y, note, Ink); }

    // A member's panel: portrait, name, LV, D'LV, SP, HP, MP, EXP (the labels are printed on the panel).
    void MemberPanel(int[] px, int x, int y, Member m) {
        art.Draw(px, MenuArt.MemberPanel, x, y);
        int[] face;
        if (art.Faces.TryGetValue(m.Name, out face)) Face(px, face, x + 6, y + 8, m.Hp > 0);
        else hud.Portrait(px, x + 8, y + 8, m.Name, m.Hp > 0 ? 1f : 0.5f);   // an older Menu.bin: the battle face
        Text(px, x + 58, y + 3, m.Name, Ink);
        art.Digits(px, x + 168, y + 7, m.Level.ToString());
        art.Digits(px, x + 124, y + 18, m.Dlv.ToString()); art.Digits(px, x + 168, y + 18, m.Sp.ToString());
        art.Digits(px, x + 123, y + 29, m.Hp.ToString()); art.Digits(px, x + 168, y + 29, m.MaxHp.ToString());
        art.Digits(px, x + 123, y + 40, m.Mp.ToString()); art.Digits(px, x + 168, y + 40, m.MaxMp.ToString());
        art.Digits(px, x + 123, y + 51, m.Exp.ToString()); art.Digits(px, x + 168, y + 51, m.Next.ToString());
    }
    const int PanelX = 191, PanelTop = OY + 8, PanelPitch = 72;
    static void Face(int[] px, int[] face, int x0, int y0, bool awake) {   // KO'd members' faces are dimmed
        int n = MenuArt.FaceSize;
        for (int j = 0; j < n; j++) {
            int y = y0 + j; if (y < 0 || y >= H) continue;
            for (int i = 0; i < n; i++) {
                int x = x0 + i, c = face[j * n + i];
                if (c == 0 || x < 0 || x >= W) continue;
                px[y * W + x] = awake ? c : unchecked((int)0xff000000) | ((c >> 1) & 0x7f7f7f);
            }
        }
    }

    // ---- the main screen (as the game's: location; the menu; gold, time and spirits; the party)
    void DrawMain(int[] px) {
        art.Draw(px, MenuArt.LocationPanel, 8, OY + 11);
        Text(px, 30, OY + 16, "Dragon Campaign", Ink); Text(px, 44, OY + 30, party.Place, Ink);
        int mx = 10, my = OY + 53;
        art.Draw(px, MenuArt.MenuPanel, mx, my);
        for (int k = 0; k < MainWords.Length; k++) {
            int ty = my + 19 + 13 * k;
            if (k == mainChoice) art.Draw(px, MenuArt.Bar, mx + 12, ty - 3);
            CentreText(px, mx + 54, ty, MainWords[k], k == mainChoice ? Picked : Ink);
        }
        int gx = 10, gy = OY + 168, gold, secs;
        art.Draw(px, MenuArt.GoldPanel, gx, gy);
        party.Progress.TryGetValue("#gold", out gold); party.Progress.TryGetValue("#time", out secs);
        art.Digits(px, gx + 96, gy + 10, gold.ToString());
        art.Digits(px, gx + 166, gy + 10, SaveFiles.Clock(secs));
        // Dragoon spirits, each in its own place (Red-Eye, Jade, White-Silver, Darkness, Violet, Blue-Sea, Golden)
        foreach (string who in party.Members) {
            int spirit = who == "Zieg" ? 0 : who == "Shirley" ? 2 : who == "Rose" ? 3 : -1;
            if (spirit >= 0) art.Draw(px, MenuArt.FirstOrb + spirit, gx + 27 + 13 * spirit, gy + 27);
        }
        art.Digits(px, gx + 166, gy + 33, "0");   // Star Dust
        for (int i = 0; i < party.Members.Count && i < 3; i++) MemberPanel(px, PanelX, PanelTop + PanelPitch * i, View(party.Members[i]));
    }

    // ---- Status (and Armed): the member; equipment; the stats table; Additions (Status) or what can be equipped
    void DrawStatus(int[] px, bool armed) {
        string who = party.Members[member]; Member m = View(who);
        MemberPanel(px, 8, OY + 4, m);
        int ex = 196, ey = OY + 4;
        art.Draw(px, MenuArt.EquipPanel, ex, ey);
        for (int s = 0; s < Gear.Slots; s++) {
            bool sel = armed && s == armedSlot;
            if (sel) art.Draw(px, MenuArt.WideBar, ex + 24, ey + 2 + 17 * s);
            Text(px, ex + 30, ey + 4 + 17 * s, Gear.Name(Gear.Equipped(party.Progress, who, s)), sel ? Picked : Ink);
        }
        // stats: Body (level), Weapon (all equipment), Total, Dragoon (multipliers at this Dragoon level)
        List<int> cand = armed && armedList ? Candidates(who, armedSlot) : null;
        int preview = cand != null && cand.Count > 0 ? cand[Math.Min(armedRow, cand.Count - 1)] : -1;
        int[] gear = Gear.Total(party.Progress, who, preview >= 0 ? armedSlot : -1, preview);
        int[] was = Gear.Total(party.Progress, who, -1, -1);
        int[] body = { m.Body.At, m.Body.Df, m.Body.Mat, m.Body.Mdf, m.Body.Spd };
        int sx = 8, sy = OY + 98;
        art.Draw(px, MenuArt.StatsPanel, sx, sy);
        for (int r = 0; r < Gear.Stats; r++) {
            int y = sy + 23 + 12 * r; string pct = r >= Gear.AHit ? "%" : "";
            if (r < body.Length) art.Digits(px, sx + 70, y, body[r].ToString());
            art.Digits(px, sx + 102, y, gear[r] + pct);
            int total = (r < body.Length ? body[r] : 0) + gear[r];
            int left = art.Digits(px, sx + 134, y, total + pct);
            if (preview >= 0 && gear[r] != was[r]) Arrow(px, left - 6, y + 1, gear[r] > was[r]);
            if (m.Prog != null && r < 4) {
                int d = r == Gear.At ? m.Prog.DAt[m.Dlv] : r == Gear.Df ? m.Prog.DDf[m.Dlv] : r == Gear.Mat ? m.Prog.DMat[m.Dlv] : m.Prog.DMdf[m.Dlv];
                art.Digits(px, sx + 170, y, d + "%");
            }
        }
        int lx = 196, ly = OY + 98;
        art.Draw(px, MenuArt.ListPanel, lx, ly);
        if (!armed) {
            string[] adds = Battle.AdditionList(who); int pick = Preferred(who);
            for (int k = 0; k < adds.Length; k++) Text(px, lx + 26, ly + 17 + 14 * k, adds[k], k == pick ? Picked : Ink);
            if (adds.Length == 0) Text(px, lx + 26, ly + 17, "(her bow)", Faint);
            Text(px, 196, OY + 220, Bindings.Label(Bindings.Left) + " / " + Bindings.Label(Bindings.Right) + "  Change member", Faint);
            return;
        }
        if (!armedList) {
            List<int> fits = Candidates(who, armedSlot);
            for (int k = 0; k < fits.Count && k < ListRows; k++) {
                Text(px, lx + 26, ly + 17 + 14 * k, art.Names[fits[k]], Faint);
                art.Digits(px, lx + 162, ly + 18 + 14 * k, Count(art.Names[fits[k]]).ToString());
            }
            if (fits.Count == 0) Text(px, lx + 26, ly + 17, "Nothing else fits", Faint);
        } else {
            for (int k = armedTop; k < cand.Count && k < armedTop + ListRows; k++) {
                int y = ly + 17 + 14 * (k - armedTop); bool sel = k == armedRow;
                if (sel) art.Draw(px, MenuArt.WideBar, lx + 22, y - 3);
                Text(px, lx + 26, y, art.Names[cand[k]], sel ? Picked : Ink);
                art.Digits(px, lx + 162, y + 1, Count(art.Names[cand[k]]).ToString());
            }
            Scroll(px, lx + 150, ly + 4, armedTop > 0, armedTop + ListRows < cand.Count);
        }
        DrawNote(px, 196, OY + 220);
    }
    // a small up / down triangle beside a changed stat: up in green, down in red
    static void Arrow(int[] px, int x, int y, bool upwards) {
        int c = upwards ? unchecked((int)0xff1f7a26) : unchecked((int)0xffb01818);
        for (int j = 0; j < 5; j++) {
            int half = upwards ? j : 4 - j;
            for (int i = -half; i <= half; i++) {
                int xx = x + 2 + i, yy = y + j;
                if (xx >= 0 && xx < W && yy >= 0 && yy < H) px[yy * W + xx] = c;
            }
        }
    }
    void Scroll(int[] px, int x, int y, bool more_up, bool more_down) {
        if (more_up) art.Draw(px, MenuArt.ScrollUp, x, y);
        if (more_down) art.Draw(px, MenuArt.ScrollDown, x, y + 104);
    }

    // ---- Item: the bag's consumables with their counts and description; the party to use them on
    void DrawItems(int[] px) {
        List<string> items = Consumables();
        int lx = 8, ly = OY + 4;
        art.Draw(px, MenuArt.ListPanel, lx, ly);
        for (int k = itemTop; k < items.Count && k < itemTop + ListRows; k++) {
            int y = ly + 17 + 14 * (k - itemTop); bool sel = k == itemRow;
            if (sel) art.Draw(px, MenuArt.WideBar, lx + 22, y - 3);
            int pct; bool all, revive; bool usable = Usable(items[k], out pct, out all, out revive);
            Text(px, lx + 26, y, items[k], sel ? Picked : usable ? Ink : Faint);
            art.Digits(px, lx + 162, y + 1, Count(items[k]).ToString());
        }
        if (items.Count == 0) Text(px, lx + 26, ly + 17, "The bag is empty", Faint);
        Scroll(px, lx + 150, ly + 4, itemTop > 0, itemTop + ListRows < items.Count);
        int dx = 8, dy = OY + 124;
        art.Draw(px, MenuArt.NotePanel, dx, dy);
        if (items.Count > 0) {
            int id = art.ItemId(items[Math.Min(itemRow, items.Count - 1)]);
            string[] lines = id >= 0 ? art.Descriptions[id].Split('\n') : new string[0];
            for (int k = 0; k < lines.Length && k < 3; k++) Text(px, dx + 12, dy + 6 + 13 * k, lines[k], Ink);
        }
        for (int i = 0; i < party.Members.Count && i < 3; i++) MemberPanel(px, PanelX, PanelTop + PanelPitch * i, View(party.Members[i]));
        if (itemTarget >= 0 && items.Count > 0) {
            int pct; bool all, revive; Usable(items[itemRow], out pct, out all, out revive);
            for (int i = 0; i < party.Members.Count && i < 3; i++)
                if (all || i == itemTarget) art.Draw(px, MenuArt.Cursor, PanelX - 15, PanelTop + PanelPitch * i + 24);
            Text(px, 8, OY + 184, all ? "Use it on the whole party?" : "Use it on whom?", Ink);
        }
        DrawNote(px, 8, OY + 200);
    }

    // ---- Addition: the member; the chosen Addition; the list with the game's per-Addition numbers
    void DrawAdditions(int[] px) {
        string who = party.Members[member]; Member m = View(who);
        MemberPanel(px, 8, OY + 4, m);
        string[] adds = Battle.AdditionList(who); int pick = Preferred(who);
        art.Draw(px, MenuArt.NotePanel, 196, OY + 10);
        if (adds.Length == 0) { Text(px, 208, OY + 16, who + " fights with", Ink); Text(px, 208, OY + 30, "her bow: no Additions.", Ink); }
        else { Text(px, 208, OY + 16, "In battle: " + adds[pick], Ink); Text(px, 208, OY + 30, Bindings.Label(Bindings.Confirm) + "  Choose", Faint); }
        int lx = 8, ly = OY + 76;
        art.Draw(px, MenuArt.ListPanel, lx, ly); art.Draw(px, MenuArt.AdditionTable, lx + 176, ly);
        for (int k = 0; k < adds.Length && k < ListRows; k++) {
            int y = ly + 17 + 14 * k; bool sel = k == additionRow;
            if (sel) art.Draw(px, MenuArt.WideBar, lx + 22, y - 3);
            Text(px, lx + 26, y, adds[k], sel ? Picked : k == pick ? Ink : Faint);
            int dam = 0, sp = 0; int[][] hits;
            if (party.Data.Additions.TryGetValue(adds[k], out hits)) foreach (int[] h in hits) { dam += h[0]; sp += h[1]; }
            int tx = lx + 176, ty = y + 1;
            art.Digits(px, tx + 30, ty, "1");                 // the Addition's level: the game's starting level
            art.Digits(px, tx + 100, ty, sp.ToString());       // SP for completing it
            art.Digits(px, tx + 134, ty, dam.ToString());      // damage, all hits together
        }
        Text(px, 8, OY + 196, Bindings.Label(Bindings.Left) + " / " + Bindings.Label(Bindings.Right) + "  Change member", Faint);
        DrawNote(px, 8, OY + 212);
    }

    // ---- Replace: Rose leads ("Don't Select"); the others can change places
    void DrawReplace(int[] px) {
        for (int i = 0; i < party.Members.Count && i < 3; i++) {
            int y = PanelTop + PanelPitch * i;
            MemberPanel(px, 20, y, View(party.Members[i]));
            if (i == replaceRow) art.Draw(px, MenuArt.Cursor, 4, y + 24);
            else if (i == replacePick) art.Draw(px, MenuArt.PickedCursor, 4, y + 24);
        }
        if (now - dontSelectAt < 1.2) art.Draw(px, MenuArt.DontSelect, 50, PanelTop + 20);
        art.Draw(px, MenuArt.NotePanel, 200, OY + 20);
        Text(px, 212, OY + 26, "Rose leads the party.", Ink);
        Text(px, 212, OY + 40, replacePick < 0 ? "Pick two to swap." : "Swap with whom?", Ink);
        DrawNote(px, 200, OY + 84);
    }

    // ---- Save: three slots
    void DrawSave(int[] px) {
        art.Draw(px, MenuArt.LocationPanel, 8, OY + 6);
        Text(px, 30, OY + 12, "Save", Ink); Text(px, 30, OY + 26, "Choose a slot.", Ink);
        for (int k = 0; k < SaveFiles.Slots; k++) {
            int x = 104, y = OY + 60 + 60 * k;
            art.Draw(px, MenuArt.NotePanel, x, y);
            string[] sum = SaveFiles.Summary(k);
            if (sum == null) Text(px, x + 14, y + 6, "Slot " + (k + 1) + "   Empty", Faint);
            else { Text(px, x + 14, y + 6, "Slot " + (k + 1) + "   " + sum[0], Ink); Text(px, x + 14, y + 20, sum[1], Ink); }
            if (k == saveRow) art.Draw(px, MenuArt.Cursor, x - 16, y + 18);
        }
        DrawNote(px, 104, OY + 232);
    }
}
