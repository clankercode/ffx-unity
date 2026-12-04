# Developer tools

- **Sound in automated runs.** A headless run makes no sound unless asked: batch mode (`-batchmode`), the null graphics device (`-nographics`), or a self-test, benchmark or shot flag (`--selftest*`, `--bench`, `--shot`, `--ux-shots`, `--world-frame-times`) mutes it. `--audio` (or `--unmute`) turns sound on for such a run; `--mute` mutes any run, and also leaves the game's mix unplayed (the core's feeder follows the wall clock, which the sweep and bench rely on). Other muted runs still run the game's mix at the normal pace, and only the output is silent: Unity's listener volume is 0, and the game mix, sound replacements, a movie's soundtrack and the self-test tone are muted. Under xvfb without those flags a run counts as a normal one. The log's `FFXU audio: muted (headless)`, `muted (--mute)`, `on (--audio)` or `on (default)` line says which rule applied (`AudioPolicy`). Unity's own engine audio starts before this rule exists, so automated runs still go through `tools/headless-env.sh` (docs/building.md, "Every automated player run goes through `tools/headless-env.sh`").
- **-** toggles the compact FPS HUD (top left: FPS over the last 0.5 s and a 240-frame graph); on by default in dev builds, off in release; `--fps`/`--no-fps` override it for one run, and F9 hides it.
- **F9** toggles display frame timings: the last 240 samples, FPS, mean, p50, p99, and worst. The line chart has guides at 6.25 ms (160 fps) and 10 ms (100 fps). The chart clips at 16.7 ms; the numbers do not.
- **Shift+F12** toggles compact field/battle state. **F12** opens the developer panel. It captures game input while open and provides actor and snapshot views, developer-save and battle requests, and native speed. Hold and Next lock or refresh the view only: they do not stop or single-step the native game.
- **Host memory.** The F12 panel shows what the host has used of the game's memory (`ffxu_host_memory`): how far its 512 MB heap reaches (`heap_used`: the high-water mark, since the pinned host never gives heap space back; with the host patch of the write-up below it is the heap's own figure and can fall, and `heap_from` says which), the address space, and how many cloth set-ups the game built without vertices. The log warns once when the heap passes 85% (`ffx: host memory is filling up`) and once when it is full; past that point loads fail and the game thread ends ([docs/upstream/ffx-host-resource-leak.md](upstream/ffx-host-resource-leak.md)). A cloth set-up the game builds with a piece without vertices is noted with the vertex buffer's create and map answers (`ffxu cloth:`).

## Character pose check

`--selftest-pose --devsave=N` waits for the field and logs, per character, what the snapshot gives its model (`ffx pose:` lines): shown or hidden, position, the root matrix's scale, which bones are posed, which cloth surfaces the cloth frame matches, what a weapon is bound to, and where the character is in the camera's view. Each report also logs the pose time, the host's memory, and the people and objects the game itself has hidden, with its flags and their positions (`not shown by the game`): a model missing from a report has its reason there. Options:

- `--battle=F,G,N` (and `--party=HEX`, eight bytes, the battle party first): the same in that battle. `--pose-summon` then has Yuna summon her first aeon and reports while it arrives. Developer save 12 with `--battle=34,0,0 --party=01000405ff020306` gives Yuna, Tidus and Wakka.
- `--pose-then=N[,N...]` loads those developer saves one after another in the same process (`--pose-repeat=K` runs the list K times): a long session.
- `--pose-walk=MAP[,MAP...]` walks the player through the exit to each map number in turn: a room change as a player makes it.
- `--pose-watch=S` follows a `--loadpack` scene for S seconds instead, with a report after each map change (`--pose-tap` confirms through the talking).
- `--pose-shots=DIR` saves a picture with each report. A headless run needs `--assume-focus` for the harness's key presses to reach the game.

**Character size.** A model is drawn at the size in its root matrix, as the game's own drawing does (`StateView3D.RootScale`). Checked in a picture on a real GPU: Valefor, 4.00, beside Yuna in battle 34. Known, not verified in a picture: `f010` in `mcfr11` (developer save 80), whose root matrix gives 1.30. Not tested: large fiends and airships. Every other character seen in the lane's runs (the party, people, objects, weapons, one fiend) had 1.00.

## Ragdoll check

KO'd fighters fall as ragdolls in the Remastered look (lane R5, `Runtime/Battle/Ragdolls/README.md`). The setting is "KO'd fighters: Ragdoll / Classic" on the Game page; `--ragdolls=on|off` overrides it for a run, and `--look=classic` always keeps the game's own behaviour.

`--selftest-ragdolls` checks it in battle 34 with Yuna, Tidus and Wakka, on the test box only:

```sh
tools/test-box.sh (not published) run --headless --timeout 300 -- --devsave=12 --language=en --assume-focus --selftest-ragdolls \
  --battle=34,0,0 --party=01000405ff020306 --ragdoll-shots=r5
tools/test-box.sh (not published) fetch <stamp>/data/r5
```

- **The KO is drawing-only.** FFXU draws Tidus as KO'd; the game's Tidus is not KO'd and fights on. The check never writes to the game. It drives the battle as a player would: the menus and the game's own boosters.
- **Steps:** the fall, where it checks that the body rests on the floor inside the arena. Then ragdolls off and on again while the body lies. Then Yuna summons Valefor: the body must stay put and be pushed when Valefor lands. Then Valefor is dismissed and the party comes back. Then the revive: the body gets up where it lies and runs back, the hand-back's jump is measured, and it must come before Tidus's next command. Last, the battle goes on to its end with the boosters.
- Once a second it logs the game's state (`game update ... time ... battlers ... order ... the game's positions`): the update, the game's clock, HP, CTB, the turn order and the game's positions. The switch checks compare the game's clock over 2 s before and after each switch. The update number is no measure of pace: on the real clock the game runs 10 to 30 updates a second at a steady 1.0 game-seconds a second. Each check prints `check ok:` or `check FAILED:`, and the run ends with `PASS` or `FAIL`.
- `--ragdoll-clip=DIR` saves every drawn frame of the fall, the switch, the aeon's landing and the way back as JPEGs. The frame rate is capped at 60, so there is one picture per 16.7 ms of game time. Each frame's game time is in `DIR/frames.csv`; its first line says whether the rows were read bottom first (Vulkan: flip them). Encode a clip with `ffmpeg -framerate 60`.
- `--ragdoll-cost=S` KOs all three fighters in the drawing instead. It measures S seconds with ragdolls on, then S seconds with them off: the frame time, the ragdolls' own time a frame and what they allocate. Use it on a GPU run (`tools/test-box.sh (not published) run --timeout 180 --size 1920x1080 -- ...`).

## Benchmarks

Build a Linux player (`FFXU_UNITY_SOURCE=head tools/unity.sh build linux64`) and set `FFXU_GUI_ISOLATION` to the directory of the `isolating-gui-runs` skill. Then:

```sh
tools/bench.sh besaid
tools/bench.sh besaid-walk luca battle
```

The runner uses a private 1920×1080 KWin session, Vulkan and a private data directory. It refuses software-rendered and wrong-resolution results. On a machine with a dedicated Agent desktop, `FFXU_BENCH_AGENT=1` permits fallback to that desktop. Do not run it on a desktop that lacks the dedicated Agent desktop. Set `FFXU_PLAYER_DIR` to use a different build root.

Standalone options: `--bench=besaid|besaid-walk|luca|battle` and optionally `--bench-json=PATH`. A ready scene settles for 4 seconds, then records a 10-second VSync-off, uncapped window. JSON under `.scratch/b5/bench/` contains wall frame timing, budget misses, GC counts and available Unity counters. `-1` means the counter was unavailable, not that its cost was zero.

## Developer-save sweep

See [the reference oracle](reference-oracle.md) for the required Classic map-only manifest and images. With the Linux build ready:

```sh
tools/sweep.sh 7 22
tools/sweep.sh all
```

The sweep runs once per save, serially in CPU-rendered Xvfb. The local Markdown and JSON reports (`.scratch/sweep/`) distinguish successful captures from exact map/update matches. Mean difference is a diagnostic, not a PASS threshold; compare exact matches first. Missing images and timed-out games are reported, not silently skipped. Use `--timeout SECONDS` to change the per-player deadline.

## Room animation check

`--selftest-room-anim=DIR` (with `--devsave=N`) walks to a room and writes what every drawn frame showed, at each frame rate cap asked for. Room 146 (bsyt03, the Monks' Chamber and its lamps) from developer save 8, on the test box's GPU:

```sh
tools/test-box.sh (not published) run --timeout 420 -- --devsave=8 --language=en --assume-focus --selftest-room-anim=r146 \
  --room-anim-walk=17/83,42/84,146 --room-anim-fps=30,144,0 --room-anim-seconds=6 --room-anim-shots=12 \
  --room-anim-picture-every=100000
tools/test-box.sh (not published) fetch <stamp>/data/r146
```

- `--room-anim-walk` lists the rooms to walk through by map number (`/` between alternatives when the story picks the event); the walk is the room map check's, over the walk mesh, and it confirms dialogs on the way.
- `--room-anim-fps` lists the caps to measure at (0 is uncapped). Reading the picture back every frame holds the frame rate near 50, so `--room-anim-picture-every=N` reads only every Nth; the last `--room-anim-shots` frames of each cap are always kept as pictures.
- `DIR/fps-N.csv` has one row per frame: the game's update, the effect capture shown (update, draws, vertices), what was drawn, and the picture's mean brightness in a 16 x 9 grid.
- It fails when Unity refused a mesh upload (`Mesh.vertices is too small`): that is an effect capture drawn with the last capture's vertices, which made build 011's lamps flicker.

A hidden run on test-box-2 draws about 4 frames a second, so measure frame rates on test-box only.

## Manual save round trip

Run two player processes sequentially under `timeout` in private GUI isolation. For both, set `FFX_NO_STEAM=1` and use the same explicit `--data-dir` below `.scratch` (empty before the first run). With private Xvfb pass `--assume-focus`; without a window manager the native input device may not acquire focus. Run `--selftest-saves` first to write a manual Besaid save, then `--selftest-saves=load` to check loading that save from the title menu. Keep the resulting private test folder out of git.
