# B310 battle-win-gate: forced battle wins only in dev builds and self-checks; Status test waits under load

## Why

The B306 review (follow-up 4) found that self-tests call `FfxGame.RequestBattleWin()` (the game's own
end-of-battle path, `BtlSetEndForced(2)`) without a `BuildFlavor.IsDev` gate. These include EnemyEditor,
AbilitiesPage, CutsceneSmooth, ItemsPage, PartyBars, PartyPicker, Pose, BattleMenuUx and the cloister test.
`BattleWinShortcut`, `MultipartBattleSelfTest`, `TorchBobSelfTest` and `LookSwitchMeshSelfTest` are already gated.
A production player (`FFXU_RELEASE=1`) must never force a battle win. RULES says "fix the class, not the instance",
so the gate goes where every caller passes through, not into each test.

B306 follow-up 3: `StatusPageSelfTest` gives the Triangle menu 10 s to open, and that failed once on a busy x-left.

## Do

1. **One gate for the whole class.** Make a forced win impossible outside dev builds in one place every caller goes
   through:
   - the C# side, `FfxGame.RequestBattleWin()` in `Interop/FfxGame.cs`;
   - if it fits, also the native side, refusing in `Game::request_battle_win` (`native/ffx-unity-core/src/game.rs`)
     the way `give_firestrike_for_self_check` refuses outside its self-check.

   `Interop` may not see `BuildFlavor` (it lives in `FFXU.Runtime`). Read the asmdefs and pick the cleanest route,
   then say in the report why you picked it. Options:
   - move `BuildFlavor` down to a shared assembly;
   - pass the flag in at game creation;
   - gate the native call by a flag Unity sets once at start.

   Keep `--battle-win` and every self-test working in dev builds (progress builds are dev: `tools/release.sh` builds
   with `FFXU_RELEASE` unset).
2. **Find every caller.** Run `grep -rn RequestBattleWin unity/FFXUnity/Assets/FFXU` and list each caller in the
   report. Each one must go through the gate. Lua mods must not reach it either: check `Runtime/Modding` and say so.
3. **Status self-test under load.** Replace the 10 s Triangle-menu open limit with the cloister test's split: a no-
   progress stall check plus a wider stage limit (30-60 s). A slow box must pass, and a real hang must still fail
   with a message naming the stage.

## Tests

- EditMode: a release-flavoured call is refused, and a dev call is passed on. Test the rule as a pure function if
  the flavour is a compile-time constant. Each test must fail without its change: revert the gate once and note
  which tests fail.
- Native (if you gate there): a unit test for the refusal, like the Firestrike one.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleWin|StatusPage|Cloister|Multipart|NativeExports"`.
- If native code changed: `tools/native.sh clippy`, `tools/native.sh test linux`.

## Checks (live, on x-left)

From your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`):
- `--devsave=7 --battle-win` still wins a battle;
- `--selftest-status-page --devsave=7 --assume-focus` PASS;
- one self-test that forces a win (e.g. PartyBars or ItemsPage; read its flags) PASS.

## Report

Write `.scratch/battle-win-gate/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the gate and why there, the caller list, the mutation and the live runs.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/battle-win-gate`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Players only through `tools/xleft.sh`, with `--host x-left` and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-win-gate`. Developer saves only; never `.scratch/owner-*` saves or
  `~/.config/unity3d/`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs run in the background; wait on
  their exact PID in the foreground. Never end your turn to wait.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
