using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Scales the 384x256 field like the console does: hard pixels, no smoothing.
internal sealed class PixelBox : PictureBox {
    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
        base.OnPaint(e);
    }
}

internal sealed class Shack : Form {
    // ---- maps (disc 1 field maps, rebuilt into Maps.bin) ----
    const int Prairie = 40, Yard = 41, Hut = 42, Ravine = 43;
    static string MapName(int id) {
        switch (id) { case Prairie: return "The prairie"; case Yard: return "The path outside"; case Hut: return "The shack"; default: return "The ravine"; }
    }
    static float WalkSpeed(int id) {   // world units per second; the cameras differ, so this keeps on-screen speed similar
        switch (id) { case Hut: return 77f; case Ravine: return 110f; case Prairie: return 130f; default: return 150f; }
    }

    // A way between maps. Polys != null: walk onto those floor polygons (they run off the screen edge).
    // Polys == null: a door at (X, Z), used with X.
    sealed class Exit {
        public int From, To; public int[] Polys; public float X, Z, Radius;
        public float ToX, ToZ, ToYaw; public string Label;
        public PointF Marker;   // screen position of the spinning arrow
    }
    readonly List<Exit> exits = new List<Exit>();

    sealed class Resident {
        public readonly string Name, Model, Role, Greeting;
        public int Map; public float X, Z, Yaw;
        public readonly int StartMap; public readonly float StartX, StartZ, StartYaw;
        public bool InParty, Moving; public double WalkTime;
        public readonly List<Runtime.Message> Journal = new List<Runtime.Message>();
        public Resident(string name, string model, int map, float x, float z, float yaw, string role, string greeting) {
            Name = name; Model = model; StartMap = Map = map; StartX = X = x; StartZ = Z = z; StartYaw = Yaw = yaw; Role = role; Greeting = greeting;
        }
        public void Reset() { Map = StartMap; X = StartX; Z = StartZ; Yaw = StartYaw; InParty = false; Moving = false; WalkTime = 0; Journal.Clear(); }
    }
    readonly Resident[] cast = {
        new Resident("Zieg", "Zieg", Hut, 60, 77, .7f,
            "You are Zieg Feld, the Red-Eye Dragoon, a commander of the human army in the Dragon Campaign. You love Rose and trust her completely. You are warm and quietly protective with her, though the war weighs on you.",
            "Sit a moment. You look like you haven't rested since the last march."),
        new Resident("the lookout", "Lookout", Yard, 135, -240, .8f,
            "You are a lookout in the human army of the Dragon Campaign. Before the rebellion you were a slave of the Winglies. You keep watch from the edge of the trees beside the shack. You respect Rose, the Dark Dragoon, and are a little in awe of her.",
            "Nothing on the ridge yet. Quiet nights make me more nervous than loud ones."),
        // Shirley: Miranda's disc 4 field model, recoloured (red hair, light-blue armour) in Cast.bin.
        // Her post is just outside the shack, in the open (4.2.3; she swapped places with the lookout).
        new Resident("Shirley", "Shirley", Yard, 40, -123, .67f,
            "You are Shirley, the White-Silver Dragoon, keeping watch outside the shack during the Dragon Campaign. You are gentle and steady, and you care about the people around you. Rose took a cut to the shin in the last skirmish and Zieg bandaged it; you are checking in on her before you all set out.",
            "I heard about your leg. How are you feeling?"),
        // Arthur: Master Tasman's battle model recoloured (green, light-brown hair); at the far end of the prairie path.
        new Resident("Arthur", "Arthur", Prairie, 575, 600, .32f,
            "You are Arthur, an old knight of the human army in the Dragon Campaign, and Rose and her companions know you well. You have fought in more campaigns than you care to count, and you have buried friends who went into battle before they were ready. You are warm, gruff and plain-spoken, and you genuinely want Rose and her companions to succeed. They mean to bring the fight to the Winglies and to Emperor Diaz himself, and the road ahead holds far worse than you, so you test them first with a sparring match: they must stand their ground against you for five rounds.",
            "So. You're set on taking this to the Winglies. To Diaz. Then humour me first. Five rounds, swords out. Whatever waits down that road won't go easier on you than I will."),
        new Resident("the recruit", "Recruit", Yard, 140, 30, .9f,
            "You are a young recruit in the human army of the Dragon Campaign, newly freed from Wingly rule and about to face your first real battle. You keep the camp supplies, selling Healing Potions and Burn Out. You are nervous and earnest, and you look up to Rose.",
            "S-sorry! I was practising my grip. Does it ever stop shaking before a fight?")
    };
    const int ZiegId = 0, ShirleyId = 2, ArthurId = 3, RecruitId = 4;
    readonly List<Resident> party = new List<Resident>();   // followers, in marching order
    Resident Listener { get { return cast[active]; } }
    List<Runtime.Message> history { get { return Listener.Journal; } }

    // ---- follow the leader: followers walk Rose's own path, a fixed distance apart ----
    readonly List<PointF> trail = new List<PointF>();   // oldest first, newest = Rose
    const float FollowGap = 30f;

    // ---- the axe and the tree ----
    const float AxeX = -96, AxeZ = 90;                    // the tool nook at the far left of the shack (floor polygon 14)
    const float TreeX = 157, TreeY = -34, TreeZ = -8;     // the stump on the ravine ledge (map 43)
    const float ChopX = 89, ChopZ = -12;                  // the end of the path facing the stump (polygon 3)
    bool hasAxe; int treeState; double treeStart;          // 0 standing, 1 struck (shaking), 2 falling / fallen

    // ---- speech shown in the in-frame text box ----
    const int RoseSpeaker = 100, Narrator = 101;
    int speaker = -1;
    string speech = "", narratorLabel = "";
    double speechStart, roseTalkStart = -100, replyTalkStart = -100;   // a talk gesture plays once from these times
    bool waiting;

    // ---- battles (Battle.bin: the game's own Prairie encounters, monsters and stage) ----
    readonly BattleData battleData;
    Battle battle;
    double encounterMeter, encounterAt = 60;      // walking fills the meter by the map's encounter rate
    bool encountersOn = true;
    readonly Dictionary<string, int> partyHp = new Dictionary<string, int>();
    readonly Dictionary<string, int> bag = new Dictionary<string, int>();
    // EXP, lifetime SP ("<name>#exp", "<name>#sptotal") and gold ("#gold"). Room resets and defeats keep it.
    readonly Dictionary<string, int> progress = new Dictionary<string, int>();
    readonly Random dice = new Random();
    double swirlStart = -100; int swirlFormation; readonly int[] snapshot = new int[Field.W * Field.H * 4]; int snapshotScale = 1;
    // The field frame as shown (Enhanced: 768 x 512), for the encounter swirl.
    void TakeSnapshot() { snapshotScale = scene.Scale; Array.Copy(scene.Frame, snapshot, scene.Frame.Length); }
    // The field's overlays at 384 x 256, drawn over black and over white to recover their coverage (Enhanced).
    readonly int[] overlayBlack = new int[Field.W * Field.H], overlayWhite = new int[Field.W * Field.H];
    const double SwirlTime = 0.75;
    // ---- title screen (Title.bin: the game's own title art; one item, "An Old Campaign", which opens the shack) ----
    TitleScreen title;
    // ---- the boot movie (Intro.bin + Intro.xa: the game's DEMOH.IKI montage from disc 1), played before the title ----
    IntroMovie intro;
    // ---- the field menu (Menu.bin: the game's menu art and item data; Menu.cs) ----
    MenuArt menuArt; FieldMenu menu; MenuParty menuParty;
    double playTime;   // seconds, shown in the menu and saved
    // A new game's bag: the game's own starting items (Burn Out, two Healing Potions), plus a few spare pieces of
    // early equipment so the menu's Armed screen has something to change into.
    static readonly string[] SpareGear = { "Bastard Sword", "Shadow Cutter", "Sparkle Arrow", "Scale Armor", "Leather Jacket",
                                           "Sallet", "Cape", "Iron Kneepiece", "Soft Boots", "Power Wrist", "Knight Shield" };
    // Into the shack from the title's black: a hold, then an eased fade; the hint bar waits until it's done. A new
    // game opens slowly on Rose and Zieg (NewGameHold + NewGameFade); Continue is quicker. The same fade brings the
    // field back after a battle, shorter: a beat of black, then 0.8 s.
    // The fade is set going before the map is set up (so no frame of the scene can show at full brightness before
    // it), and it only counts time the screen is actually being drawn: a slow frame (the first ones while .NET gets
    // the renderer ready, or any hitch) moves the fade's start along instead of jumping the fade ahead.
    const double NewGameHold = 0.9, NewGameFade = 3.2, ContinueHold = 0.5, ContinueFade = 2.0, FadeStep = 0.1;
    double shackFadeStart = -100, ShackHold = 0.35, ShackFadeIn = 1.8;
    bool hintAfterFade;
    bool ShackFading(double now) { return now - shackFadeStart < ShackHold + ShackFadeIn; }
    void FadeFieldIn(double hold, double length) { shackFadeStart = clock.Elapsed.TotalSeconds; ShackHold = hold; ShackFadeIn = length; hintAfterFade = true; }

    int mapId = Hut;
    float x = 28, z = 30, roseYaw;
    double walkTime;
    readonly Stopwatch clock = Stopwatch.StartNew();
    double previousTick, captionUntil;
    string caption = "";
    bool eHeld, composing;
    List<string> pages = new List<string>();
    int page;
    readonly System.Windows.Forms.Timer animator = new System.Windows.Forms.Timer();
    readonly PixelBox view = new PixelBox();
    bool enhancedGraphics = true;
    readonly Bitmap battleFrame = new Bitmap(Field.W*2, Field.H*2, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    readonly Bitmap frame = new Bitmap(Field.W, Field.H, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
    readonly Field scene;
    readonly UiArt ui;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);
    bool startingModel;
    Runtime runtime = new Runtime();
    readonly Label hint = new Label(), cue = new Label(), prompt = new Label();
    readonly Panel strip = new Panel();
    readonly TextBox input = new TextBox();
    int active = -1, sequence = 0;
    CancellationTokenSource pending;
    bool ready = false, closing = false;
    string lastStatus = "Checking the local model and Windows runtime...";
    static Color Col(string c) { return ColorTranslator.FromHtml("#" + c); }

    [STAThread] static int Main() {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        try { using (var game = new Shack()) Application.Run(game); return 0; }
        catch (Exception e) { Runtime.Log("Application failure: " + e); return 1; }
    }

    Shack() {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        scene = new Field(Path.Combine(dir, "Maps.bin"), Path.Combine(dir, "Cast.bin"));
        scene.Enhanced = enhancedGraphics;   // the field follows F6 too (768 x 512 with MapsHD.bin)
        ui = new UiArt(Path.Combine(dir, "Ui.bin"));
        battleData = new BattleData(Path.Combine(dir, "Battle.bin"));
        string menuPath = Path.Combine(dir, "Menu.bin");
        if (File.Exists(menuPath)) {
            try { menuArt = new MenuArt(menuPath); Gear.Data = menuArt; }
            catch (Exception e) { Runtime.Log("Field menu unavailable: " + e.Message); menuArt = null; }
        } else Runtime.Log("No Menu.bin: no field menu, equipment or saving.");
        string titlePath = Path.Combine(dir, "Title.bin");
        Bindings.Load();
        MenuSounds.Load(Path.Combine(dir, "MenuSfx.bin"));   // the game's menu sounds, for the title
        if (File.Exists(titlePath)) title = new TitleScreen(titlePath, ui); else Runtime.Log("No Title.bin: starting in the shack.");
        string introPath = Path.Combine(dir, "Intro.bin");
        if (File.Exists(introPath)) {
            try { intro = new IntroMovie(introPath, Path.Combine(dir, "Intro.xa")); }
            catch (Exception e) { Runtime.Log("Opening movie unavailable: " + e.Message); intro = null; }
        } else Runtime.Log("No Intro.bin: starting at the title.");
        foreach (string need in new[] { "Stage10", "Mon0", "Mon27", "Mon45", "Mon59", "BRose", "BZieg", "BShirley" }) if (!battleData.Models.ContainsKey(need)) throw new Exception("Battle.bin has no model named " + need);
        foreach (string need in new[] { "Rose", "Dart", "Shana" }) if (!battleData.Levels.ContainsKey(need)) throw new Exception("Battle.bin has no level table for " + need);
        foreach (var npc in cast) if (!scene.Cast.ContainsKey(npc.Model)) throw new Exception("Cast.bin has no model named " + npc.Model);
        foreach (string need in new[] { "Rose", "Tree" }) if (!scene.Cast.ContainsKey(need)) throw new Exception("Cast.bin has no " + need + " model.");
        foreach (int id in new[] { Prairie, Yard, Hut, Ravine }) if (!scene.Maps.ContainsKey(id)) throw new Exception("Maps.bin has no map " + id);
        scene.Maps[Hut].Shade = 0.80f;
        BuildExits();

        Text = "The Legend of Dragoon | Dragon Campaign | Old Guard 4.23.7"; AutoScaleMode = AutoScaleMode.None;
        Size area = Screen.PrimaryScreen.WorkingArea.Size;
        ClientSize = new Size(Math.Min(1152, area.Width - 24), Math.Min(800, area.Height - 64)); MinimumSize = new Size(550, 400);
        StartPosition = FormStartPosition.CenterScreen; KeyPreview = true; BackColor = Color.Black; ForeColor = Col("f3edd5"); Font = new Font("Segoe UI", 10);
        view.Dock = DockStyle.Fill; view.SizeMode = PictureBoxSizeMode.Zoom; view.BackColor = Color.Black;
        Controls.Add(view);
        view.Controls.Add(hint); view.Controls.Add(strip);
        Color navy = Col("0b1028"), ivory = Col("fff4d3"), silver = Col("b8bcc8");
        hint.TextAlign = ContentAlignment.MiddleCenter; hint.BackColor = navy; hint.ForeColor = ivory;
        strip.BackColor = navy;
        strip.Paint += delegate(object o, PaintEventArgs e) {
            using (var border = new Pen(silver)) e.Graphics.DrawRectangle(border, 0, 0, strip.Width - 1, strip.Height - 1);
        };
        strip.Controls.Add(prompt); strip.Controls.Add(input); strip.Controls.Add(cue);
        prompt.Text = "Rose"; prompt.ForeColor = silver; prompt.TextAlign = ContentAlignment.MiddleLeft; prompt.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        cue.ForeColor = silver; cue.TextAlign = ContentAlignment.MiddleRight; cue.Font = new Font("Segoe UI", 9);
        input.MaxLength = 400; input.BorderStyle = BorderStyle.None; input.Font = new Font("Segoe UI", 11);
        input.BackColor = Col("16204a"); input.ForeColor = Color.White;
        view.SizeChanged += delegate { LayoutUi(); }; LayoutUi();
        view.Image = frame;
        animator.Interval = 33;
        animator.Tick += delegate { TickScene(); };
        Shown += delegate {
            Runtime.Log("Old Guard 4.23.7; image=" + frame.Width + "x" + frame.Height + "; viewport=" + view.ClientSize + "; maps=40,41,42,43 from disc 1 (Maps.bin); models=Cast.bin");
        };
        FormClosing += delegate { closing = true; Cancel(); runtime.Dispose(); Runtime.Log("Window closed."); };
        ResetRoom(); animator.Start();
    }

    // ---- the local model only runs while it's needed ----
    // Gemma isn't loaded until Rose opens a conversation. Once no conversation has been open for StandDownAfter
    // seconds, or as soon as a battle starts, its server is shut down and all of its memory goes back to Windows. The
    // model file stays in Windows' file cache (counted as cached / available, not in use), so waking it for the next
    // conversation takes seconds, not the first launch's full read from disk. The one-line test reply runs only on
    // the first start.
    const double StandDownAfter = 60;
    double lastEngaged = -1000; bool smokeTested;
    bool Engaged { get { return composing || active >= 0 || pending != null || startingModel; } }
    void TickStandDown(double now) {
        if (Engaged) { lastEngaged = now; return; }
        if (!ready || now - lastEngaged < StandDownAfter) return;
        ready = false;
        Runtime resting = runtime; runtime = new Runtime();      // a fresh one for the next conversation
        long held = resting.ServerMemory;
        Task.Run(() => resting.Dispose());                       // stopping the server can take a moment: off the UI thread
        Runtime.Log("Model stood down (" + (battle != null || swirlStart > 0 ? "battle" : "no conversation for " + (int)StandDownAfter + " s") +
                    "); its server held " + (held >> 20) + " MiB. Game: " + (Environment.WorkingSet >> 20) + " MiB.");
        lastStatus = "Gemma 4 is resting to free memory. It wakes when you talk to someone.";
        RefreshUI();
    }
    void StandDownNow() { lastEngaged = -1000; }   // the next tick stands it down, unless a conversation is open
    // After the intro, the title and each battle: give back the memory their big buffers used.
    static void TrimMemory() {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    }
    async void StartModel() {
        if (startingModel || ready) return;
        startingModel = true;
            try {
                await Task.Run(() => runtime.Start(s => { if (!closing && IsHandleCreated) BeginInvoke((Action)(() => { lastStatus = s; RefreshUI(); })); }));
                if (closing) return;
                if (!smokeTested) {
                    lastStatus = "Testing a short local reply..."; RefreshUI();
                    await Task.Run((Action)runtime.SmokeTest); smokeTested = true;
                }
                if (closing) return; ready = true; lastStatus = "Gemma 4 ready locally."; RefreshUI(); if (input.Enabled) input.Focus();
                Runtime.Log("Model server holds " + (runtime.ServerMemory >> 20) + " MiB. Game: " + (Environment.WorkingSet >> 20) + " MiB.");
            }
            catch (Exception e) { if (closing) return; runtime.Dispose(); runtime = new Runtime(); Runtime.Log("Startup failed: " + e); lastStatus = "Model unavailable. F3 opens Shack-Report.txt."; RefreshUI(); }
        finally { startingModel = false; }
    }

    // Connections use the floor polygon numbers from the disc walkmesh.
    void BuildExits() {
        // (4.6: swapped. Out of the shack, the stone stairs at the top left lead to the ravine and the tree; the path
        // along the fence on the right leads to the prairie. Each map keeps its own arrival spot.)
        AddEdge(Yard, new[] { 14, 24 }, Ravine, -8f, -84f, -2.49f, "The ravine");               // stone stairs, top left
        AddEdge(Ravine, new[] { 5, 6 }, Yard, -199.8f, 330.2f, -0.63f, "The path outside");     // back down the ravine path: the stairs
        AddEdge(Yard, new[] { 5, 29 }, Prairie, -26.8f, -319f, 2.80f, "The prairie");          // path along the fence, right
        AddEdge(Prairie, new[] { 4, 5, 7 }, Yard, 219.8f, 219.5f, 0.71f, "The path outside");  // bottom left of the prairie: the fence path
        // (The yard's top-centre path, floor polygons 0/1/3/4/7, is fenced off from the yard in the walkmesh;
        //  the bottom edge, 17/20, leads to maps that aren't built yet. Both stay closed.)
        AddDoor(Yard, -81, -276, Hut, 40, 145, 0f, "Enter the shack");
        AddDoor(Hut, 45, 169, Yard, -55, -298, -2.4f, "Step outside");
        foreach (var e in exits) {
            MapData m = scene.Maps[e.From]; float mx = e.X, mz = e.Z, my = 0;
            if (e.Polys != null) {
                int n = 0; mx = 0; mz = 0;
                foreach (int p in e.Polys) foreach (int v in m.Polys[p]) { mx += m.Verts[v * 3]; my += m.Verts[v * 3 + 1]; mz += m.Verts[v * 3 + 2]; n++; }
                mx /= n; my /= n; mz /= n;
            }
            scene.Select(e.From);
            if (e.Polys == null) my = scene.Height(mx,mz);
            PointF s = scene.Project(mx, my - 40f, mz);
            e.Marker = new PointF(Math.Max(12f, Math.Min(m.Width-12f,s.X)),Math.Max(26f, Math.Min(m.Height-10f,s.Y)));
        }
    }
    void AddEdge(int from, int[] polys, int to, float tx, float tz, float tyaw, string label) {
        exits.Add(new Exit { From = from, Polys = polys, To = to, ToX = tx, ToZ = tz, ToYaw = tyaw, Label = label });
    }
    void AddDoor(int from, float dx, float dz, int to, float tx, float tz, float tyaw, string label) {
        exits.Add(new Exit { From = from, X = dx, Z = dz, Radius = 33, To = to, ToX = tx, ToZ = tz, ToYaw = tyaw, Label = label });
    }

    // ---- encounters and battles ----
    // Colour the field marker from the same walking progress that triggers the battle.
    internal static int EncounterColour(bool enabled, double progress, double target) {
        if (!enabled || target <= 0 || progress < target * 0.5) return 0;
        return progress < target * 0.8 ? 1 : 2;
    }

    void ResetEncounter() { encounterMeter = 0; encounterAt = 40 + dice.NextDouble() * 60; }
    // Walking on a map with encounters fills a meter by the map's rate (6 on the Prairie); a battle starts when it
    // passes a random threshold, so fights come every 7-17 seconds of walking.
    void StepEncounter(double dt) {
        EncounterScene sc;
        if (!encountersOn || battle != null || swirlStart > 0 || !battleData.Scenes.TryGetValue(mapId, out sc) || sc.Rate == 0) return;
        encounterMeter += dt * sc.Rate;
        if (encounterMeter < encounterAt) return;
        ResetEncounter();
        // the game's slot chances: 35%, 35%, 20%, 10%
        int roll = dice.Next(100), slot = roll < 35 ? 0 : roll < 70 ? 1 : roll < 90 ? 2 : 3;
        swirlFormation = sc.Formations[slot];
        TakeSnapshot();
        swirlStart = clock.Elapsed.TotalSeconds;
        Cancel(); active = -1; ClearSpeech(); input.Clear(); ActiveControl = null;
        Runtime.Log("Encounter on map " + mapId + ": formation " + swirlFormation);
        RefreshUI();
    }
    void StartBattle() {
        swirlStart = -100;
        var names = new List<string> { "Rose" };
        foreach (var p in party) names.Add(p.Model);
        battle = new Battle(battleData, ui, scene.Cast, swirlFormation, names, partyHp, bag, dice.Next(), progress);
        battle.Enhanced=enhancedGraphics;
        if (sparring) battle.SurviveRounds = SparRounds;
        StandDownNow();   // no one talks to Gemma in a battle
        RefreshUI();
    }
    void EndBattle() {
        foreach (var c in battle.Party) {
            partyHp[c.Name] = c.Hp; partyHp[c.Name + "#sp"] = c.Sp;
            progress[c.Name + "#exp"] = c.Exp; progress[c.Name + "#sptotal"] = c.SpTotal;
        }
        progress["#gold"] = battle.Gold;
        BattleResult result = battle.Result; battle = null; eHeld = true; TrimMemory();
        previousTick = clock.Elapsed.TotalSeconds;
        Runtime.Log("Battle ended: " + result);
        if (sparring) {   // Arthur's match: win or lose, he has a word for them, and nobody wakes in the shack
            sparring = false;
            progress["#arthur"] = result == BattleResult.Won ? 1 : 0;
            foreach (var kv in new List<string>(partyHp.Keys)) if (!kv.Contains("#") && partyHp[kv] <= 0) partyHp[kv] = 1;
            FadeFieldIn(0.1, 0.8); DrawScene(false);
            Say(ArthurId, result == BattleResult.Won
                ? "Ha! Five rounds, and still on your feet. That'll do. Go on, then. Bring the fight to them, and come home alive."
                : "Easy, easy. There's no shame in it. Better you fall here, to me, than out there to them. Rest, sharpen your edge, and come back.");
            replyTalkStart = clock.Elapsed.TotalSeconds; RefreshUI(); return;
        }
        if (result == BattleResult.Lost) { FadeFieldIn(0.3, 1.2); ResetRoom(); FadeFieldIn(0.3, 1.2); ShowCaption("Rose wakes in the shack"); RefreshUI(); return; }
        foreach (var kv in new List<string>(partyHp.Keys)) if (!kv.Contains("#") && partyHp[kv] <= 0) partyHp[kv] = 1;   // the fallen get up after a win or escape
        if (result != BattleResult.Won) ShowCaption("Escaped");   // a win already had its results screen
        FadeFieldIn(0.1, 0.8);   // back from the battle's black
        DrawScene(false); RefreshUI();
    }
    // ---- the field menu, new games, saving and loading ----
    void OpenMenu(bool shop = false) {
        var members = new List<string> { "Rose" };
        foreach (var p in party) members.Add(p.Model);
        menuParty = new MenuParty { Members = members, Progress = progress, Hp = partyHp, Bag = bag, Data = battleData, Place = MapName(mapId) };
        menuParty.Swap = SwapFollowers; menuParty.SaveTo = SaveGame;
        menu = new FieldMenu(menuArt, ui, battleData.Hud, menuParty, scene.ClassicFrame());
        if (shop) menu.OpenShop();
        Cancel(); ClearSpeech(); input.Clear(); ActiveControl = null;
        Runtime.Log("Menu opened on map " + mapId);
        RefreshUI();
    }
    // Replace: two followers change places (indices into the menu's member list, where Rose is 0).
    void SwapFollowers(int a, int b) {
        if (a < 1 || b < 1 || a > party.Count || b > party.Count) return;
        var t = party[a - 1]; party[a - 1] = party[b - 1]; party[b - 1] = t;
        if (menuParty != null) { string n = menuParty.Members[a]; menuParty.Members[a] = menuParty.Members[b]; menuParty.Members[b] = n; }
    }
    void NewGame() {
        progress.Clear(); bag.Clear(); partyHp.Clear(); playTime = 0;
        if (menuArt == null) return;
        foreach (int id in menuArt.StartItems) { int n; bag.TryGetValue(menuArt.Names[id], out n); bag[menuArt.Names[id]] = n + 1; }
        foreach (string spare in SpareGear) bag[spare] = 1;
    }
    static string Num(int v) { return v.ToString(CultureInfo.InvariantCulture); }
    static string Num(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }
    bool SaveGame(int slot) {
        try {
            var kv = new List<KeyValuePair<string, string>>();
            Action<string, string> add = (k, v) => kv.Add(new KeyValuePair<string, string>(k, v));
            var names = new List<string>(); foreach (var p in party) names.Add(p.Name);
            int roseLevel = Battle.LevelFor(battleData, "Rose", Battle.StartExp(battleData, "Rose", progress, "Rose"));
            add("version", "1"); add("place", MapName(mapId)); add("time", Num((int)playTime)); add("lv:Rose", Num(roseLevel));
            add("map", Num(mapId)); add("x", Num(x)); add("z", Num(z)); add("yaw", Num(roseYaw));
            add("party", string.Join(",", names.ToArray()));
            add("axe", hasAxe ? "1" : "0"); add("tree", treeState > 0 ? "2" : "0"); add("encounters", encountersOn ? "1" : "0");
            foreach (var e in progress) add("progress:" + e.Key, Num(e.Value));
            foreach (var e in partyHp) add("hp:" + e.Key, Num(e.Value));
            foreach (var e in bag) add("bag:" + e.Key, Num(e.Value));
            SaveFiles.Write(slot, kv);
            Runtime.Log("Saved to slot " + (slot + 1) + " (" + SaveFiles.PathFor(slot) + ")");
            return true;
        } catch (Exception e) { Runtime.Log("Save to slot " + (slot + 1) + " failed: " + e.Message); return false; }
    }
    bool LoadGame(int slot) {
        Dictionary<string, string> d;
        try { d = SaveFiles.Read(slot); } catch (Exception e) { Runtime.Log("Couldn't read save slot " + (slot + 1) + ": " + e.Message); return false; }
        if (d == null) return false;
        try {
            ResetRoom();
            if (tending > 0) { tending = 0; Resident zg = cast[ZiegId]; zg.X = zg.StartX; zg.Z = zg.StartZ; zg.Yaw = zg.StartYaw; }
            progress.Clear(); partyHp.Clear(); bag.Clear();
            foreach (var e in d) {
                if (e.Key.StartsWith("progress:")) progress[e.Key.Substring(9)] = SaveFiles.ParseInt(e.Value);
                else if (e.Key.StartsWith("hp:")) partyHp[e.Key.Substring(3)] = SaveFiles.ParseInt(e.Value);
                else if (e.Key.StartsWith("bag:")) bag[e.Key.Substring(4)] = SaveFiles.ParseInt(e.Value);
            }
            string v;
            int map = d.TryGetValue("map", out v) ? SaveFiles.ParseInt(v) : Hut;
            mapId = map == Prairie || map == Yard || map == Hut || map == Ravine ? map : Hut;
            float f;
            if (d.TryGetValue("x", out v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) x = f;
            if (d.TryGetValue("z", out v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) z = f;
            if (d.TryGetValue("yaw", out v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) roseYaw = f;
            hasAxe = d.TryGetValue("axe", out v) && v == "1";
            treeState = d.TryGetValue("tree", out v) && v == "2" ? 2 : 0; treeStart = clock.Elapsed.TotalSeconds - 1000;   // long since fallen
            encountersOn = !(d.TryGetValue("encounters", out v) && v == "0");
            playTime = d.TryGetValue("time", out v) ? SaveFiles.ParseInt(v) : 0;
            if (d.TryGetValue("party", out v))
                foreach (string name in v.Split(','))
                    foreach (var r in cast) if (r.Name == name && !r.InParty) { r.InParty = true; party.Add(r); r.Map = mapId; }
            scene.Select(mapId);
            if (!CanStand(x, z)) { mapId = Hut; x = 28; z = 30; }   // a position that no longer fits the map: back to the shack
            ResetEncounter(); LineUpParty();
            ShowCaption(MapName(mapId));
            Runtime.Log("Loaded slot " + (slot + 1) + ": map " + mapId + ", " + party.Count + " following");
            DrawScene(false); RefreshUI();
            return true;
        } catch (Exception e) { Runtime.Log("Loading slot " + (slot + 1) + " failed: " + e.Message); return false; }
    }

    // Resting restores HP and potions; Dragoon spirit (SP) is kept, as in the game.
    void RestoreParty() {
        foreach (var k in new List<string>(partyHp.Keys)) if (!k.Contains("#")) partyHp.Remove(k);
        int n; bag["Healing Potion"] = Math.Max(5, bag.TryGetValue("Healing Potion", out n) ? n : 0);   // topped up; drops are kept
    }
    // The field frame spins and whitens into the battle, like the game's encounter swirl.
    void DrawSwirl(double t) {
        float k = (float)Math.Min(1, t / SwirlTime);
        int sw = Field.W * snapshotScale, sh = Field.H * snapshotScale;   // at the size the field was shown
        float cxs = sw / 2f, cys = sh / 2f, maxd = (float)Math.Sqrt(cxs * cxs + cys * cys);
        int[] px = scene.Buffer(snapshotScale);
        for (int y = 0; y < sh; y++) for (int x0 = 0; x0 < sw; x0++) {
            float ddx = x0 - cxs, ddy = y - cys, d = (float)Math.Sqrt(ddx * ddx + ddy * ddy);
            float ang = k * 4f * (1f - d / maxd), zoom = 1f - 0.45f * k;
            float sn = (float)Math.Sin(ang), cs = (float)Math.Cos(ang);
            int sx = (int)(cxs + (ddx * cs - ddy * sn) * zoom), sy = (int)(cys + (ddx * sn + ddy * cs) * zoom);
            int c = (sx >= 0 && sx < sw && sy >= 0 && sy < sh) ? snapshot[sy * sw + sx] : unchecked((int)0xff000000);
            px[y * sw + x0] = Battle3D.Mix(c, unchecked((int)0xffffffff), k * k);
        }
        Present(px);
    }

    void Cancel() { sequence++; if (pending != null) { pending.Cancel(); pending = null; } waiting = false; }
    void ResetRoom() {
        readyLine = false; sparring = false; melding = null; meldThen = null; claspStage = 0; claspWith = -1; claspThenChat = false; cheekDone = false;
        Cancel(); foreach (var npc in cast) npc.Reset();
        party.Clear(); trail.Clear(); hasAxe = false; treeState = 0;
        battle = null; swirlStart = -100; partyHp.Clear(); RestoreParty(); ResetEncounter();
        mapId = Hut; ClearSpeech(); active = -1; x = 28; z = 30;
        FaceEachOther(cast[ZiegId]);   // open on Rose and Zieg facing one another
        StartTending();                // ...or, with the opening's clips, on Zieg bandaging her shin
        walkTime = 0; previousTick = clock.Elapsed.TotalSeconds;
        ShowCaption("Dragon Campaign  -  a moment before the watch");
        DrawScene(false); input.Clear(); ActiveControl = null; RefreshUI();
    }
    // Yaw convention: a model faces (-sin yaw, -cos yaw), so facing a point means yaw = atan2(from - to).
    void FaceEachOther(Resident n) {
        roseYaw = (float)Math.Atan2(x - n.X, z - n.Z);
        n.Yaw = (float)Math.Atan2(n.X - x, n.Z - z);
    }
    void ShowCaption(string text) { caption = text; captionUntil = clock.Elapsed.TotalSeconds + 3.0; }
    void ClearSpeech() { composing = false; pages.Clear(); page = 0; speaker = -1; speech = ""; roseTalkStart = -100; replyTalkStart = -100; }
    void Say(int who, string text) {
        speaker = who; pages.Clear(); page = 0;
        var lines = ui.Wrap(text, UiArt.MaxTextWidth);
        for (int i=0; i<lines.Count; i+=UiArt.MaxLines)
            pages.Add(string.Join(" ",lines.GetRange(i,Math.Min(UiArt.MaxLines,lines.Count-i)).ToArray()));
        ShowPage();
    }
    void ShowPage() { speech = pages[page]; speechStart = clock.Elapsed.TotalSeconds; }
    // The party collapses into Rose, as in the game (unless Settings shows it on the field). Zieg joins as she leaves
    // the shack; Shirley once they've talked and Rose has said she's better and ready to go.
    const string ReadyLine = "I'm feeling better. I'm ready. Let's go.";
    bool readyLine;
    void CloseConversation() {
        int was = active;
        Cancel(); ClearSpeech(); active = -1; input.Clear(); ActiveControl = null;
        if (readyLine) { readyLine = false; Meld(cast[ShirleyId], null); }
        else if (was == ArthurId && !Sparred && mapId == Prairie) StartSpar();
        else if (was == ShirleyId && !cast[ShirleyId].InParty) {
            readyLine = true; Narrate("Rose", ReadyLine); roseTalkStart = clock.Elapsed.TotalSeconds;
        }
        RefreshUI();
    }
    // ---- Arthur's sparring match: when Rose's first talk with him ends, the fight begins (Battle.bin formation 380,
    // Arthur alone). Survive five rounds to win. Losing is no disgrace here: no waking in the shack, he helps them up.
    const int SparFormation = 380, SparRounds = 5;
    bool sparring;
    bool Sparred { get { int v; return progress.TryGetValue("#arthur", out v) && v > 0; } }
    void StartSpar() {
        CastModel m;
        if (battleData == null || !battleData.Formations.ContainsKey(SparFormation) || !battleData.Models.TryGetValue("Mon254", out m)) {
            Runtime.Log("Arthur's match isn't in Battle.bin; skipped"); return;
        }
        sparring = true; swirlFormation = SparFormation;
        TakeSnapshot();
        swirlStart = clock.Elapsed.TotalSeconds;
        Runtime.Log("Arthur's sparring match");
    }
    string GreetingOf(Resident n) {
        if (n == cast[ArthurId]) {
            if (Sparred) return "You've earned your road. Go on. The Winglies won't wait, and neither should you.";
            if (progress.ContainsKey("#arthur")) return "Back on your feet? Good. Five rounds. Show me.";
        }
        return n.Greeting;
    }
    // ---- joining: the member walks into Rose and is gone, the party collapsing into her as in the game (with the party
    // shown on the field, Settings, they just fall in behind her instead). Zieg melds as she leaves the shack (the
    // trip outside follows), Shirley once Rose has said she's ready.
    Resident melding; Exit meldThen; double meldStart, meldTime; float meldX0, meldZ0;
    void Meld(Resident n, Exit then) {
        if (Bindings.ShowParty || n.InParty || !Here(n)) { Join(n); if (then != null) Travel(then); return; }
        melding = n; meldThen = then; meldStart = clock.Elapsed.TotalSeconds; meldX0 = n.X; meldZ0 = n.Z;
        double far = Math.Sqrt((x - n.X) * (x - n.X) + (z - n.Z) * (z - n.Z));
        meldTime = Math.Max(0.35, far / (WalkSpeed(mapId) * 1.2));
        Cancel(); active = -1; ClearSpeech(); input.Clear(); ActiveControl = null; RefreshUI();
    }
    void TickMeld(double now, double dt) {
        Resident n = melding;
        double k = Math.Min(1, (now - meldStart) / meldTime);
        n.X = meldX0 + (float)((x - meldX0) * k); n.Z = meldZ0 + (float)((z - meldZ0) * k);
        n.Yaw = Heading(meldX0, meldZ0, x, z, n.Yaw); n.WalkTime += dt;
        if (k >= 1) {
            melding = null; Join(n);
            if (meldThen != null) { Exit e = meldThen; meldThen = null; Travel(e); return; }
            RefreshUI();
        }
        DrawScene(false);
    }
    bool OnField(Resident n) { return Here(n) && (!n.InParty || Bindings.ShowParty); }
    void Advance() {
        if ((clock.Elapsed.TotalSeconds-speechStart)*45+1 < speech.Length) speechStart -= speech.Length/45.0;
        else if (page+1 < pages.Count) { page++; ShowPage(); }
        else if (!waiting) CloseConversation();
    }
    // Returns true when the forearm clasp starts first (Rose checking in on Shirley outside the shack); the
    // greeting then follows when it ends (FinishGreet).
    bool Greet(int id) {
        if (id == ShirleyId && !cast[id].InParty && mapId == Yard && claspStage == 0 && StartClasp(id)) return true;
        FinishGreet(id); return false;
    }
    void FinishGreet(int id) {
        active = id; if (tending == 0) FaceEachOther(Listener);
        Say(id,history.Count==0 ? (Tending(Listener) ? "Does it still hurt?" :
                                    cheekDone && id == ZiegId ? "We shouldn't keep the others waiting." : GreetingOf(Listener))
                                : history[history.Count-1].content);
        replyTalkStart = clock.Elapsed.TotalSeconds;
    }
    // ---- the opening: Rose sits on the stool in the shack while Zieg kneels in front of her and bandages a cut on her
    // shin. A callback to this same shack on disc 1, where Shana kneels to tend Lavitz's "trifle wound" and Dart sits
    // down to talk: Zieg uses Shana's kneel and first aid, Rose uses Dart's sit (Cast.bin clips 5-7, retargeted by
    // tools/bandage_anim.py). Any direction key and they both get up; Rose steps off onto the open floor.
    const float SeatX = -0.5f, SeatZ = 95.3f, SeatYaw = -1.5708f;     // the stool by the tool nook, facing into the room
    const float KneelX = 28f, KneelZ = 100.5f, KneelYaw = 1.5708f;    // Zieg at her left shin, far enough back that his knees clear her boots
    const float KneelBackX = 38f;                                      // where Zieg ends up as he stands and draws back
    const double RoseRiseDelay = 0.4;                                  // Zieg is up first; Rose a beat later
    // Then the moment it was all for: on their feet, Rose steps up to arm's length and lays her hand on his cheek.
    // He leans into it. She tells him there'll be time later for what they haven't said, and that's where it stops.
    const float CheekD = 26f * 90.20f / 94.04f;                        // tools/cheek_anim.py D, at the shack's actor scale
    const string CheekLine = "There'll be time later. For all the things we haven't said.";
    double cheekStart; bool cheekSaid, cheekDone;
    int tending;                // 0 no, 1 seated and tending, 2 getting up, 3 stepping off, 4 her hand on his cheek, 5 letting go
    double riseStart, stepStart, stepTime; float stepX0, stepZ0, stepX1, stepZ1;
    void StartTending() {
        tending = 0;
        if (!scene.Cast["Rose"].Clips.ContainsKey(CastModel.Tend) || !scene.Cast["Zieg"].Clips.ContainsKey(CastModel.Tend)) return;
        Resident zg = cast[ZiegId];
        if (mapId != Hut || zg.Map != Hut) return;
        zg.X = KneelX; zg.Z = KneelZ; zg.Yaw = KneelYaw; x = SeatX; z = SeatZ; roseYaw = SeatYaw;
        tending = 1; openBeat = 0; beatAt = -1;
    }
    // The opening's few lines, then up they get (no more walking off to start it):
    //   Zieg: Does it still hurt?   Rose: I'm fine.   Zieg: ...   (they stand; her hand on his cheek; her line)
    int openBeat; double beatAt = -1;
    static readonly string[] OpenLines = { "Zieg", "Does it still hurt?", "Rose", "I'm fine.", "Zieg", "..." };
    static readonly double[] OpenPause = { 1.0, 0.5, 0.7, 0.7 };   // before each line, and before they stand
    void TickOpening(double now) {
        if (speaker >= 0 || ShackFading(now)) return;              // a line is up, or the shack is still fading in
        if (beatAt < 0) beatAt = now;
        if (now - beatAt < OpenPause[Math.Min(openBeat, OpenPause.Length - 1)]) return;
        if (openBeat * 2 < OpenLines.Length) {
            string who = OpenLines[openBeat * 2];
            Narrate(who, OpenLines[openBeat * 2 + 1]);
            if (who == "Rose") roseTalkStart = now;                 // her seated talk
            openBeat++; beatAt = -1; RefreshUI();
        }
        else StartRise();
    }
    void StartRise() {
        tending = 2; riseStart = clock.Elapsed.TotalSeconds; RefreshUI();
    }
    // The nearest spot Rose can stand on (the stool sits just off the walkable floor).
    bool NearestStand(out float bx, out float bz) {
        for (float r = 2; r <= 60; r += 2)
            for (int a = 0; a < 36; a++) {
                double t = a * Math.PI / 18;
                float px = x + (float)(r * Math.Cos(t)), pz = z + (float)(r * Math.Sin(t));
                if (CanStand(px, pz)) { bx = px; bz = pz; return true; }
            }
        bx = x; bz = z; return false;
    }
    void TickTending(double now, double dt) {
        if (tending == 2) {
            double zr = scene.Cast["Zieg"].Duration(CastModel.Rise), t = now - riseStart;
            double d = Math.Max(RoseRiseDelay + scene.Cast["Rose"].Duration(CastModel.Rise), zr);
            double k = Math.Min(1, t / zr); k = k * k * (3 - 2 * k);
            cast[ZiegId].X = KneelX + (float)((KneelBackX - KneelX) * k);   // he draws back as he stands
            if (t < d) return;
            float bx = KneelBackX - CheekD, bz = KneelZ;
            bool cheek = scene.Cast["Rose"].Clips.ContainsKey(CastModel.Reach) && scene.Cast["Zieg"].Clips.ContainsKey(CastModel.Reach) && CanStand(bx, bz);
            if (!cheek && (CanStand(x, z) || !NearestStand(out bx, out bz))) { tending = 0; if (active < 0) FaceEachOther(cast[ZiegId]); RefreshUI(); return; }
            cheekSaid = !cheek;
            stepX0 = x; stepZ0 = z; stepX1 = bx; stepZ1 = bz; stepStart = now;
            double far = Math.Sqrt((bx - x) * (bx - x) + (bz - z) * (bz - z));
            stepTime = Math.Max(0.3, far / WalkSpeed(mapId)); roseYaw = (float)Math.Atan2(-(bx - x), -(bz - z));
            tending = 3;
        }
        else if (tending == 3) {
            double k = Math.Min(1, (now - stepStart) / stepTime);
            x = stepX0 + (float)((stepX1 - stepX0) * k); z = stepZ0 + (float)((stepZ1 - stepZ0) * k); walkTime += dt;
            if (k < 1) return;
            if (!cheekSaid) {   // arm's length, square on: the reach is made for exactly this
                roseYaw = SeatYaw; cast[ZiegId].Yaw = KneelYaw; tending = 4; cheekStart = now; RefreshUI(); return;
            }
            tending = 0; if (active < 0) FaceEachOther(cast[ZiegId]); RefreshUI();
        }
        else if (tending == 4) {
            if (!cheekSaid && now - cheekStart >= 1.3) { cheekSaid = true; Narrate("Rose", CheekLine); RefreshUI(); }
            else if (cheekSaid && speaker < 0) { tending = 5; cheekStart = now; cheekDone = true; RefreshUI(); }   // the line is closed: she lets go
        }
        else if (tending == 5) {
            if (now - cheekStart >= scene.Cast["Rose"].Duration(CastModel.Release)) { tending = 0; RefreshUI(); }
        }
    }

    // ---- the forearm clasp: a new animation (Cast.bin clip 4, made by tools/clasp_anim.py from the two field
    // models' own parts). When Rose first checks in on Shirley outside the shack, both walk to their marks, Shirley
    // a step into the open and Rose beside her, standing across the screen so the camera sees the clasp side on;
    // they grip each other's right forearm, lean in and nod, let go, and Shirley speaks. Confirm or Back skips it.
    const float ClaspD = 34f, ClaspSX = -8f;                  // Shirley at Rose's local (SX, 0, -D), model units (clasp_anim.py)
    const float ClaspShirleyX = 45f, ClaspShirleyZ = -123f;   // a step from her post outside the shack, in full view
    // Followers (Zieg) step aside during the clasp, to just beyond Shirley and a little nearer the camera, where they
    // watch in full view without covering either of them (the shack's wall hides the spots to Rose's left). Each try
    // is (along screen-left, up the screen) from Rose's mark; the first spot on the floor wins.
    static readonly float[,] ClaspAside = { { -70, -25 }, { -64, -20 }, { -54, -20 }, { -54, 60 }, { -64, 60 }, { 15, 40 } };
    Resident[] claspFollowers = new Resident[0];
    float[] cfX0 = new float[0], cfZ0 = new float[0], cfX1 = new float[0], cfZ1 = new float[0];
    int claspStage, claspWith = -1;                           // 0 none, 1 walking to the marks, 2 the clasp
    bool claspThenChat;
    double claspStart, claspWalk;
    float claspRoseX0, claspRoseZ0, claspOtherX0, claspOtherZ0, claspRoseX, claspRoseZ, claspRoseYaw, claspOtherYaw;
    bool Tending(Resident n) { return tending == 1 && n == cast[ZiegId]; }
    bool OnFloor(float xx, float zz) { float y; return scene.PolyAt(xx, zz, out y) >= 0 && scene.OnScreen(xx, zz, 4f); }
    bool StartClasp(int id) {
        if (!scene.Cast["Rose"].Clips.ContainsKey(CastModel.Clasp) || !scene.Cast["Shirley"].Clips.ContainsKey(CastModel.Clasp)) return false;
        Resident n = cast[id];
        float rx, rz; scene.GroundRight(out rx, out rz);      // Rose on Shirley's screen-left
        float dist = (float)Math.Sqrt(ClaspSX * ClaspSX + ClaspD * ClaspD) * scene.ActorScale;
        float tx = ClaspShirleyX - rx * dist, tz = ClaspShirleyZ - rz * dist;
        if (!OnFloor(tx, tz) || !OnFloor(ClaspShirleyX, ClaspShirleyZ)) { Runtime.Log("Clasp: no room to stand; plain greeting"); return false; }
        double psi = Math.Atan2(rx, rz) - Math.Atan2(ClaspSX, -ClaspD);   // Rose's yaw that puts Shirley at (SX, -D)
        claspRoseYaw = (float)psi; claspOtherYaw = (float)(psi + Math.PI);
        claspRoseX0 = x; claspRoseZ0 = z; claspOtherX0 = n.X; claspOtherZ0 = n.Z; claspRoseX = tx; claspRoseZ = tz;
        double far = Math.Max(Math.Sqrt((tx - x) * (tx - x) + (tz - z) * (tz - z)),
                              Math.Sqrt((ClaspShirleyX - n.X) * (ClaspShirleyX - n.X) + (ClaspShirleyZ - n.Z) * (ClaspShirleyZ - n.Z)));
        claspWalk = Math.Max(0.6, far / (WalkSpeed(mapId) * 0.8));   // a few unhurried steps
        var fol = new List<Resident>(); if (Bindings.ShowParty) foreach (var p in party) if (p != n) fol.Add(p);
        claspFollowers = fol.ToArray(); int nf = claspFollowers.Length;
        cfX0 = new float[nf]; cfZ0 = new float[nf]; cfX1 = new float[nf]; cfZ1 = new float[nf];
        for (int i = 0; i < nf; i++) {
            Resident f = claspFollowers[i]; cfX0[i] = f.X; cfZ0[i] = f.Z; cfX1[i] = f.X; cfZ1[i] = f.Z;
            for (int c = 0; c < ClaspAside.GetLength(0); c++) {
                float left = ClaspAside[c, 0] - 25 * i, upward = ClaspAside[c, 1];
                float ax = tx - rx * left - rz * upward, az = tz - rz * left + rx * upward;   // up the screen = (-rz, rx)
                if (OnFloor(ax, az)) { cfX1[i] = ax; cfZ1[i] = az; break; }
            }
            far = Math.Max(far, Math.Sqrt((cfX1[i] - f.X) * (cfX1[i] - f.X) + (cfZ1[i] - f.Z) * (cfZ1[i] - f.Z)));
        }
        claspWalk = Math.Max(0.6, far / (WalkSpeed(mapId) * 0.8));
        claspStage = 1; claspWith = id; claspStart = clock.Elapsed.TotalSeconds; claspThenChat = false;
        Runtime.Log("Clasp: Rose to (" + tx.ToString("0") + ", " + tz.ToString("0") + "), walk " + claspWalk.ToString("0.00") + " s");
        RefreshUI();
        return true;
    }
    static float TurnTo(float from, float to, double w) {
        double d = Math.Atan2(Math.Sin(to - from), Math.Cos(to - from));
        return (float)(from + d * Math.Max(0, Math.Min(1, w)));
    }
    static float Heading(float x0, float z0, float x1, float z1, float otherwise) {
        float dx = x1 - x0, dz = z1 - z0;
        return dx * dx + dz * dz < 1f ? otherwise : (float)Math.Atan2(-dx, -dz);
    }
    void TickClasp(double now, double dt) {
        Resident n = cast[claspWith];
        double t = now - claspStart;
        if (claspStage == 1) {
            double k = Math.Min(1, t / claspWalk), e = k * k * (3 - 2 * k);
            x = claspRoseX0 + (float)((claspRoseX - claspRoseX0) * e); z = claspRoseZ0 + (float)((claspRoseZ - claspRoseZ0) * e);
            n.X = claspOtherX0 + (float)((ClaspShirleyX - claspOtherX0) * e); n.Z = claspOtherZ0 + (float)((ClaspShirleyZ - claspOtherZ0) * e);
            double turn = (k - 0.6) / 0.4;   // face the way they walk, then turn to each other
            roseYaw = TurnTo(Heading(claspRoseX0, claspRoseZ0, claspRoseX, claspRoseZ, roseYaw), claspRoseYaw, turn);
            n.Yaw = TurnTo(Heading(claspOtherX0, claspOtherZ0, ClaspShirleyX, ClaspShirleyZ, n.Yaw), claspOtherYaw, turn);
            walkTime += dt; n.WalkTime += dt;
            float midX = (claspRoseX + ClaspShirleyX) / 2, midZ = (claspRoseZ + ClaspShirleyZ) / 2;
            for (int i = 0; i < claspFollowers.Length; i++) {
                Resident f = claspFollowers[i];
                f.X = cfX0[i] + (float)((cfX1[i] - cfX0[i]) * e); f.Z = cfZ0[i] + (float)((cfZ1[i] - cfZ0[i]) * e);
                float watch = (float)Math.Atan2(f.X - midX, f.Z - midZ);   // facing the pair
                f.Yaw = TurnTo(Heading(cfX0[i], cfZ0[i], cfX1[i], cfZ1[i], watch), watch, turn);
                f.Moving = k < 1 && (Math.Abs(cfX1[i] - cfX0[i]) + Math.Abs(cfZ1[i] - cfZ0[i]) > 1f); f.WalkTime += dt;
            }
            if (k >= 1) { claspStage = 2; claspStart = now; roseYaw = claspRoseYaw; n.Yaw = claspOtherYaw; }
        }
        else if (t >= scene.Cast["Rose"].Duration(CastModel.Clasp)) EndClasp();
        DrawScene(false);
    }
    void SkipClasp() {
        Resident n = cast[claspWith];
        x = claspRoseX; z = claspRoseZ; n.X = ClaspShirleyX; n.Z = ClaspShirleyZ; roseYaw = claspRoseYaw; n.Yaw = claspOtherYaw;
        for (int i = 0; i < claspFollowers.Length; i++) {
            Resident f = claspFollowers[i]; f.X = cfX1[i]; f.Z = cfZ1[i]; f.Moving = false;
            f.Yaw = (float)Math.Atan2(f.X - (claspRoseX + ClaspShirleyX) / 2, f.Z - (claspRoseZ + ClaspShirleyZ) / 2);
        }
        EndClasp();
    }
    void EndClasp() {
        int id = claspWith; bool chat = claspThenChat;
        claspStage = 0; claspWith = -1; claspThenChat = false;
        FinishGreet(id);
        if (chat) { eHeld = true; composing = true; StartModel(); if (input.Enabled) input.Focus(); }
        RefreshUI();
    }

    // Scripted lines use the same X paging as companion dialogue.
    void Narrate(string label, string text) { narratorLabel = label; Say(Narrator, text); }

    bool Here(Resident n) { return n.Map == mapId; }
    void Join(Resident n) {
        if (n.InParty) return;
        n.InParty = true; party.Add(n); n.Map = mapId;
        ShowCaption(n.Name + " joins the party");
    }

    // ---- exits ----
    Exit DoorHere() {
        foreach (var e in exits) {
            if (e.From != mapId || e.Polys != null) continue;
            float dx = x - e.X, dz = z - e.Z;
            if (dx * dx + dz * dz <= e.Radius * e.Radius) return e;
        }
        return null;
    }
    Exit EdgeUnder(float px, float pz) {
        float y; int poly = scene.PolyAt(px, pz, out y);
        if (poly < 0) return null;
        foreach (var e in exits) if (e.From == mapId && e.Polys != null && Array.IndexOf(e.Polys, poly) >= 0) return e;
        return null;
    }
    // Lay the trail out behind Rose so the party arrives in single file.
    void LineUpParty() {
        trail.Clear();
        float bx = (float)Math.Sin(roseYaw), bz = (float)Math.Cos(roseYaw);   // "behind" = opposite of facing
        scene.Select(mapId);
        for (int i = 1; i <= party.Count + 1; i++) {
            PointF behind = new PointF(x + bx*FollowGap*i, z + bz*FollowGap*i);
            float floor; if (scene.PolyAt(behind.X,behind.Y,out floor)<0) break;
            trail.Insert(0,behind);
        }
        trail.Add(new PointF(x, z));
        foreach (var p in party) p.Map = mapId;
        UpdateFollowers(0);
    }
    void Travel(Exit e) {
        if (e.From == Hut) Join(cast[ZiegId]);                           // Zieg joins as Rose leaves the shack
        Cancel(); active = -1; ClearSpeech(); input.Clear(); ActiveControl = null;
        mapId = e.To; x = e.ToX; z = e.ToZ; roseYaw = e.ToYaw;
        ResetEncounter();
        bool hurt = false; foreach (var k in partyHp.Keys) if (!k.Contains("#")) hurt = true;
        int potions; bag.TryGetValue("Healing Potion", out potions);
        if (mapId == Hut && (hurt || potions < 5)) { RestoreParty(); ShowCaption("The party rests in the shack"); }
        LineUpParty();
        if (caption != "The party rests in the shack" || clock.Elapsed.TotalSeconds > captionUntil) ShowCaption(MapName(mapId));
        Runtime.Log("Entered map " + mapId + " (" + MapName(mapId) + ")");
        DrawScene(false); RefreshUI();
    }

    // ---- follow the leader ----
    void UpdateFollowers(double dt) {
        if (trail.Count == 0 || Math.Abs(trail[trail.Count - 1].X - x) + Math.Abs(trail[trail.Count - 1].Y - z) > 1.5f)
            trail.Add(new PointF(x, z));
        for (int i = 0; i < party.Count; i++) {
            Resident f = party[i]; if (active >= 0 && cast[active] == f) continue;
            PointF p = AlongTrail(FollowGap * (i + 1));
            float dx = p.X - f.X, dz = p.Y - f.Z, d = (float)Math.Sqrt(dx * dx + dz * dz);
            // Walk toward their place in the line at up to 1.4x Rose's speed (so a new member catches up on foot);
            // snap only on arriving in a map (dt == 0) or if they have fallen far behind.
            float step = (float)(WalkSpeed(mapId) * 1.4 * dt);
            if (dt <= 0 || d > 160f || d <= step) { f.X = p.X; f.Z = p.Y; }
            else { f.X += dx / d * step; f.Z += dz / d * step; }
            float floor;
            if (scene.PolyAt(f.X,f.Z,out floor)<0) { f.X=p.X; f.Z=p.Y; }
            f.Moving = d > 0.3f && dt > 0;
            if (f.Moving) { f.Yaw = (float)Math.Atan2(-dx, -dz); f.WalkTime += dt; }
        }
        // keep only as much trail as the last follower needs
        float need = FollowGap * (party.Count + 1) + 20, sum = 0;
        for (int i = trail.Count - 1; i > 0; i--) {
            sum += Dist(trail[i], trail[i - 1]);
            if (sum > need && i > 1) { trail.RemoveRange(0, i - 1); break; }
        }
    }
    PointF AlongTrail(float distance) {
        float left = distance;
        for (int i = trail.Count - 1; i > 0; i--) {
            float seg = Dist(trail[i], trail[i - 1]);
            if (seg >= left && seg > 0) {
                float t = left / seg;
                return new PointF(trail[i].X + (trail[i - 1].X - trail[i].X) * t, trail[i].Y + (trail[i - 1].Y - trail[i].Y) * t);
            }
            left -= seg;
        }
        return trail[0];
    }
    static float Dist(PointF a, PointF b) { float dx = a.X - b.X, dy = a.Y - b.Y; return (float)Math.Sqrt(dx * dx + dy * dy); }

    // ---- the axe and the tree ----
    bool NearAxe() { return mapId == Hut && !hasAxe && Near(AxeX, AxeZ, 45); }
    bool NearTree() { return mapId == Ravine && treeState == 0 && Near(ChopX, ChopZ, 40); }
    bool Near(float px, float pz, float r) { float dx = x - px, dz = z - pz; return dx * dx + dz * dz <= r * r; }
    void UseAxeSpot() {
        hasAxe = true;
        Narrate("Rose", "An old wood axe. This could be useful.");
    }
    void UseTree() {
        if (!hasAxe) {
            if (cast[ZiegId].InParty) Narrate("Zieg", "If we brought that tree down, it would bridge the gap. We'd need an axe.");
            else Narrate("Rose", "That tree could bridge the gap, if I had an axe.");
            return;
        }
        roseYaw = (float)Math.Atan2(x - TreeX, z - TreeZ);
        treeState = 1; treeStart = clock.Elapsed.TotalSeconds;
        Narrate("Rose", "There. That should bridge the gap.");
    }

    void LayoutUi() {
        float zoom = Math.Min(view.ClientSize.Width / (float)Field.W, view.ClientSize.Height / (float)Field.H);
        int w = (int)(Field.W * zoom), h = (int)(Field.H * zoom);
        if (w < 100 || h < 100) return;
        int left = (view.ClientSize.Width - w) / 2, bottom = (view.ClientSize.Height + h) / 2;
        int inset = Math.Max(8, w / 48);
        hint.SetBounds(left + inset, bottom - inset - 26, w - 2 * inset, 26);
        strip.SetBounds(left + inset, bottom - inset - 34, w - 2 * inset, 34);
        prompt.SetBounds(10, 6, 52, 22);
        cue.SetBounds(strip.Width - 250, 6, 240, 22);
        input.SetBounds(64, 8, strip.Width - 64 - 256, 22);
    }
    int Nearest() {
        int id = -1; float best = 65 * 65;
        for (int i = 0; i < cast.Length; i++) {
            Resident n = cast[i]; if (!OnField(n)) continue;
            float dx = x - n.X, dz = z - n.Z, d = dx * dx + dz * dz;
            if (d <= best) { best = d; id = i; }
        }
        return id;
    }
    void RefreshUI() {
        int near = Nearest(); strip.Visible = composing && title == null; hint.Visible = !composing && battle == null && menu == null && swirlStart < 0 && title == null && !ShackFading(clock.Elapsed.TotalSeconds);
        Exit door = DoorHere();
        string keyX = Bindings.Label(Bindings.Confirm), keyE = Bindings.Label(Bindings.Chat);
        hint.Text = speaker == Narrator ? keyX + "   Continue / close" :
            active >= 0 ? (waiting ? "Waiting for reply…" : keyX + "   Continue / close   ·   " + keyE + "   Chat with "+Listener.Name) :
            door != null ? keyX + "   " + door.Label :
            NearAxe() ? keyX + "   Take the axe" :
            NearTree() ? (hasAxe ? keyX + "   Fell the tree" : keyX + "   Look at the tree") :
            near == RecruitId && menuArt != null ? keyX + "   Buy supplies   ·   " + keyE + "   AI chat" :
            near >= 0 ? keyX + "   Speak with " + cast[near].Name + "   ·   " + keyE + "   AI chat" :
            WalkLabel() + "   Walk   ·   " + Bindings.Label(Bindings.Back) + "   Menu   ·   F4   Encounters " + (encountersOn ? "on" : "off") + "   ·   F2   Reset   ·   F3   Report";
        input.Enabled = composing && active >= 0 && ready && pending == null;
        cue.Text = !ready ? lastStatus : pending != null ? "Listening…   ·   Esc  Close" : "Enter  Send   ·   Esc  Back";
        if (intro != null) { hint.Text = Bindings.Label(Bindings.Confirm) + "   Skip"; hint.Visible = !intro.Skipping; }
        else if (claspStage > 0) { hint.Text = Bindings.Label(Bindings.Confirm) + "   Skip"; hint.Visible = true; }
        else if (tending > 0 && speaker < 0) hint.Visible = false;   // between the opening's lines
    }
    // "WASD / arrows" by default; otherwise the four walking keys as they're bound
    static string WalkLabel() {
        int[] dirs = { Bindings.Up, Bindings.Left, Bindings.Down, Bindings.Right };
        Keys[] arrowKeys = { Keys.Up, Keys.Left, Keys.Down, Keys.Right };
        string[] labels = new string[4]; bool single = true, arrows = true, shown = false;
        for (int j = 0; j < 4; j++) {
            labels[j] = Bindings.Label(dirs[j]); if (labels[j].Length != 1) single = false;
            if (Bindings.Action(arrowKeys[j]) != dirs[j]) arrows = false;
            if (labels[j] == Bindings.KeyName(arrowKeys[j])) shown = true;
        }
        string joined = string.Join(single ? "" : " ", labels);
        return arrows && !shown ? joined + " / arrows" : joined;
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keys) {
        bool swirling = clock.Elapsed.TotalSeconds - swirlStart < SwirlTime + 0.5;
        if (keys==Keys.F6 && (battle!=null || menu!=null || (title==null && intro==null && !swirling))) {
            if ((msg.LParam.ToInt64() & (1L<<30))==0) {
                enhancedGraphics=!enhancedGraphics;
                if (battle!=null) battle.Enhanced=enhancedGraphics;
                scene.Enhanced=enhancedGraphics;
                Runtime.Log("Graphics: "+(enhancedGraphics ? "enhanced 768x512" : "classic 384x256"));
                if (battle==null && menu==null) DrawScene(false);
            }
            return true;
        }
        if (keys == Keys.F3) { Process.Start("notepad.exe", "\"" + Runtime.Report + "\""); return true; }
        if (intro != null) {
            if ((keys & Keys.Modifiers) != 0) return base.ProcessCmdKey(ref msg, keys);
            intro.Key(keys, (msg.LParam.ToInt64() & (1L << 30)) != 0); RefreshUI(); return true;
        }
        if (title != null) {
            if ((keys & Keys.Modifiers) != 0) return base.ProcessCmdKey(ref msg, keys);   // Alt+F4 and the like still work
            title.Key(keys, (msg.LParam.ToInt64() & (1L << 30)) != 0); return true;       // bit 30: auto-repeat
        }
        if (menu != null) {
            if ((keys & Keys.Modifiers) != 0) return base.ProcessCmdKey(ref msg, keys);
            menu.Key(keys, (msg.LParam.ToInt64() & (1L << 30)) != 0); return true;
        }
        if (keys == Keys.F2) { ResetRoom(); return true; }
        if (battle != null) { battle.Key(keys, (msg.LParam.ToInt64() & (1L << 30)) != 0); return true; }   // bit 30: auto-repeat
        if (swirlStart > 0) return true;
        if (keys == Keys.F4 && active < 0) { encountersOn = !encountersOn; ResetEncounter(); ShowCaption("Encounters " + (encountersOn ? "on" : "off")); RefreshUI(); return true; }
        bool repeat = (msg.LParam.ToInt64() & (1L << 30)) != 0;
        if (composing) {
            if (eHeld && Bindings.Is(Bindings.Chat, keys)) return true;
            if (keys == Keys.Escape) {
                composing = false; input.Clear(); ActiveControl = null; RefreshUI(); return true;
            }
            if (keys == Keys.Enter) { if (input.Enabled && !repeat) Submit(); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }
        int act = Bindings.Action(keys);
        if (melding != null) return true;   // someone is joining: a moment
        if (tending > 0 && (speaker < 0 || (tending != 1 && tending != 4))) return true;   // the opening plays out; its lines page as usual
        if (claspStage > 0) {   // the forearm clasp is playing: Confirm or Back skips to the greeting
            if (!repeat && (act == Bindings.Confirm || act == Bindings.Back)) SkipClasp();
            return true;
        }
        if (act == Bindings.Back && speaker >= 0) { CloseConversation(); return true; }
        if (act == Bindings.Back && active < 0 && !repeat && menuArt != null) { OpenMenu(); return true; }   // the game's Triangle
        if (act == Bindings.Confirm) {
            if (repeat) return true;
            if (speaker >= 0) { Advance(); return true; }
            Exit door = DoorHere();
            if (door != null) { if (door.From == Hut && !cast[ZiegId].InParty) Meld(cast[ZiegId], door); else Travel(door); }
            else if (NearAxe()) UseAxeSpot();
            else if (NearTree()) UseTree();
            else if (Nearest() == RecruitId && menuArt != null) OpenMenu(true);
            else if (Nearest() >= 0) Greet(Nearest());
            RefreshUI(); return true;
        }
        if (act == Bindings.Chat) {
            if (repeat || speaker == Narrator || waiting) return true;
            if (active < 0) {
                int id = Nearest(); if (id < 0) return true;
                if (Greet(id)) { claspThenChat = true; return true; }   // the chat box opens once the clasp is done
            }
            eHeld = true; composing = true; RefreshUI(); StartModel(); if (input.Enabled) input.Focus(); return true;
        }
        if (active < 0 && ((act >= Bindings.Up && act <= Bindings.Right) || keys == Keys.Up || keys == Keys.Down || keys == Keys.Left || keys == Keys.Right)) return true;
        return base.ProcessCmdKey(ref msg, keys);
    }
    static bool Down(Keys k) { return (GetAsyncKeyState((int)k) & 0x8000) != 0; }
    static bool Held(int action) { return Bindings.Held(action, Down); }
    // Rose can stand on the floor, away from people who aren't following her, and on screen
    // (except on the floor polygons that lead off the edge to another map).
    bool CanStand(float xx, float zz) {
        foreach (var n in cast) {
            if (!Here(n) || n.InParty) continue; float dx = xx - n.X, dz = zz - n.Z;
            if (dx * dx + dz * dz <= 18 * 18) return false;
        }
        float y;
        if (scene.PolyAt(xx, zz, out y) < 0) return false;
        return EdgeUnder(xx, zz) != null || scene.OnScreen(xx, zz, 4f);
    }
    void TickScene() {
        double now = clock.Elapsed.TotalSeconds, frameGap = now - previousTick, dt = Math.Min(.08, frameGap); previousTick = now;
        if (closing) return;
        TickStandDown(now);   // runs while minimised, in battles and in menus too
        if (WindowState == FormWindowState.Minimized) return;
        if (!Held(Bindings.Chat)) eHeld = false;
        if (intro != null) {
            intro.Tick(now); intro.Draw(); Present(intro.Pixels);
            if (intro.Done) { intro.Dispose(); intro = null; TrimMemory(); RefreshUI(); }
            return;
        }
        if (title != null) {
            title.Tick(now); title.Draw(); Present(title.Pixels);
            if (title.Done) {
                int slot = title.LoadSlot; title = null; TrimMemory();
                double hold = slot < 0 ? NewGameHold : ContinueHold, fade = slot < 0 ? NewGameFade : ContinueFade;
                FadeFieldIn(hold, fade);   // dark from the very first frame drawn while the map is set up...
                if (slot < 0 || !LoadGame(slot)) { hold = NewGameHold; fade = NewGameFade; NewGame(); ResetRoom(); }
                FadeFieldIn(hold, fade);   // ...and the fade itself starts once it's ready
                captionUntil = clock.Elapsed.TotalSeconds + ShackHold + ShackFadeIn + 1.0;   // the caption stays up a moment after
                eHeld = true; previousTick = clock.Elapsed.TotalSeconds; RefreshUI();
            }
            return;
        }
        if (swirlStart > 0) {
            if (now - swirlStart >= SwirlTime) StartBattle(); else { DrawSwirl(now - swirlStart); return; }
        }
        playTime += dt; progress["#time"] = (int)playTime;   // the game's clock runs in battles and menus too
        if (battle != null) {
            battle.Tick(now); battle.Draw(); Present(battle.Pixels);
            if (battle.Finished) EndBattle();
            return;
        }
        if (menu != null) {
            menu.Tick(now); menu.Draw(); Present(menu.DisplayPixels(enhancedGraphics));
            if (menu.Done) { menu = null; menuParty = null; previousTick = clock.Elapsed.TotalSeconds; eHeld = true; DrawScene(false); RefreshUI(); }
            return;
        }
        scene.Select(mapId);
        if (ShackFading(now) && frameGap > FadeStep) shackFadeStart += frameGap - FadeStep;   // a slow frame doesn't eat the fade
        if (claspStage > 0) { TickClasp(now, dt); return; }
        if (melding != null) { TickMeld(now, dt); return; }
        if (tending == 1) TickOpening(now);
        if (tending >= 2) TickTending(now, dt);
        int wasNear = Nearest(); Exit wasDoor = DoorHere(); bool wasAxe = NearAxe(), wasTree = NearTree(), moving = false;
        if (active < 0 && speaker != Narrator && ContainsFocus) {
            int dx = (Held(Bindings.Right) ? 1 : 0) - (Held(Bindings.Left) ? 1 : 0);
            int dz = (Held(Bindings.Up) ? 1 : 0) - (Held(Bindings.Down) ? 1 : 0);
            if (tending == 0 && (dx != 0 || dz != 0)) {
                float distance = (float)(dt * WalkSpeed(mapId) / Math.Sqrt(dx * dx + dz * dz));
                float nextX = x + dx * distance, nextZ = z + dz * distance;
                if (CanStand(nextX, nextZ)) { x = nextX; z = nextZ; moving = true; }
                else if (dx != 0 && CanStand(nextX, z)) { x = nextX; moving = true; }
                else if (dz != 0 && CanStand(x, nextZ)) { z = nextZ; moving = true; }
                roseYaw = (float)Math.Atan2(-dx, -dz);
            }
        }
        if (moving) {
            walkTime += dt;
            Exit edge = EdgeUnder(x, z);
            if (edge != null) { Travel(edge); return; }
        }
        UpdateFollowers(dt);
        if (active >= 0) { if (tending == 0) FaceEachOther(cast[active]); }
        else if (tending == 0) {
            int nearest = Nearest();
            if (nearest >= 0 && !cast[nearest].InParty) {
                Resident n = cast[nearest]; double target = Math.Atan2(n.X - x, n.Z - z);
                double delta = Math.Atan2(Math.Sin(target - n.Yaw), Math.Cos(target - n.Yaw));
                n.Yaw += (float)Math.Max(-dt * 3, Math.Min(dt * 3, delta));
            }
        }
        if (treeState == 1 && now - treeStart > scene.Cast["Tree"].Duration(CastModel.Talk)) { treeState = 2; treeStart = now; }
        DrawScene(moving);
        if (moving) StepEncounter(dt);
        if (wasNear != Nearest() || wasDoor != DoorHere() || wasAxe != NearAxe() || wasTree != NearTree()) RefreshUI();
    }
    async void Submit() {
        string q = input.Text.Trim(); if (q.Length == 0 || active < 0 || !ready || pending != null) return;
        int serial = ++sequence; var cancel = new CancellationTokenSource(); pending = cancel;
        var withRose = new List<string>();
        foreach (var n in cast) if (n != Listener && Here(n)) withRose.Add(n.Name + (n.InParty ? " (travelling with Rose)" : ""));
        string where = " You are at " + MapName(mapId).ToLowerInvariant() + " near the shack on the prairie." +
            (withRose.Count > 0 ? " Also here: " + string.Join(", ", withRose.ToArray()) + "." : "") +
            (Listener.InParty ? " You are travelling with Rose." : "") +
            (cheekDone && Listener == cast[ZiegId] ? " A little while ago you bandaged a cut on Rose's shin and asked if it still hurt; she said she was fine. Then she laid her hand on your cheek and told you there would be time later for all the things the two of you haven't said. You haven't spoken of it since; you keep it close and don't press her." : "") +
            (Listener == cast[ArthurId] ? (Sparred ? " Rose and her companions have already stood five rounds against you; they have your respect, and you wish them well." :
                " When this conversation ends you will spar with them; say so plainly if they ask.") : "") +
            (Tending(Listener) ? " Right now Rose is sitting on the stool in the shack and you are kneeling in front of her, bandaging a shallow cut on her shin from the last skirmish. It is only a small wound." : "");
        var messages = new List<Runtime.Message>();
        messages.Add(new Runtime.Message("system", Listener.Role + where + " Speak to Rose during the Dragon Campaign. You know each other well: never introduce yourself, and don't address anyone by name, since every line is already shown with the speaker's name. Keep it understated. This is an imagined prequel scene. Speak as a person with a moment to spare. Respond to the words she actually says. Do not refer to the future, invent quests, or speak for Rose. Answer in one or two short sentences."));
        messages.AddRange(history); var question = new Runtime.Message("user", q); messages.Add(question);
        composing = false; ActiveControl = null; input.Clear(); Say(RoseSpeaker, q); roseTalkStart = clock.Elapsed.TotalSeconds; waiting = true; RefreshUI();
        try {
            string reply = await Task.Run(() => runtime.Reply(messages, cancel.Token));
            if (closing || serial != sequence) return;
            var h = history; h.Add(question); h.Add(new Runtime.Message("assistant", reply));
            while (h.Count > 8) h.RemoveRange(0, 2);
            waiting = false; Say(active, reply);
            replyTalkStart = clock.Elapsed.TotalSeconds;
        }
        catch (Exception e) {
            if (!closing && serial == sequence) {
                Runtime.Log("Dialogue failed: " + e.GetType().Name + " " + e.Message); input.Text = q; waiting = false; composing = true;
                Say(active, "(No reply. Press Enter to try again, or F3 for the report.)");
            }
        }
        finally { if (!closing && serial == sequence) { pending = null; RefreshUI(); if (input.Enabled) input.Focus(); } cancel.Dispose(); }
    }

    // ---- idle variations (Cast.bin clips 10-13, tools/idle_anim.py): look around, glance down, sway, head tilt ----
    // Each is exactly one breath of the idle with something added, so one can stand in for a whole breath, starting
    // as the idle loop comes round and handing back to it at the end. Whether a breath gets one, and which, comes from
    // a hash of who it is and which breath it is: everyone fidgets at their own times, about one breath in three,
    // never two breaths running, and never in the first breath after they stop walking, talking or gesturing (so a
    // variation always starts from the idle's own first frame). In a conversation, the two talking only glance down
    // or shift their weight: looking away or tilting the head mid-sentence reads as not listening.
    const int IdleLook = 10, IdleGlance = 11, IdleSway = 12, IdleTilt = 13, IdleChance = 35, RoseSeed = 101;
    static readonly int[] IdleVariations = { IdleLook, IdleGlance, IdleSway, IdleTilt };
    double roseStillSince; double[] stillSince;
    bool Conversing { get { return active >= 0 || speaker >= 0 || composing; } }
    static int IdleHash(int seed, long breath) {
        unchecked {
            uint h = (uint)seed * 2654435761u ^ (uint)breath * 2246822519u ^ (uint)(breath >> 32);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (int)(h & 0x7fffffff);
        }
    }
    static int IdleClip(CastModel m, int seed, double t, double since, bool listening, out double clipTime) {
        clipTime = t;
        double length = m.Duration(CastModel.Idle);
        if (length <= 0 || !m.Clips.ContainsKey(IdleLook)) return CastModel.Idle;
        long breath = (long)Math.Floor(t / length); double start = breath * length;
        if (start < since) return CastModel.Idle;                            // only just stopped: let a breath come round
        int h = IdleHash(seed, breath);
        if (h % 100 >= IdleChance || IdleHash(seed, breath - 1) % 100 < IdleChance) return CastModel.Idle;
        int role = IdleVariations[(h / 100) % IdleVariations.Length];
        if (listening && (role == IdleLook || role == IdleTilt)) return CastModel.Idle;
        if (!m.Clips.ContainsKey(role)) return CastModel.Idle;
        clipTime = t - start; return role;
    }
    void DrawScene(bool walking) {
        double now = clock.Elapsed.TotalSeconds;
        scene.Begin(mapId,x,z);
        // Idle is the game's base stand (slot 1). A talk gesture plays exactly once when a line starts, then back to idle.
        CastModel rose = scene.Cast["Rose"];
        double rt = now - roseTalkStart;
        bool roseIdling = false;
        if (tending == 1) {
            if (rt >= 0 && rt < rose.Duration(CastModel.SeatedTalk)) scene.Draw(rose, x, z, roseYaw, CastModel.SeatedTalk, rt, true, float.NaN);
            else scene.Draw(rose, x, z, roseYaw, CastModel.Tend, now);
        }
        else if (tending == 2) {
            if (now - riseStart < RoseRiseDelay) scene.Draw(rose, x, z, roseYaw, CastModel.Tend, now);
            else scene.Draw(rose, x, z, roseYaw, CastModel.Rise, now - riseStart - RoseRiseDelay, true, float.NaN);
        }
        else if (tending == 3) scene.Draw(rose, x, z, roseYaw, CastModel.Walk, walkTime);
        else if (tending == 4) scene.Draw(rose, x, z, roseYaw, CastModel.Reach, now - cheekStart, true, float.NaN);
        else if (tending == 5) scene.Draw(rose, x, z, roseYaw, CastModel.Release, now - cheekStart, true, float.NaN);
        else if (claspStage == 2) scene.Draw(rose, x, z, roseYaw, CastModel.Clasp, now - claspStart, true, float.NaN);
        else if (claspStage == 1) scene.Draw(rose, x, z, roseYaw, CastModel.Walk, walkTime);
        else if (rt >= 0 && rt < rose.Duration(CastModel.Talk)) scene.Draw(rose, x, z, roseYaw, CastModel.Talk, rt);
        else if (walking) scene.Draw(rose, x, z, roseYaw, CastModel.Walk, walkTime);
        else {
            double roseIdleT; int roseIdle = IdleClip(rose, RoseSeed, now, roseStillSince, Conversing, out roseIdleT);
            scene.Draw(rose, x, z, roseYaw, roseIdle, roseIdleT); roseIdling = true;
        }
        if (!roseIdling) roseStillSince = now;
        if (stillSince == null || stillSince.Length != cast.Length) stillSince = new double[cast.Length];
        for (int id = 0; id < cast.Length; id++) {
            Resident n = cast[id]; if (!OnField(n)) continue;
            CastModel m = scene.Cast[n.Model];
            double nt = now - replyTalkStart, npcClock = now + id * 0.37;
            bool npcIdling = false;
            if (n == melding) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Walk, n.WalkTime);           // walking into Rose
            else if (id == ZiegId && tending == 1) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Tend, now);   // working through the talk too
            else if (id == ZiegId && tending == 4) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Reach, now - cheekStart, true, float.NaN);
            else if (id == ZiegId && tending == 5) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Release, now - cheekStart, true, float.NaN);
            else if (id == ZiegId && tending >= 2 && now - riseStart < m.Duration(CastModel.Rise)) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Rise, now - riseStart, true, float.NaN);
            else if (claspStage == 2 && id == claspWith) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Clasp, now - claspStart, true, float.NaN);
            else if (claspStage == 1 && id == claspWith) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Walk, n.WalkTime);
            else if (active == id && nt >= 0 && nt < m.Duration(CastModel.Talk)) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Talk, nt);
            else if (n.InParty && n.Moving && m.Clips.ContainsKey(CastModel.Walk)) scene.Draw(m, n.X, n.Z, n.Yaw, CastModel.Walk, n.WalkTime);
            else {
                double npcIdleT; int npcIdle = IdleClip(m, id, npcClock, stillSince[id], Conversing && (active == id || speaker == id), out npcIdleT);
                scene.Draw(m, n.X, n.Z, n.Yaw, npcIdle, npcIdleT); npcIdling = true;
            }
            if (!npcIdling) stillSince[id] = npcClock;
        }
        if (mapId == Ravine) {
            CastModel tree = scene.Cast["Tree"];
            if (treeState == 0) scene.Draw(tree, TreeX, TreeZ, 0f, CastModel.Idle, now, false, TreeY);
            else if (treeState == 1) scene.Draw(tree, TreeX, TreeZ, 0f, CastModel.Talk, now - treeStart, true, TreeY);
            else scene.Draw(tree, TreeX, TreeZ, 0f, CastModel.Action, now - treeStart, true, TreeY);
        }
        if (scene.Enhanced) {   // overlays at 384 x 256, scaled up over the 768 x 512 frame as the battle HUD is
            for (int q = 0; q < overlayBlack.Length; q++) { overlayBlack[q] = unchecked((int)0xff000000); overlayWhite[q] = -1; }
            DrawFieldOverlay(overlayBlack, now, rose); DrawFieldOverlay(overlayWhite, now, rose);
            for (int q = 0; q < overlayBlack.Length; q++) {
                int black = overlayBlack[q], white = overlayWhite[q];
                int alpha = Math.Max(0, Math.Min(255, 255 - ((white & 255) - (black & 255))));
                alpha = Math.Max(alpha, Math.Max((black >> 16) & 255, Math.Max((black >> 8) & 255, black & 255)));
                overlayBlack[q] = (alpha << 24) | (black & 0xffffff);
            }
            InterfaceScaler.Draw2x(overlayBlack, scene.Frame);
        }
        else DrawFieldOverlay(scene.Pixels, now, rose);
        if (ShackFading(now)) {
            double k = Math.Max(0, Math.Min(1, (now - shackFadeStart - ShackHold) / ShackFadeIn));
            Darken(scene.Frame, k * k * (3 - 2 * k));   // in from the title's black, eased at both ends
        }
        else if (hintAfterFade) { hintAfterFade = false; RefreshUI(); }
        Present(scene.Frame);
    }
    // Markers, icons, the caption and the speech box, at 384 x 256 (Classic: straight onto the frame).
    void DrawFieldOverlay(int[] px, double now, CastModel rose) {
        // Spinning red markers over every way out of this map; the '!' over things Rose can use.
        foreach (var e in exits) if (e.From == mapId) ui.Marker(px, e.Marker.X-scene.ScrollX, e.Marker.Y-scene.ScrollY, (int)(now * 12));
        EncounterScene encounter;
        bool hostile = encountersOn && battleData.Scenes.TryGetValue(mapId,out encounter) && encounter.Rate > 0;
        PointF head = scene.Project(x,scene.Height(x,z)-rose.HeadHeight*scene.ActorScale*(tending == 1 ? 0.8f : 1f),z);   // lower while she's seated
        ui.DrawMarker(px,head.X,Math.Max(16f,head.Y-3f),(int)(now*12),
                      EncounterColour(hostile,encounterMeter,encounterAt));
        if (NearAxe()) { PointF p = scene.Project(AxeX, -50f, AxeZ); ui.Icon(px, p.X, p.Y); }
        if (NearTree()) { PointF p = scene.Project(TreeX, TreeY - 150f, TreeZ); ui.Icon(px, p.X, p.Y); }
        ui.BackgroundKeep = mapId == Hut ? 0.5f : 0.30f;   // outdoors the scene is brighter, so the box lets less through
        if (now < captionUntil) ui.Caption(px, caption);
        if (speaker >= 0) DrawSpeech(px, now);
    }
    static void Darken(int[] px, double k) {
        int s = (int)(Math.Max(0, Math.Min(1, k)) * 256);
        for (int i = 0; i < px.Length; i++) {
            int c = px[i];
            px[i] = unchecked((int)0xff000000) | ((((c >> 16) & 255) * s >> 8) << 16) | ((((c >> 8) & 255) * s >> 8) << 8) | ((c & 255) * s >> 8);
        }
    }
    void Present(int[] px) {
        Bitmap target = px.Length==battleFrame.Width*battleFrame.Height ? battleFrame : frame;
        var bits = target.LockBits(new Rectangle(0, 0, target.Width, target.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, frame.PixelFormat);
        try { System.Runtime.InteropServices.Marshal.Copy(px, 0, bits.Scan0, px.Length); }
        finally { target.UnlockBits(bits); }
        if (view.Image!=target) view.Image=target;
        view.Invalidate();
    }

    // Speech boxes use the game's own font, frame and arrow (Ui.bin, extracted from the disc).
    void DrawSpeech(int[] px, double now) {
        float ax, az; string label;
        if (speaker == RoseSpeaker) { ax = x; az = z; label = "Rose"; }
        else if (speaker == Narrator) {
            Resident zieg = cast[ZiegId];
            if (narratorLabel == "Zieg" && OnField(zieg)) { ax = zieg.X; az = zieg.Z; } else { ax = x; az = z; }
            label = narratorLabel;
        }
        else { ax = cast[speaker].X; az = cast[speaker].Z; label = cast[speaker].Model; }
        int total = ui.Normalize(speech).Length;
        int shown = Math.Min(total, (int)((now - speechStart) * 45) + 1);
        bool done = shown >= total;
        // The red 'next' arrow animates once a line has finished typing; while Rose waits for an answer it stays hidden.
        int arrowStep = done && speaker != RoseSpeaker ? (int)(now * 10) : -1;
        float y = scene.Height(ax, az);
        string model = speaker == Narrator ? (narratorLabel == "Zieg" ? "Zieg" : "Rose") : speaker == RoseSpeaker ? "Rose" : cast[speaker].Model;
        PointF head = scene.Project(ax, y - scene.Cast[model].HeadHeight*scene.ActorScale - 5f, az), feet = scene.Project(ax, y + 6f, az);
        ui.Speech(px, label, speech, head.X, head.Y, feet.Y, shown, arrowStep);
    }

    protected override void Dispose(bool disposing) {
        if (disposing) { MenuSounds.Dispose(); if (intro != null) { intro.Dispose(); intro = null; } animator.Dispose(); view.Image = null; frame.Dispose(); battleFrame.Dispose(); }
        base.Dispose(disposing);
    }
}
