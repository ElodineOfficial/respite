# The Shack — Dragon Campaign — Old Guard 4.23.7

Personal test scene. Run `Launch-Shack.bat` (Windows 10/11 x64; it compiles the app with the built-in .NET 4 compiler and writes `Shack-Report.txt`).

## The disc boots, in 4.23.7

Battles still play exactly as in 4.23.5. Behind the scenes, the recompiled game now runs from your Disc 4 up to its own title screen, drawn by its own code.

**What runs:**
- the logo, the intro background and the Legend of Dragoon title with its animated eye;
- the New Game / Continue / Option menu. Continue is greyed because there's no memory card.

Scripted button presses drive it. New Game loads the field code, and the game asks to **insert Disc 1**: a new game starts on Disc 1, and only Disc 4 is here.

**Added:**
- every remaining overlay (title, field, world map and the rest), recompiled: about 3,100 functions in all;
- a software graphics chip;
- the BIOS string routines;
- memory card answers;
- the controller.

**The plan, with your end goal in it:** the app gets two branches on the same engine. "New Game" runs the disc as it is. "Old Guard" (this campaign) runs the same original logic with Zieg, Rose and Shirley. The next steps are getting into a battle, then putting the engine inside the app. `research/battle/README.md` has the details.

## Porting the whole battle, started in 4.23.6

Battles play exactly as in 4.23.5. This release is the groundwork for running the entire battle from the disc's own code, drawn by the game itself.

**What's done:**
- **The whole battle program is recompiled.** `research/battle/recompile_battle.py` translates MAIN, BTTL and the battle overlays from your disc into C#: about 2,340 functions, 140,000 instructions. It compiles in about 1.5 seconds. The camera tests pass unchanged against it.
- **A bring-up host** runs the game from its real entry point, with a PlayStation underneath. The host supplies:
  - the BIOS calls the game makes;
  - interrupts;
  - DMA;
  - a CD drive that reads your disc image;
  - the GPU's ports and VRAM;
  - the sound chip's registers.

  The game gets through its hardware set-up and runs its main loop at 60 frames a second.

**Where it stops:** just before its first file load. `research/battle/README.md` has the details and the plan.

**App change:** `app/Psx.cs` gains the hooks the whole program needs: routing calls by address, BIOS calls, hardware registers and interrupt points. The current app doesn't use them yet.

## The game's own battle camera, in 4.23.5

Battles now run the original camera. The hand-written camera is gone.

**What runs.** These are all the game's own, from your Disc 4:
- **The camera script** (DRGN1 file 401), on a one-to-one port of the game's script interpreter (MAIN 0x80015f6c, `app/ScriptVm.cs`).
- **The camera code itself.** BTTL's camera and everything it calls were translated from the disc's machine code, one C# method per original function (`app/PsxCode.g.cs`, made by `research/battle/recompile.py`). It runs on a small PlayStation machine (`app/Psx.cs`: memory, registers and the geometry coprocessor).
- **The stage's camera records** (S_BTLD), and the random numbers that pick the opening and the preset.

Severed Chains isn't used anywhere in it: every function slot, address and table the port uses was read from the disc's own code.

**What you'll see.** Every shot is now the game's:
- the openings, and the move to the battle's preset;
- attack shots 67, 68 (over the hero's shoulder, now possible on the Prairie) and 69 (no change);
- the lens zooming as the hero jumps home, and easing back;
- the Mantis's and the Crescent Bee's swing shot;
- three victory shots round the member who acted last, and three defeat shots.

The camera steps 20 times a second, as in the game. The view drawn between steps is blended, except across a cut.

**Checked.** The port was run against the disc's own code in an emulator, frame by frame:
- the camera calls alone: 1,800 random sequences, about 202,000 states;
- the script and camera together: 550 sequences, about 94,000 frames.

Every state was identical. Full battles were also run headless on all the Prairie formations, through to victory or defeat.

**Still ours.** `research/battle/README.md` has the full list. The main points:
- **Who moves.** Battle.cs still moves the combatants and asks for cameras where the party's and monsters' scripts do, so tracked shots follow our run-ins and jumps.
- **The Dragoon transformation view** is ours, placed with the game's own camera calls.
- **Heights.** The camera script measures a combatant's height from its model's parts. Battle.bin has a new `JNT0` block with each model's idle pose from the disc, which is what it measures here.
- **Lens.** It's scaled from the game's 240 lines to our 256: the same framing top to bottom, a little more at the sides.

**Also fixed.** The attack-shot rule was read the wrong way round in 4.23.4's notes. Camera 68 is for targets of size class *under* 4, which is every Prairie monster.

**Files.**
- New: `app/BattleCode.bin`, `app/BattleScripts.cs`, `app/ScriptVm.cs`, `app/Psx.cs`, `app/PsxCode.g.cs`. The launcher checks for them and compiles them in.
- Changed: `app/Battle.bin` gains the `JNT0` block at the end; nothing before it changed. `tools/export_battle.py` writes it, and `tools/export_battle_code.py` builds BattleCode.bin from your disc.

## The original battle code, isolated, in 4.23.4

The game doesn't play any differently in this version. It adds a research kit for rebuilding battles on the original code. **`research/battle/README.md`** has the details.

**What's in it.** It's taken from Disc 4 and made readable:
- the main program and battle overlays, unpacked;
- the camera system's machine code, labelled;
- the camera "director" script and the party's battle script, disassembled;
- a map of 986 battle-time functions, each checked against the disc.

**How the camera works.** The write-up traces the battle camera through its six layers:
1. the scripts that ask for camera N;
2. the director script that runs 103 camera routines;
3. the 19 camera calls;
4. a two-point state machine that keeps following combatants after a move ends;
5. the per-frame update;
6. the lens.

**Where ours differs.** The write-up lists ten differences with our `BattleCamera`, each tied to an address. The biggest:
- **Routines:** we re-typed 7 of the 103.
- **Callers:** ours decides when to move the camera; in the game, each action's own script asks.
- **Lens:** the game zooms as the hero jumps home; ours never does.
- **Endings:** the game's moves that slow to rest stop 1/frames short of their target; ours land exactly on it.
- **Victory and defeat:** the game asks for cameras 195 and 211; ours makes up its own shot.
- **Field of view:** ours shows a wider view than the game's.

The suggested next step is to port the script engine and camera one to one, and run the game's camera script as it is.

**Rebuilding.** `python research/battle/extract_battle_code.py DISC4.bin research/battle/out` regenerates everything (needs `pip install capstone`).

## Battle portraits in 4.23.3

**Portraits-4.23.3.png** shows both portraits before and after, next to Rose's.

**Shirley's white backdrop.** Miranda's portrait has a near-white backdrop: palette 8, colour 4, the same white Miranda shows. Shirley's recolour has a rule for the portrait's edges (5 pixels in from the left, the right side, the top 3 rows) that turns the edges of Miranda's hair red. That rule included colour 4, so 37 backdrop pixels had turned pink: a strip down her left side, and the gaps between strands at the top. Colour 4 is now left out of the rule, and those pixels are Miranda's white again. Nothing else in her portrait changed.

**Zieg, a little wider.** His portrait now takes in about 10% more of his picture: 26.7 × 35.6 of its pixels instead of 24 × 32. The bottom moved down to show three rows of his red collar, as Rose's and Shirley's show theirs. To keep the pixel art sharp, each portrait pixel takes the nearest picture pixel; averaging blurred it. `tools/art/zieg_battle_portrait.png` is updated, and his menu face is unchanged.

**Checked.** `export_battle.py`'s own portrait code was run on the game's portrait page. It gives Rose's portrait unchanged, Shirley's with just those 37 pixels changed, and Zieg's from the new picture, so Battle.bin matches what a rebuild would make.

## Zieg's own portrait, in 4.23.2

Zieg now has his own face in place of Dart's with the headband painted out. **Zieg-portrait-4.23.2.png** shows the old and new faces beside Rose's and Shirley's.

- **Where it comes from.** The new art came as a 944 × 1126 enlargement of pixel art. Its pixels are 19.2 × 23.3 screen pixels each, so it's 48 pixels tall and about 49 wide. Each pixel was read back from the middle of its block.
- **Menu (Menu.bin).** Zieg's 48 × 48 face is the art pixel for pixel. The extra column at the left was all backdrop and is left out. It keeps its tan backdrop.
- **Battle (Battle.bin).** The 24 × 32 portrait is cut from the same pixels, pixel for pixel and not resized. It's framed as the game frames its portraits: from the forehead to the collar, with his eyes 14 rows down, as on Dart's. The tan backdrop is white (as on Rose's and Miranda's). The backdrop is found by spreading inwards from the edges through tan pixels. The tan edge pixels where hair meets backdrop are lightened by however much backdrop they hold, so there's no tan fringe.
- **Files.** Both pictures are in `tools/art` (`zieg_menu_face.png`, `zieg_battle_portrait.png`). `export_menu.py` and `export_battle.py` use them when they're there, so a rebuild keeps them; without them, the exporters fall back to Dart's repainted faces.
- **Nothing else changed.** Only Zieg's face in Menu.bin and his portrait in Battle.bin are different.

## Fixes in 4.23.1: Shirley's face in battle

Shirley's battle model had a red smear across her nose and cheeks. It's gone. **Shirley-face-4.23.1.png** shows her head in 4.23 and 4.23.1 from the front, from the side and from below.

**The cause.** Miranda's battle model (DRGN0 4010) keeps the hair and the face in one object, the head (object 11). Both are untextured polygons, shaded from corner to corner. To make the hair red, 2.6 turned every golden colour on that object red. The face's darker skin shades (down the nose, under the eyes, along the cheeks and under the jaw) are golden enough to pass that test, so they turned red as well. They then blended into the light skin that was left alone, which made the smear.

**The fix in Battle.bin.**
- The face's 29 triangles have their skin back. That's 50 corner colours in `BShirley` (100 bytes); nothing else in the file changed.
- The original skin colours aren't kept anywhere in the build, so they're worked back from the reds. For each stored red, I took every colour that the recolour turns into exactly that red and kept the ones at the skin hue of her own face texture (27°, measured from its skin texels). Then I averaged them.
- The result is four tan shades, from (173, 117, 72) to (139, 96, 62). Each one goes back through the old recolour to the exact red that was stored. They sit among the face texture's own skin tones.

**The exporter.** In `tools/export_battle.py` the hair rule now skips the face (`SHIRLEY_FACE`: the face's triangles, named by the head's own vertex numbers). In 4.23's Battle.bin the hair and the face use separate colours, so the list could be checked against it: it picks out exactly the 29 face triangles and none of the 85 hair triangles. A rebuild from the disc gives Miranda's exact skin shades, which may differ from the reconstructed ones by a shade.

**Unchanged.** Her field model and her portraits were already right.

## Title menu sounds in 4.23

The title menu now plays the game's own menu sounds. They are rendered from the disc, not recorded or approximated.

**What the retail title plays.** The title overlay (TTLE) loads only its pictures and the logo model. It loads and starts no music, so the retail title has no music after the opening movie, and this one has none either. Its only sounds come from the game's menu-sound call (SCUS 0x80019a60, sound type 0):

- **Sound 1:** the cursor moves, including option toggles.
- **Sound 2:** confirm.
- **Sound 3:** back.

The field menus (S_ITEM) also use **sound 40** when something can't be done. Pressing a key to skip the title's fade-in plays nothing, as in the game.

**Where they play here.**
- **Menu:** Up and Down play sound 1. Choosing any item plays sound 2.
- **Continue:** moving plays 1, loading a save plays 2, Back plays 3, and choosing an empty slot plays 40.
- **Settings:** moving and toggling play 1. Confirm plays 2, and so does a key once it is bound. Back and Esc play 3. A key that can't be bound plays 40.
- **About:** leaving plays 3.

**How they're made.** The four sounds come from the menu sound bank, DRGN0 file 5739. That bank holds a sound table, an SShd header with sound-effect sequences and instrument programs, and the sample data. `tools/export_menu_sounds.py` reads the sequences and plays them through a model of the PlayStation sound chip. The model covers ADPCM decoding, the ADSR envelope generator, and the driver's own pitch, volume and pan formulas; the script's header names the code each formula comes from. The script writes 44.1 kHz stereo WAVs into `app/MenuSfx.bin`.

The cursor sound is a quick triple tick (0.2 s), confirm a bright chime (0.54 s), back a low swish (0.32 s) and "can't" a short buzz (0.18 s).

**Differences from the PlayStation.**
- Reverb is left out. It is switched on for one of the confirm sound's two layers.
- Samples are interpolated with a cubic curve rather than the chip's own 4-point table.
- Windows' sound player plays one sound at a time, so a quick new press cuts off the previous sound.

The in-game field menu is still silent. The same file and player can supply its sounds too.

**Rebuilding.** Run `python tools/export_menu_sounds.py app/MenuSfx.bin DRGN0.BIN [folder]`. With a folder, it also writes the four WAVs there to listen to. Without MenuSfx.bin the menus stay silent.

## Battle speed and camera in 4.22

Both fixes come from the retail code and data, not from estimates. **Battle-camera-4.22.gif** previews the new camera work with a Python copy of the renderer: one opening, a turn, Rose's Whip Smack and the Mantis's second attack.

**Why animations ran too fast.** The battle runs at 20 frames a second, because BTTL sets VSync mode 3. Earlier builds assumed 30. A battle model also advances only one keyframe every two frames and draws a blended frame in between (SCUS 0x80020b98). That gives 10 keyframes a second. Earlier builds played the party at 15 to 25.

- **Party moves** (idle, hit, run, guard, fall, weak, jump back, victory and dash) and all of Zieg's Dragoon moves now play at 10 keyframes a second. Rose's idle breath, for example, takes 2 seconds instead of 1.3.
- **Additions are the exception.** Around an Addition, the player script switches the model to one keyframe per frame (script call 139, wrapped around animation 16). Additions therefore play at 20 keyframes a second, two thirds of their 4.21 speed. Double Slash's two swings now take 2.0 seconds instead of 1.33, and Whip Smack's 1.2 seconds instead of 0.8. The bow shot and the Dragoon Addition use the same rate.
- **Addition timing.** The Addition timing and the button, SP and name animations count in 1/20-second battle frames. Presses still fall on the same point of each swing. The windows keep their sizes in frames, so the one-frame late grace is now 50 ms.
- **Unchanged.** Monsters already played at the game's rate. Their travel times are also unchanged.

**The camera** now comes from the game's camera script (DRGN1 file 401) and BTTL's camera code. The script places a viewpoint and a look point in world space, relative to a combatant or orbiting one, and moves them in straight, speeding-up or slowing-down moves measured in battle frames. Battle.cs ports these placements and moves in `BattleCamera`, with the script's own numbers.

- **Presets.** Each Prairie battle picks one of its four camera presets at random (presets 16, 1, 21 and 19 from S_BTLD's stage table). At every party turn the camera slows to rest on that preset over 20 frames, unless it is already within 800 units (camera 33).
- **Openings.** A battle opens with one of the Prairie's two openings. Camera 2 pans across the field at head height. Camera 3 pulls back along the field from the monsters' side. Each then cuts and eases to the preset over 40 frames. As in the game, the first turn waits until the opening finishes, about 4.6 seconds.
- **Party attacks.** Half of attacks use camera 67. It starts in front of and beside the hero as they set off, closes in over 47 frames, and at frame 41 swings in 8 frames to view the target from the party's side, framed on the monster's camera point. The other half leave the camera in place (camera 69), as the script's random choice does. When the hero heads back, the camera returns to the preset over 17 frames (camera 226).
- **Monster attacks.** A monster's plain charge leaves the camera where it is, because none of the Prairie monster scripts set one. The Mantis's and Crescent Bee's second attack requests camera 82. Half of the time that becomes a slow 80-frame swing around the monster; otherwise the camera stays put.
- **Orientation.** The retail presets view from the other side of the field than 4.21's fixed camera did. The party now stands on the right and the monsters on the left, as in the game. The backdrop painting's centre now faces the presets' average heading.
- **Not ported yet.** The victory and transformation views are not part of the ported camera work. They keep their 4.21 shots, mirrored to the presets' side of the field. Also missing: camera 68 (for large monsters, none on the Prairie), the script's slight zoom during some attacks, the orbit that plays while a battle loads, and magic cameras.

**Rebuilding.** `tools/export_battle.py` now also reads disc 4's `DRGN1.BIN`, from a sixth argument or from beside DRGN0.BIN. Battle.bin gains a `CAM0` block with the stage presets and openings, and each monster's camera point and attack-camera flag. Older Battle.bin files without that block fall back to the game's preset 0 and the first opening. The command is `python export_battle.py Battle.bin DRGN0.BIN S_BTLD.OV_ SMAP.OV_ S_ITEM.OV_ [DRGN1.BIN]`.

## Retail vendor art in 4.21

The yard Recruit opens the two-item Buy list. The shop uses the original eight panel placements from the US S_ITEM overlay at offset 0x18D98, the consumables counter (sprite 94), the two selection bars (122 and 123), and the Healing Potion and Burn Out icons (33 and 38 in the second sprite bank). The originals for the panel layout and both icons produce identical Shop.bin files from US Discs 1 and 4. The Python exporter is included under tools for reference. The Windows launcher uses the packaged assets directly.

The dimmed commands reproduce the retail command panel. This demo opens directly in Buy. Use Up/Down to select stock, X to buy and Esc to leave with the default bindings. ITEM displays selected quantity over total carried to reflect this demo's inventory rules.

## Camp supplies in 4.20

Approach the Recruit in the yard outside the shack. Confirm (X by default) opens his shop. Up and Down select an item, Confirm buys one, and Back leaves. Chat (E by default) still opens his conversation. The shop shows current gold, unit prices, and quantities in the party bag. A Healing Potion costs 5 G and restores half of one ally's maximum HP. Burn Out costs 10 G and deals 12 damage to one living enemy in this demo. Battles supply the gold for purchases.

The field item page, shop, battle item menu and saves use the same bag. The battle Items command offers carried supplies, including the existing Pellet, Spinning Gale, and Angel's Prayer drops. Pellet and Spinning Gale use the same single-target damage rule as Burn Out. Angel's Prayer revives one fallen ally at half HP. A cancelled selection, a potion at full HP, or a rejected purchase keeps the item or gold.

Each defeated Vampire Kiwi in a won encounter rolls independently for one Healing Potion at 50 percent. Successful drops appear on the results screen and are credited to the bag once. The other enemy reward rows retain their original rates. Existing saves can be used with this build.

## Performance in 4.19

Enhanced battles draw the static stage in horizontal bands using up to four CPU workers. Once the same camera repeats, both graphics modes reuse the stage colour and depth while drawing the animating characters, effects, and HUD each frame. The renderer also reuses its character pose buffer. Menus reuse their scaled image when the composed pixels match the previous image.

Median batch-average rendering time in milliseconds on the development host, optimized C# under Mono. Each case used five batches of ten draws after warm-up. The measurements exclude the Windows display, input, and AI inference.

| Enhanced render test | 4.18 | 4.19 |
| --- | ---: | ---: |
| Prairie battle, moving camera | 39.91 | 20.21 |
| Same battle, stationary camera | 40.00 | 7.27 |
| Open party menu, settled | 4.27 | 1.41 |
| Shack, two animated actors | 3.29 | 3.44 |

The Windows launcher and F6 switch work as before. The 2x battle stage cache adds about 3 MiB when used. The comparison of 108 battle and menu frames, including moving poses, fades and resolution switches, produced identical pixel hashes. The 4.18 battle pacing checks also passed.

## Battle pacing in 4.18

Enemy movement now has three stages. Each enemy reaches its target, plays its chosen attack clip, and returns home. The next action waits for the target to finish reacting. Mantis attacks A and B have 20 and 10 source poses on both US discs. With the demo's existing playback rates those clips last 2.0 and 1.0 seconds. The approach and return each take half a second. Enemy contact is estimated at 45 percent of the selected motion. Matching exact retail contact frames still requires tracing individual monster events or measuring a retail battle capture.

Party jump-backs use each model's clip duration. Completed Additions finish their final timing span, and the SP tally fades before the next command. Failed Additions finish the last earned motion. Zieg's transformation completes its rise before the command menu opens. A victory confirmation queues the results fade until the living party members finish their victory poses.

Disc reference: US Disc 1 and Disc 4 DRGN0 monster animation packages and S_BTLD Addition records. Double Slash's two spans are 15 and 19 battle frames. The timing table and the input windows from 4.17 are preserved.

## Additions in 4.17: the game's own sprites, colours and motion

4.16 matched the button, the SP row and the name to screenshots. 4.17 replaces all of that with what the game itself does, read from its battle code (BTTL, the battle overlay, and S_EFFE, the battle-effects overlay). **Addition-HUD.gif** plays a whole Volcano at half speed with every piece below.

**Where the art and colours come from.**
- **Texture page.** BTTL loads the battle HUD file (DRGN0 4113) as one texture page plus 96 palettes, numbered by the file's TIM and row.
- **Sprite table.** BTTL's HUD sprite table (at 0x800faaa0) names each sprite's place on that page and its palette. Some entries store their corners in reverse, which is how the arrow is drawn upside down.
- **Blending.** Everything is drawn through one routine (SCUS 0x80018a5c) in additive mode: texels whose palette entry has the top bit set are added to the screen, the rest are drawn solid. That's why the name, the arrow and the numbers glow over the scene.
- **In the build.** Battle.bin now carries all 96 palettes exactly as the game numbers them, with their blend bits. Palettes 25 and 26 from 4.16 were guesses and are gone.

**The button** (S_EFFE 0x80106050):
- **At rest:** the X button (sprite 35, a grey cap with a blue X) with the yellow arrow (sprite 36) above it.
- **When it's time to press:** from the frame before the square closes until the window ends, the arrow drops 8 pixels, the button switches to its pressed cap (sprite 33) 2 pixels lower, and a red glow (sprite 37) lights it.
- **For counters:** the Circle button (sprites 38 and 40, a grey cap with an orange ring) is also on the page, ready for when counters exist.

**The SP each hit earns** (BTTL 0x800d4338 creates each number, 0x800d4018 moves it):
- **Motion:** each number appears in the middle of the screen and rises, 8 pixels the first frame and 2 less each frame after. Then it falls to the row at y 80 while sliding into its place in a row that starts at x −146 (7 frames to get there).
- **Trail:** its last 8 positions trail behind it, each an eighth fainter.
- **Look:** from the second hit on there's a "+" in front. Each hit uses the next palette: white, then yellow shading to green. The digits, "+" and "sp" are the page's 8 × 16 cells at y 40.
- **Fading:** when the attack is over the row fades, 16 brightness steps a frame.

**The name and the total** (BTTL 0x800d3d74 and 0x800d4580, both moved by 0x800d3bb8):
- **Name:** the letters fly in from the left at 120 pixels a frame, each starting 80 further back than the one before, and stop right-aligned. They use the bold alphabet in the game's order and with its width table.
- **Total:** the SP total and "points" fly in the same way at 40 a frame, in pink. For its first 25 frames it's drawn twice every other frame, so it flashes.
- **Trail:** each piece trails 8 copies 10 pixels apart, each fainter by 16. Once it arrives, the trail shrinks by one a frame.
- **Timing:** both appear when the last hit lands and go when the attacker is back home.

**Squares:** the outer square is now the game's colour for normal squares, (72, 96, 255) from S_EFFE's colour table.

**Mapping the game's screen onto this one.** The game places all of this relative to the middle of its 320 × 240 screen.
- The button, name and total keep the same distance from the bottom-right corner.
- The SP row spreads out from the middle in proportion to the wider screen.
- Heights scale to 256 lines.

**What's still my choice.** The battle scripts decide when to show the numbers, the name and the total, and I haven't decompiled those. Here the SP appears as each hit lands, the name and total appear on the last hit, and everything clears when the attacker gets home.

## Additions in 4.15: the game's own timing

The Addition timing used to be my estimate: each press was due about halfway through a clip, with a window I picked by feel. It now follows the game's rules, taken from its own code, with no outside sources. **Volcano-timing.gif** plays Volcano at half speed with every frame numbered, the windows marked and each hit shown as it lands.

**Where the rules live.**
- The Addition table we already read for damage and SP (S_BTLD) also holds each hit's timing.
- The battle overlay (BTTL) copies the chosen Addition out of it when a battle loads.
- The battle-effects overlay (S_EFFE) runs the squares. I disassembled the parts that build the squares, step them each frame, judge your presses and report results back to the battle scripts.

**Timing.** Everything counts in battle frames of 1/30 s from the moment the Addition starts. The animation moves one key per frame.
- Each hit has a span. The first span starts at frame 13; the table gives each span's length and the frame within it where the hit lands.
- Every hit except the last has a square, which closes exactly as that hit lands. A press in its window carries the chain on to the next hit.
- The window is 3 frames (100 ms) long, or 2 frames on the last square of some Additions. These are the game's exact numbers.

| Addition | Hits land on frame | Press windows |
|---|---|---|
| Double Slash | 22, 39 | 22–24 |
| Volcano | 22, 55, 76, 96 | 22–24, 55–57, 76–78 |
| Whip Smack | 18, 35 | 18–20 |

I checked each against the animation: Dart's overhead cut and thrust, Volcano's four strikes, and Rose's lunge and slash all fall on those frames. Rose's clips start once she's already at the enemy, so she runs for 15 frames (half a second) first. The game's frame count includes that run.

**Judging presses.**
- Presses in the first 9 frames are ignored.
- After that, any press while a square is waiting is judged on the spot: inside the window it succeeds, anywhere else the chain ends. That includes pressing before the square appears, so mashing no longer works.
- If the window passes with no press, the chain ends too.
- When the chain ends, the hero finishes the current hit's span and jumps back from there.

**The square.** As in the game:
- **Spiral:** the outer square arrives as 17 copies, one per frame, over the 16 frames before it closes. Each is 10 units smaller than the one before (180 down to the target's 20), and together they turn half a turn. Each copy lasts 5 frames, fading.
- **Target:** the inner square fades in over the 17 frames before the hit.
- **Results:** a white flash if you pressed in time, grey for a press outside the window, and the square's own blue if you didn't press at all.

**One change from the game:** `LateGrace` in Battle.cs gives each window one extra frame at the late end, to make up for the delay between the game drawing a frame and it showing on a PC monitor (the game was built for a CRT). Set it to 0 for the game's exact windows.

**Not changed:** the Dragoon Addition. In the game it's a different mechanic (its table rows have no press windows), so it keeps the older timing here for now.

**Rebuilding.** `tools/export_battle.py` now writes the timing into Battle.bin as an `ADD1` block. Battle.cs still reads the older `ADD0` block, and falls back to the old timing without it. Only that block changed in Battle.bin.

## Memory in 4.14

Almost all of the memory this demo uses is Gemma's, not the game's. The model file is about 15 GB, and once the AI had started for the first conversation, its server kept all of it until you quit. The game itself is in the low hundreds of MB: maps, models, battle data and frame buffers.

**The AI now stands down when it isn't needed.**
- **Starting:** it still doesn't start until Rose opens a conversation.
- **Standing down:** once no conversation has been open for 60 seconds (`StandDownAfter` in Shack.cs), its server is shut down and its memory goes back to Windows. A battle stands it down straight away. The chat strip says so ("Gemma 4 is resting to free memory…").
- **Waking:** the next conversation starts it again. Windows keeps the model file in its file cache (shown as cached / available memory, not in use), so waking takes seconds rather than the first launch's full read from disk. The test reply only runs the first time.
- **Talking to several people in a row** doesn't reload it in between, because of the 60-second grace period.
- **In the report:** Shack-Report.txt now logs how much the server held each time it's ready and each time it stands down, along with the game's own working set.

**The game gives memory back after big moments.** After the intro, after the title and after each battle, it runs one full garbage collection, compacting the large-object heap, so the space their big buffers used is returned instead of kept.

## Idle variations in 4.13

Standing still used to mean breathing in place and nothing else. Now everyone who stands about (Rose, Zieg, Shirley, the lookout and the recruit) sometimes does one of four small things. Open **Idle-variations-4.13.gif** to see all four on each of them:
- **Look around:** the head turns one way, holds, glances the other way and comes back, and the chest follows a little.
- **Glance down:** the head and chest dip, as if checking a boot or thinking something over.
- **Sway:** the weight eases onto one foot and back. Everything above the feet rolls a couple of degrees, and the head rights itself against it.
- **Head tilt:** a slow, curious tilt to one side and back.

**Timing.** Each variation is exactly one breath long and is built on top of that character's own breathing idle, so it starts and ends on the idle's first frame and the breathing carries on underneath. Shack.cs decides breath by breath, from a hash of who it is and which breath it is:
- About one breath in three gets a variation, and never two in a row.
- Everyone keeps their own timing; the idles were already staggered so nobody breathes in step.
- Each character turns their own way and by a slightly different amount, so two people doing the same thing don't mirror each other.
- Nobody starts one in the first breath after they stop walking, talking or gesturing.
- **In conversation,** the two talking only glance down or sway, since looking away mid-sentence reads as not listening.

**How it's made.** `tools/idle_anim.py` (run by `export_cast.py`) turns each model's head, chest and body about their own joints, the same way the game's clips are posed. The variations are Cast.bin clips 10–13. Arthur keeps his battle stance, which already moves. Cast.bin is about 4.7 MB bigger.

**The opening.** Zieg is back in a little, to `KneelX` 28. Rose's tucked feet still clear his knees by about 3 units.

## Opening fixes in 4.12

**Rose's boots and Zieg's knees.** At 768 × 512 you could see Rose's boots pushing into Zieg's knees while he tends her. Two changes fix it (**Opening-pose-4.13.png** shows 4.12 and 4.13 side by side):
- **Rose tucks her feet in.** Dart's sit, which her seated pose comes from, has his feet well out in front. `tools/bandage_anim.py` now swings her shins 14° back under the stool about the knee (`ROSE_TUCK`). Each boot is then pitched toes-down just far enough to rest on the floor again, so her toes now reach about 9 units less far forward. As she stands up the tuck eases out over the first 40% of the rise, and her boots stay on the floor throughout. Only Rose's clips 5–7 in Cast.bin changed; everything else is byte-for-byte the same, and FieldLight.bin still matches.
- **Zieg kneels a little further back:** `KneelX` 25 → 32 in Shack.cs (4.13 brings him back in to 28). There's now a clear gap between her boots and his knees, and his hands still work at her shin.

**A slow fade into the opening.** A new game now holds on black for 0.9 s and then fades in over 3.2 s (`NewGameHold`, `NewGameFade`). Continue uses 0.5 s and 2.0 s. The first line waits until the fade is done. Two things made the old fade look like a hard cut:
- **A bright first frame.** The shack was set up (and drawn once at full brightness) before the fade began. Now the fade starts first, so every frame from the title's black onward is dark.
- **Slow first frames.** The first few frames are slow while .NET readies the renderer, and on a clock the fade was mostly over before it was seen. Now any frame that takes longer than 0.1 s moves the fade's start along by the extra time (`FadeStep`), so the whole fade plays on screen. The same applies to the fades back from battles.
- **The caption** ("a moment before the watch") stays up until a second after the fade ends.

## Enhanced field in 4.11

The field maps (the shack, outside it, the prairie and the ravine) now render at 768 × 512 in Enhanced mode, like battles: the painted backgrounds, their foreground cut-outs, and every character and prop. **F6** now also switches the field between Enhanced and Classic (384 × 256), except during the encounter swirl. As before, the choice lasts for the session and covers battles and menus too. Open **Field-HD-comparison.png** for the same four scenes in both modes at the same size.

**The backgrounds: MapsHD.bin.** Each map is a painting plus cut-outs (posts, ropes, trees, the stump), every pixel with a depth. `tools/export_maps_hd.py` upscales each map to twice the size, layer by layer, so nothing bleeds between a cut-out and what's behind it:
1. **Layers.** Neighbouring pixels at near-equal depth form a layer; the painted background is one layer. The prairie has 211 layers, the yard 174, the shack 49 and the ravine 2.
2. **Coverage.** Each new pixel takes its two strongest layers by interpolated coverage. Cut-outs get smooth, anti-aliased silhouettes instead of doubled stair steps, and they don't move.
3. **Colour.** Catmull-Rom (a sharp cubic) over each layer's own pixels only.
4. **Depth.** Taken from each layer's own pixels, so characters pass in front of and behind every cut-out exactly where they did.
5. **Detail.** A light unsharp mask (0.6, radius 1) restores the fine contrast an upscale softens. It's skipped within two pixels of a layer boundary, so cut-outs never pick up a halo.

**Characters behind cut-outs.** About 77,800 edge pixels across the four maps are stored with the cut-out's own colour, its coverage, and the depth of what lies behind. When a character stands between a cut-out and the background (Rose and Zieg behind the shack's ropes, say), Field.cs blends the edge over the character, not over the painting, so there's no light fringe around posts and ropes.

**Models.** Rasterised at twice the size, with the battle renderer's filtered texture sampling. Colour mixes only with neighbouring texels that are drawn and share the same PS1 blend flag, so key-colour holes keep their edges. The 4.7 normal lighting still applies.

**Overlays.** The exit markers, Rose's encounter marker, the "!" icons, captions and speech boxes are drawn at 384 × 256, twice (over black and over white, to recover their coverage). Then they're scaled up over the frame with the 4.10 edge-aware filter, the same path as the battle HUD. The fade-in from the title, the encounter swirl and the field menu's backdrop all follow the mode.

**Rebuilding.** `python tools/export_maps_hd.py app/Maps.bin app/MapsHD.bin` (needs NumPy and SciPy; about 6 seconds). It's 11.6 MB. If it's missing, Enhanced falls back to each pixel doubled.

**What hasn't been checked on Windows:** the build was written without a C# compiler or Windows at hand. The Enhanced field path was checked with a Python mirror of the new Field.cs code (`Field-HD-comparison.png`, which leaves out the 4.7 lighting on both sides) and by reading the code. The frame time on your machine is untested; F6 drops back to Classic if walking feels slow.

## Enhanced interface in 4.10

Enhanced mode displays the battle HUD, all eight field-menu pages, and the post-battle results at 768 × 512. A 2× edge-aware filter smooths the original game's sprite lettering, portraits, command icons, and window borders. Translucent battle panels are composited over the high-resolution 3D scene. The enclosed screenshot compares 4.9 and 4.10 at the same display size.

Press **F6** during a battle, on the results screen, or in the field menu to switch between Enhanced and Classic. That selection applies to subsequent battles and menus in the current session.

## Enhanced battle rendering in 4.9

Battles start at 768 × 512. Press **F6 during a battle** to switch immediately between Enhanced and Classic (384 × 256). The choice lasts through subsequent encounters in the same session. The normal launcher and report still apply. The F6 choice is recorded in the report.

Enhanced mode rasterizes the 3D scene at twice the width and height, samples the original disc textures with bilinear colour filtering, and presents the larger framebuffer to the window. The sampler preserves transparent cutouts and separates texels with different PlayStation blend flags. Battle HUD sprites and text retain their pixel-art scale. Field graphics, the MCQ forest artwork, the texture atlases and combat timing settings come from 4.8. Open Battle-rendering-comparison.png at full size for an equal-sized comparison of the same encounter, animation frame, camera and HUD.

Enhanced mode costs more CPU frame time. Use F6 during the encounter if input for Additions feels less responsive.

## Prairie battle graphics in 4.8

At the command camera, look behind the large stage tree and through the light patches of mist. The forest there is the original Stage 10 painting. The steep opening camera can show only the terrain, so wait for the camera to settle. See Prairie-battle-comparison.png for the decoded painting and the same battle pose rendered in 4.7 and 4.8.

The US Disc 1 and Disc 4 images contain identical Stage 10 mesh, painting, and texture members in DRGN0 entry 2507. The earlier renderer used only two colours from the MCQ header. This build loads the full 65,580-byte MCQ and assembles its 384 individually paletted tiles into a 256 × 384 image before battle. The existing stage, mist and characters draw over it. Camera yaw and pitch move the background. Its placement, scale and mirrored edge treatment were chosen for the demo. Matching its registration to retail requires a capture of the original game.

Checks included comparing the runtime's 98,304 decoded backdrop pixels against an independent tile reconstruction, and drawing the same encounter at the opening, command, target and victory camera positions. Separately decoding the stage texture pages and Rose's battle pages from the disc produced exact matches for all 917,504 and 786,432 texels, respectively, in Battle.bin. This verifies atlas contents. Camera projection, mesh lighting and the final Windows display are separate from that check. Version 4.8 confines the rendering change to the backdrop so the visual comparison isolates this omission.

To re-extract the native asset, run `python tools/export_battle_backdrop.py "path/to/retail-disc.bin" app/Prairie.mcq` from the extracted project folder. Normal gameplay uses the copy included in the ZIP.

## Graphics investigation in 4.7

Open Field-lighting-comparison.png for a four-times enlargement of the same shack pose rendered by both builds. Each field frame was first drawn at the game's working resolution of 384 × 256. Look at the near shoulder and forearm on Zieg, and the highlight across Rose's knee.

| Question | What we measured |
| --- | --- |
| Did the painted maps lose detail between export and packaging? | Rebuilding maps 40–43 from the US Disc 1 DRGN21 container produced an identical Maps.bin, including foreground depth. SHA-256: 24f3ad96ad690d36cba5c437dc90221bc21893ac8fc32287f9335576d3ab00e6. This checks the packaged result against our exporter. The exporter itself still needs a console reference. |
| Did the model textures lose colour during packing? | Independently unpacked Disc 4 entry 758's four-bit indices and looked up the palette for each pixel. Rose matched 90,112 of 90,112 stored texels (11 palette tiles), Zieg 65,536 of 65,536 (8 tiles). This verifies the contents of the selected texture banks. Bank selection uses a heuristic, so the game's choice of bank and palette still merits a frame comparison. |
| Why did rounded forms read flat? | 4.6 preserved texture colours and vertex positions but discarded mesh normals, the directions the game can use to light each surface. 4.7 restores the per-corner normals for all seven field models, matching every source triangle against the shipped geometry. Each normal follows the animated pose and the actor's turn. Direction and strength are chosen for this demo. The original per-scene lighting settings are unverified. |
| Could enlargement affect the result? | The Windows view requests nearest-neighbour sampling. When the zoom is fractional, individual source pixels can occupy unequal numbers of display pixels. The comparison uses an exact integer enlargement. |
| What about battles? | The separate battle renderer uses perspective-correct texture coordinates. The PS1 GPU interpolated texture coordinates across the screen, which can make the ground shift differently in motion. The battle renderer also expands a packed neutral modulation channel to about 131.6 where its formula expects 128. These findings need a battle comparison at the same camera angle before tuning. See [PlayStation GPU interpolation](https://psx-spx.consoledev.net/dev/ps1/gpu/misc/). |

The C# renderer was exercised on all four maps, with every field model and all its clips sampled. Empty-map framebuffers matched 4.6 pixel for pixel. The comparison is between PC builds. A matched frame from retail hardware or an emulator is still needed to measure console fidelity.

To reproduce the lighting asset from extracted containers, run `python tools/export_field_light.py DRGN21.BIN DRGN24.BIN DRGN0.BIN app/Cast.bin app/FieldLight.bin` with NumPy installed. DRGN21 is from US Disc 1. DRGN24 and DRGN0 are from US Disc 4. The shipped build already includes the result.

## Changes in 4.6

- **Joining is a meld.** When Rose steps out of the shack, Zieg walks across to her and into her, and is gone: he's joined the party, and the trip outside follows. Shirley does the same once Rose has told her she's ready. Input waits the moment it takes. With **Settings → Party on the field** shown, they just fall in behind her as before.
- **Guard doesn't wait for X.** "Zieg guards." (and the 10% heal) now shows for 0.8 s and the battle moves on by itself. X still skips it.
- **The yard's ways out are swapped.** Out of the shack, the **stone stairs at the top left** now lead to **the ravine** and the tree, and the **path along the fence on the right** leads to **the prairie**. Coming back, the ravine path brings you down the stairs and the prairie brings you along the fence. Each map keeps its own arrival spot.

## Fixes in 4.5.2

- **It builds again.** In 4.5.1 the sparring match's round check, in `Battle.cs`, used `p` as a lambda name inside a method that already has a local `p`. C# 5 refuses that (CS0136). The lambda's name is now `who`.
- `Shack.Visible(Resident)` is renamed `OnField`, since it hid the window's own `Visible` property (warning CS0108).

## Fixes in 4.5.1: quieter dialogue

Everyone here knows each other, and every speech box already shows who's talking. So nobody introduces themselves or calls anyone by name, and the lines say less:

| Who | Was | Now |
|---|---|---|
| **Arthur** | "Hold there, Dragoons. Name's Arthur. …" | "So. You're set on taking this to the Winglies. To Diaz. Then humour me first. Five rounds, swords out. Whatever waits down that road won't go easier on you than I will." |
| **Arthur** (after a loss) | "Back on your feet? Good. Five rounds, Dragoons. Show me." | "Back on your feet? Good. Five rounds. Show me." |
| **Shirley** | "Rose. Zieg told me about your leg. How are you feeling?" | "I heard about your leg. How are you feeling?" |
| **Rose** (the cheek) | "Zieg... There'll be time later. …" | "There'll be time later. For all the things we haven't said." |
| **Zieg** (afterwards) | "Shirley's keeping watch outside. We shouldn't keep her waiting." | "We shouldn't keep the others waiting." |
| **Zieg** (other times) | "Rose. Come in, sit for a moment. …" | "Sit a moment. You look like you haven't rested since the last march." |
| **The lookout** | "Lady Rose. Nothing on the ridge yet. …" | "Nothing on the ridge yet. Quiet nights make me more nervous than loud ones." |
| **The recruit** | "R-Rose! Sorry. …" | "S-sorry! I was practising my grip. …" |
| **Rose** (the axe) | "An old wood axe hangs in the corner. Rose takes it." | "An old wood axe. This could be useful." |
| **Rose** (the tree) | "Rose swings the axe. The trunk shudders, …" | "There. That should bridge the gap." |

**The AI voices** are now told that they all know each other well. They shouldn't introduce themselves or address anyone by name, since each line already shows who's speaking, and they should keep it understated. Arthur's AI knows the party knows him.

**Arthur's facing.** In the game he faces the party. Battle.cs turns every monster −90°, which points a model facing −z (Tasman's eyes are at −z of his head) towards the party. On the field he faces the same way as everyone else at the same yaw. In battle, measured through every frame, his face stays within 6° of the party at rest and in his thrust, and within 53° as he swings into his cut. The backwards Arthur was in 4.5's preview image, whose script turned monsters +90°. The script is fixed.

## Arthur, the old knight at the end of the prairie, in 4.5

At the far end of the prairie's right-hand path, (575, 600), stands **Arthur**, an old knight of the human army. He's friendly. He's buried friends who went into battle before they were ready, and he wants this party to succeed. They mean to bring the fight to the Winglies and to Diaz, and the road ahead holds far worse than him, so first he wants to see them hold their ground.

**Talking to him.** His greeting lays out the challenge. Chat with him as long as you like (E for AI chat; his AI knows who he is and what's coming). When you close the conversation, the sparring match begins.

**The match: survive five rounds.**
- **A round** ends each time Arthur finishes his turn. A counter, *Round 1 / 5*, sits at the top left.
- **Winning:** if anyone is still standing when his fifth turn ends, the battle ends with *"You held your ground!"* and the results screen (450 EXP, 150 gold).
- **Arthur doesn't go down:** he has 3,000 HP and stops at 1, so the point is to survive, not to win.
- **No escape:** Escape gets *"Arthur won't let you walk away from this one."*
- **Losing:** if the party falls, *"Arthur lowers his sword."* Nobody wakes in the shack. You're back on the prairie beside him with the fallen at 1 HP, and he tells you there's no shame in it and to come back when you're ready. Talking to him again restarts the match.
- **Afterwards:** once you've won, he sends you on your way. Talking to him again won't start another fight.
- **His numbers:** AT 16, DF 40, MDF 50, SPD 50 (as fast as Zieg and Rose). At level 7 his hits take about 35–40% of a member's HP: about 58 on Rose, 75 on Shirley, 80 on Zieg, halved by Guard. These are first numbers to make sure it all works, and easy to tune in `tools/export_battle.py` (`ARTHUR_STATS`) and `Shack.cs` (`SparRounds`).

**His model: Master Tasman, recoloured.** In the game, Tasman is Dart's sword master in Seles. After the Black Monster's raid he asks Dart for a match before he leaves for Hellena: *"I want to see if you have the ability to rescue Shana."* Arthur's reality check echoes that scene.
- **Where he comes from:** Tasman is monster 254 (formation 380 on disc 1), and his model and textures are on disc 4 (DRGN0 3391, textures 3005). He has no field model on any disc, so the prairie shows the same battle model scaled to the field cast's height (93 units). Both are built by `export_battle.arthur_model`.
- **The recolour:**
  - Every red in his clothes (belt, sash, armour trim, the tie of his topknot) is now green.
  - His black hair and moustache (untextured polygons on the head) are light brown.
  - His brows and eyes (the darkest colour of his eye-strip palette) are a darker light brown.
- **His moves:**
  - His lunging cut (pack slot 1) and his two-handed thrust (extra slot 25) are his two attacks.
  - He has no hurt clip, so he stands his ground when hit.

**Rebuilding.** `export_cast.py` now also needs disc 4's `DRGN0.BIN` (4th argument, or beside DRGN24.BIN), and Cast.bin models may now have wider textures (the writer records each model's own width).

## The party walks as one, in 4.4

As in the original game, party members now collapse into Rose. Only she walks the field:
- **Zieg** joins as Rose leaves the shack.
- **Shirley** joins once Rose has told her she's all right. Her greeting is now a check-in: *"I heard about your leg. How are you feeling?"* Her AI knows about the cut. Talk with her as long as you like (X, or E for AI chat). When you close the conversation, Rose answers *"I'm feeling better. I'm ready. Let's go."*, and Shirley joins the party.
- **No more automatic joining:** Shirley no longer falls in when Rose leaves the yard. If you never talk to her, she stays at her post.

**Settings → Party on the field** brings the walking followers back. It's in both the title's Settings and the in-game Config, and it's saved in `Controls.txt` as `ShowParty=1`. Left, Right or X toggles it. It's **Hidden** by default.
- **Hidden:**
  - Party members aren't drawn, and you can't walk up and talk to them.
  - Lines they speak (Zieg's at the ravine tree) appear over Rose.
  - Zieg doesn't step aside during the clasp, since he isn't there to be in the way.
- **Shown:** everything works as in 4.3: single-file following, talking to party members, and Zieg stepping aside to watch the clasp.

The follow-the-leader code keeps running underneath either way, so turning it on mid-game puts everyone straight into line behind Rose. The settings window is now titled *Settings*, since it holds more than controls.

## The opening plays as a scene, in 4.3

The opening now runs on its own, as one connected moment. Once the shack has faded in:

| | |
|---|---|
| **Zieg** (kneeling, bandaging her shin) | Does it still hurt? |
| **Rose** (seated, talking with her hands) | I'm fine. |
| **Zieg** | ... |

They stand: Zieg first, drawing back, and Rose a beat later, stepping up to him. She lays her hand on his cheek and he leans into it:

| | |
|---|---|
| **Rose** | There'll be time later. For all the things we haven't said. |

When you close that line, she lowers her hand and the game is yours.

- **X:** each line pages with X, the same as any other dialogue. Esc closes a line early.
- **Other keys:** walking, the menu and talking to people wait until the scene ends. You no longer press a direction to make them stand; the scene does it after Zieg's silence.
- **When it plays:** a new game, F2, and waking after a defeat. Loading a save skips it.
- **Afterwards:** Zieg's AI knows what passed between them, and the first thing he says to you is that they shouldn't keep the others waiting.

## Shirley's new post

Shirley and the lookout have swapped places:
- **Shirley** keeps watch just outside the shack, in the open by the porch, at (40, −123).
- **The lookout** now stands at the edge of the trees, (135, −240), and his AI knows that's where he watches from.

The forearm clasp now happens a step from Shirley's post: she steps to (45, −123) and Rose to (11.5, −123). That's the best-scoring spot near the shack in a visibility search, with 99% of the pair in view.

**Zieg steps aside.** He's still in the party, so before, he'd stop wherever Rose stopped and block the clasp. Now he walks with them as they go to their marks, to a spot beyond Shirley and a little nearer the camera, at (81.5, −148), and turns to watch. I searched for spots where all three of them stay in full view and he doesn't cover either of them on screen. Spots to Rose's left lose him behind the shack's wall. Once the clasp is done he falls back into line behind Rose.

## Fixes in 4.2.2: Rose's sit

Rose's seated legs were crossed and lopsided: one thigh tilted up, her right foot turned out. That's why she looked awkward and sat low on the stool.

**The cause.** Her standing pose (the base the retarget works from) puts her weight on one leg, with her right foot back on its toes. The retarget carried Dart's leg *movement* across from his standing pose to hers, so her lopsided stance came with it.

**The fix.** Her legs now take the *directions* of Dart's:
- **Thighs and shins** point where his do, with each knee facing the same way as his.
- **Feet** point their toes and tops the way his do.

Her joints are rebuilt from her hips along her own leg lengths. Directions carry over because the two models are built differently: his leg parts hang along their local y at rest, and hers lie along their local x.

**The result.** She sits like him: thighs level and apart, shins straight down, boots flat on the floor. Her seat comes out at the stool's own height (23.9 against 23.5), so 4.2.1's 4-unit lift is gone. Her getting-up clip uses the same fix.

Her shins now sit 4.5 units further forward, so Zieg kneels at x 25. His hands stay on her shin, with the same space between his knees and her boots.

## Fixes in 4.2.1

- **Rose sits on the stool, not slightly into it.** Her seated clips are raised 4 units. The lift eases out as she gets up, so she still stands on the floor.
- **Zieg kneels further back** (x 20.5 instead of 15.5). Shana's kneel puts his knees well out in front of his hands, so up close they ran under Rose's feet. From the shack camera their silhouettes now overlap about half as much, mostly where his hands are on her shin. Angling him to one side doesn't help: from this camera it only adds overlap.

## Her hand on his cheek, in 4.2

The opening now ends on a new moment between Rose and Zieg. When Rose gets up:
1. Zieg draws back as he stands, and Rose steps up to arm's length.
2. She reaches up and lays her right hand on his left cheek, and he tilts his head into it.
3. She says: *"There'll be time later. For all the things we haven't said."*
4. Her hand stays there until you close the line (X). Then she lets go and you have control. (From 4.3 the whole opening plays as one scene; see above.)

Nothing more is said. In the game, that time doesn't come until after the credits, so the callback comes full circle. Zieg's AI remembers the moment afterwards but doesn't press her about it.

Zieg also kneels a step further back while he's bandaging her shin, a little more respectful of her space.

**How it's made.** It's a new animation, like the clasp, built from the two field models' own parts by `tools/cheek_anim.py` (Cast.bin clips 8 and 9, run by `export_cast.py`):
- **The reach and hold, clip 8:** Rose's arm rises over 1.3 s and leans her in 4°. Her palm settles on his cheek, about a palm's thickness off his face, with her fingers up toward his ear. A beat later his head tilts 6° into her hand. Both keep breathing underneath.
- **The release, clip 9:** one second for her hand to come down and his head to straighten.
- **The arm:** the wrist and elbow are solved for every frame, with the elbow down and out to her side. The palm follows his cheek as his head moves. The arm parts turn the same way the clasp's do, so the arm keeps its natural twist.
- **The staging:** they stand 26 model units apart, square on. At that distance she uses 97% of her reach, and her right hand and his left cheek face the shack's camera.

## The opening, in 4.1: Zieg tends Rose's wound

The game now opens on Rose sitting on the little stool by the tool nook, with Zieg kneeling in front of her, bandaging a cut on her shin. It's a callback to this same shack on disc 1. There, Lavitz brushes off a "trifle wound" while Shana kneels to tend it ("I learned first aid, I thought it would be useful"), and Dart sits down to talk.

**The animations are the game's own, from that scene.** The shack's object bundle (DRGN21 entry 128) holds the hut's cast and every animation it uses:
- **Shana, slot 9:** rising from a kneel. Played backwards, it's kneeling down.
- **Shana, slot 10:** kneeling with her hands working. This is the first aid.
- **Dart, slot 23:** sitting down.
- **Dart, slot 24:** seated and talking with his hands.

The shack's script confirms the scene. Its lines are all there, and the stool is about 23 units high, which is where Dart's sit puts a seated person.

**How they fit Rose and Zieg.** `tools/bandage_anim.py` retargets the animations:
- **Zieg takes Shana's kneel and first aid.** They share a body plan, and her joints stay put relative to each other through both clips (within a few units). Each of his parts takes her part's turn away from her standing pose, and his joints are rebuilt down his own bone chain, so his limbs keep their length.
- **Rose takes Dart's sit.** His clips don't keep joints fixed the same way, so Rose, who is his height, takes each joint's movement directly. Her two hair pieces follow her head.
- **The small adjustments:** Rose leans back 9° and breathes while seated. Zieg works at the front of her shin. Shana's first aid was made for Lavitz standing, and anywhere closer puts the two of them face to face.

**Playing it.**
- **Talking while seated:** talk to Zieg (X or E) and he keeps working. He opens with Shana's line from that scene: "Does it still hurt?" His AI knows he's bandaging a small cut on Rose's shin, and Rose uses Dart's seated talk when she speaks.
- **Getting up:** (from 4.3 the scene stands them up itself, after Zieg's silence)
- **When it plays:** every fresh start in the shack opens this way: a new game, F2, and waking after a defeat (Zieg patches her up). Loading a save doesn't.

## The forearm clasp, in 4.0

When Rose first checks in on Shirley outside the shack, they greet each other with a forearm clasp, the Roman or warrior handshake: each grips the other's right forearm, no shaking. It's a new animation. The game has nothing like it, so it's built from Rose's and Shirley's own field models and plays like any of their other animations.

**The scene.**
1. Press X (or E) by Shirley in the yard.
2. Shirley takes a step into the open and Rose walks up beside her. They stand across the screen so the camera sees the clasp side on.
3. Rose reaches out, and Shirley a beat later.
4. They grip each other's forearm just below the elbow, lean in a little and nod.
5. They let go, and Shirley speaks and joins the party.

It takes about three and a half seconds. X or Esc skips straight to her greeting. If you opened the meeting with E, the chat box opens once it's done.

**How it's made.** This is `tools/clasp_anim.py`, run by `tools/export_cast.py` into Cast.bin as each model's clip 4.

The game's field animations place every body part on its own. Arm parts are bones: each one extends from its joint, and its position *is* that joint (shoulder, elbow, wrist). That meant I could pose the arms directly:
- **Finding the elbows:** for each frame, the elbows are worked out together for both of them, so the two forearms lie level and side by side between them, with each hand closing on the other's forearm.
- **Turning the parts:** every arm part turns from its standing position by the smallest rotation that gets it there, so the arms keep their natural twist.
- **Lean and nod:** the upper body leans about the chest and the head nods on its own joint.
- **Breathing:** underneath, both keep breathing with their usual idle.

These models have short arms, about a quarter of their height from shoulder to wrist, where a person's is a third. So the clasp is held high, elbows just below the shoulders, which lets the joined forearms span the space between them.

**How it was checked.** I previewed the scene through the yard's own camera with the Python mirror of the field renderer, and in close-up from four sides to make sure the hands close round the forearms without passing through. Shirley's mark, (125, −240), was chosen by testing spots near her for the one where nothing in the scenery hides either of them. Everything else in Cast.bin is byte-for-byte what it was.

## The menu's own faces, in 3.9.1

The menu now shows the game's real menu faces, not enlarged battle faces. They were in the menu's own file all along (DRGN0 6665), which holds five images, not the one I'd been reading. The third is the face page and the last two are its palettes.

**How the game stores them.** Each 48×48 face is full colour, built from three 16-colour layers: one for red, one for green, one for blue. Each layer is drawn with a pure single-colour ramp, and the three are added together. All 27 layers (the nine characters, red, then green, then blue) run as one long strip wrapped across the page. The very last layer doesn't fit, so its final 16 columns sit at the bottom of the page as three small tiles.

**Ours.** Rose's face is her own. Zieg's is Dart's with the red headband painted as blond hair. Shirley's is Miranda's with red hair and a white headband, her own face left as it is, the same as their battle faces. `tools/export_menu.py --faces FILE` draws all nine of the game's faces and ours, for checking.

**How they were found.** This came from an end-to-end sweep of every file on discs 1 and 4: all four DRGN archives, both main programs, every overlay (decompressed), and the small files. Every archive was opened to its deepest level and every piece scanned byte by byte for embedded images, 33,946 found in all (6,468 distinct). DRGN0 and the program code were then reviewed by eye; DRGN21 and DRGN24 were catalogued but not reviewed visually, since the faces turned up first.

## The field menu in 3.9

**Back** (Esc by default, the game's Triangle) opens the menu in the field whenever nobody's talking. The field fades to black and the menu fades in, as in the game. Back closes it again. Everything on it is the game's own, read from your discs:

- **The art is the menu's own page** (DRGN0 6665): the parchment, the panel frames with their printed labels (GOLD, D'LV, Star Dust, AT … M-AV, Body / Weapon / Total / Dragoon, LV / ADD / SP / DAM% / Next LV), the orange selection bars, the digits, the cursor, the Dragoon spirit orbs and "Don't Select".
- **The game's sprite table** (DRGN0 6666) says how each panel is assembled from that page: which pieces, where, mirrored or stretched. So the panels go together exactly as the game builds them, down to the panels' see-through insides.
- **The data** comes from the menu overlay S_ITEM.OV_: all 256 item names and descriptions, and the equipment table (slot, who can wear it, AT, DF, MAT, MDF, SPEED, hit and avoid). It was checked against a real Status screen: Heat Blade, Armet, Chain Mail, Iron Kneepiece and Power Wrist add up to exactly AT 28, DF 25, MAT 23, MDF 29 and 100% A-HIT / M-HIT. The starting equipment comes from the title overlay's new-game table.

The screens:

- **Main:** where you are, the menu, gold, play time, the Dragoon spirits you hold (Darkness, Red-Eye, White-Silver, each in its own place in the row) and a panel per member.
- **Status:** the member, their five pieces of equipment, the stats table (Body from their level, Weapon from all equipment, Total, Dragoon from their Dragoon level), and their Additions. Left / Right change member.
- **Item:** consumables with counts and the game's description. Healing Potion, Healing Fog, Healing Rain, Healing Breeze and Angel's Prayer can be used here, on one member or the whole party as each one says. Battle items say they can't be used here.
- **Armed:** pick a slot, then something from the bag that fits that slot and that member. The stats table previews the change, with green and red arrows, before you confirm. What you take off goes back into the bag.
- **Addition:** the Additions a member has here (Zieg: Double Slash and Volcano; Rose: Whip Smack) with the game's SP and damage for each. Confirm picks the one their turns start on in battle. Up / Down in battle still switch.
- **Replace:** Rose leads ("Don't Select", as the game says of its leader). Pick two of the others to swap their places in the line and in battle.
- **Config:** the controls window from the title's Settings.
- **Save:** three slots. You can save anywhere, since this is a test.

**Equipment counts in battle now.** Each member's AT, DF, MAT, MDF and SPEED are their level's plus their equipment's, and their A-AV comes from it too. Until now battles used the level tables alone, so fights are a little easier, as in the game.

**A new game** starts with the game's own starting items (Burn Out and two Healing Potions; the shack still tops potions up to five) and the game's starting equipment. Zieg starts in Dart's, Shirley in Miranda's (the same as Shana's) and Rose in her own. There are also a few spare early pieces in the bag so Armed has something to do: Bastard Sword, Shadow Cutter, Sparkle Arrow, Scale Armor, Leather Jacket, Sallet, Cape, Iron Kneepiece, Soft Boots, Power Wrist and Knight Shield.

**Continue.** The title now has **Continue**, built from the game's own lettering. It's greyed out until there's a save; then it lists the three slots, showing where, play time and who. Saves are plain text in `app\Saves\Slot1.txt` and so on. They hold the map and position, who has joined, the axe and the tree, HP, the bag, equipment, Additions, EXP, SP, gold and play time.

What's not here yet:
- **Dragoon magic list:** the Status screen's magic list is left out, because the spell names aren't stored as text on the discs.
- **Item icons and Addition levelling:** there are no item icons yet (the game's icon page is now found: the second image in DRGN0 6665), and Additions don't level up yet. LV shows the starting level 1, and ADD and Next LV are blank.

## Settings and About on the title, in 3.8

The title menu now has three items: **An Old Campaign**, **Settings** and **About**. Up and Down choose, and the orange glow follows the chosen one. The new words are cut from the game's own menu lettering like the first. That lettering has no lowercase s, so "Settings" uses the capital S from "Sound", scaled down to lowercase height.

**Settings: controls.** Pick an action with Up and Down, and its first or second key with Left and Right. Press Confirm, then the new key. Esc cancels.
- Every action has two keys: Move up, down, left and right; Confirm / Addition; Back / Cancel; AI chat. The defaults are the keys you had: W A S D or the arrows, X or Enter, Esc or Q, and E.
- **Binding a key that's already in use swaps the two**, so no key ever does two jobs.
- **Restore defaults** puts everything back. Function keys can't be bound (F2 reset, F3 report, F4 encounters stay where they are), and neither can Shift, Ctrl, Alt or the Windows keys.
- The bindings apply everywhere: walking, talking, battles (the Addition press is Confirm), the results screen, the opening movie's skip, and the title itself. The hints follow too, so if Confirm is Space, the bar says "Space   Speak with…".
- If a key ends up bound to nothing, it keeps its old job, so Enter, Esc and the arrows can always get you around the menus.
- They're saved to `app/Controls.txt` and loaded at launch.
- Typing to the AI still uses the text box's own keys: Enter sends, Esc closes.
- Battles no longer take E, Space or Backspace as extra confirm or back keys, so each action is exactly the keys shown in Settings.

**About: end credits.** The logo and menu fade away, the relief darkens, and the credits roll up over it, starting with the game's logo. They describe this as a fan's test project and proof of concept, not a finished game, not for sale and not affiliated with Sony. They then credit the cast, Gemma for the villagers, the original game, and the tools. The roll stops on "Thank you for playing." Confirm or Back returns to the menu at any point.

## The boot movie in 3.7.1

Before the title, the game plays its boot montage: the captioned trailer ("When the clash of swords echo…", "The doors of fate are opened") with the logo reveal, set to its theme song. It's on disc 1 as `/STR/DEMOH.IKI` (1 min 31 s), and now it plays at launch, then the title fades in. (3.7 played `/STR/OPENH.IKI` by mistake. That's the cutscene that starts a new game.)

- **X skips it** (so do Enter, Space, E and Esc). The picture and the sound fade out together over 0.7 s, then the title starts. A small "X   Skip" sits in the control bar while it plays.
- **Straight from your disc.** The movie uses the game's .iki variant of PlayStation STR video. `tools/iki.py` decodes it: an LZ-packed list of each block's first code, then MPEG-1-style coefficient codes, the MDEC's quantisation and inverse DCT, YCbCr to RGB. The soundtrack is the CD-XA ADPCM interleaved with the video (37.8 kHz stereo). `tools/export_intro.py` writes `app/Intro.bin` (1,364 frames, 320×192 at 15 fps, as JPEGs with their start times) and `app/Intro.xa`: the disc's sound sectors as they are, a quarter the size of a WAV. The player decodes them in memory at launch, and that decoder was checked sample for sample against the Python one. `--movie /STR/OPENH.IKI` exports a different movie.
- **Shown as the game shows it:** stretched to the field's width and letterboxed, with smooth (bilinear) scaling. Frames are timed against the clock the sound started on, so picture and sound stay together even if a frame is late.
- If `Intro.bin` is missing the game starts at the title, and if `Intro.xa` is missing the movie plays silently. Both cases are noted in `Shack-Report.txt`.
- This is the first sound in the build. It's played through Windows' own sound player, and the skip fade briefly turns down this program's volume slider, then puts it back.

## Into and out of battle in 3.6

**Victory poses** were already in: each hero plays their own victory clip from their move file when the last enemy falls (Rose, Zieg as Dart, Shirley as Miranda, and Zieg Feld if he's transformed). The camera now comes round to the front of the party for them, instead of watching from behind.

**Transitions, every step eased (no straight-line fades):**
- **Into battle:** the field swirls into white (as before). The battle holds that white for 0.15 s, then fades in over 0.6 s while the camera sweeps down, so there's no cut where the swirl ends.
- **Victory to results:** X fades the poses to black (0.4 s), then the results screen fades in (0.35 s).
- **Out of battle:** an eased fade to black (0.55 s), then a short beat of black and the field fades back in (0.8 s). Escapes and defeats come back the same way; after a defeat the fade is a little longer and Rose wakes in the shack. The control bar waits until the field has faded in, and a win no longer shows a "Victory" caption on the field, since the results screen already said it.

**Sound:** the build has no audio at all yet, so there is nothing to fade. The game's music and effects are on your disc (sound banks and sequences), and they would be a project of their own.

## The results screen, as the game draws it, in 3.5

Rebuilt from your captures of the original (measured on the clean 640×480 one, an exact 2× of the game's 320×240, and centred on our 384×256):
- **Black behind three windows.** Top left is what was won (gold, EXP, items); below it is the party's gold. On the right, one 64-pixel block per member: portrait, name, LV, D'LV, and EXP / EXP for the next level. Every label and number sits where it does in the capture.
- **The counts run the way the game's do.** The gold and EXP won count down to 0 as they're handed over, while the party's gold and each member's EXP count up. That's why your captures show "GOLD 0G, EXP. 0" once a screen has finished.
- **Window style, measured from the capture.** The fill is a corner-to-corner Gouraud shade in two triangles: grey-blue (70, 69, 68) at the top left, navy (0, 10, 40) along the anti-diagonal, black at the bottom right. It sits inside the same bronze frame as the dialogue boxes.
- **The game's own lettering.** The labels (GOLD, G, EXP., ITEMS, LV, D'LV), digits and LEVUP! come from the battle HUD page. Names are set in the page's bold alphabet, with each glyph's width measured from the page, so Zieg and Shirley look like the game's own name sprites. The page stores R before Q in that alphabet.
- **LEVUP!** pops up beside LV on anyone who levels, as their count crosses the line. It also shows when the battle's SP raised their Dragoon level.
- **Not yet:** the item icons beside found items. They live in the menu graphics, which I haven't decoded, so items are listed by name only for now. The original's results screen has no "X Continue" hint, so ours doesn't either: X still finishes the count, then leaves.

## Element tags and Shirley's portrait in 3.4

**Element tags.** The target's name window is now the game's element tag: a band in the element's colour with white lettering. Every band in the reference shares one shading pattern: darker to the left and at the top, brightest just right of centre, with a diagonal sheen. So each tag is that pattern times the element's colour.
- **Shading:** measured from the reference image, averaged over all eight bands, and kept as a 48×8 table that is smoothly interpolated (`TagShade` in `app/Battle.cs`).
- **Colours, measured:**

  | Element | Colour |
  |---|---|
  | Fire | #630303 |
  | Water | #1F4D5E |
  | Wind | #1E6B42 |
  | Earth | #4C2E00 |
  | Light | #595218 |
  | Darkness | #0A0635 (a deep navy, not the purple I'd guessed) |
  | Thunder | #360363 |
  | Non-elemental | #353535 |

  Non-elemental targets now get their grey tag too.
- **On the Prairie:** the Mantis and Mole show earth, the Crescent Bee wind, and the Vampire Kiwi darkness. Party members show their Dragoon's element: Zieg fire, Rose darkness, Shirley light.

**Shirley's portrait, cleaned up.** Miranda's portrait palette shares colours between her hair and her face: one golden-brown is both a hair tone and cheek shading, and two blondes also mark her eyelids. The 2.8 recolour turned those colours red everywhere, which left red flecks on the eyelids, right cheek, chin and neck. Two changes fix it:
- The recolour now stays outside her face. The face is found from the portrait itself: the connected skin and shading colours around its centre, with eyes and brows filled in. Above the brows the hair rule applies everywhere, so the fringe is still red.
- Her brows and eyelids are a muted auburn to suit the red hair, instead of Miranda's blonde.

Only 81 pixels changed, all on her face; the hair, headband and the other portraits are untouched.

## The results screen in 3.3

After "Victory!", X opens a results screen instead of going straight back to the map:
- **The top window:** the gold and EXP won, counting up, and any items found.
- **One row per member:** portrait, level, EXP, EXP to the next level, Dragoon level, and lifetime SP against the next Dragoon level.
- **LEVUP!** pops up on anyone who crosses a level as the count passes their threshold.
- **Keys:** X finishes the count, then X again returns to the field.
- **The art is the battle HUD page's own:** the EXP., D'LV, GOLD, G, ITEMS and LEVUP! lettering.

**All the numbers are your disc's** (`tools/export_battle.py` → `app/Battle.bin`, blocks `PRG0`, `RWD0`, `ITM0`):
- **Rewards:** S_BTLD 0x170f0, 8 bytes per monster: EXP, gold, drop chance and drop item. They match the published Prairie yields:

  | Monster | EXP | Gold | Drop |
  |---|---|---|---|
  | Mantis | 12 | 6 | Pellet, 8% |
  | Vampire Kiwi | 8 | 9 | Healing Potion, 8% |
  | Mole | 11 | 9 | Angel's Prayer, 8% |
  | Crescent Bee | 10 | 6 | Spinning Gale, 8% |
- **Item names:** S_ITEM 0x1dfb4, the game's table of 256 item names.
- **EXP to reach each level:** S_ITEM 0x17d78, seven tables of 61 levels. Zieg uses Dart's (548, 819, 1166 for levels 7-9), Rose her own (561, 838, 1193), Shirley Shana's (559, 835, 1189).
- **Dragoon levels by lifetime SP:** S_ITEM 0x18424. Level 2 comes at 1200 SP for Dart and Rose and 1000 for Shana.
- **MP and D-AT / D-DF per Dragoon level:** the Dragoon table at S_ITEM 0x163d4 (MP 20, 40, 60, 80, 100).

**How it plays:**
- **EXP** is divided equally among the members still standing, and knocked-out members get none, as the game does it. The Prairie's two-monster fights give about 7 EXP each.
- **Levels** come from EXP. A level-up brings the new level's stats from the level tables, and the extra max HP is added to current HP. New parties start at level 7 as before.
- **SP counts toward Dragoon levels even when the gauge is full**, as in the game. Each Dragoon level adds a 100-SP bar to the gauge (two at Dragoon level 2, so two Dragoon turns), raises MP, and raises Zieg's D-AT / D-DF to that level's values.
- **Gold** carries over. Dropped items go into the bag: Healing Potions can be used in battle, and the others are kept for later. Resting in the shack tops potions up to 5 without taking away any you found.
- **Progress** (EXP, lifetime SP, gold) survives a room reset (F2) and a defeat. Rose still wakes in the shack after a defeat, but nobody forgets what they learned.
- **Escape** is now 80%, the figure every Prairie map lists, instead of my 90%.

**My layout, not the game's.** I haven't seen the original results screen, so the arrangement and the count-up timing are mine, built from its parts on the HUD page. Screenshots of it would let me match it.

## Colours and SP in 3.2

**The Addition table, from your disc.** S_BTLD holds the game's table at 0x12ee0: 16-byte records, eight per Addition, one block per character, each ending with that character's Dragoon Addition. Each record holds the hit's frames, the frame the square meets, damage % and SP. It matches the published hit data exactly: Double Slash 100 + 50, Volcano 4 × 50, Madness Hero 20, 20, 20, 20, 10, 10. `tools/export_battle.py` now writes the Additions used here into `app/Battle.bin` (block `ADD0`), and battles read them:
- **SP is per hit, as the game gives it.** Double Slash gives 30 on the first hit and 5 on the second, Volcano 5 per hit, Whip Smack 30 + 5. Before, I split each total evenly, so a broken chain gave the wrong amount. Different Additions now pay out differently, exactly as written. Shirley's bow has no Addition, so its 20 SP is still my estimate.
- **Dart's Dragoon Addition** (Zieg's D-Attack) is 100, 10, 20, 30, 40 %, not the five equal 40 % hits I'd guessed.

**Colours as the game uses them:**
- **Battle numbers:** damage is gold (the HUD page's own gold palette), healing blue, and SP gained green. After an attack, the SP it earned rises from the attacker as "+35" in the game's big digits; the '+' is the page's own, right after the 9.
- **SP gauge:** the first bar is blue, and higher Dragoon levels stack turquoise, yellow, orange and red bars over it. Everyone here is Dragoon level 1, so the gauges are blue (they were red). A full gauge blinks, and the digit beside it now counts full bars, the Dragoon turns ready (it showed 1 all the time).
- **The target's name window** is tinted by its element, read from each monster's element byte: fire red, water blue, wind green, earth gold. On the Prairie, the Mantis and Mole are earth (gold), the Crescent Bee wind (green), and the Vampire Kiwi dark. Party members show their Dragoon's element: Zieg fire, Rose dark, Shirley light.

**The Addition square stays blue for every Addition.** The game's table has no colour field. Its one documented colour change is an enemy counterattack, which turns the square a different colour and calls for Circle instead of X. No Prairie monster counters, so that's for later.

**My picks, not from the game:**
- the exact shades of the five SP bar colours (only their order is documented);
- the window colours for dark, light and thunder (only fire, water, wind and earth are documented).

## Cleanup in 3.1

- **Smooth title scroll.** The carved dragon rises about 6 rows a second, and stepping it a whole row at a time showed as a judder. Each screen row now blends the two relief rows it falls between, so it glides.
- **A gentler way into the shack.** After "An Old Campaign", the screen holds black for a moment, then the shack fades in over 1.8 s, easing in and out. The control bar at the bottom appears once the fade has finished instead of popping in over the black.
- **Additions look like the game's.** The cue now sits in the middle of the screen as in the original:
  - A translucent blue square is the target. The outer square spirals in onto it, turning half a turn as it shrinks from four times the size, with a fading trail of earlier squares.
  - Pressed in time, the two flash white together.
  - Pressed early, the centre turns grey; late or not at all, it turns blue. Either way the chain ends.
  - That replaces my "Too early", "Too late" and "Complete" text, which the game doesn't have. The Addition's name still shows at the top as the attack starts.
  - The timing window is unchanged from 2.9.2.
- **Portraits reverted** to the 2.8 ones: Zieg is Dart's portrait with the red headband painted out as blond hair, and Shirley is Miranda's with red hair and a white headband. `tools/export_battle.py` and `app/Battle.bin` are back to 2.8.1's, and `tools/portraits/` is gone.

## The title screen in 3.0

The Shack now opens on The Legend of Dragoon's own title screen, with one menu item: **An Old Campaign**. Choosing it (X, E, Enter or Space) makes the item blink, the screen fades to black, and the shack fades in. The first key press during the fade-ins skips straight to the menu.

**From your disc 4** (`tools/export_title.py` → `app/Title.bin`). The title overlay, TTLE.OV_, loads DRGN0 5718 and 5719:
- **The carved dragon** backdrop, 384×424 (two 8-bit halves). It rises slowly over 30 seconds until the dragon's green eye comes into view.
- **The logo**, the **TM** mark and the **copyright lines**.
- **The burning logo.** 5719 is a 3D mesh that traces the logo's letters and swoosh. It is textured with the title's four smoke textures and blended additively over the logo. I fitted it to the logo's silhouette: 0.065 px per unit, origin at logo pixel (178, 50), 76% overlap.
- **The menu lettering**: crisp white words with blurred glow words behind them, and palettes for white and the orange glow.

**"An Old Campaign"** isn't in the game, so it is cut letter by letter from the game's own menu words:
- **O, n:** On. **l, a:** Monaural. **d:** Sound. **C:** Continue. **m:** Game. **p, i:** Option.
- **A:** Vibrate's V turned 180° (its thin and thick strokes then fall where a roman A has them, and its serifs become feet), with a hairline crossbar.
- **g:** Option's p mirrored into a q, with the lower curve of Sound's S as its tail.
- **The glow** is made from those letters with a blur recipe fitted to the game's own glow for "New Game". It matches to within 0.6 of the glow's 15 levels.

**My emulation, not decoded from the overlay:**
- the timing (fade-ins, rise, blink);
- the screen positions;
- the fire's motion: the smoke textures' grey palettes are cycled in a wave, so the noise crawls like flame;
- the glow's gentle breathing.

F3 still opens the report on the title screen; F2 and F4 work once you're in the shack. Without a `Title.bin` the game starts in the shack as before.

Rebuild: `python tools/export_title.py app/Title.bin DRGN0.BIN` (disc 4; needs numpy and scipy).

## Additions fixed in 2.9.2

The timed presses for Additions were nearly impossible to land:
- **The window was half missing.** A hit with no press yet was thrown out the moment a frame passed its beat. A press even slightly after the beat (the natural reaction to the square you see) could never count.
- **Presses were timed on the last frame's clock.** Frames come 33 ms or more apart, so an on-time press could read as early.

Now:
- **Window.** A press lands a hit from 0.10 s before its beat to 0.15 s after. The late side is wider because the square on screen is up to a frame old. Presses are timed on the real clock, not the frame's.
- **Before the square appears** (more than 0.42 s ahead), presses are ignored, so pressing during the previous hit doesn't break the chain.
- **Early or late presses** while the square is up end the chain, and a banner says "Too early" or "Too late", so you can feel the timing out. A finished chain still shows "<Addition>  Complete".
- **X is the Addition button** (as on the PlayStation, and matching your field key), alongside E, Enter and Space. X also confirms in the battle menus.
- **Held keys don't press:** Windows key auto-repeat is ignored. A confirm held down from the target window can't fire into the Addition.

The window sizes are my estimate, not the game's (`EarlyWindow`, `LateWindow`, `CueLead` at the top of the battle code in `app/Battle.cs`).

## Rose’s encounter indicator in 2.9.1

A spinning triangle follows Rose on the field. In encounter areas it turns yellow halfway to the next fight and red at 80%. Walking advances it. Safe maps and disabling encounters with F4 show blue.

## Field controls in 2.9

Press X near a companion to speak. X finishes the current page, advances to the next page, then closes the conversation after the last page. X also operates doors, the axe, and the ravine tree. Walking onto an open path still changes maps.

Press E near a companion or during their dialogue to open AI chat. The first use starts the local model. Type a message and press Enter to send. Esc backs out of typing. Once the reply arrives, X reads it or E opens another turn.

The Prairie uses its full 640×384 painting with a moving 384×256 view. All four maps render actors against foreground depth at their walkmesh position. The actor scale uses the original field protagonist’s standing height as its reference.

## What changed in 2.8.1: compile fix

- `Battle.cs` reused the name `nc` for two counts in one method (the character tables and the HUD palettes), which the C# compiler rejects (CS0136). The palette count is now `nClut`. The slip had been there since 2.3, when the HUD page was added; nothing else changed.

## What changed in 2.8: Zieg's Red-Eye Dragoon form, monsters facing the party

**Monsters face the party.** Party and monster models both face -z in their files, but the monsters were given the party's turn, so they stood with their backs to you. They're now turned the other way.

**Zieg's real battle model: Zieg Feld.**
- The winged Zieg in the bestiary is a real battle model. He is monster **387, "Zieg Feld"** in S_BTLD (12,000 HP): the disc 4 boss, fought in formation 442. My name list in 2.6 stopped at 363, which is why I missed him.
  - His mesh is DRGN0 3137 + 387.
  - His texture is formation 442's page for him (DRGN0 2625 + 442), the second page in the formation's type order.
- His rig is the Red-Eye Dragoon's: the same 29 parts, in the same order, as Dart's Dragoon form (DRGN0 4012). So Dart's Dragoon animations drive him directly:
  - 4012: hover, hurt, fall, low HP;
  - 4103 (Dart's Dragoon move file): flying in (36), flying back (38), the rise out of the transformation (41), the victory flourish (47) and the sword stroke of the Dragoon Addition (16).
- Zieg's **human** form still has no battle model on the disc, so he keeps Dart's recoloured one.
  - His field model's 15 parts don't line up with a battle rig's local frames, and its mesh is much lower-poly.
  - Zieg Feld's head can't simply be moved onto Dart's body either: the two heads sit in different local frames.

**The Dragoon command works for Zieg.**
- Once his SP reaches 100, choosing DRAGOON whites him out. Zieg Feld rises from the glow under a "Red-Eye Dragoon" banner, and the turn continues in the Dragoon menu.
- The Dragoon menu is the game's **D-ATTACK** (sword) and **MAGIC** (the wand icon from the HUD page), with the game's own labels.
  - D-Attack is the **Dragoon Addition**: he flies to the target and makes five sword strokes. The first always lands, and each further stroke needs a timed press (the same square).
  - Magic is shown dimmed: Dragoon magic isn't built yet.
- **Dragoon stats** come from S_ITEM's Dragoon table (0x163d4: 9 characters × 6 Dragoon levels × MP, spell, D-AT, D-MAT, D-DF, D-MDF). At Dragoon level 1, Dart's row (used for Zieg) gives MP 20, D-AT 150%, D-MAT 200%, D-DF 200% and D-MDF 200%.
  - D-Attack hits with AT × 150%.
  - Enemy hits on him use DF × 200%.
- **SP cost:** one Dragoon turn costs 100 SP. At level 1 that is one action. At his next turn he glows back into human form and takes an ordinary turn. No SP is gained in Dragoon form.
- **Rose and Shirley** still get "Dragoon form isn't in this build yet". Rose's Dragoon model (4018) and moves (4106) are on the disc. Shirley would use Miranda's (4028 / 4111) recoloured. That's the next step if you want it.

**My estimates, not the game's:**
- the Dragoon Addition's per-stroke damage (5 × 40%);
- the transformation's timing and glow. The game's transformation is a long effect sequence that isn't decoded.

**Fixed:** the DRAGOON label no longer shows a sliver of the next letter.

## What changed in 2.7: monster textures fixed, PS1 transparency

Checked against the bestiary sheet, all four Prairie monsters had the wrong textures. The cause: monster textures aren't stored per monster. DRGN0 2625 + formation holds one texture page per monster type in that encounter, in the order of the formation's monster list. I had been loading 2625 + monster id, which is another encounter's page.

Each monster now takes its page from an encounter it appears in:
- the Vampire Kiwi's head and body are gold, not green;
- the Mole's mound is green moss, not orange lava;
- the Mantis is all green, without stray navy patches;
- the Crescent Bee is orange-brown.

Their HP (Mantis 20, Crescent Bee 9, Mole 16, Kiwi 13) already matched the bestiary.

The battle renderer also now does the PlayStation's semi-transparency. A polygon marked semi-transparent blends with what's behind it using the texture page's blend mode: half-and-half, add, subtract, or add a quarter. For textured polygons only the texels with the STP bit blend. What this changes on screen:
- the Mole's ground shadow subtracts instead of showing as a black ring;
- the Bee's wings and the Mantis's wing membranes are translucent;
- the stage's clouds, which drew as dark slabs before, now glow against the sky as additive sprites.

## What changed in 2.6: real battle models and animations

The party now fights with the heroes' own battle models and battle animations from disc 4 (DRGN0), not scaled-up field models:
- **Rose:** her battle model (DRGN0 4000, texture 3999) and her animations: stance, hit, guard, fall, low-HP kneel, run, jump back and victory. She attacks with her real **Whip Smack** Addition animation (4055, slots 16-17).
- **Shirley:** **Miranda's** battle model (4010), recoloured like her field model.
  - The blonde hair (untextured polygons on the head) is now red.
  - The red-brown armour (texture palettes 497/499/504/506/508) is now light blue.
  - The headband (palette 502) is now white.

  She shoots with Miranda's own bow animation (4095, slot 16).

  The disc also has a real battle model named **Shirley** (enemy 288, from the Shrine of Shirley), with red hair, a robe and a bow. Switching to it is a one-line change.
- **Zieg:** there is no battle model of Zieg in human form on the disc. (His Dragoon form, Zieg Feld, is there: see 2.8.) He uses **Dart's** battle model (3994), recoloured towards his field model: lighter blond hair, the red headband turned into a gold circlet, and grey trousers turned to red armour.

  Since Zieg already uses Dart's stats and Additions, he now plays **Dart's real Addition animations**: Double Slash (4033) and Volcano (4034).
- **Attacks:**
  - Melee attacks dash in with the run animation, then play the Addition's clips. The clips carry the forward lunge themselves, so the hero is placed to finish right beside the target.
  - Each hit lands about halfway through its clip. The timing squares follow those hits.
  - A broken chain stops after the last landed hit, and the hero then jumps back home with the jump-back animation.
- Where the animations live: DRGN0 3993-4030 hold the nine heroes' battle models (and their Dragoon forms, 4012-4030), each paired with its texture. 4032-4102 hold each hero's Addition files: slot 16 onward is the Addition, 34-63 the shared moves.

## What changed in 2.5: the command bar, matched to the original

The command bar was rebuilt against native-resolution screenshots of the original (see `preview/bar_compare.png` in the chat):
- **Size, spacing and position.**
  - Icons are drawn at their own size (16 px), 20 px apart.
  - They sit on a pale translucent blue band that fades in from the left, at a fixed spot left of centre just above the status window. That is where the original puts the bar in all five reference shots.
- **The icons' own colours.** The HUD page stores the icons as plain shading ramps; the game colours them with palettes kept elsewhere. Each icon's colours were measured index by index from the screenshot:
  - grey blade and blue hilt on the sword;
  - green shield with a yellow face and gold crest;
  - red-brown chest with gold bands;
  - gold boot with a dark red outline;
  - blue Dragoon orb with a white highlight.
- **The chosen icon** sits on a soft pink glow and keeps turning through its three frames on the page. The sword turns from diagonal to upright, as in the screenshots where it stands straight up. Its name (ATTACK, GUARD, ITEMS, ESCAPE, DRAGOON) sits just above and to the left of it, in the game's lettering.
- **Dragoon** appears as a fifth icon once a character's SP reaches 100, as in the game. The transformation itself isn't built yet.
- The Addition no longer shows on the bar. Up/Down still switches it on Attack, and the new name shows for a moment.

## What changed in 2.4: the battle screen, matched to the original

The battle screen is laid out like the original's, using art from the battle HUD page (DRGN0 4113):
- **One status window** runs across the bottom in the game's blue with its frame.
  - Each member has a portrait (24x32, shown at 1.5x), their name, HP and MP in the game's digits, and an SP gauge with their Dragoon level.
  - The acting character's portrait gets the white frame.
- **Portraits:**
  - Rose's is the game's own.
  - Shirley's is Miranda's with red hair and a white headband, matching her field model.
  - The game has no Zieg portrait, so Zieg uses Dart's with the red headband painted out as blond hair.
- **SP** now fills from landed Addition hits: 35 per Double Slash or Whip Smack, 20 per Volcano or bow shot. It caps at 100 (Dragoon level 1) and carries over between battles. All three show MP 20/20 (Dragoon level 1). The Dragoon command itself isn't in yet.
- **Command row.**
  - The icons sit on a glowing blue band near the acting character, each in its own colours: blue sword, green shield, gold chest, gold boot.
  - The chosen one has a pink glow, with its name above in the game's lettering, and on Attack the current Addition beside it. Left/Right picks a command; Up/Down picks the Addition.
  - The green shield and blue pointer are recoloured from the page's palettes. The game colours them from palettes outside the page.
- **Targeting** hides the icons and shows a wide name window at the top, with the game's blue pointer bobbing over the target.

## What changed in 2.3: the battle menu

The battle HUD now uses the game's own battle texture page (DRGN0 file 4113, loaded at VRAM 768,0), stored in `Battle.bin`:
- **Command row.** The Attack (sword), Guard (shield), Items (chest) and Escape (boot) icons float over the acting character's status window.
  - Left/Right moves between them. The chosen icon is gold and lifted; the others are dimmed.
  - Its name (ATTACK, GUARD, ITEMS, ESCAPE, in the game's own lettering) sits in a small window above.
  - On Attack, the window also shows the current Addition. Up/Down switches Addition when a character has more than one.
- **Status windows** show HP with the game's HP label and status digits. Low HP (under 25%) turns the current value gold.
- **Damage numbers** use the game's big battle digits with a small hop. Heals use the blue palette, and misses show the game's "Miss" graphic.
- **The item list** shows the potion count in the game's digits, with a description line underneath.

## What changed in 2.2: battles

Walking on the prairie (40), the path outside (41) and the ravine (43) now leads to random battles, using the
game's own encounter data for those maps. The shack has no encounters, as in the original. F4 turns encounters off and on.

**What comes from your disc** (`tools/export_battle.py` → `app/Battle.bin`):
- **Encounter tables** (field overlay SMAP): each map's battle stage (10, the prairie field), encounter rate (6) and four formations, picked 35/35/20/10%.
  - Prairie: Mantis + Crescent Bee · Vampire Kiwi ×2 · Kiwi + Mole + Kiwi · Mole
  - Path outside: Mole ×2 · Kiwi + Mole + Kiwi · Mantis + Kiwi · Kiwi
  - Ravine: Kiwi · Mantis · Crescent Bee · Mole
- **Formations** (S_BTLD): which monsters appear and where each one stands.
- **Monster stats** (S_BTLD): HP, AT, MAT, SPD, DF, MDF, evasion and element, plus their names.
- **Monster models, textures and animations** (DRGN0): idle, hit, and two attacks for each Prairie monster.
- **Battle stage 10** (DRGN0): the ground, trees and rocks with their textures and shading.
- **Character level tables** (S_ITEM): Zieg uses Dart's stats, Shirley uses Shana's (Miranda shares them), and Rose uses her own. Everyone is level 7, about where the original party crosses the Prairie.

**How a battle plays**
- The field spins and whitens into the battle, then the camera sweeps in.
- Turn order fills by SPD.
- On a party member's turn:
  - **Attack** uses an Addition, and the first hit always lands. For each further hit, a white square closes onto a blue one over the target: press E, Enter or Space as they meet. A mistimed press ends the chain.
    - Zieg has Double Slash (100 + 50%) and Volcano (4 × 50%, from level 2). Switch between them with Left/Right on the Attack row.
    - Rose has Whip Smack (75 + 25%).
    - Shirley fires a single bow shot, like Shana.
  - **Guard** halves damage until her next turn and restores 10% HP.
  - **Items** holds 5 Healing Potions, each restoring 50% of max HP.
  - **Escape** works 90% of the time.
- Damage uses the community-documented formulas:
  - Additions: floor(hit% × AT / 100) × (LV + 5) × 5 / DF.
  - Enemies: floor(AT² × 5 / DF), halved by Guard.
- The Crescent Bee's 20% evasion can make an attack miss.
- Monsters flash when hit and dissolve when defeated.
- HP carries over between battles. Entering the shack rests the party and refills the potions. If everyone falls, Rose wakes in the shack.

**Not from the disc (yet)**
- Monster AI scripts: monsters simply attack a random party member, using their own attack animations.
- EXP, gold and drops (rewards table not decoded): there's no levelling.
- Equipment, SP and Dragoon forms.
- Escape chance: I didn't find the per-battle value, so 90% is my placeholder.
- The panoramic battle backdrop: its format isn't decoded yet. The sky uses the stage's haze colours from that file, as a gradient.
- Party members fight with their field models (scaled up) and field animations, with no attack animations of their own.
- The square-timing window (±0.09 s) is my approximation of the game's.

Rebuild: `python tools/export_battle.py app/Battle.bin DRGN0.BIN S_BTLD.OV_ SMAP.OV_ S_ITEM.OV_` (all disc 4 files).

## What changed in 2.1

- **Two new maps, connected as in the original** (disc 1 field maps):
  - **40, the prairie**: up the stone stairs at the top left of the yard.
  - **43, the ravine**: along the fenced path at the top right of the yard.
  - 41, the yard, and 42, the shack, as before. Every way out has the spinning red marker.
- **All four maps are rebuilt straight from your disc 1** into `app/Maps.bin`. That covers the painted background, the foreground cut-outs, the per-pixel depth, the game's camera and the walkable floor. FieldScene.dll is no longer used. Against the old DLL, maps 41/42 come out pixel-identical, and the new engine draws characters identically too.
- **Party follow-the-leader.** Zieg falls in behind Rose when she leaves the shack. Shirley joins when you talk to her or leave the yard. They walk Rose's own path in single file, with their walk and idle animations, and line up behind her on every map change. The lookout and the recruit stay at their posts. You can still talk to anyone, party members included.
- **The axe and the tree.** In the original, the axe comes from the shack and the tree stands on the stump in the ravine. Take the axe from the tool nook at the far left of the shack (the game's '!' icon shows when you're close), then fell the tree at the end of the ravine path. The tree is the game's own model and animations (stand, shudder, fall).
- Walking off the screen edge only works where the map has a real exit; the other edges are closed (see below).

Not yet: random encounters and battles. Those are the next step.

### Map notes
- Connections are by floor polygon: yard 14/24 lead to the prairie, prairie 4/5/7 lead back, yard 5/29 lead to the ravine, ravine 5/6 lead back. `tools/reach.py` checks that every exit can actually be walked to.
- The yard's top-centre path (floor polygons 0/1/3/4/7) is fenced off from the yard in the game's own walkmesh, so it stays closed. The yard's bottom edge and the prairie's other edges lead to maps that aren't built yet.
- The screen centre isn't stored in the map files. For 41/42 it comes from FieldScene.dll (96/128). For 40/43 I solved it (96/128) from where the foreground cut-outs meet the floor, then checked it by eye against the floor mesh.
- Rebuild everything with `python tools/export_maps.py app/Maps.bin DRGN21.BIN` and `python tools/export_cast.py app/Cast.bin DRGN24.BIN DRGN21.BIN` (disc 1's DRGN21 is needed for the tree and the opening).

## What changed in 2.0

- **Smoother, slower breathing.** The game's base stand (slot 1) stores its breathing in steps of 1/4096 of a turn and loops every 1-2 seconds, so with linear blending it ticked and looked like panting. The exporter now treats each idle as a periodic signal and keeps its lowest three harmonics. It then rebuilds the idle as a seamless smooth curve with the same depth, stretched to a resting breath: Rose 4.0 s, Zieg 4.4 s, Shirley 4.2 s, lookout 3.8 s, recruit 3.4 s (staggered so nobody breathes in sync). The breath length is the 4th value on each IDLE entry in `tools/export_cast.py`.
- Talk and walk use curved (Catmull-Rom) blending between keys instead of straight lines, with the same timing.

## What changed in 1.9

- **Idle animations match the game.** Every character now idles on animation slot 1, the game's base stand, which moves less than 2 degrees (breathing). 1.8 looped cutscene gestures as idles: Rose's slot 13 swings 60 degrees, Zieg's slot 7 31 degrees, the lookout's slot 4 20 degrees.
- **Talk gestures play once** when a line starts (Rose when she speaks, the listener when they reply), then return to the stand. Before, they looped for 1.5 seconds or more.
- Playback is 20 frames a second, two interpolated frames per keyframe. That matches the frame count stored in each animation file, which is always twice its key count.

## What changed in 1.8

- **Exit markers.** The game's spinning red triangle (12 frames, from the field overlay SMAP.OV_) now hovers over both map connections: the shack doorway inside, and the porch outside.
- **Darker boxes outdoors.** Indoors the box lets half the scene through (PS1 mode 0). Outdoors it lets 30% through, so text reads over the bright prairie. This is `BackgroundKeep` in `app/Ui.cs`.
- **Facing.** The shack opens with Rose and Zieg facing each other. Whoever you talk to turns to face Rose at once, and they stay facing for the whole conversation.
- **Shirley's headband** no longer has the red hair strand crossing it.
- `tools/export_ui.py` now takes the field overlay too: `python tools/export_ui.py app/Ui.bin DRGN0.BIN SMAP.OV_`

## What changed in 1.7

- **Speech boxes use the game's own UI art**, extracted from your disc 4 (DRGN0 entry 6669) into `app/Ui.bin`:
  - the Latin dialogue font (16x12 cells, proportional widths measured from the glyphs)
  - the bronze bevelled text box frame, 9-sliced to fit the text
  - the animated red 'next' arrow (7 frames), shown once a line has finished typing
- **Name plate** on every box (Rose, Zieg, Shirley, Lookout, Recruit), in the same frame.
- **Transparency** is PS1 semi-transparency mode 0 (half scene, half fill) over a dark navy gradient. The colours are the `Fill*` values at the top of `app/Ui.cs` if you want to tune them against a real screenshot.
- Everything is drawn at the field's native 384x256 and scaled with hard pixels, like the console.
- **Shirley's headband is white.** Miranda's head palette draws the band with entries 0-4 and 6, which now map to a white/grey ramp; the rest of that palette stays red hair.
- New tools: `tools/export_ui.py` (rebuild Ui.bin from DRGN0.BIN), `tools/uibox.py` (Python mirror of the box renderer, for previews).

## What changed in 1.6

- **Shirley replaces the healer.** She's built from Miranda's disc 4 field model (DRGN24 submap 986, object 1): blonde hair recoloured red, the copper armour pieces (shoulders, chest, belt) recoloured light blue. Face, gloves, boots and the white top are untouched. She uses Miranda's own stand and gesture animations, and the Shirley personality and greeting from 1.4.
- Recolours are data, not hand-painted textures: see the `spec` list in `tools/export_cast.py`. Each rule names body parts, palette rows (or `'flat'` for untextured polygons) and a rule (`hair_red`, `armor_lightblue`). Add more rules there to build other Old Guard members the same way.

## What changed from 1.4

- **Cast trimmed.** Inside the shack it's just Rose and Zieg. Outside are three people (in 1.5: a lookout, a healer and a recruit).
- **Real field (non-combat) models from your disc 4**, replacing the Dragoon battle forms:
  - Rose: DRGN24 submap 758, object 1 (her field model; the lavender palette in 1.4 was the wrong colour table)
  - Zieg: DRGN24 submap 758, object 2 (his field model from the ending scene with Dart and Rose)
  - Lookout / Recruit: DRGN24 submap 593, objects 2 / 4
  - Shirley: DRGN24 submap 986, object 1 (Miranda), recoloured
  - Animations are the game's own: idle, talk gesture, and Rose's walk.
- **Dialog boxes** are drawn into the 384×256 field itself, above whoever is speaking (or under their feet if there's no room), with typed-out text and a blinking arrow. The display is pixel-sharp, with no smoothing, like the console. Your typing still happens in a slim strip at the bottom.
- The cast is no longer tied to array order. Each resident names its model (`Model` field in `Shack.cs`), so you can rename, move or re-role people freely.

## Files

- `app/Shack.cs`: the scene, cast, dialogue flow and text boxes
- `app/Field.cs`: the software renderer (maps from `Maps.bin`, characters and props from `Cast.bin`)
- `app/Runtime.cs`: unchanged (local Gemma via llama.cpp)
- `app/Maps.bin`: the four field maps rebuilt from disc 1 (replaces FieldScene.dll)
- `app/Battle.bin`: Prairie encounters, monsters, stage, level tables, battle HUD page, portraits, the party's battle models and animations, and Zieg's Dragoon form (Zieg Feld) from disc 4
- `app/Battle.cs`: the battle scene (3D stage renderer, turn order, Additions, Guard, Items, Escape)
- `app/Cast.bin`: characters baked from your disc
- `app/Title.cs` / `app/Title.bin`: the title screen (logo, burning-logo mesh, carved dragon, "An Old Campaign")
- `app/Ui.cs` / `app/Ui.bin`: dialogue font, frame and arrow from your disc, drawn into the field buffer

## Swapping characters (tools/)

Python 3 + numpy + Pillow. These read your own disc images; nothing from the game is included.

    python tools/sevenz.py "Disc 4.7z" disc4            # if your image is in a .7z
    python tools/psxiso.py disc4/*.bin get /SECT/DRGN24.BIN DRGN24.BIN
    python tools/catalog.py DRGN24.BIN d4               # contact sheet of every field model -> d4_sheet.png
    DRGN=DRGN24.BIN python tools/subrender.py 758,593 subs.png   # render whole submaps with textures
    python tools/export_cast.py app/Cast.bin DRGN24.BIN # rebuild Cast.bin (edit the `spec` list to change who/which anims)

Format notes found along the way: field objects take 33 slots each in a submap bundle (TMD + up to 32 animations); part rotations are applied as Rz·Ry·Rx; textures are relocated per object into 64×128 blocks of the three trailing VRAM pages. The block is matched by palette-row fingerprint (`subrender.assign`).

## Known limits

- The Old Guard (Damia, Shirley, Belzac, Syuveil, Kanzas) only exist in the game as Dragoon battle forms or ghosts, so field versions have to be built by editing existing party models (as done for Shirley).
- Models are drawn unlit, with a flat ambient shade per field (0.8 inside, 1.0 outside), rather than the PS1's per-vertex lighting.
- The game's font only has the characters it ships with. Curly quotes, ellipses and semicolons are mapped to the closest ones it has, and anything else becomes '?'.
- The box fill colour and the name plate's placement are my best reading of the game, not measured from a screenshot.
- Not compiled here (no Windows/.NET in my workspace). If the launcher reports an error, attach `Shack-Report.txt`.
