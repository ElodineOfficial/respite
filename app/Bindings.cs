using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

// The controls, rebindable from the title's Settings. Each action has two keys. Binding a key that another action
// already uses swaps the two, so no key ever does two things. Kept in Controls.txt beside the app.
// Function keys stay fixed: F2 reset, F3 report, F4 encounters. Typing to the AI uses the text box's own keys
// (Enter sends, Esc closes) whatever the bindings are.
internal static class Bindings {
    internal const int Up = 0, Down = 1, Left = 2, Right = 3, Confirm = 4, Back = 5, Chat = 6, Count = 7;
    internal static readonly string[] Names = { "Move up", "Move down", "Move left", "Move right", "Confirm / Addition", "Back / Cancel", "AI chat" };
    static readonly string[] Ids = { "Up", "Down", "Left", "Right", "Confirm", "Back", "Chat" };
    static readonly Keys[,] Defaults = {
        { Keys.W, Keys.Up }, { Keys.S, Keys.Down }, { Keys.A, Keys.Left }, { Keys.D, Keys.Right },
        { Keys.X, Keys.Enter }, { Keys.Escape, Keys.Q }, { Keys.E, Keys.None } };
    // When a key isn't bound to anything, these still work as they always have, so menus can't be locked out.
    static readonly Keys[] Fallback = { Keys.Up, Keys.Down, Keys.Left, Keys.Right, Keys.Enter, Keys.Escape, Keys.None };
    static readonly Keys[,] bind = new Keys[Count, 2];
    // Settings that aren't keys, kept in the same file. ShowParty: party members walk behind Rose on the field
    // (off by default: the party collapses into Rose, as in the original game).
    internal static bool ShowParty;

    static string SettingsPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Controls.txt"); } }

    static Bindings() { Reset(); }

    internal static void Reset() { for (int a = 0; a < Count; a++) for (int s = 0; s < 2; s++) bind[a, s] = Defaults[a, s]; }

    internal static Keys Get(int action, int slot) { return bind[action, slot]; }

    // The action a key press means: its binding, or its old meaning if nothing is bound to it; -1 for none.
    internal static int Action(Keys k) {
        k &= Keys.KeyCode;
        if (k == Keys.None) return -1;
        for (int a = 0; a < Count; a++) if (bind[a, 0] == k || bind[a, 1] == k) return a;
        for (int a = 0; a < Count; a++) if (Fallback[a] == k) return a;
        return -1;
    }
    internal static bool Is(int action, Keys k) { return Action(k) == action; }

    // For held keys (walking): either bound key, or the fallback key if it's free.
    internal static bool Held(int action, Func<Keys, bool> down) {
        if (bind[action, 0] != Keys.None && down(bind[action, 0])) return true;
        if (bind[action, 1] != Keys.None && down(bind[action, 1])) return true;
        Keys f = Fallback[action];
        return f != Keys.None && Bound(f) < 0 && down(f);
    }
    static int Bound(Keys k) {
        for (int a = 0; a < Count; a++) if (bind[a, 0] == k || bind[a, 1] == k) return a;
        return -1;
    }

    // Keys that can't be bound: modifiers, function keys (the app's own), Windows keys.
    internal static bool Bindable(Keys k) {
        k &= Keys.KeyCode;
        if (k == Keys.None || (k >= Keys.F1 && k <= Keys.F24)) return false;
        switch (k) {
            case Keys.ShiftKey: case Keys.ControlKey: case Keys.Menu: case Keys.LShiftKey: case Keys.RShiftKey:
            case Keys.LControlKey: case Keys.RControlKey: case Keys.LMenu: case Keys.RMenu: case Keys.LWin: case Keys.RWin:
            case Keys.Apps: case Keys.CapsLock: case Keys.NumLock: case Keys.Scroll: case Keys.PrintScreen: return false;
        }
        return true;
    }

    // Bind k to action's slot; whatever slot held k before takes this slot's old key (a swap).
    internal static void Assign(int action, int slot, Keys k) {
        k &= Keys.KeyCode;
        Keys old = bind[action, slot];
        for (int a = 0; a < Count; a++)
            for (int s = 0; s < 2; s++)
                if (bind[a, s] == k && !(a == action && s == slot)) bind[a, s] = old;
        bind[action, slot] = k;
    }

    internal static string KeyName(Keys k) {
        k &= Keys.KeyCode;
        switch (k) {
            case Keys.None: return "-";
            case Keys.Enter: return "Enter";
            case Keys.Escape: return "Esc";
            case Keys.Space: return "Space";
            case Keys.Back: return "Backspace";
            case Keys.Tab: return "Tab";
            case Keys.Up: return "Up";
            case Keys.Down: return "Down";
            case Keys.Left: return "Left";
            case Keys.Right: return "Right";
            case Keys.PageUp: return "Page Up";
            case Keys.PageDown: return "Page Down";
            case Keys.Oemcomma: return ",";
            case Keys.OemPeriod: return ".";
            case Keys.OemMinus: return "-";
            case Keys.OemQuestion: return "/";
            case Keys.OemQuotes: return "'";
            case Keys.OemSemicolon: return "Semicolon";
            case Keys.OemOpenBrackets: return "[";
            case Keys.OemCloseBrackets: return "]";
        }
        if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
        if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num " + (char)('0' + (k - Keys.NumPad0));
        return k.ToString();
    }
    // What to print in a hint for an action: its first key, or its second if the first is unset.
    internal static string Label(int action) {
        Keys k = bind[action, 0] != Keys.None ? bind[action, 0] : bind[action, 1];
        if (k == Keys.None) k = Fallback[action];
        return KeyName(k);
    }

    internal static void Load() {
        string path = SettingsPath;
        if (!File.Exists(path)) return;
        try {
            foreach (string raw in File.ReadAllLines(path)) {
                string line = raw.Trim(); int eq = line.IndexOf('=');
                if (line.Length == 0 || line[0] == '#' || eq < 0) continue;
                if (line.Substring(0, eq).Trim() == "ShowParty") { ShowParty = line.Substring(eq + 1).Trim() == "1"; continue; }
                int a = Array.IndexOf(Ids, line.Substring(0, eq).Trim()); if (a < 0) continue;
                string[] keys = line.Substring(eq + 1).Split(',');
                for (int s = 0; s < 2 && s < keys.Length; s++) {
                    Keys k;
                    if (Enum.TryParse(keys[s].Trim(), out k) && (k == Keys.None || Bindable(k))) bind[a, s] = k;
                }
            }
            // a hand-edited file could bind one key twice: keep the first
            for (int a = 0; a < Count; a++)
                for (int s = 0; s < 2; s++) {
                    if (bind[a, s] == Keys.None) continue;
                    for (int b = 0; b < Count; b++)
                        for (int t = 0; t < 2; t++)
                            if ((b > a || (b == a && t > s)) && bind[b, t] == bind[a, s]) bind[b, t] = Keys.None;
                }
        } catch (Exception e) { Runtime.Log("Controls.txt unreadable, using the defaults: " + e.Message); Reset(); }
    }
    internal static void Save() {
        try {
            var sb = new StringBuilder("# The Shack controls (set from the title's Settings). Two keys per action.\r\n");
            for (int a = 0; a < Count; a++) sb.Append(Ids[a] + "=" + bind[a, 0] + "," + bind[a, 1] + "\r\n");
            sb.Append("ShowParty=" + (ShowParty ? "1" : "0") + "\r\n");
            File.WriteAllText(SettingsPath, sb.ToString());
        } catch (Exception e) { Runtime.Log("Couldn't save Controls.txt: " + e.Message); }
    }
}

// The controls window: the title's Settings and the field menu's Config. Up / Down pick an action, Left / Right its
// first or second key, Confirm waits for the new key (Esc cancels). Binding a key in use swaps the two.
internal sealed class ControlsWindow {
    const int W = Field.W, H = Field.H;
    const int Rows = Bindings.Count + 3, PartyRow = Bindings.Count, ResetRow = Bindings.Count + 1;
    const int White = unchecked((int)0xfff8f8f8), Grey = unchecked((int)0xff9098a8), Gold = unchecked((int)0xffe8c068), Lit = unchecked((int)0xffffe080);
    const int BoxX = 44, BoxY = 30, BoxW = 296, BoxH = 196, KeyX1 = 188, KeyX2 = 256;
    int row, slot; bool capturing; double openedAt, noticeAt = -10; string notice = "";

    internal void Open(double now) { row = 0; slot = 0; capturing = false; openedAt = now; noticeAt = -10; }
    // The title's Settings plays the game's menu sounds through this (MenuSounds in Title.cs); unset, it's silent.
    internal Action<int> Sound;
    void Play(int id) { if (Sound != null) Sound(id); }

    // True when the player leaves the window (Back, or Done).
    internal bool Key(Keys k, bool repeat, double now) {
        Keys code = k & Keys.KeyCode;
        if (capturing) {
            if (repeat) return false;
            if (code == Keys.Escape) { capturing = false; Play(MenuSounds.Back); return false; }
            if (!Bindings.Bindable(code)) { notice = Bindings.KeyName(code) + " can't be bound"; noticeAt = now; Play(MenuSounds.Cant); return false; }
            int before = Bindings.Action(code);
            Bindings.Assign(row, slot, code); Bindings.Save(); capturing = false; Play(MenuSounds.Confirm);
            if (before >= 0 && before != row) { notice = "Swapped with " + Bindings.Names[before]; noticeAt = now; }
            return false;
        }
        int act = Bindings.Action(k);
        if (act == Bindings.Up) { row = (row + Rows - 1) % Rows; Play(MenuSounds.Cursor); }
        else if (act == Bindings.Down) { row = (row + 1) % Rows; Play(MenuSounds.Cursor); }
        else if ((act == Bindings.Left || act == Bindings.Right) && row < Bindings.Count) { slot = 1 - slot; Play(MenuSounds.Cursor); }
        else if ((act == Bindings.Left || act == Bindings.Right || (act == Bindings.Confirm && !repeat)) && row == PartyRow) {
            Bindings.ShowParty = !Bindings.ShowParty; Bindings.Save(); Play(MenuSounds.Cursor);   // the game's option toggles use sound 1
        }
        else if (act == Bindings.Back && !repeat) { Play(MenuSounds.Back); return true; }
        else if (act == Bindings.Confirm && !repeat) {
            Play(MenuSounds.Confirm);
            if (row < Bindings.Count) { capturing = true; openedAt = now; }
            else if (row == ResetRow) { Bindings.Reset(); Bindings.Save(); notice = "Controls restored"; noticeAt = now; }
            else return true;
        }
        return false;
    }

    internal void Draw(int[] px, UiArt ui, double now) {
        ui.Box(px, BoxX, BoxY, BoxW, BoxH);
        Centre(px, ui, BoxY + 8, "Settings", Gold);
        ui.Text(px, KeyX1 + 2, BoxY + 24, "Key 1", Grey);
        ui.Text(px, KeyX2 + 2, BoxY + 24, "Key 2", Grey);
        int y0 = BoxY + 40, pitch = 13;
        for (int i = 0; i < Rows; i++) {
            int y = y0 + i * pitch + (i >= Bindings.Count ? 6 : 0);
            bool sel = i == row;
            if (sel) Band(px, BoxX + 6, y - 2, BoxW - 12, pitch);
            if (i < Bindings.Count) {
                ui.Text(px, BoxX + 12, y, Bindings.Names[i], sel ? White : Grey);
                for (int s2 = 0; s2 < 2; s2++) {
                    int x = s2 == 0 ? KeyX1 : KeyX2;
                    bool here = sel && s2 == slot;
                    string label = here && capturing ? ((int)((now - openedAt) * 3) % 2 == 0 ? "Press a key" : "") : Bindings.KeyName(Bindings.Get(i, s2));
                    if (here) Pointer(px, x - 6, y + 2);
                    ui.Text(px, x + 2, y, ui.Normalize(label), here ? Lit : sel ? White : Grey);
                }
            } else if (i == PartyRow) {
                ui.Text(px, BoxX + 12, y, "Party on the field", sel ? White : Grey);
                if (sel) Pointer(px, KeyX1 - 6, y + 2);
                ui.Text(px, KeyX1 + 2, y, Bindings.ShowParty ? "Shown" : "Hidden", sel ? Lit : Grey);
            } else {
                string label = i == ResetRow ? "Restore defaults" : "Done";
                ui.Text(px, BoxX + 12, y, label, sel ? Lit : Grey);
            }
        }
        string foot = capturing ? "Press a key for " + Bindings.Names[row] + "     Esc  Cancel"
            : row == PartyRow && now - noticeAt >= 2.0 ? "Hidden: the party walks as one, as in the game"
            : now - noticeAt < 2.0 ? notice
            : Bindings.Label(Bindings.Confirm) + "  Change     " + Bindings.Label(Bindings.Back) + "  Back";
        Centre(px, ui, BoxY + BoxH - 20, foot, Grey);
    }
    static void Pointer(int[] px, int x0, int y0) {   // a small right-pointing triangle beside the chosen key
        for (int j = 0; j < 7; j++) {
            int w = 4 - Math.Abs(j - 3);
            for (int i = 0; i < w; i++) { int x = x0 + i, y = y0 + j; if (x >= 0 && x < W && y >= 0 && y < H) px[y * W + x] = Lit; }
        }
    }
    static void Centre(int[] px, UiArt ui, int y, string text, int colour) {
        string s2 = ui.Normalize(text);
        ui.Text(px, (W - ui.Width(s2)) / 2, y, s2, colour);
    }
    internal static void Band(int[] px, int x0, int y0, int w, int h) {   // the chosen row: a lighter blue band
        for (int y = y0; y < y0 + h && y < H; y++)
            for (int x = x0; x < x0 + w && x < W; x++) {
                int i = y * W + x, d = px[i];
                int r = (((d >> 16) & 255) * 3 + 70) >> 2, g = (((d >> 8) & 255) * 3 + 90) >> 2, b = ((d & 255) * 3 + 160) >> 2;
                px[i] = unchecked((int)0xff000000) | (r << 16) | (g << 8) | b;
            }
    }
}
