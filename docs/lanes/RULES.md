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
   `nice -n 10`. At most two heavy jobs per lane at once. Never kill a process you did not start,
   and kill yours by exact PID.
7. **The Unity editor only through the CLI.** Start it with `unity run`, `unity open`, `unity build`,
   `unity test` (never `Editor/Unity` directly: the licence lives in the CLI's sign-in). One editor
   at a time per project folder: take `flock` on `.scratch/unity.lock` around each editor run.
8. **No visible windows.** Headless runs only (`-batchmode`, `-nographics`, `--headless`); when a
   display is needed use `xvfb-run -a` or the isolation script below. Nothing may appear on the
   machine's own desktop. Xvfb renders on the CPU (llvmpipe): its frame times are not the
   project's numbers. **GPU benchmarks** (the >100/160 fps targets) run on the real GPU in one of
   two isolated ways, with the agent skill `isolating-gui-runs` (its folder is `$FFXU_GUI_ISOLATION`;
   the lead gives the path in the brief; read its `SKILL.md` first):
   `scripts/isolated-run --wayland --timeout N -- <player>` (a private headless KWin; check the log
   says the GPU, "RADV", not llvmpipe), or, when that does not reach the GPU,
   `scripts/kwin-desktops launch-on Agent --class '^FFXUnity' -- <player>` (the machine's
   permanent "Agent" virtual desktop, set aside for real frame timing; never the user's desktop;
   kill the player by PID afterwards; never remove the Agent desktop). One GPU benchmark at a time.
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
  in at creation (rebuild them with `tools/native.sh` when you change `native/`). The tools share
  what must be machine-wide through the main tree (`tools/shared.sh`): the Unity lock (one heavy
  Unity job on the machine at a time), the reference pictures (`.scratch/refs`) and the Cargo
  target. Your `.scratch/` (logs, your Unity mirror, whose first build takes several minutes)
  and `.build/player` are your worktree's own. To take others' landed work, run
  `git merge ffxu-dev` in your worktree (never rebase a branch others may have merged). When a
  slice is done and green, tell the lead: the lead lands it into `ffxu-dev` (`tools/wt.sh land`)
  and merges `ffxu-dev` into `main` at milestones. Commit messages: subject
  `lane(<name>): <what changed>` (at most 72 characters) and a body that says why, with no
  attribution or co-author lines. Never stage `Library/`, `Temp/`, `Logs/`, `.scratch/`,
  `.build/`, Unity's generated `*.csproj`/`*.sln`, or anything under `upstream/`.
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
- **Build paths.** Native builds use `FFX_RUST_DIR=$REPO/upstream/ffx-rust` and the main tree's
  `.build/cargo-target` (`tools/native.sh` sets both, from any worktree; cargo serialises with its
  own lock).
  The game folder is `FFX_GAME_DIR` (see "The game folder" above; never hard-code it).
- **Headless players run through `tools/headless-env.sh`** (from 2026-12-04):
  `tools/capped.sh nice -n 10 tools/headless-env.sh xvfb-run -a <player> ...`. Without it, Unity's
  engine audio can reach the machine owner's desktop audio session, or hang at start-up (see
  `docs/building.md`). GPU benchmarks through the isolation script are the one exception: that script
  has its own private session.
- **CPU limits** (the owner, 2026-12-04: three test players drove the load past 150 on 32 cores; later the same
  day, other projects' gates needed more room).
  - **Per run:** every command run through `tools/capped.sh` gets three cores at most, and all of FFXU together
    gets eight (`tools/ffxu.slice`). For unattended runs, `tools/capped.sh --runtime-max=N` sets a
    scope-wide deadline in seconds to clean up descendants that escape the inner player timeout.
  - **Under Xvfb:** `tools/headless-env.sh` limits the software renderer to two threads (`LP_NUM_THREADS`).
  - **Players at once:** run at most two players at the same time.
  - **Never** set `FFXU_CPU_QUOTA` or `FFXU_LP_THREADS` higher. Only `tools/bench.sh`'s real-GPU runs do,
    and it handles that itself.
- **Real-GPU runs on x-left** (the owner, 2026-12-04). `tools/xleft.sh sync` copies your built player to the GPU
  box, and `tools/xleft.sh run --timeout S -- <player args>` runs it there in a normal window on the box's desktop
  (Radeon, Vulkan), with the box's one shared, read-only game copy, a fresh data folder per run and the box's GPU
  lock. Its log comes back to `.scratch/xleft/`. The owner likes to watch these runs: no warning is needed. Use it
  for frame timing, visual checks and anything llvmpipe gets wrong. Never copy the game to the box yourself, and
  never run anything there outside the script.
- **Players always run under `timeout`** (`timeout 300 tools/capped.sh nice -n 10 .build/player/...`).
  `-quit` is an editor flag: a player ignores it and runs until killed. Check afterwards that no
  player of yours is left (`pgrep -af FFXUnity.x86_64`) and stop yours by exact PID.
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

## Definition of done (a lane's deliverable)

1. It builds and its tests pass through the project's check commands (listed in the brief).
2. The privacy check passes: `python3 -I tools/check-privacy.py` (no home paths, user names or
   e-mail addresses in tracked files).
3. Its files are committed (path-scoped), with third-party code listed in `THIRD-PARTY-NOTICES.md`.
4. Its documentation is updated: what it does and how to run it, in the place the brief names.
5. The lane's report (at most 400 words) states: what was built, the exact commands run and their
   results, what is known not to work, and what the next lane needs to know.
6. A review follows every lane: an independent reviewer checks the work against the brief and the
   design; findings are fixed before the lane is called done.
7. Its leftovers are cleaned up: no player of yours still running, no temporary players or data
   folders left, and only the cited evidence kept in `.scratch/<lane>/`.
