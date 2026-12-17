ready 47f25a338

# B490 devboot-sphere-totals: report

Branch `lane/devboot-sphere-totals`, ffxu-dev (7090c5a8a) merged, tree compiles (`FFXU compile ok`,
`logs/unity-check2.log`). Every other check ran on 7c3cfadfe, which differs from 47f25a338 only by the
boss-bars-nits lane's files (ModHudAnim, ModHudView, their tests): no file of this lane, no native file.
7 files, +972/-40 against the merge-base. No ABI change, no API change (CurrentApi stays 42). Developer saves only.

## What changed

- `native/ffx-unity-core/src/devboot.rs` (new): the frame a `DevSave` request is answered, the game's own load-path
  rebuild runs once: `eiAbmParaGet()` (0x00a54860: `MsInitChrAbilityMap`, then `MsSetSaveParamAll` for all
  eighteen). It runs as the first frame-job observer at the start of `FFXApplication_animate`, after the boundary
  copied the save block in, so nothing of FFXU reads the records before it. If a battle is on (`g_BtlStatus` or
  `g_BtlExe`) it waits, up to 600 frames, then says so instead of rebuilding inside a battle.
- `game.rs`: `devboot::loaded(n)` when the request is answered, `devboot::observe(exec)` in `run_frame_jobs`,
  `devboot::reset()` in `run_game`. One line among the request results, e.g.
  `developer save 108: the sphere grid's totals rebuilt after the developers' loader: Tidus Strength 15 -> 55, max HP 520 -> 4420; ...`
- `save_editor/stats.rs`: comments only.
- Side effect that is a fix: the save editor's forget rule reads `g_BtlAbilityMap`'s learned words. They were empty
  at a developer save's boot, so every grid-taught ability looked forgettable ("click to forget"). Now they stay.
- Lane B484's live check relied on that and failed (`no learned ability of Tidus's can be forgotten on this save`).
  `SaveEditorAttributesSelfTest.cs` now teaches one first (not learned, not started with, not the grid's, on a page
  with another learned one), forgets it, teaches it again, and its save+reload check keeps it. Stills keep their
  names. `docs/modding.md` says so.

## Numbers, developer save 108, straight after the developers' boot (before -> after)

- Tidus, Strength before gear: 15 -> 55. An in-game load gives 55 (lane B484's run).
- Tidus, max HP before gear: 520 -> 4,420. An in-game load gives 4,420; the file stores 4,520.
- Party, Strength / max HP before gear: Yuna 5 -> 7 / 475 -> 1,875; Auron 20 -> 64 / 1,030 -> 5,030;
  Kimahri 16 -> 45 / 644 -> 2,944; Wakka 14 -> 51 / 618 -> 5,218; Lulu 5 -> 12 / 380 -> 2,380;
  Rikku 10 -> 32 / 360 -> 360.
- Abilities page, Tidus, after: 85 rows, 12 learned (all 12 the grid teaches), 0 can be forgotten, 73 to teach.
  Before: the same 12 learned, all 12 offered as forgettable.

## Checks

- Native unit tests (`devboot`, fixture mirrors save 108): 5/5. Red run `logs/red.log`, green `logs/green.log`.
- Native integration test `tests/devboot.rs`: 1/1, three runs after its last edit (`logs/integration-1..3.log`)
  and once more inside the full suite.
- `tools/native.sh clippy`: exit 0 (`logs/clippy2.log`).
- `tools/native.sh test linux`: 28 result lines, 1057 passed, 0 failed, 4 ignored, 0 game-gated skipped
  (`logs/native-full2.log`).
- `tools/native.sh build linux` + `install-unity linux`: OK, plug-in "built at c2dbc1de8" with the new strings
  (`logs/native-build.log`, `logs/native-install.log`). No non-test native code changed after that.
- `tools/unity.sh check`: `FFXU compile ok`, after the last merge (`logs/unity-check.log`).
- `tools/unity.sh test EditMode "SaveEditor|DevSave|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  55 passed, 0 failed, 0 skipped, from the XML (`logs/editmode-totals.txt`; DevSave 1, SaveEditor 24, QuitCodes 9,
  FloatSort 2, AllocationWindowsRule 1, UiOrder 10, SelfTestRetapGuard 8). The filter passes
  `tools/check-test-filter.py` (no test class changed on the branch).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)` (`logs/player-build.log`).
- Live, x-boss hidden, `--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus --mute`:
  PASS on 7c3cfadfe (`.scratch/xleft/20261217-125454-652391.log`; before the last merge
  `20261217-124139-237116.log`). The log carries the rebuilt line with `Tidus Strength 15 -> 55, max HP 520 -> 4420`,
  and the window reads `Strength (before gear) 55`, `base max HP 4420`. The taught ability is 0x3008 Sleep Attack.
- The release's developer-save-7 checks on this player: smoke PASS, overdrive PASS, walk PASS
  (`.scratch/xleft/20261217-124254-270201.log`, `-124307-276212.log`, `-124333-288101.log`). Save 7's grid adds
  nothing (`Tidus Strength 15 -> 15`), so these three do not exercise the change.

## Not run, limits

- The sweep: x-left only, and its oracle loads developer saves through the game's debug loader without this rebuild.
- I read no pictures. B484's stills 07 to 09 now show Sleep Attack, taught by the check.
- The wait-then-report branch (a battle on at the frame of the copy) is covered by the unit tests, not live.
- The full EditMode suite: not run. Shared C# code is untouched; the shared native `game.rs` got three calls.

## Owner check

Nothing to check unless the owner boots a developer save (`--devsave=N`): then Esc > Mods > Save Editor > Attributes
reads base + sphere grid from the first frame (Strength 55 for Tidus on save 108, not 15), and the Abilities page
no longer offers abilities the sphere grid teaches as "click to forget".

## Follow-ups for the lead

1. `docs/lanes/BACKLOG.md` B484 follow-up 1 (the developer boot's sphere totals) is this lane: close it.
2. The red commit's body (955fc24d6) says the game "holds 4,520". Superseded: an in-game load gives 4,420.
3. A self-test calibrated on a developer boot's old stats (the bonus alone) would read right on a late save and
   wrong on an early one only if it hard-codes numbers. The release's three devsave-7 checks pass.
4. `--battle=F,G,N` runs on developer saves now start with the rebuilt totals; only a same-frame race with the
   request waits (600 frames at most).
5. Optional: `--selftest-save-editor-attributes --devsave=108` is not in `tools/release.sh`; it is the one release
   check that would notice this class of bug on a late save.

## Evidence

`.scratch/devboot-sphere-totals/logs/` (red, green, unit, integration, clippy, native-full2, native-build,
native-install, unity-check, editmode, editmode-totals, player-build, filter-check, live2, live3, release-*),
`.scratch/unity-EditMode.*.xml`, `.scratch/xleft/20261217-12*.log`. Run folder on x-boss removed, `.scratch/native`
empty.

## Commits

955fc24d6 red test; 4821d374f the rebuild; c8fe0b19d docs and comments; 0129c82b0 clippy; c2dbc1de8 merge ffxu-dev;
511ffbe3e the live check teaches its own ability, the test waits for the map; 7c3cfadfe merge ffxu-dev (13c6402ad);
47f25a338 merge ffxu-dev (7090c5a8a). This report is the last commit.
