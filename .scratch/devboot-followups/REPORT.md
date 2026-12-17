ready f7db810d9

# B496 devboot-followups: report

Branch `lane/devboot-followups`, ffxu-dev (0e99e1cd3) merged (merge f7db810d9), tree clean. Test-first: both parts
had a red commit before their fix. Developer saves only. No ABI change; `tools/release.sh` untouched.

## What changed

- **A. Shadow saveLoad skips what the rebuild writes** (`Runtime/Shadow/SaveLoadCheckpoint.cs`): the rebuild B490
  added (MsSetSaveParam inside eiAbmParaGet, see `devboot.rs` and `save_editor/stats.rs`) writes max HP, max MP,
  the stats, the merged commands, and clamps current HP/MP. `CompareBlock`/`CompareParty` now take a `rebuilt`
  flag, set on the developer-save boot after the rebuild answered, and mark those six party fields
  `r.NotComparable` with a reason naming MsSetSaveParam; every other party field (name, joined, ap, totalAp,
  sphereLevels, limitCharge(+Max), weapon, armour, overdriveMode(s)) is still compared, including the per-member
  loop. docs/shadow.md documents it. Red first: file max HP 4520 vs live 4420 no longer a mismatch; a planted
  wrong `ap` still is (`ShadowTests` green 28/28; red run 26/2).
- **B. The rebuild note is a `devboot:` line, not a request answer** (native + interop): devboot.rs prefixes all
  three serve lines with `pub const NOTE_PREFIX = "devboot: "`; `FfxGame.RequestResults()` filters lines starting
  with that prefix centrally (`IsDevBootNote`/`RequestAnswers`), so every `RequestResults()` reader gets only
  request answers (grep found all readers drain the shared queue: GameHost, StateOverlay, BattleWinShortcut,
  RoomGraphView, RoomWarpSelfTest, TorchBob/BattleInfo/CaptureHelper/Multipart/Gil/Tutorial self-tests,
  HostCostTest). `ShadowHarness.OnLog` keeps the first answer and skips notes. `ffx_unity_core.h` notes the
  prefix. Red first both native (`tests/devboot.rs`: 5 pass/1 fail) and EditMode (`ShadowTests`: 28/2), green
  native 6/6 and EditMode 30/30.

## Checks (on f7db810d9)

- `tools/native.sh clippy`: OK (`logs/clippy.log`).
- `tools/native.sh test linux`: 28 result lines, 1058 passed, 0 failed, 4 ignored, 0 game-gated skipped
  (`logs/native-full.log`); devboot unit tests 6/6 include the new note-is-not-an-answer test.
- `tools/native.sh build linux` + `install-unity linux`: OK, plug-in "built at f7db810d9"
  (`logs/native-build.log`, `logs/native-install.log`).
- `tools/unity.sh check`: FFXU compile ok (`logs/unity-check.log`).
- `tools/unity.sh test EditMode "Shadow|SaveLoadCheckpoint|DevSave|SaveEditor|RoomWarp|QuitCodes|
  SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 143 passed, 0 failed, 0 skipped
  (XML `.scratch/unity-EditMode.YhiloFFa.xml`, `logs/editmode-brief.log`). `python3 -I tools/check-test-filter.py`
  on that filter: ok, selects ShadowTests (exit 0), on the merged committed tree.
- `tools/unity.sh build linux64`: Succeeded, 0 errors (`logs/player-build.log`); synced to x-boss (f7db810d9).
- Live x-boss hidden, developer saves only:
  - `--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus --mute`: PASS
    (`.scratch/xleft/20261217-143754-380885.log`). The log carries the rebuilt line prefixed `ffx: devboot: ...`
    and the request line `ffx: request: developer save 108 ...` separately.
  - `--shadow --shadow-seconds=90 --devsave=108 ...`: 72919 checks, 72919 match, 0 mismatch, 0 missing, 9
    unsupported; saveLoad 366/366 match (`20261217-143844-407535.log`, report `.scratch/xleft/shadow-report.json`).
    The saveLoad unsupported are exactly the six derived party fields with their reasons:
    `saveLoad.party.maxHp/maxMp/stats/commands/hp/mp` (counts 1 each, e.g. maxHp: "the rebuild works max HP out
    from the sphere grid, bonus and gear (MsSetSaveParam); the file stores what was saved"). Non-derived party
    fields still compared and matched: ap 18/18, name 18/18, weapon 18/18, armour 18/18, overdriveMode(s)
    18/18, sphereLevels 18/18, limitCharge 18/18, joined 18/18, members 1/1.
  - Release smoke `--selftest-devsave --devsave=7`: PASS (`.scratch/xleft/20261217-144110-495859.log`); the
    rebuild note also appears there, `Tidus Strength 15 -> 15` (save 7's grid adds nothing).

## Not run, limits

- I read no pictures; all runs were headless and muted.
- The first attributes run failed because I forgot `--mods` (the self-test needs the save editor); rerun with it
  PASSed — both logs kept as evidence.
- The battle-wait give-up branch of the note is unit-tested, not live.

## Follow-ups for the lead

1. BACKLOG B490 follow-ups A and B are this lane: close them.
2. Docs B490's note examples (`docs/dev-tools.md`, docs/shadow.md) may still quote the old un-prefixed line in
   other places; this lane updated docs/shadow.md only.

## Evidence

`.scratch/devboot-followups/logs/` (red-a, green-a, red-b-native, red-b-unity, green-b-native, green-b-unity,
clippy, native-full, native-build, native-install, native-steps, unity-check, editmode-brief, player-build,
live-attributes, live-attributes2, live-shadow, live-smoke7), `.scratch/unity-EditMode.*.xml`,
`.scratch/xleft/20261217-14*.log` + `shadow-report.json`. Run folders on both boxes removed
(x-boss folder deleted, x-left empty).

## Commits

e935c6778 red test: rebuilt developer save compares derived fields; daa954a29 fix A (compare + docs);
a608ef002 red tests: a devboot note is not a request answer; 59c8d6011 fix B (prefix + central filter);
f7db810d9 merge ffxu-dev (0e99e1cd3). This report is the last commit.
