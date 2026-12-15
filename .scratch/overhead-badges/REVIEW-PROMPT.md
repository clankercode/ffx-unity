# Review and fix B375 overhead-badges (agy Gemini 4 Neon, high)

You own the independent review of lane B375 in `/data/projects/ffx-unity-wt/overhead-badges` (branch
`lane/overhead-badges`). The implementer reported `ready 03c7ab85b`; its report is
`.scratch/overhead-badges/REPORT.md` (pictures and logs beside it); the brief is
`docs/lanes/briefs/B375-overhead-badges.md`. The diff is `git diff ffxu-dev...HEAD` (32 files: native battle view
wire 88 → 104 B, `BattleModel`, `BattleStatuses`, `ModBadges`, `ModHudView.Badges`, `ModHudAnim`, `ModRuntime`,
`ModHost.Api19`, bundled `capture-helper` and `ronso-hint`, tests, self-test).

## Do

1. **Merge `ffxu-dev` first; it conflicts.** B371 map-fog landed Lua **API 19** (`ModHost.Api19.cs`, `ModHost.cs`,
   `docs/modding.md`). This lane also called its API 19. Keep B371's API 19 exactly as it is and renumber this lane's
   API to **20**: rename the file to `ModHost.Api20.cs` (new `.meta` GUID), `ModManifest.CurrentApi = 20`, the
   bundled mods' `api = 20`, the API-isolation tests (≤ 19 mods must not see `ffxu.badges` or the new battler
   fields), and the docs section. Commit the merge, then compile and run the filtered tests before going on.
2. **Native wire.** The battler record grows 88 → 104 B. Check every reader and writer (Rust encoder, the C header,
   `BattleModel` parse, any stride constants, ABI layout tests on both sides) agree; an 88-byte record still parses;
   the native ABI version or layout test changes where the project's rules need it. Check the Doom counter offsets
   (`+0x5c8`, `+0x5c9`) and the 13 status-counter bytes (`+0x608..+0x614`) against the game's own reads (ffx-rust and
   upstream are read-only references); say which source you checked.
3. **Doom and counted statuses.** The badge value equals the game's counter and ticks with it; Remastered shows
   finite turn counts only (not Nul*, not 0xfe/0xff); Classic shows what the game shows (the report says bare
   pulsing digits for Doom only: confirm against the game). Doom on a party member too, not only enemies.
4. **Layout.** One row per battler above its bar, never over a bar, a name, the CTB, the command menu, the boss band
   or another row; many badges, narrow aspect (4:3, 16:9, 21:9) and UI scales 1.0/1.5/2.0. Built-in badges with Lua
   mods off.
5. **Smoothed anchor.** Bars and badges sit still at idle, snap on camera cuts and when a battler moves (a monster
   that moves or flies; a target change), never lag far behind a real move. `ModBattler.X/Y` raw for mods stays
   right.
6. **Lua API.** `ffxu.badges.set/remove/clear` validate input (ids, lengths, colours, priority, icon paths inside the
   mod's folder only), are bounded (count per battler, per mod), are cleared on battle end, mod reload and mod
   disable, and can't affect another mod's badges.
7. **Cost.** No per-frame allocation from badges, layout or anchor; the 3-enemy cost before/after. The report says
   `mods alloc` p95 ~125 KB is "pre-existing": check it is the same on ffxu-dev, and name what it is.
8. **Tests.** The new tests must fail on ffxu-dev's code (revert the runtime files in a scratch commit, run them,
   restore). Add a test for any fix.
9. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test battle::tests` (and any ABI layout test), `tools/native.sh build
  linux` + `install-unity linux`.
- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BossBars|Modding|Badge|BattleStatus|HudAnimAvoidance|FollowPlacement|BattleInfo|Fog|Map"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/overhead-badges-review`, developer saves only (`--devsave=82
  --battle=57,0,1 ... --selftest-overhead-badges`): your own pictures, both looks, one narrow aspect; look at them.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/overhead-badges-review tools/xleft.sh --host
  x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/overhead-badges/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line
2 `reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
