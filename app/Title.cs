using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;

// The game's menu sounds (MenuSfx.bin, rendered from the menu sound bank DRGN0 5739 by
// tools/export_menu_sounds.py). The title overlay (TTLE) plays sound 1 when the cursor moves, 2 on confirm and 3 on
// back; the field menus add 40 when something can't be done. The retail title has no music, so neither does this
// one. Without MenuSfx.bin the menus are silent.
internal static class MenuSounds {
    internal const int Cursor = 1, Confirm = 2, Back = 3, Cant = 40;
    static readonly Dictionary<int, SoundPlayer> players = new Dictionary<int, SoundPlayer>();
    internal static void Load(string path) {
        if (!File.Exists(path)) { Runtime.Log("No MenuSfx.bin: the menus are silent."); return; }
        try {
            using (var r = new BinaryReader(File.OpenRead(path))) {
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODS") throw new Exception("not a sound file");
                r.ReadInt32();
                int n = r.ReadByte();
                for (int i = 0; i < n; i++) {
                    int id = r.ReadByte(); int len = r.ReadInt32();
                    var player = new SoundPlayer(new MemoryStream(r.ReadBytes(len)));
                    player.Load();
                    players[id] = player;
                }
            }
        } catch (Exception e) { Runtime.Log("Menu sounds unavailable: " + e.Message); Dispose(); }
    }
    // One sound at a time, as the system's sound player allows: a new one cuts off the last, which for these short
    // sounds is what a quick run of presses wants anyway.
    internal static void Play(int id) {
        SoundPlayer player;
        if (!players.TryGetValue(id, out player)) return;
        try { player.Play(); } catch (Exception e) { Runtime.Log("Menu sound " + id + " failed: " + e.Message); players.Remove(id); }
    }
    internal static void Dispose() {
        foreach (var p in players.Values) { try { p.Stop(); p.Dispose(); } catch (Exception) { } }
        players.Clear();
    }
}

// The title screen, built from the game's own title (DRGN0 5718 / 5719, the files the title overlay TTLE.OV_
// loads; see tools/export_title.py). The carved dragon rises behind the logo, the logo burns, and the menu has three
// items cut glyph by glyph from the game's menu lettering: "An Old Campaign" fades into the shack, "Settings" opens
// the controls (rebindable keys, see Bindings.cs) and "About" rolls the credits.
// Drawn at the PlayStation's 384x256 like the field. The fire's motion is an emulation: the flame mesh and its
// smoke textures are the game's; their grey palettes are cycled here, a stand-in for the overlay's own animation.
internal sealed class TitleScreen {
    internal const int W = 384, H = 256;
    internal readonly int[] Pixels = new int[W * H];
    internal bool Done;

    sealed class Img { public int W, H; public int[] P; }
    readonly Img backdrop, logo, tm, copy;
    readonly Img[] menus, glows;
    readonly UiArt ui;
    readonly int[] scratch = new int[W * H];
    readonly byte[][] smokeIdx; readonly int[][] smokePal;
    readonly float[] vx, vy;
    readonly int[] primN, primTex, primPal, primIdx, primRgb; readonly byte[] primU, primV;
    readonly int[][] firePal = new int[4][];

    const int LogoX = 16, LogoY = 34, MenuY = 140, MenuPitch = 18, CopyY = H - 36, TmDX = 337, TmDY = 40;
    const double PanTime = 30.0, PanRows = 168;          // the relief rises from its foot to the dragon's eye
    const double FadeIn = 1.5, LogoAt = 1.0, FireAt = 1.6, MenuAt = 3.0, Settled = 3.8;
    const double FadeOutAt = 0.45, FadeOutTime = 1.0;     // after confirming: the item blinks, then black

    double start = -1, now, confirmAt = -1;

    // Pages: the menu, Settings (a window over the dimmed title) and About (the credits roll over the relief).
    const int MenuPage = 0, SettingsPage = 1, AboutPage = 2, LoadPage = 3;
    // the menu's items, by what they do (Title.bin v2 with four words; older files have no Continue)
    int campaignItem = 0, continueItem = -1, settingsItem = 1, aboutItem = 2;
    internal int LoadSlot = -1;   // Continue: the save slot to load, when Done
    int loadRow; bool[] filled = new bool[SaveFiles.Slots]; string[][] summaries = new string[SaveFiles.Slots][];
    const double PageTime = 0.3;
    int choice, page = MenuPage, leaving = -1;            // leaving: the page fading out on the way back to the menu
    double pageAt = -10, movedAt = -10;
    readonly ControlsWindow controls = new ControlsWindow { Sound = MenuSounds.Play };   // Settings (Bindings.cs)

    internal TitleScreen(string path, UiArt ui) {
        this.ui = ui;
        using (var r = new BinaryReader(File.OpenRead(path))) {
            if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "LODT") throw new Exception(path + " is not a title file.");
            int version = r.ReadInt32();
            backdrop = ReadImg(r); logo = ReadImg(r); tm = ReadImg(r); copy = ReadImg(r);
            if (version >= 2) {
                int items = r.ReadByte(); menus = new Img[items]; glows = new Img[items];
                for (int i = 0; i < items; i++) { menus[i] = ReadImg(r); glows[i] = ReadImg(r); }
            } else { menus = new[] { ReadImg(r) }; glows = new[] { ReadImg(r) }; }
            if (menus.Length >= 4) { continueItem = 1; settingsItem = 2; aboutItem = 3; }
            int n = r.ReadByte(); smokeIdx = new byte[n][]; smokePal = new int[n][];
            for (int k = 0; k < n; k++) {
                smokeIdx[k] = r.ReadBytes(64 * 64); smokePal[k] = new int[16];
                for (int i = 0; i < 16; i++) smokePal[k][i] = r.ReadInt32();
            }
            int nv = r.ReadUInt16(); vx = new float[nv]; vy = new float[nv];
            for (int i = 0; i < nv; i++) { vx[i] = r.ReadSingle() + LogoX; vy[i] = r.ReadSingle() + LogoY; }
            int np = r.ReadUInt16();
            primN = new int[np]; primTex = new int[np]; primPal = new int[np]; primIdx = new int[np * 4]; primRgb = new int[np * 12];
            primU = new byte[np * 4]; primV = new byte[np * 4];
            for (int p = 0; p < np; p++) {
                primN[p] = r.ReadByte(); primTex[p] = r.ReadByte(); primPal[p] = r.ReadByte(); r.ReadByte();
                for (int k = 0; k < 4; k++) primIdx[p * 4 + k] = r.ReadUInt16();
                for (int k = 0; k < 4; k++) primU[p * 4 + k] = r.ReadByte();
                for (int k = 0; k < 4; k++) primV[p * 4 + k] = r.ReadByte();
                for (int k = 0; k < 12; k++) primRgb[p * 12 + k] = r.ReadByte();
            }
        }
        for (int k = 0; k < 4; k++) firePal[k] = new int[16];
    }
    static Img ReadImg(BinaryReader r) {
        var m = new Img(); m.W = r.ReadUInt16(); m.H = r.ReadUInt16(); m.P = new int[m.W * m.H];
        for (int i = 0; i < m.P.Length; i++) m.P[i] = r.ReadInt32();
        return m;
    }

    internal void Tick(double t) { now = t; if (start < 0) start = t; if (confirmAt >= 0 && now - confirmAt > FadeOutAt + FadeOutTime + 0.1) Done = true; }

    // Keys follow the bindings (Bindings.cs). On the menu the first press skips the fade-ins; then Up / Down choose
    // and Confirm picks. Settings: Up / Down pick an action, Left / Right its first or second key, Confirm waits for
    // the new key (Esc cancels). About: Confirm or Back returns to the menu.
    internal void Key(Keys k, bool repeat) {
        if (start < 0 || confirmAt >= 0) return;
        if (page == SettingsPage) { SettingsKey(k, repeat); return; }
        int act = Bindings.Action(k);
        if (page == LoadPage) { LoadKey(act, repeat); return; }
        if (page == AboutPage) { if (!repeat && (act == Bindings.Confirm || act == Bindings.Back)) { MenuSounds.Play(MenuSounds.Back); ShowPage(MenuPage); } return; }
        if (now - start < Settled) { if (!repeat && act >= 0) start = now - Settled; return; }
        if (now - pageAt < PageTime) return;
        int n = menus.Length;
        if (act == Bindings.Up || act == Bindings.Down) {
            int step = act == Bindings.Up ? n - 1 : 1;
            choice = (choice + step) % n;
            if (choice == continueItem && !SaveFiles.Any()) choice = (choice + step) % n;   // nothing to continue
            movedAt = now; MenuSounds.Play(MenuSounds.Cursor);
        }
        else if (act == Bindings.Confirm && !repeat) {
            MenuSounds.Play(MenuSounds.Confirm);
            if (choice == campaignItem) confirmAt = now;
            else if (choice == continueItem) { if (SaveFiles.Any()) ShowPage(LoadPage); }
            else ShowPage(choice == settingsItem ? SettingsPage : AboutPage);
        }
    }

    // Continue: the three save slots; Confirm on a saved one starts the game from it.
    void LoadKey(int act, bool repeat) {
        if (now - pageAt < PageTime) return;
        if (act == Bindings.Up) { loadRow = (loadRow + SaveFiles.Slots - 1) % SaveFiles.Slots; MenuSounds.Play(MenuSounds.Cursor); }
        else if (act == Bindings.Down) { loadRow = (loadRow + 1) % SaveFiles.Slots; MenuSounds.Play(MenuSounds.Cursor); }
        else if (act == Bindings.Back && !repeat) { MenuSounds.Play(MenuSounds.Back); ShowPage(MenuPage); }
        else if (act == Bindings.Confirm && !repeat && filled[loadRow]) { MenuSounds.Play(MenuSounds.Confirm); LoadSlot = loadRow; confirmAt = now; }
        else if (act == Bindings.Confirm && !repeat) MenuSounds.Play(MenuSounds.Cant);   // an empty slot
    }
    void DrawLoad(int[] px) {
        const int bx = 64, by = 52, bw = 256, bh = 156;
        ui.Box(px, bx, by, bw, bh);
        Centre(px, by + 8, "Continue", Gold);
        for (int i = 0; i < SaveFiles.Slots; i++) {
            int y = by + 30 + 38 * i; bool sel = i == loadRow;
            if (sel) ControlsWindow.Band(px, bx + 6, y - 3, bw - 12, 34);
            ui.Text(px, bx + 14, y, "Slot " + (i + 1), sel ? White : Grey);
            if (!filled[i]) { ui.Text(px, bx + 70, y, "Empty", Grey); continue; }
            ui.Text(px, bx + 70, y, ui.Normalize(summaries[i][0]), sel ? White : Grey);
            ui.Text(px, bx + 70, y + 13, ui.Normalize(summaries[i][1]), Grey);
        }
        Centre(px, by + bh - 20, Bindings.Label(Bindings.Confirm) + "  Load     " + Bindings.Label(Bindings.Back) + "  Back", Grey);
    }

    void ShowPage(int p) {
        if (p == MenuPage) leaving = page; else leaving = -1;
        if (p == SettingsPage) controls.Open(now);
        if (p == LoadPage) {
            loadRow = -1;
            for (int i = 0; i < SaveFiles.Slots; i++) {
                summaries[i] = SaveFiles.Summary(i); filled[i] = summaries[i] != null;
                if (filled[i] && loadRow < 0) loadRow = i;
            }
            if (loadRow < 0) loadRow = 0;
        }
        page = p; pageAt = now;
    }

    void SettingsKey(Keys k, bool repeat) {
        if (now - pageAt < PageTime) return;
        if (controls.Key(k, repeat, now)) ShowPage(MenuPage);
    }

    static double Smooth(double a, double b, double t) { double x = Math.Max(0, Math.Min(1, (t - a) / (b - a))); return x * x * (3 - 2 * x); }

    internal void Draw() {
        double t = start < 0 ? 0 : now - start;
        // the relief, fading up from black while it slowly rises
        double fade = Smooth(0, FadeIn, t);
        // Sub-pixel scroll: the relief moves about 6 rows a second, so whole-row steps showed as a judder. Each screen
        // row blends the two relief rows it falls between.
        double pos = PanRows * (1 - Smooth(0, PanTime, t));
        int oy = Math.Min(backdrop.H - H - 1, (int)Math.Floor(pos)), wb = (int)((pos - oy) * 256), wa = 256 - wb;
        // pages: k is how far the open page has faded in (or, going back to the menu, how much is left of it)
        double pk = Smooth(pageAt, pageAt + PageTime, now);
        int shown = page != MenuPage ? page : leaving;
        float pageK = shown < 0 ? 0f : (float)(page != MenuPage ? pk : 1 - pk);
        if (page == MenuPage && pk >= 1) leaving = -1;
        float hideMenu = shown >= 0 ? pageK : 0f, hideLogo = hideMenu;   // both pages clear the logo away
        float dim = shown == AboutPage ? 0.6f * pageK : shown >= 0 ? 0.5f * pageK : 0f;
        int f = (int)(fade * (1 - dim) * 256);
        for (int y = 0; y < H; y++) {
            int src = (y + oy) * backdrop.W, dst = y * W;
            for (int x = 0; x < W; x++) {
                int c0 = backdrop.P[src + x], c1 = backdrop.P[src + backdrop.W + x];
                int r = (((c0 >> 16) & 255) * wa + ((c1 >> 16) & 255) * wb) >> 8;
                int g = (((c0 >> 8) & 255) * wa + ((c1 >> 8) & 255) * wb) >> 8;
                int b = ((c0 & 255) * wa + (c1 & 255) * wb) >> 8;
                if (f < 256) { r = r * f >> 8; g = g * f >> 8; b = b * f >> 8; }
                Pixels[dst + x] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
        // the logo: its palette is all semi-transparent, drawn additively (over the dark relief it reads as solid gold)
        float la = (float)Smooth(LogoAt, LogoAt + 1.5, t) * (1 - hideLogo);
        if (la > 0) Blit(logo, LogoX, LogoY, la, true);
        float fa = (float)Smooth(FireAt, FireAt + 2.0, t) * (1 - hideLogo);
        if (fa > 0) DrawFlames(t, fa);
        if (la > 0) Blend(tm, LogoX + TmDX, LogoY + TmDY, la, false);
        // the menu: the orange glow breathes behind the chosen word (it fades across when the choice moves);
        // the others are a little dimmer; confirming makes the chosen one blink
        float m = (float)Smooth(MenuAt, MenuAt + 0.8, t) * (1 - hideMenu);
        if (m > 0) {
            float pulse = confirmAt >= 0 ? ((int)((now - confirmAt) * 12) % 2 == 0 ? 1f : 0.25f) : (float)(0.75 + 0.25 * Math.Sin(t * 2.4));
            float moved = (float)Smooth(movedAt, movedAt + 0.18, now);
            for (int i = 0; i < menus.Length; i++) {
                int mx = (W - menus[i].W) / 2, my = MenuY + i * MenuPitch;
                float lit = i == choice ? moved : 0f;
                if (lit > 0) Blit(glows[i], mx - 3, my - 4, m * pulse * lit, true);
                float off = i == continueItem && !SaveFiles.Any() ? 0.35f : 1f;
                Blend(menus[i], mx, my, m * (0.7f + 0.3f * lit) * off, true);
            }
        }
        float ca = (float)Smooth(MenuAt, MenuAt + 0.8, t) * (1 - hideLogo);
        if (ca > 0) Blit(copy, (W - copy.W) / 2, CopyY, ca * 0.8f, true);
        if (shown == SettingsPage && pageK > 0) Overlay(pageK, DrawSettings);
        if (shown == AboutPage && pageK > 0) Overlay(pageK, DrawCredits);
        if (shown == LoadPage && pageK > 0) Overlay(pageK, DrawLoad);
        if (confirmAt >= 0) {
            double k = 1 - Smooth(confirmAt + FadeOutAt, confirmAt + FadeOutAt + FadeOutTime, now);
            int s = (int)(k * 256);
            for (int i = 0; i < Pixels.Length; i++) {
                int c = Pixels[i];
                Pixels[i] = unchecked((int)0xff000000) | ((((c >> 16) & 255) * s >> 8) << 16) | ((((c >> 8) & 255) * s >> 8) << 8) | ((c & 255) * s >> 8);
            }
        }
    }

    // A page is drawn onto a copy of the frame, then mixed in by k, so windows and text fade like everything else.
    void Overlay(float k, Action<int[]> draw) {
        Array.Copy(Pixels, scratch, Pixels.Length);
        draw(scratch);
        if (k >= 1) { Array.Copy(scratch, Pixels, Pixels.Length); return; }
        int a = (int)(k * 256), b = 256 - a;
        for (int i = 0; i < Pixels.Length; i++) {
            int d = Pixels[i], c = scratch[i]; if (d == c) continue;
            int r = (((d >> 16) & 255) * b + ((c >> 16) & 255) * a) >> 8, g = (((d >> 8) & 255) * b + ((c >> 8) & 255) * a) >> 8, bl = ((d & 255) * b + (c & 255) * a) >> 8;
            Pixels[i] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | bl;
        }
    }

    const int White = unchecked((int)0xfff8f8f8), Grey = unchecked((int)0xff9098a8), Gold = unchecked((int)0xffe8c068);

    void DrawSettings(int[] px) { controls.Draw(px, ui, now); }
    void Centre(int[] px, int y, string text, int colour) {
        string s2 = ui.Normalize(text);
        ui.Text(px, (W - ui.Width(s2)) / 2, y, s2, colour);
    }

    // ---- About: end credits. Each entry: 0 body, 1 heading, 2 a gap, 3 the game's logo ----
    static readonly object[] Credits = {
        3, "",
        0, "Dragon Campaign: Old Guard",
        2, "",
        1, "A test project",
        0, "A proof of concept, made for fun",
        0, "by a fan, from their own discs.",
        0, "Not a finished game, not for sale,",
        0, "and not affiliated with Sony.",
        2, "",
        1, "Starring",
        0, "Rose",
        0, "Zieg  -  in Dart's armour, recoloured",
        0, "Shirley  -  in Miranda's armour, with Shana's skills",
        2, "",
        1, "The villagers",
        0, "spoken live by Gemma,",
        0, "running locally on your own computer",
        2, "",
        1, "From the original game",
        0, "The Legend of Dragoon",
        0, "(c) 2000 Sony Computer Entertainment Inc.",
        0, "Its maps, models, art and movie are read",
        0, "straight from the player's own discs.",
        2, "",
        1, "Built with",
        0, "Claude, by Anthropic",
        0, "jPSXdec's notes on PlayStation video",
        0, ".NET Framework and a great many hex dumps",
        2, "",
        1, "Direction and playtesting",
        0, "You",
        2, "", 2, "",
        0, "Thank you for playing.",
    };
    const double CreditSpeed = 18;   // pixels a second
    const int LineH = 14, GapH = 12;

    void DrawCredits(int[] px) {
        double t = now - pageAt;
        int total = 0; for (int i = 0; i < Credits.Length; i += 2) total += EntryHeight((int)Credits[i]);
        // the roll starts below the screen and stops with the last line on the centre
        double scroll = Math.Min(t * CreditSpeed, H + total - LineH - H / 2);
        int y = (int)Math.Round(H - scroll);
        for (int i = 0; i < Credits.Length; i += 2) {
            int kind = (int)Credits[i], h = EntryHeight(kind);
            if (y + h > 0 && y < H) {
                if (kind == 3) BlitTo(px, logo, LogoX, y, EdgeFade(y + h / 2));
                else if (kind != 2) Centre(px, y, (string)Credits[i + 1], Scale(kind == 1 ? Gold : White, EdgeFade(y + 6)));
            }
            y += h;
        }
        if (scroll >= H + total - LineH - H / 2) {
            float a = (float)Smooth(0, 1, (t - (H + total - LineH - H / 2) / CreditSpeed) - 1.0);
            if (a > 0) Centre(px, H - 18, Bindings.Label(Bindings.Confirm) + "  Back", Scale(Grey, a));
        }
    }
    static int EntryHeight(int kind) { return kind == 3 ? 100 : kind == 2 ? GapH : LineH; }
    static float EdgeFade(int y) { return (float)Math.Min(1, Math.Min(Math.Max(0, y - 8) / 36.0, Math.Max(0, H - 8 - y) / 36.0)); }
    static int Scale(int c, float a) {
        int r = (int)(((c >> 16) & 255) * a), g = (int)(((c >> 8) & 255) * a), b = (int)((c & 255) * a);
        return unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    }
    // the logo onto a page buffer, additive like on the title
    static void BlitTo(int[] px, Img im, int x0, int y0, float a) {
        if (a <= 0) return;
        int s = (int)(a * 256);
        for (int y = 0; y < im.H; y++) {
            int sy = y0 + y; if (sy < 0 || sy >= H) continue;
            for (int x = 0; x < im.W; x++) {
                int sx = x0 + x; if (sx < 0 || sx >= W) continue;
                int c = im.P[y * im.W + x]; if (((c >> 24) & 255) == 0) continue;
                int i = sy * W + sx, d = px[i];
                int r = Math.Min(255, ((d >> 16) & 255) + (((c >> 16) & 255) * s >> 8));
                int g = Math.Min(255, ((d >> 8) & 255) + (((c >> 8) & 255) * s >> 8));
                int b = Math.Min(255, (d & 255) + ((c & 255) * s >> 8));
                px[i] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
    }

    // additive: where the image isn't clear, add its colour times a
    void Blit(Img im, int x0, int y0, float a, bool additive) {
        int s = (int)(a * 256);
        for (int y = 0; y < im.H; y++) {
            int sy = y0 + y; if (sy < 0 || sy >= H) continue;
            for (int x = 0; x < im.W; x++) {
                int sx = x0 + x; if (sx < 0 || sx >= W) continue;
                int c = im.P[y * im.W + x]; if (((c >> 24) & 255) == 0) continue;
                Add(sy * W + sx, ((c >> 16) & 255) * s >> 8, ((c >> 8) & 255) * s >> 8, (c & 255) * s >> 8);
            }
        }
    }
    // blended: mix towards the image's colour by its alpha (byAlpha) or fully where it isn't clear, times a
    void Blend(Img im, int x0, int y0, float a, bool byAlpha) {
        for (int y = 0; y < im.H; y++) {
            int sy = y0 + y; if (sy < 0 || sy >= H) continue;
            for (int x = 0; x < im.W; x++) {
                int sx = x0 + x; if (sx < 0 || sx >= W) continue;
                int c = im.P[y * im.W + x], ca = (c >> 24) & 255; if (ca == 0) continue;
                float k = a * (byAlpha ? ca / 255f : 1f);
                int i = sy * W + sx, d = Pixels[i];
                int r = (int)(((d >> 16) & 255) * (1 - k) + ((c >> 16) & 255) * k), g = (int)(((d >> 8) & 255) * (1 - k) + ((c >> 8) & 255) * k), b = (int)((d & 255) * (1 - k) + (c & 255) * k);
                Pixels[i] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
        }
    }
    void Add(int i, int r, int g, int b) {
        int d = Pixels[i];
        r = Math.Min(255, ((d >> 16) & 255) + r); g = Math.Min(255, ((d >> 8) & 255) + g); b = Math.Min(255, (d & 255) + b);
        Pixels[i] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
    }

    // Fire: each smoke palette's grey levels (1..14; 0 is white, 15 clear) brighten and dim in a wave that runs
    // through the levels, so the noise's contours crawl like flame. Texels are tinted by the mesh's vertex colours
    // (black at the edges to orange, 128 = full) and added to the screen.
    void DrawFlames(double t, float fa) {
        for (int k = 0; k < smokePal.Length && k < 4; k++) {
            for (int i = 0; i < 16; i++) {
                int c = smokePal[k][i];
                if (((c >> 24) & 255) == 0) { firePal[k][i] = 0; continue; }
                int level = i == 0 ? 14 : i; int b = smokePal[k][level];
                double ph = level / 14.0 - t * 0.9 + k * 0.25;
                double w = (0.25 + 0.75 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * ph))) * fa;
                firePal[k][i] = unchecked((int)0xff000000) | ((int)(((b >> 16) & 255) * w) << 16) | ((int)(((b >> 8) & 255) * w) << 8) | (int)((b & 255) * w);
            }
        }
        for (int p = 0; p < primN.Length; p++) {
            Tri(p, 0, 1, 2);
            if (primN[p] == 4) Tri(p, 1, 3, 2);
        }
    }
    void Tri(int p, int a, int b, int c) {
        int ia = primIdx[p * 4 + a], ib = primIdx[p * 4 + b], ic = primIdx[p * 4 + c];
        float ax = vx[ia], ay = vy[ia], bx = vx[ib], by = vy[ib], cx = vx[ic], cy = vy[ic];
        float d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
        if (Math.Abs(d) < 1e-6f) return;
        int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), x1 = Math.Min(W - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        int y0 = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)))), y1 = Math.Min(H - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
        byte[] tex = smokeIdx[primTex[p]]; int[] pal = firePal[primPal[p] & 3];
        float ua = primU[p * 4 + a], ub = primU[p * 4 + b], uc = primU[p * 4 + c], va = primV[p * 4 + a], vb = primV[p * 4 + b], vc = primV[p * 4 + c];
        int ra = p * 12 + a * 3, rb = p * 12 + b * 3, rc = p * 12 + c * 3;
        for (int y = y0; y <= y1; y++) {
            float py = y + 0.5f;
            for (int x = x0; x <= x1; x++) {
                float px = x + 0.5f;
                float w0 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d;
                float w1 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d;
                float w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                int u = (int)(w0 * ua + w1 * ub + w2 * uc) & 63, v = (int)(w0 * va + w1 * vb + w2 * vc) & 63;
                int tc = pal[tex[v * 64 + u]]; if (tc == 0) continue;
                float cr = w0 * primRgb[ra] + w1 * primRgb[rb] + w2 * primRgb[rc];
                float cg = w0 * primRgb[ra + 1] + w1 * primRgb[rb + 1] + w2 * primRgb[rc + 1];
                float cb = w0 * primRgb[ra + 2] + w1 * primRgb[rb + 2] + w2 * primRgb[rc + 2];
                Add(y * W + x, (int)(((tc >> 16) & 255) * cr / 128f), (int)(((tc >> 8) & 255) * cg / 128f), (int)((tc & 255) * cb / 128f));
            }
        }
    }
}
