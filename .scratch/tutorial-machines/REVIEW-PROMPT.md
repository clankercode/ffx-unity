# Review and fix B304 tutorial-machines (high effort)

You own the independent review of lane B304 `tutorial-machines`: the worktree
`/data/projects/ffx-unity-wt/tutorial-machines` (branch `lane/tutorial-machines`). The implementer (agy, Gemini 4
Neon) reported `ready ac39fda5d`; its report is `.scratch/tutorial-machines/REPORT.md`, its survey
`.scratch/tutorial-machines/SURVEY.md`, the brief `docs/lanes/briefs/B304-tutorial-machines.md` (owner request: the
world's tutorial machines, the Sphere Monitors, get an FFXU UI like the Monster Arena's B289). The diff,
`git diff ffxu-dev...HEAD` (18 files, +2287/-71): native `arena.rs` + `ffx_unity_arena.h` (the `sa_menu` observer
extended to Sphere Monitor `sbin 11` and Triangle › Help `sbin 5`, picture records, occlusion filter,
`MAX_TEXT_BYTES` 4096), C# `ArenaModel`/`ArenaPage`/`ArenaState`/`HelpDiagramCache` (loads `helpgra` pictures from the
player's game archive), `FieldMenuView`, `MessageView`, `SkipTutorialButton`, a self-test and tests.

## Do

1. **Game data.** `HelpDiagramCache` reads the owner's game archive at runtime: it must only read (never write,
   copy or cache a decoded picture to disk), cope with a missing archive or picture (no NRE, the page still works
   without the diagram), free its textures on close/room change, and never put game art into git. Check that
   nothing under `.scratch/` with game pictures is tracked.
2. **B289 Arena must not regress.** `ArenaModel`/`ArenaPage` were the Monster Arena's; the new layouts
   (`TwoColumnGrid`, `DiagramOnly`, `Article`, callouts) must not change the Arena screens. Run the Arena tests and
   look at one Arena page live.
3. **Native observer.** The `sbin` checks, the occlusion filter (could it drop a real record on another screen?),
   the 4096-byte text cap (ABI/struct size, C# side matches the header), bounds on every read, read-only.
4. **SkipTutorialButton.** The new "opened from a Sphere Monitor" rule must not stop story tutorials from being
   auto-skipped when the owner's setting says skip, and must reset (no sticky state across rooms, loads, F7).
5. **Input.** B85 click rules, B29 owned taps cleared on close/block/focus loss/player input; keyboard, pad, mouse;
   Esc and F7 leave no stuck taps; Back vs Exit right.
6. **Cost.** Closed costs nothing beyond a mask check; open/idle 0 B/frame; the diagram load is off the main thread
   or small (measure the first open).
7. **Tests.** Each new test fails without its change: run one mutation yourself. Rerun the gates yourself.
8. Fix what you find, each as its own commit with a test.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; `tools/native.sh install-unity`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Tutorial|Arena|FieldMenuPages|HelpPage|FlashScreens|NativeExports|SkipTutorial"`.
- Live from the head you review (`xleft.sh sync`): `--selftest-tutorial-machines=calm --devsave=82` and `=help`, and
  one Monster Arena page; both looks; pictures you look at yourself, kept in `.scratch/tutorial-machines/review/`,
  never in git.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tutorial-machines-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/tutorial-machines/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, cost, follow-ups, and an owner-check text.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tutorial-machines-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art, models, text or pictures). The game folder, `upstream/`,
  ffx-rust and Steam are read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both sides).
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
