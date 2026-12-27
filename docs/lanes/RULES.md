# Lane rules (every subagent working in this repository)

These rules apply to every lane (subagent, worktree or workflow) in ffx-unity. A lane's
brief adds its scope; these rules never change per lane. Read them once, follow them always.

## What this project is

ffx-unity ("FFX Unity", FFXU) ports FINAL FANTASY X (Steam HD Remaster) to Unity 6.3 LTS
(URP). The game logic is **ffx-rust** (an MIT OR Apache-2.0 Rust reimplementation, pinned as the
submodule `upstream/ffx-rust`), embedded in Unity through a native library. The architecture is a
port of **gd-ffx** (`upstream/gd-ffx`, MIT OR Apache-2.0, a Godot 4 frontend for the same core):
its Rust GDExtension becomes our C-ABI library, its C# views become Unity views.
Read `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` for the design and
`docs/research/` for the research behind it.

## Hard rules

1. **Nothing of the game is ever committed or shipped.** No game files, no extracted or converted
   assets, no decompilation output, no saves, no textures or maps made from the game's. The game is
   read from the player's own Steam install at run time.
2. **The game folder and Steam are read-only.** Never write under a Steam library, a Steam prefix
   (`compatdata/...`), or the game folder. Never let a run reach a Steam account: every run of the
   game core sets `FFX_NO_STEAM=1` and passes an isolated documents folder (`--documents`, under
   `.scratch/`). Saves of the machine's owner are never read or written.
3. **`upstream/` is read-only.** The submodules are references. Do not edit, commit in, or format
   them; do not leave them on another commit. Changes that upstream needs are written up in your
   report, not applied there.
4. **Privacy in tracked files.** No home paths, user names, e-mail addresses or machine-specific
   absolute paths in tracked files (code, docs, scripts, scenes, project settings). Resolve paths
   from the repository root, environment variables (`FFX_GAME_DIR`, `FFX_RUST_DIR`) or settings.
5. **Licences.** Code ported or copied from gd-ffx, ffx-rust or Godot keeps its licence notice
   (MIT OR Apache-2.0; Godot's math is MIT). No GPL code in anything that ships. Fahrenheit and
   VBFExtract are references for facts only: do not copy or port their code. List third-party code
   you bring in, with its licence, in `THIRD-PARTY-NOTICES.md`.
6. **The machine is shared and short on memory.** Every heavy command (cargo, the Unity editor, a
   player, Godot, the game core) runs through `tools/capped.sh` (the shared 18 GB cap, no swap) with
   `nice -n 15` (`tools/unity.sh` and `tools/native.sh` do both; other projects' live tests stop when the
   machine's load passes 30, 2026-12-04). **Three FFXU builds at a time** (`FFXU_BUILD_SLOTS` in
   `tools/shared.sh`, the owner, 2026-12-06; each job gets 3 cores (`FFXU_CPU_QUOTA`), cargo 4 jobs, a Unity
   editor 2 job workers, and the slice caps them all together at 8 cores and 18 GB). Cargo and Unity take a slot
   (`tools/native.sh`, `tools/unity.sh` and `tools/capped.sh cargo|unity`; "Waiting for another FFXU build"
   means every slot is taken). Never bypass it. Every wait and hold is logged to the main tree's
   `.scratch/build-lock.log` (queued, acquired, released, worktree, command, wait and hold seconds), and a
   waiting message names the current holders and how long they have held. A filtered test
   (`tools/unity.sh test EditMode <filter>`) is a small job: it leaves a ticket in
   `.scratch/build-small-next/` and ordinary waiters hold back for it, within the same slot count and memory
   cap; a progress build's priority remains highest. Never kill a process you did not start, and kill yours by
   exact PID. Player runs are not this lock: they go through `tools/xleft.sh`, on x-left or hidden on this
   machine (`--host x-boss`), and a lane waiting on a slot should still use a free box. A lane may also put the
   editor on x-left (B556): `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64|check|test EditMode <filter>`
   syncs the project there (Library warm; one editor on the whole host at a time under a host lock taken by the
   editor's own session, ended at `FFXU_UNITY_REMOTE_TIMEOUT`, default an hour) and fetches the
   player/log/results home; `tools/release.sh` inherits the same variable. The run takes this machine's
   build and Unity slots only once the host's editor lock is free (B566), so waiting for x-left blocks
   nobody here. Unset is unchanged and stays the default. IL2CPP, win64, `open` and `configure-splash`
   are refused on a remote host (exit 2).
   See docs/dev-tools.md, "Building on x-left".
7. **The Unity editor only through the CLI.** Start it with `unity run`, `unity open`, `unity build`,
   `unity test` (never `Editor/Unity` directly: the licence lives in the CLI's sign-in). One editor
   at a time per project folder: take `flock` on `.scratch/unity.lock` around each editor run.
8. **No visible windows on this machine, and players only through `tools/xleft.sh`.** Every player run (self-checks,
   the sweep, GPU benchmarks, screenshots) goes through `tools/xleft.sh` (see "Every player runs on the test box"
   below). Since 2026-12-05 this machine (x-boss) takes **hidden runs** too: `tools/xleft.sh --host x-boss run
   --headless ...` runs the player through this machine's own tmc, on its GPU (Radeon 8060S, Vulkan), on a virtual
   display, two at once (the owner: "we can run unity builds locally again ... load significantly down"). Use it for
   self-checks, stills and logs. Windowed GPU runs, benchmarks, cited frame times and the sweep stay on x-left. Never
   start a player here any other way (no `xvfb-run`, no `FFXU_LOCAL_PLAYER`).
9. **Scope.** Change only what your brief owns. Do not reformat, refactor or "improve" other lanes'
   files; report problems you see there instead.
10. **No pushing.** Commits are local. Pushing, publishing, opening issues or pull requests upstream
    is the integrator's job.

## Working conventions

- **English everywhere**: code, comments, identifiers, commit messages, docs, reports.
- **Git: each lane in its own worktree** (from 2026-12-03 on). The lead creates it with
  `tools/wt.sh new <lane>`: a checkout at `../ffx-unity-wt/<lane>` on branch `lane/<lane>`, made
  from the integration branch **`ffxu-dev`**. Work, build and commit only there; nobody else
  edits your files, and your half-done files break nobody's build. `upstream/` in a worktree holds
  clones of the main tree's submodules at the pinned commits (still read-only; your first native
  build compiles ffx-rust's crates once for your worktree's path), and the native plug-ins are copied
  in at creation. The new worktree's ignored `Library/` is copy-on-write seeded from the main tree's
  mirror (when free), and generated project files plus their stamp are copied only if they validate
  against the lane's own sources (`FFXU_WT_SEED_LIBRARY=0` turns both off), so the first check is not a
  cold import and can often use the quick path. When you change `native/` (or merge a change to it), run `tools/native.sh build linux` and
  `tools/native.sh install-unity linux` before the player build: the Unity build copies whatever plug-in is
  installed and never rebuilds it, and `native.sh test` doesn't install one either (2026-12-04: a lane's player
  ran a plug-in hours older than its native tests). `tools/native.sh test` runs `ffx-unity-core`, `ffx-import`,
  and `ffx-state-cs` with `FFX_GAME_DIR` (from `tools/find-game.sh` when unset; fails if configured and missing;
  summarizes skipped game-gated tests at the end), and `tools/native.sh clippy` lints those same three crates
  (`--all-targets -- -D warnings`). `install-unity` installs only the plug-in your own worktree's
  last `build` produced (kept in `.build/native/`, with the commit it was built at), never the shared Cargo
  target's, which holds whichever lane built last; it refuses if your worktree hasn't built one. Cargo can't
  tell checkouts apart in the shared target (same fingerprint, freshness by file time), so `native.sh` makes
  your crates newer whenever another checkout built last ("native: the shared Cargo target was last built from
  another checkout"; 2026-12-05: a build got another lane's plug-in and test binary). Before trusting a run, check
  your installed plug-in has your change (`nm -D` for a new export, `strings` for a new log line). The tools share
  what must be machine-wide through the main tree (`tools/shared.sh`): the Unity lock (one heavy
  Unity job on the machine at a time), the reference pictures (`.scratch/refs`) and the Cargo
  target. Your `.scratch/` (logs, your Unity mirror, whose first build takes several minutes)
  and `.build/player` are your worktree's own. To take others' landed work, run
  `git merge ffxu-dev` in your worktree (never rebase a branch others may have merged). When a
  slice is done and green, tell the lead: the lead lands it into `ffxu-dev` (`tools/wt.sh land`)
  and merges `ffxu-dev` into `main` at milestones. **Never `git stash`:** every worktree shares
  one stash list, so a failed stash makes the next `pop` take another lane's entry. Commit your
  work in progress before a merge instead, and fold it into your next commit. Commit messages: subject
  `lane(<name>): <what changed>` (at most 72 characters) and a body that says why, with no
  attribution or co-author lines. Never stage `Library/`, `Temp/`, `Logs/`, `.scratch/`,
  `.build/`, Unity's generated `*.csproj`/`*.sln`, or anything under `upstream/`. Unity re-saves its settings
  assets during a check or build (`Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset`: shader prefilter
  flags, URP upgrade fields). Those diffs aren't yours: `git checkout --` them before you commit, unless your brief
  is about render or project settings (2026-12-05: B30's worktree showed four such files).
- **Probe with lua.sh (lane B530)** before writing a mod folder for a one-off question: `tools/lua.sh start --devsave 7`
  boots a hidden session player once; each `tools/lua.sh 'code'` (or `-f probe.lua`, stdin; `--session NAME` keeps one
  plain table in memory) runs once at a frame boundary in a throwaway env and prints one JSON object. Examples:
  `return ffxu.state.party[1].hp`; `return ffxu.dev.u32(ADDR)` / `ffxu.dev.dump(ADDR, 64)`; press-wait-read in one call:
  `ffxu.dev.tap("enter"); ffxu.dev.wait(30); return ffxu.state.room`
  (mods are off in a session unless `start` gets `-- --mods`). `tools/lua.sh stop` ends it (idle timeout and the
  recorded PID bound it too). Dev builds only; see docs/dev-tools.md "Lua eval".
- **Lanes started before worktrees** still work in the main tree on `ffxu-dev`: never switch,
  create or rename branches, rebase, reset or stash there (others' uncommitted work is in it);
  commit your own paths only (`git add <paths>` then `git commit -- <paths>`, never `git add -A`);
  if `git` fails on `index.lock`, wait a few seconds and retry.
- **The game folder.** `export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"` (it reads
  Steam's library list; never write the path into a tracked file, a log you commit, or a
  message).
- **C# for Unity is C# 9** (Unity 6.3's compiler): no collection expressions (`= []`), no
  primary constructors, no `required`, no raw string literals, no file-scoped namespaces.
- **Commands that take longer than 20 seconds** run in the background; keep working meanwhile.
- **Build paths.** Native builds use a patched copy of the pinned ffx-rust under the main tree's
  `.build/ffx-rust-patched/` (the carried patches, `docs/upstream/carried-patches.txt`, such as
  the host heap fix) and the main tree's `.build/cargo-target`. `tools/native.sh` sets both from
  any worktree, and cargo serialises with its own lock. Don't set `FFX_RUST_DIR` yourself: a
  directory without the patches is refused. Before running `cargo` directly in `native/`, run
  `tools/ffx-rust-source.sh --write-config` once (`tools/wt.sh new` does it for new worktrees),
  and update with `cargo update -p <crate>`, never a plain `cargo update`.
  The game folder is `FFX_GAME_DIR` (see "The game folder" above; never hard-code it).
- **CPU limits** (the owner, 2026-12-04: three test players drove the load past 150 on 32 cores; later the same
  day, other projects' gates needed more room).
  - **Per run:** every command run through `tools/capped.sh` gets three cores at most, and all of FFXU together
    gets eight (`tools/ffxu.slice`). For unattended runs, `tools/capped.sh --runtime-max=N` sets a
    scope-wide deadline in seconds to clean up descendants that escape the inner player timeout.
  - **On the box:** a headless player gets two software-renderer threads, four cores and 6 GB of memory, and the box
    takes three headless players at most (the script enforces all of it).
  - **Never** set `FFXU_CPU_QUOTA` higher, and never set `FFXU_LOCAL_PLAYER` (it exists for the lead's emergencies).
- **Every player runs on the test box, x-left, or hidden on this machine through tmc** (the owner, 2026-12-04:
  players here took 3-6 GB of RAM each; 2026-12-05: local runs again, the load being down). `tools/capped.sh` still
  refuses to start a player, `xvfb-run` or the sweep directly on this machine. Builds, cargo, the editor and EditMode
  tests run here.
  - **x-boss (this machine):**
    - `tools/xleft.sh --host x-boss sync`, then `tools/xleft.sh --host x-boss run --headless --timeout S -- <args>`;
    - its folders are `/data/shared/ffxu-runs/<lane>`, and `fetch` and `clean` take `--host x-boss` the same way;
    - two hidden runs at once, 6 GB and four cores each, through tmc (`tmc status --game ffxu` lists them);
    - no windowed runs, no `--exclusive`, no sweep there: the script refuses them.
    - Use it when x-left is busy or for quick self-checks. Pictures from it are fine as evidence; frame times aren't.
  The rest of this section is about x-left (the default host).
  - `tools/xleft.sh sync` copies your built player to the box (its folder is `/data/shared/ffxu-runs/<lane>`).
  - `tools/xleft.sh run --headless --timeout S -- <player args>`: a self-check or any hidden run, muted, with 6 GB of
    memory and four cores. On x-left it's a hidden `tmc` run on the Radeon (Vulkan, on a virtual display the owner
    can watch in tmc's viewer); three at most on the box, shared by every lane (it waits for a slot, and while a GPU
    benchmark runs). Three hidden runs share the GPU, so take frame times only from GPU runs (below).
  - `tools/xleft.sh run --timeout S -- <player args>`: a real-GPU run in a normal window on the box's desktop
    (Radeon, Vulkan). Use it for visual checks, clips and anything llvmpipe gets wrong. The owner likes to watch these
    runs: no warning is needed. `--api glcore` runs it on OpenGL core instead (through the desktop's XWayland), which
    is what many Linux players get, the owner's included; measure both when a cost matters. The box's screen is
    1920×1080, so larger windows don't fit there.
    **Several GPU runs play at once** (the owner, 2026-12-04: "most of the time we don't actually need or want
    exclusivity... we can while maintaining 60fps"): each holds the box's GPU lock (`~/x-left-gpu.lock`) shared.
    **`--exclusive` is for benchmarks only:** the run has the GPU lock to itself, for at most `--timeout 300` (the
    script refuses more). Shared runs and tmc's hidden runs queue behind it, and none starts while it waits, so keep it
    short and use it only when a figure needs the GPU alone: a frame-time or cost measurement you cite or compare.
    A clip at 60 fps or a visual check doesn't need it.
    **Every GPU run logs what else used the GPU** (other players, the desktop, browsers): their share and the shader
    clock every 2 s (`tools/gpu-others.sh`; the line `GPU during the run: ...` in the run's output, and
    `.scratch/xleft/STAMP.gpu-others.txt`); an `--exclusive` run first waits up to 30 s for them to be quiet. Cite
    that line with every frame time or GPU cost. A figure taken while others used more than about 10%, or at
    different clocks, isn't comparable: rerun it with `--exclusive`. **The CPU counts too:** the line ends with the
    box's CPU busy share (all 16 cores, this run included). Shared runs and ffx-wasm's browsers can starve the game
    thread while the GPU looks quiet (2026-12-04: CPU load 23.6 on 16 cores, others 13% of the GPU, and movie-speed's
    game thread ran 4x slower). Treat a game-thread or frame time taken above about 60% box CPU as contended too.
    `--exclusive` holds off other GPU runs but not browsers or builds, so check the CPU figure on exclusive runs as
    well. Under light load the Radeon drops its shader clock (2100 to 800 MHz) and its memory clock (500 to 100 MHz,
    which slowed a cost run's frames by about 1 ms), so compare only segments taken at the same clocks.
  - **Frame time means the work, not the gap** (the owner, 2026-12-06: "measure the time to render each frame minus
    any sleeps, rather than just the time between frames... only the latter will hide details and issues"). The time
    between frames (`Time.unscaledDeltaTime`, frames per second) is padded by the frame limit's sleep, VSync and the
    wait for present, so a capped run hides a cost that grew. Cite the work: the main thread's time minus its waits
    (the frame limiter's sleep, `Gfx.WaitForPresentOnGfxThread`, present wait), the render thread's, and the GPU's
    (`GPU Frame Time`), each as mean and p95/p99. The time between frames may go beside them, labelled as such,
    never alone. A cost is the change in the work, measured both ways (before and after) the same way.
  - **Self-checks that walk or press must stop when they're stuck** (the owner, 2026-12-04, after a walk pressed at
    Besaid's temple guard for minutes). If the position or the step hasn't changed for about 5 s, fail at once and say
    where; give each run a timeout that fits it (minutes, not a quarter of an hour).
  - `tools/xleft.sh sweep all|N...`: the developer-save sweep on the box, with the shared reference pictures; the
    results come back to `.scratch/sweep/`. Its players always use software GL under Xvfb (the references were made
    that way). It runs on x-left only (see below).
    **Sweep only the saves your change can touch** (the owner, 2026-12-04: a full sweep took about 35 s a save, over
    an hour, and long runs slow every lane). It draws in software on the CPU, so it adds to the box's CPU load. Pick
    the saves that show what you changed, and list them: `tools/xleft.sh sweep 7 18 45`. A handful is usually
    enough. A full `sweep all` is the lead's call, for changes that touch every room (the importer, the shared
    renderer, the camera, the core's load path). Ask before running one, and run it at most once per lane. A lane
    brief that says "the sweep no worse" means the saves your change can affect.
  - Every run has the box's one shared, read-only game copy and a fresh data folder per run; its log comes back to
    `.scratch/xleft/`, and `tools/xleft.sh fetch STAMP/...` brings back what it wrote.
  - **No player runs on x-alpha** (the owner, 2026-12-04: "we should only run it on boxes where we use the gpu";
    x-alpha's GTX 1050 Ti has a broken NVIDIA driver, so its runs fell back to software GL, and one ran for nearly
    3 hours). `tools/xleft.sh --host x-alpha run` and `... sweep` refuse until its GPU works again. Every player run
    and sweep goes to x-left.
  - **Clips at 60 fps, at least 30** (the owner, 2026-12-04), shader and effect clips above all. Capture every
    frame of game time: one picture per 16.7 ms (`--shot-every-ms=17` with the effect self-check, or every rendered
    frame at a 60 fps cap), and encode at 60 fps (`ffmpeg -framerate 60`). Never show a clip made of pictures taken
    hundreds of milliseconds apart as if it were motion; label slow-motion clips as slow motion.
  - **Hidden runs on x-left go through `tmc`** (merged 2026-12-04), so the owner can watch them; `tmc status --game
    ffxu` on x-left lists them with your lane as the holder. Never start tmc yourself; the script does it.
    A hidden x-left run waits while a benchmark holds or waits for the GPU lock alone (ours with `--exclusive`, and
    ffx-wasm's),
    and its `--timeout` counts only from the start, so it can wait a long time with no player.log (`[tmc] waiting
    for .../x-left-gpu.lock` in `~/.local/share/ffxu-multibox/native-N.log` on the box). Never stop a waiting run
    of another lane.
  - `tools/xleft.sh clean` empties your lane's run folders on a box once you've fetched what you cite (add
    `--host x-alpha` for that box); `clean --all` removes your player there too, when the lane is finished.
  - Never copy the game to a box yourself, and never run anything there outside the script.
- **Players always run under a timeout** (`tools/xleft.sh run --timeout S`). `-quit` is an editor flag: a player
  ignores it and runs until killed.
- **Editor runs.** `unity run <project> -- <editor arguments>` starts the editor in batch mode
  (`-- -batchmode -quit -nographics -executeMethod <Type.Method> -logFile <file>`), waits, and
  tails the log. Exit codes and `error CS` lines in the log are the compile verdict.
- **Evidence before claims.** A report says what was run and what it printed. A step that was
  not run is marked "not run". Never claim a check passed without its output.
- **Clean up as you go (the owner, 2026-12-04).** The disk is shared and fills fast: a player copy
  is about 160 MB, a Unity mirror about 2.5 GB.
  - Build into one player folder per purpose and reuse it; don't keep a copy per attempt.
  - Delete your temporary players, data folders and logs once you've read them.
  - Keep only the pictures and logs your report cites, in `.scratch/<lane>/`.
  - Never delete what another lane or the lead owns, or what a running process uses.
  - Your final report lists what you left in `.scratch/` and why.
  - The lead removes a finished lane's worktree with `tools/wt.sh rm <lane>` (it refuses while
    anything is uncommitted or unlanded), and runs `tools/clean.sh` (dry run first) for the main
    tree after each progress build.
  - `wt.sh rm` keeps the lane's `.scratch/<lane>/` in `.scratch/landed/<lane>/`. It also copies the written text
    (prompts, review prompts, reports, reviews, state, notes and the lane's own scripts) into the **ticket log**,
    a local git repo beside the project (`../ffxu-ticket-log`, `tools/ticket-log.sh`, `INDEX.md` lists every lane).
    The log keeps every ticket's record for later reuse, e.g. for bugs shared with an FFX-2 port. It is never
    pushed, because reports can quote game text. So write prompts and reports as files in `.scratch/<lane>/`,
    not only in chat, and **never commit them** (the owner, 2026-12-27): `.scratch/` is ignored, no `git add -f`,
    and `wt.sh land` refuses a lane that adds or changes a file there.
  - Turn a frame dump into the clip or the few pictures your report cites, then delete the frames. 60 or more
    numbered pictures in one folder are a dump.
- **Lua first where it fits, and grow the Lua API (the owner, 2026-12-06).** The Lua mods (`docs/modding.md`,
  `Runtime/Modding/`, lane B62) reload live, without a rebuild or a restart. When a lane builds UI, a HUD element,
  a toast, a rule or a tunable behaviour that doesn't need C#'s speed or engine access, consider writing it as a
  bundled Lua mod over the API, or making its layout and values readable from Lua. When a lane needs something the
  API can't do yet, add it to the API (a new `ffxu.*` call or event, documented in `docs/modding.md` under the next
  API version, sandboxed and budgeted like the rest, with an EditMode test) rather than working around it. Say in
  your report what you exposed to Lua, or why the work stayed in C#.
- **Progress builds** are made with `tools/release.sh NNN SLUG`, then `tools/release.sh --publish NNN SLUG`
  (`docs/dev-tools.md`, "Progress builds"), never with a copied script. It reuses native and EditMode results that are
  proven for the same sources, so run `tools/unity.sh test` at a clean HEAD after a landing (its pass is stamped). A
  waiting release takes the build lock before newly queued lane jobs ("a progress build goes first"); nothing running
  is interrupted.

- **Settings enums use button groups (lane B357).** On Settings (`Runtime/UI/OptionsPanel.cs`), any new boolean or
  short fixed-choice enum row (up to 6 options) must use `ChoiceRow(...)` (`PcMenuChoiceRow`) rather than a `‹ value ›`
  stepper, so players can see all choices at once. Keep `Choice(...)` steppers only for actions ("Open", "Reload"),
  numeric/percentage ranges, dynamic lists (resolutions, monitors), or lists too long to show on two lines at 1280×720.
- **IL2CPP-safe code (the owner, 2026-12-06).** Builds made often (progress builds, your players) are Mono, the
  fastest build; production builds are IL2CPP, which compiles C# ahead of time. Keep code working under both: a
  delegate handed to native code is a static method marked `[AOT.MonoPInvokeCallback]` (see `FfxGame.WithProgress`),
  no `System.Reflection.Emit` or other runtime code generation, and a type found only by reflection goes in
  `Assets/link.xml`. A Mono run won't show a break here (`docs/dev-tools.md`, "An IL2CPP player").

- **Test only what you touched (the owner, 2026-12-06).** The full EditMode suite (1400+ tests, behind the shared
  Unity lock) is not a lane's routine check. Run `tools/unity.sh check` (the quick `dotnet` compile when the generated
  projects are current, otherwise the editor fallback; `FFXU_UNITY_CHECK_MODE=quick|editor` forces a path) and only
  the test classes for the code you changed or added: `tools/unity.sh test EditMode <filter>` (a name filter such as
  `BattleUiTests` or `BattleUiTests|LiveLookTests`; filtered tests get the small-job queue). A test Linux build reuses
  the last player for C#-only changes (`tools/unity.sh build linux64`; `--full` forces the editor). Run the whole suite
  only when you change shared code many systems use (`GameHost`, `Ui.cs`, `SafeArea`, `UserSettings`, the native
  seams, the look passes, saves) or the brief asks for it; the lead runs it once after each landing anyway. A
  **small task** (a colour, a label, a position, one setting row) gets: compile, its own test class if it has one, and
  one live picture. No sweep, no clip, no review round, no full suite.
- **Test isolation (lane B125).** EditMode tests never read or write the machine's real data folder. The assembly
  `RealDataIsolation` SetUpFixture points `Paths.Data` at a fresh temp folder for every test (deleted after each test)
  and resets `UserSettings`, `LiveLook`, `FfxuKeys` and other cached settings/override statics before and after it; a
  test that needs a look or a setting pins it explicitly. Under that fixture `UserSettings.Save` throws for the real
  data folder or any non-temp folder, and the real data folder is checked before and after the run (Unity's own
  `TestResults*.xml`, `PerformanceTestResults.json`, `Player*.log`, `prefs` and `Unity/` excluded; note a concurrent
  live player or pre-B125 test run writing to the default folder can still trip it). New statics loaded from real files
  must join that reset; never write a test that saves to the real settings.
- **Never sit waiting (the owner, 2026-12-06).** "We should really try to avoid them ever waiting for this kind of
  thing. If an agent is ever waiting, they can spend time on optimizing the build process etc so that there will be
  less waiting in future." Start every long job (a Unity check, tests, a player build, an x-left run, a box sync) in
  the background and keep working while it queues or runs: the next step, the next test, the docs, a re-read of your
  own diff, the report. Never end a turn with "waiting for a build slot". If your lane has nothing left to do until
  the job ends, spend the wait making waits shorter: measure where your job's time went (lock wait, mirror sync, editor
  start, compile, domain reload, tests, player build, box sync; the logs have the times) and write one file,
  `/data/projects/ffx-unity/.scratch/build-waits/<lane>.md` (the one place in the main tree a lane may write), with
  the numbers and your best idea to cut them. The slot waits and holds are already in the main tree's
  `.scratch/build-lock.log`; use them (and the holder lines in a wait message) rather than guessing. Lane B105
  `build-speed` owns `tools/unity.sh`, `tools/shared.sh`, `tools/xleft.sh` and `tools/release.sh` and reads those
  files; don't change those four scripts in your own lane.
- **Fix the general problem, not the one room (the owner, 2026-12-06).** "With anything like this, we should treat
  it as a general problem rather than one off isolated." A bug seen in one room, boss or menu (flames set up again
  and again on map 65, then the same on klyt03) is a symptom of a shared cause. Find the mechanism, fix it for every
  room it can reach, and add a check that would catch it anywhere: a census over all rooms, a self-test that walks
  several rooms, or an EditMode rule test. Don't add the next room to a list. Report the audit's numbers (rooms
  checked, rooms affected before and after). If the general fix is too big for your lane, fix what you can, say so
  in REPORT.md, and name the general fix as a follow-up. A slider whose change rescales the layout it sits in applies
  on release, never while the pointer is held (lane B395): a mid-drag relayout moves the track from under the pointer.
- **A self-test ends in its verdict line, never in a silent wait** (lane B543, 2026-12-18). Unity
  stops a coroutine that throws without a word: release 244's save-editor check read an empty object
  after its "forget" edit, threw, and waited out the run's 300 s limit with no FAIL line (245 again).
  Start a self-test's steps with `SelfTestSteps.Start(this, Run(host), seconds, fail)` and start no
  coroutine of your own: a throw is a FAIL line at once, with where it was thrown, and so is a wait
  that uses up the run's time. A read a step walks may not be there yet: a section that answers
  nothing is "not yet", never an empty object. Ask again within a bound (`SaveEditorRead.Reading`)
  and put `SaveEditorRead.Why(host)` in the FAIL detail. `SaveEditorSelfTestRules` reads the sources.
- **A test that flakes under load is fixed at its cause, never retried** (lane B543). Reproduce it
  under load first and note the red rate before and after in REPORT.md. Load is a CPU-burn loop of
  your own, by exact PID, only while your run's editor is actually running: in the Unity queue it
  loads every other lane's run. Start and stop it in the script around the run (a trap on exit) and
  never while it waits for the lock. A zero-allocation window that came at a collection is no
  measurement: `Allocations.LeastBytes` holds the collector off while it measures and asks again for
  such a window. A window the private per-thread `GC.Alloc` recorder did not see is another thread's,
  whatever the shared recorder and the process-wide total say (lane B562). The byte window opens at the
  lambda's first `AllocCounter.TotalBytes()` read, so the lambda's first statement is that read: work it
  needs first (a `new`, a warm-up update) goes in `Allocations.LeastBytes(setup, measure)`'s first
  argument, outside the gate. Under load, work inside counted as its own 40/40 (B562 review); the source
  scan fails it. Nothing asserts inside the window either: a passing `Assert.That` allocates 432 B, with the
  same result under load, so checks are made after the window (the scan fails that too).
  `LeastBytesShared` is for logging only, never a gate. A "nothing is kept alive" check
  collects a few times before it judges (`Garbage.AliveAfter`).
- **A test that guards speed is measured against the machine, not the wall clock** (lane B557, 2026-12-18).
  No new speed assert holds a `Stopwatch`, `Elapsed*` or `*Ms` figure to a fixed limit: the box is shared, and a
  loaded one fails the test with the code unchanged (B523's worst-profile turn read 138 ms against 50). Time the
  work with `LoadFreeTiming.Least` (`LeastCpu`, the thread's own CPU time, when all of it can run on the calling
  thread: `ClothFallbackTests`, lane flakes-294-reliability), and hold its ratio (the work's ms for each ms of
  the machine loop) to a limit measured, not chosen: above the highest of about ten loaded runs and below a 3x
  slowdown planted in the work (about 2x-2.5x idle), with the idle ratio, the measured one and the raw ms printed.
  Work that cannot run twice as it is gets a fresh setup per block, outside the timed part (`Least(prepare, work)`),
  and several such works take their blocks in rounds, so one burst of load cannot sit on every block of one.
  Step-count asserts stay as they are, with one limit (lane B592): a bound under `ModBudget.MostInstructions` is a
  speed assert in disguise whenever the call's time budget is worth about that many instructions (a tight Lua loop
  runs the cap's 50 million in about half a second in the editor). Such a test accepts either stop, the cap or the
  clock, and asserts what the budget guarantees; a stop the clock must make gets a budget that has already run out
  (`TheClockAloneStopsAnEndlessLoop`). Every EditMode test starts with a mod load budget of a minute
  (`RealDataIsolation.TestLoadBudgetMs`), so a loaded machine never stops a mod while it loads (release 291: 500 ms
  did); a runaway is stopped by the cap, and a test about the budget sets its own. A fixture that loads bundled mods
  ends its `CreateHost` in `host.BundledRunning()`, which fails with the mod's own error. A bound that only says "does not hang" (200 ms and up, on work that should
  take about 0 ms) may stay on the wall clock.

## Definition of done (a lane's deliverable)

1. It builds and the tests for the code it touched pass (`tools/unity.sh check`, `tools/unity.sh test EditMode
   <filter>`; the whole suite only as the rule above says). Add the source-scan guards to every filter:
   `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` (self-tests quit through
   `SelfTestExit.Quit`, never `Application.Quit`; timed re-taps go through `SelfTestInput.TapIfIdle`; zero-allocation
   windows go through `Allocations.LeastBytes`; layers move with `UiOrder.Forward`/`Settle`, never a bare
   `BringToFront`). Four lands in a row (B386, B382, B384, 2026-12-15) broke these after their own filters passed.
   Before the EditMode run, `python3 -I tools/check-test-filter.py "<filter>"` must pass: the filter has to select
   every test class the branch added or grew (B461's filter left out two of its own test files; the land batch
   skips a lane whose filter misses one).
2. The privacy check passes: `python3 -I tools/check-privacy.py` (no home paths, user names or
   e-mail addresses in tracked files).
3. Its files are committed (path-scoped), with third-party code listed in `THIRD-PARTY-NOTICES.md`.
4. Its documentation is updated: what it does and how to run it, in the place the brief names.
5. The lane's report (at most 400 words) states: what was built, the exact commands run and their
   results, what is known not to work, and what the next lane needs to know.
6. A review follows every lane: an independent reviewer checks the work against the brief and the
   design; findings are fixed before the lane is called done. An Opus reviewer or helper runs at effort `high`, or
   `medium` for a short review, never `xhigh` (the owner, 2026-12-04, to save quota): the Agent tool's
   `effort: "high"`.
7. Its leftovers are cleaned up: no player of yours still running, no temporary players or data
   folders left, and only the cited evidence kept in `.scratch/<lane>/`.
