# Review and fix B289 arena-ui (high effort)

You own the independent review of lane B289 `arena-ui`: the worktree `/data/projects/ffx-unity-wt/arena-ui`
(branch `lane/arena-ui`). The implementer reported `ready 4ea8fd245`; its report is `.scratch/arena-ui/REPORT.md`;
the brief is `docs/lanes/briefs/B289-arena-ui.md`. The diff, `git diff ffxu-dev...HEAD` (31 files, +5601): native
`arena.rs` (read-only `sa_menu` observer, "FXAR"), `arena_captures.rs` (capture-count reader, "FXAC"), `abi/arena.rs`,
`ffx_unity_arena.h`, `game.rs`, `lib.rs`; C# `FfxGame.Arena.cs`, `UI/Arena/{ArenaState,ArenaCapturesState,ArenaModel,
ArenaDriver,ArenaPage}.cs`, `ffxu-arena.uss`, `FieldMenuView.cs` (bit 11 now ArenaPage instead of HelpPage),
`ArenaSelfTest.cs`, `ArenaTests.cs`, docs.

## Do

1. **Read-only.** The observer and the capture reader never write guest memory. The only write is
   `ffxu_arena_seed_for_self_check`: show it is reachable only under `--selftest-arena` in a dev build, never from a
   normal run, a mod or Lua. Check the `Overlay` copy really keeps the evaluation off guest memory.
2. **Bit 11 is shared.** `MainMask` bit 11 (`TkMenuCtrlHelp`, `sa_menu`) also serves Help and the Sphere Monitor (and
   maybe other `sa_menu` screens). Check that every non-arena `sa_menu` screen still works: the generic fallback must
   show them at least as well as the old `HelpPage` did. List which `sa_menu` screens exist (SA_MENU_SBIN values) and
   try at least one non-arena one live.
3. **Driver.** Input goes only through scan-code taps along the game's own nav links. B85 (first click focuses,
   second confirms, hover sends nothing, drift abort) and B29 (owned taps cleared on close/block/player input) hold.
   No stuck tap after Esc, F7, focus loss, a battle starting from the confirm, or leaving the room.
4. **Duplicate reader.** Lane B291 `capture-helper` (worktree `/data/projects/ffx-unity-wt/capture-helper`, in its
   own review) wrote its own reader, `native/ffx-unity-core/src/capture.rs`, for the same 139-entry table and capture
   counts. B289 lands first. Compare the two (offsets, the at-least-once vs 10 rule, gating on a valid save) and write
   down any disagreement; make B289's reader the shared one B291 can switch to (public, documented, tested). Don't
   edit B291's worktree.
5. **Cost and leaks.** Closed costs only the mask check; open and idle allocates 0 B per frame (measure it). Open and
   close the arena 20 times: no growth.
6. **Tests.** Each fails without its change: run one mutation yourself (native and C#). Rerun the gates yourself.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; then `tools/native.sh install-unity` (a stale plug-in hides new
  exports); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Arena|Shop|FlashScreens|FieldMenuPages|TutorialPages|HelpPage"`.
- Live `--selftest-arena=unlocked` and `=preunlock` from the head you review (`xleft.sh sync`), both looks, with
  pictures you look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/arena-ui/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, the reader comparison, follow-ups, and an owner-check text.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-ui-review`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text). `upstream/`, ffx-rust and the game folder are
  read-only. No GPL/LGPL.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- Never push, never run `tools/wt.sh land`, never edit the main tree.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
