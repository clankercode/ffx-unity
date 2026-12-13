# Review and fix B291 capture-helper (high effort)

You own the independent review of lane B291 `capture-helper`: the worktree `/data/projects/ffx-unity-wt/capture-helper`
(branch `lane/capture-helper`). The implementer (Opus) reported `ready 3f17a2ae1` (report commit 46692ff8b); its report
is `.scratch/capture-helper/REPORT.md`; the brief is `docs/lanes/briefs/B291-capture-helper.md`. The diff,
`git diff ffxu-dev...HEAD` (33 files, +2061): native `capture.rs` (new), `abi/capture.rs`, hooks in `battle.rs` and
`game.rs`, `ffx_unity_core.h`; C# `FfxGame.Capture.cs`, `ModHost.Api13.cs` (mod API 13, arena reader), `ModState.cs`,
`ModRuntime.cs`, `ModHost.cs`, `ModManifest.cs`, a shared change in `ModWindows.cs` (`ModWindowFrame.Apply`, padded
windows no longer `alignItems = Auto`), the bundled mod `StreamingAssets/mods/capture-helper/`, the self-test
`CaptureHelperSelfTest.cs`, tests (`ModdingTests`, `CaptureNativeTests`, `ModWindowFrameTests`, `BattleInfoTests`) and
`docs/modding.md`.

## Do

1. **The capture grant can't turn on by itself.** The self-test grants a Capture weapon (`0x00ff -> 0x807a` in the
   report). Show that this write is reachable only under `--selftest-capture-helper` (dev build), never from a normal
   run, a mod, Lua or a setting. Everything else the mod and API 13 do must be read-only on game memory.
2. **The arena reader is right.** The captured counts come from the game's own arena data: check the offsets, the
   fiend id → area mapping, the 10-cap, and what the mod shows for fiends with no arena entry, bosses, and battles
   outside capture areas. Compare against the report's live runs. No game text is stored in git (names come from the
   game's dictionary at run time).
3. **API 13 shape and safety.** Mod API versioning rules (ModManifest), sandbox and budgets from B62/B91 kept; the new
   calls validate their arguments; Off/no-mod costs nothing.
4. **Shared window fix.** `ModWindows.cs` changes every padded mod window. Check the other bundled mods' windows
   (encounters, ronso-hint, any other) still look right; look at `zoom-encounters-before-after.png` yourself. Note: in
   the full-width Gold Element window the name still touches the value ("Gold Element1200 / 1200"). Decide if a small
   gap rule belongs in this lane (cheap, shared) or a follow-up; say which.
5. **Native entry-point warning.** A missing native export gives one warning and a self-test failure. Judge whether
   `CaptureNativeTests` (warn-once) is enough coverage, or whether a test should assert the exports exist in the
   built plug-in.
6. **Tests.** Each fails without its change: run one mutation yourself (native and C#). Rerun the gates yourself.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test`; then `tools/native.sh install-unity` (a stale plug-in hides new
  exports); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Capture|ModWindowFrame|BattleInfo|Arena|UiOrder"`.
- One live `--selftest-capture-helper` run from the head you review (`xleft.sh sync`), Remastered, with pictures you
  look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-helper-review tools/xleft.sh sweep 7 15 27` stays exact.

## Finish

Write `.scratch/capture-helper/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups, and an owner-check text.

Commit it last (`git add -f`, `.scratch/` is ignored) and stop. Then send the lead a 5-line summary.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-helper-review`.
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
