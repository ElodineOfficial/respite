# The original battle system, isolated: the camera first

This folder holds the game's own battle code, taken from US Disc 4 and made readable, plus a map of how it works. Since 4.23.5 the camera part runs in the game (see **The port**, below). The camera is traced all the way down. Everything else that runs during a battle is mapped in `symbols.tsv`, ready for the same treatment.

**Regenerate everything from your disc:**

    pip install capstone
    python research/battle/extract_battle_code.py "Legend of Dragoon, The (USA) (Disc 4).bin" research/battle/out

**What's here:**

| File | What it is |
|---|---|
| `out/code/MAIN.bin` | The main program. SCUS_945.86 holds it packed (BPE at file offset 0xa00). Runs at 0x80010000. |
| `out/code/BTTL.bin` | The battle overlay, unpacked. Runs at 0x800c6688. Holds the battle flow, combatants and camera. |
| `out/code/S_BTLD.bin`, `S_EFFE.bin` | The second overlay slot (0x800fb778): battle data while loading, then effects. |
| `out/code/camera_script.bin` | DRGN1 file 401, the camera "director" script. |
| `out/code/player_script.bin` | The party's battle script, packed inside S_BTLD. |
| `out/camera_code.s` | The camera system's machine code (156 functions in BTTL), labelled, with its 10 dispatch tables. |
| `out/camera_script.txt` | The camera script, with each routine labelled by its camera number. |
| `out/player_script.txt` | The player script, decoded. |
| `out/checks.txt` | What was checked against the disc, and the result. |
| `symbols.tsv` | 986 battle-time functions: address, overlay, layer, name. |
| `script_functions.tsv` | The 452 numbered script functions available in battle (`call N`). |
| `scriptdis.py`, `scriptflow.py` | A disassembler for the game's script bytecode, and a control-flow follower. |
| `function_slots.json` | The battle's script function table (474 slots), rebuilt from MAIN's boot copy loops. |
| `psxcpu.py` | A small PlayStation CPU and GTE that runs the disc's own code: the reference for the tests. |
| `camref.py`, `vmref.py` | The original camera code, and the original interpreter running the camera script, in `psxcpu.py`. |
| `recompile.py` | The static recompiler: BTTL's camera and what it reaches, MIPS to C# (`app/PsxCode.g.cs`). |
| `test_port.py` + `TestPort.cs`, `test_vm.py` + `TestVm.cs` | The differential tests: the port against the emulated original, frame by frame. |
| `recompile_battle.py` | The whole-program recompiler: MAIN, BOOT, BTTL, S_BTLD, S_EFFE, S_ITEM from your disc, one C# file each. |
| `runtime/` | Running it: `PsxProgram.cs` (routing by overlay), `Host.cs` (bring-up host), `Hw.cs` (the hardware), `HleBios.cs` (the BIOS calls). |

**Where the names come from, and how far to trust them.** Function names come from Severed Chains, the community decompilation of this game. Its methods carry the original addresses. Nothing was taken on trust:
- **Addresses:** every one of the 986 functions in `symbols.tsv` begins a real function in your disc's code (a stack-frame prologue, a function end just before it, or a call or table pointing at it). These are the battle overlays' functions, the script engine's and the effects'. The 23 battle addresses that failed the check are left out.
- **Camera:** all 156 camera functions check out, and all 112 entries of the camera's 10 dispatch tables point where the decompilation says.
- **Script numbering:** the game's own function table lists the camera calls in the order the decompilation numbers them.
- **Behaviour:** every behaviour claim below was read from the disc's machine code or script bytecode. The addresses are given so you can check them in `out/`.

---

## How the camera works, top to bottom

The camera has six layers. Layers 2 to 6 now run as the original; Battle.cs plays the callers in layer 1.

### 1. Callers: who asks for camera work

Nobody moves the camera directly. Any code or script asks for **camera N** by writing N into game variable 44. These are the callers found so far:

| Who | When | Camera | Where |
|---|---|---|---|
| BTTL (battle start) | The opening | The stage's opening id + 1 (Prairie: 2 or 3) | S_BTLD stage table |
| Player script | The end of an item or other non-attack action | A helper waits 20 frames, then asks for 33 (back to the preset) | 0x2c14, called from 7 places |
| Player script | Attack | 0x8d0c: if the target's size class (stat 63) is under 4, 67, 68 or 69 at random; otherwise 67 or 69 | 0x8d0c |
| Player script | Jumping home | 226 (back to the preset, `var[54]` = 17 frames), and the lens eases from 320 to 338 over 17 frames | 0x7698, 0x7938 |
| Player script | End of the action | 226 over 16 frames, lens back to 320 over 16 frames (227 after camera 68) | 0x85b0–0x8614 |
| Player script | Items and other actions | var[80] = the user and var[81] = its target, which later shots follow. Some paths also ask for 76 | 0x2b14, 0x2aec |
| Monster scripts | Their own moves | Their own choice: the Mantis's and Crescent Bee's second attacks ask for 82 | DRGN1 file id + 1 |
| Battle menu (BTTL) | The rotate-camera button | 33, after moving to the stage's next preset | 0x800f6590 |
| BTTL (battle end) | Victory / defeat | 195 / 211, from a table at 0x800fa6c4 | 0x800c80b0 |

### 2. The director: DRGN1 file 401

One script runs for the whole battle (main loop at 0x40, once a frame):
- **Requests:** when var[44] holds a request, it copies it, clears var[44] to −1, and resets the stage counters var[88] and var[89].
- **Every frame:** it calls routine N from its table at 0x9764. Routines are re-entered every frame, not run once.
- **Stages:** most routines step through numbered stages. var[88] is the stage, and a routine moves itself on with `incr var[88]` when a stage's work is done. Waits inside a stage (`wait stor[28]`) hold the routine there.
- **Chaining:** routines can roll dice and request another camera. For example, 82 picks 83 or "no change" at random.
- **Size:** 237 routine slots; **103 do something** (1–37, 67, 68, 76, 77, 82–151 in part, 195–200, 211–214, 226–236).
- **Data:** the presets are tables inside this script: viewpoints at 0x3cd4, look points at 0x4184.

### 3. Camera calls: script functions 32–50

| Call | What it does |
|---|---|
| 32 | Reset all camera movement |
| 33 / 34 | Set the viewpoint / refpoint (the look-at point), by mode |
| 35 / 36 | Move the viewpoint / refpoint over N frames at a steady speed |
| 39 / 40 | Accelerate the viewpoint / refpoint: speed changes steadily, with the script giving either the start speed or the end speed |
| 37 / 38 | Move variants: viewpoint / refpoint (`FUN_800db688`, `FUN_800db79c`) |
| 41 | Is the camera still moving? |
| 42 | Measure: where a point is, in the terms of a mode |
| 44 | Wobble (screen shake) |
| 45 | Stop camera movement |
| 46 | Twist (roll) |
| 47 | Zero the speed change |
| 48 / 49 / 50 | Set / get / move the projection plane (the lens) |

Arguments:
- **Positions:** 8-bit fixed point (divide by 256).
- **Angles:** 4096 to a turn.
- **Even modes** place a point by **offset**; **odd modes** by **orbit**: angle round, angle up and distance from a centre.
- **The centre:**

| Mode | Viewpoint | Refpoint |
|---|---|---|
| 0 / 1 | the world origin | the world origin |
| 2 / 3 | does nothing | the viewpoint |
| 4 / 5 | the refpoint | does nothing |
| 6 / 7 | a combatant | a combatant |

Note the asymmetry between the two points. The game's scripts only ever use refpoint modes 0, 1 and 6.

### 4. The camera state machine (BTTL)

The camera lives in a struct at 0x800c67f0. It holds the GTE view record (viewpoint, refpoint, twist) at its start, then a viewpoint half and a refpoint half. Each half has its own **state**, stored at +0x120 and +0x121, chosen from 24 per-frame routines (tables 0x800facbc and 0x800fad1c).

A state number is **8 × kind + mode**:
- **Kind 0, settled.** Absolute modes stop updating. **Relative modes keep following every frame**: viewpoint 4/5 follow the refpoint; 6/7 (both points) follow a combatant, read fresh each frame. This is the tracking.
- **Kind 1, a steady move.** A step is added each frame for N frames. Orbit moves step the two angles and the distance. The `stepType` bits pick the way round: 0 holds that angle, 1 turns it upwards through 4096, and 2 or 3 turn it downwards.
- **Kind 2, an accelerating move.** The point travels in a straight line, or a straight line in angle space for orbits, towards the target. Each frame, the speed changes first (`speed += acceleration`), then the point moves. With the start speed s given, the end speed is 2·distance/frames − s; with the end speed given, it's the other way round.
  - Because the speed changes before it's applied (BTTL 0x800d959c–0x800d95b8), a move that **slows to rest stops short of its target by distance/frames**. One that speeds up from rest goes **past it by the same amount**.
  - In orbit accelerates only the angles accelerate; the distance changes at a steady rate.
- **At the end of a move:** a relative move hands over to the settled state of the same mode, so the point carries on following. An absolute move simply stops.

### 5. Each battle frame

The battle runs at 20 frames a second (VSync mode 3, set in BTTL 0x800c76a0). The first thing MAIN 0x8001890c does each battle frame is call BTTL 0x800d8f10, which:
1. Runs the viewpoint's state.
2. Runs the refpoint's state. A viewpoint that follows the refpoint therefore sees last frame's refpoint.
3. Builds the view with GsSetRefView2L (MAIN 0x8003cfb0) from viewpoint, refpoint and twist.
4. Steps the wobble.
5. Steps the lens.

### 6. Screen and lens

The battle screen is 320 × 240 with a projection plane (focal distance) of 320, both set in BTTL 0x800c76a0. Scripts change the lens with calls 48–50, using the same accelerate rule as the points.

---

## The port (4.23.5): the game's camera, running

Battles now run the game's own camera. Nothing in it is re-typed: the camera script is the disc's, the interpreter that runs it is a one-to-one port, and the camera code is the disc's machine code, translated mechanically. The hand-written `BattleCamera` is gone.

| Piece | File | What it is |
|---|---|---|
| Script interpreter | `app/ScriptVm.cs` | MAIN 0x80015f6c ported by hand: 72 script slots, the 24 parameter kinds, every opcode the battle scripts use, the gosub stack, the allocator and fork/consume, the game's random numbers (MAIN 0x800133ac) |
| Camera code | `app/PsxCode.g.cs` | 194 functions, BTTL's camera and everything it reaches in MAIN, translated by `recompile.py`. Each C# line carries the original address and instruction |
| The machine it runs on | `app/Psx.cs` | Registers, 2 MB of memory and the GTE (the geometry coprocessor), with its register quirks |
| The game's data | `app/BattleCode.bin` | From your disc by `tools/export_battle_code.py`: the camera script (DRGN1 401), BTTL's tables and constants, MAIN's sine and arctangent tables, and S_BTLD's 96 stage camera records |
| The glue | `app/BattleScripts.cs` | Combatants laid out in memory as the game keeps them (state table at 0x800bc1c0, record +0x174 position), the battle functions the camera script calls, and the battle start (S_BTLD 0x80109050 / 0x80109170) |

**Checked against the original, frame by frame.** `psxcpu.py` is a small PlayStation CPU and GTE that runs the disc's own code here. Two differential tests compare the port against it:
- `test_port.py` (camera calls alone): 1,800 random call sequences in every mode, with combatants moving; about 202,000 states. Identical.
- `test_vm.py` (camera script + camera, `vmref.py` running the game's own interpreter): 550 sequences asking for every camera routine that does something; about 94,000 frames. Identical, including the script's storage, its resume point and every variable it writes.

The emulator runs whatever the disc holds, so a mistake in the port shows up as a difference.

**What the battle supplies.** `Battle.cs` still moves the combatants and plays the party's and monsters' parts, so it asks for cameras where their scripts do:

| Moment | Request | From |
|---|---|---|
| Battle start | The stage record into var[46], the opening and the preset from the game's random numbers, var[58] = 0x4f | S_BTLD 0x80109050, 0x80109170 |
| Monsters set up | Flag 4 in their state's stor[7]; monster lists in vars 50–53 | S_BTLD 0x801096a8–0x80109734 |
| Attack | var[80] attacker, var[81] target, then 67, 68 or 69 (67 or 69 for a target of size class 4 or more), kept in var[45][178] | player script 0x8d0c |
| Jumping home | var[54] = 17, camera 226, lens to 338 over 17 frames (call 50) | 0x7938 |
| Home | Camera 227 after 68; otherwise var[54] = 16, camera 226, lens to 320 over 16 frames | 0x8584–0x8614 |
| Mantis / Crescent Bee second attack | var[80] the monster, camera 82; 33 after | their scripts |
| Victory / defeat | 195 with var[59] = the member who acted last / 211 | BTTL 0x800c80b0 |

**Still ours, for now:**
- **Who moves.** The combatants' run-ins, jumps and monster charges are still Battle.cs's, so tracked shots follow our paths.
- **Camera 33 at each party turn.** A safety net: it does nothing when the camera is already within 800 of the preset, which is almost always.
- **The Dragoon transformation.** The game's transformation shots aren't ported, so it's our view, placed with the game's own calls 39 and 40.
- **Call 835 (a combatant's height)** reads the part positions of the model's current animation frame in the game. Battle.bin's `JNT0` block carries each model's idle pose, first key, from the disc.
- **Call 544 (an effect's position)** returns 0. Only cameras 85 and 86 use it, and nothing asks for those yet.
- **Between frames.** The camera steps 20 times a second as in the game. The view drawn in between is blended from the two last steps, except across a cut.
- **The lens** is scaled from the game's 240 lines to our 256 (320 becomes 341), so the picture is framed top to bottom as the game's and shows a little more at the sides.

**One thing that looks like a bug and isn't.** The lens move the party script uses (call 50, mode 2) ends at 339 on the way out and 318 on the way back, not 338 and 320. That's the game's own arithmetic; the emulated original does the same.

**About names.** Some labels in the listings (`out/*.txt`, `symbols.tsv`, `script_functions.tsv`) came from a community decompilation; they're labels only. The port depends on none of them. Every slot and function it uses was found in the disc's code: the function table built by MAIN's boot copy loops (`function_slots.json`), the opcode table at 0x8004e098 and the camera handlers' addresses.

**Rebuilding and re-testing:**

    python research/battle/recompile.py research/battle/out/code app/PsxCode.g.cs
    python tools/export_battle_code.py app/BattleCode.bin SCUS_945.86 BTTL.OV_ S_BTLD.OV_ DRGN1.BIN
    python research/battle/test_port.py research/battle/out/code 200
    python research/battle/test_vm.py research/battle/out/code app/BattleCode.bin 50

The tests need Mono's `mcs` and `mono` to build and run the C# side.

## The whole program (4.23.6–4.23.7, in progress)

The next stage: run the battle itself from the disc's code, with the game's own drawing. Nothing in the game uses it yet.

**Recompiled: all of it.** `recompile_battle.py` reads MAIN and the overlays straight from your disc and translates every function it can find. It writes one C# file per module:

| Module | Where | Functions | Instructions |
|---|---|---|---|
| MAIN | 0x80010000, always loaded | 1,070+ | 56,000 |
| BOOT | MAIN's start-up tail, 0x800c6688, until BTTL loads over it | 30 | 1,250 |
| BTTL | slot 1, 0x800c6688 | 725 | 51,600 |
| S_BTLD | slot 2, 0x800fb778, while a battle loads | 9 | 660 |
| S_EFFE | slot 2, while a battle runs | 353 | 30,400 |
| S_ITEM | slot 2, menus | 152 | 21,300 |

That's about 2,340 functions and 140,000 instructions. Functions are found from every `jal` and every code address built in a register. Pointer tables in data count too, including MAIN's start-up data, which holds the script function table's pointers into BTTL.

A call into a slot from code that can't know what's loaded there goes through `runtime/PsxProgram.cs`. It routes by address to whichever overlay is in memory. Jump tables come in both of the compiler's shapes: a base from `lui`, or a base in a saved register.

Two fixes made it workable:
- **Compile time.** Mono's compiler took minutes over a method with a few dozen `goto`s into loops. Labels are now blocks of a `for (;;) switch`. The whole program compiles in about 1.5 seconds.
- **Interrupts.** Every block entry calls `Psx.Poll`. That's where the host delivers interrupts, as the hardware would between two instructions.

**Building it.** The output isn't in the zip; it comes from your disc:

    python research/battle/recompile_battle.py "<Disc 4>.bin" research/battle/out/whole
    mcs -langversion:5 -nowarn:0164,0162,0168,0219,0649,0414 -out:Host.exe app/Psx.cs app/PsxCode.g.cs research/battle/runtime/*.cs research/battle/out/whole/*.g.cs
    MAXPOLLS=30000000 mono Host.exe research/battle/out/code/MAIN.bin "<Disc 4>.bin" host.log

**Checked.** The camera tests run unchanged against the whole program: `WHOLE=<output folder> python test_port.py …` and `test_vm.py`. Both are identical, so routing, the new code shape and the overlay layout all hold.

**Bring-up** (`runtime/Host.cs`, `Hw.cs`, `HleBios.cs`) runs MAIN from its real entry point, 0x8002ced8 (the PS-X EXE header inside SCUS_945.86). The host supplies:
- **The BIOS calls the program makes:** setjmp, events, the interrupt queue, memory routines.
- **Interrupts the way libapi expects them:** the custom exit set by B0:19 is its `if (setjmp(buf)) dispatcher();`, so the host calls the dispatcher on that buffer's stack. ReturnFromException comes back to the host.
- **The hardware:** interrupt controller, DMA (GPU linked lists, CD, SPU, ordering-table clear), timers, a CD drive reading your disc image (Setloc, ReadN, Init, GetTN, GetID and the rest), the GPU's ports and VRAM transfers, and SPU registers and RAM.

**Where it stands (4.23.7): the game boots from your disc and plays its own title screen.** Everything on screen is the disc's code drawing through the software GPU:
- the "Sony Computer Entertainment America presents" logo;
- the intro background and the animated Legend of Dragoon logo;
- the title menu (New Game / Continue / Option). Continue is greyed because there's no memory card.

The scripted controller presses work. Picking New Game loads the field overlay (SMAP), and the game puts up its own **PLEASE INSERT DISC 1** screen. That's correct: a new game starts on Disc 1, and only Disc 4 is here.

What it took, besides the hardware in `Hw.cs`:
- **The BIOS string routines.** CdSearchFile builds `\OVL\S_INIT.OV_;1` with them.
- **The CD drive starts with its interrupts enabled**, as the BIOS leaves it after booting the disc.
- **GPUSTAT's field bit toggles each VBlank.** VSync waits on it in interlaced modes.
- **Every overlay is recompiled:** TTLE, SMAP, WMAP, TEMP, S_INIT and S_STRM, as well as the battle ones (3,100 functions). The engine-state table at 0x8004dbc0 names each state's overlay.
- **Overlays are recognised by their code**, a few words at known function entries, because MAIN's start-up tail can still sit past the end of a small overlay.
- **Memory card events.** `_card_info` answers "no card" by calling the event handlers the game opened with EvMdINTR.
- **The controller.** libpad's receive buffer for port 1 is at 0x800bedbe (PadInitDirect's buffer; the game decodes it at MAIN 0x8002b40c): status, id 0x41, then the buttons. `INPUT="700:start,715:none,1150:cross,1165:none"` scripts presses.

Run it with:

    INPUT="700:start,715:none,1150:cross,1165:none" SHOTS=50 LENIENT=1 MAXPOLLS=200000000 mono Host.exe MAIN.bin "<Disc 4>.bin" host.log

`SHOTS=n` writes the TV picture every n frames into `shots/` next to the log.

**Next, in order:**
1. **Into a battle.** Either Disc 1 (New Game), or a Disc 4 field with the game state set as a save would set it. A battle uses the same code paths as the title (CD, overlays, GPU), plus BTTL and S_EFFE.
2. **The host inside the app**, as its own window. The engine is built once into a DLL, so the launcher doesn't recompile it every time. Input from the keyboard and pad bindings; the picture drawn at 2x.
3. **Sound:** the SPU, with XA streaming for music and voices.
4. **The two branches.** "New Game" runs the disc as it is. "Old Guard" runs the same engine with our campaign: Zieg, Rose and Shirley in Dart's, Rose's and Miranda's slots, with their models packed in the game's format.

## Next steps (before the whole-program work)

1. **Run the player script** on the interpreter, with the battle functions its attack flow calls (`call 128`/`129` and the movement calls). Then the party moves and asks for cameras by itself, as in the game.
2. **Then the monsters' scripts** (DRGN1, monster id + 1).
3. **The rotate-camera button** (BTTL 0x800f6590: the stage's next preset, then camera 33).
