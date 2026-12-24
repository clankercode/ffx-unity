ready c7af2f56dd79f368adaf2d057231cb3d0b552216 (reviews 1 and 2 fixed; see "After Review 2")

# B614 mp-encounters: mod API 63

## What mods get

| Call or event | Needs `shared_battle` | What it does |
| --- | --- | --- |
| `ffxu.encounters.enabled()` | no | whether random battles can come, and who says no |
| `ffxu.encounters.set(on)` | yes | `false`: no random battles while this mod runs |
| `ffxu.encounters.hold(on)`, event `encounter_roll(label, seconds)` | yes | a random battle waits up to 8 s, then starts by itself |
| `ffxu.encounters.zone([room])` | no | the room's formations and weights, read-only |
| `ffxu.field.warp(room, entrance)` | yes | takes the player to a room, or says why not |

`shared_battle = true` in mod.toml needs `net = true` and the player's network switch. `CurrentApi` stays 65. The docs are in
`docs/modding.md`, "API version 63"; a test runs their example.

## How it is built

- **FFXU never writes `g_BattleEnable`.** Nothing in FFXU wrote it before either. `set(false)` answers the game's roll with "no
  battle" in a hook. No old value has to be put back, and what a script sets meanwhile counts by itself.
- **A hold only delays the game's own start.** Every way out of it is that start. Only a room change drops a held battle, as
  the game does with any battle that has not begun.
- **If the C# side goes silent for 10 s**, the native side lets go of both by itself.
- **Story battles and formations a script forces** are neither stopped nor held.
- **Room, entrance and label are checked natively** against the game's own tables. Rooms 23, 348, 349 and 399 are
  refused (since review 1 also 0 to 2, 292 and 393 to 398; since review 2 also 365, 230, 240, 321 and 352).

## Checks

| Check | Result |
| --- | --- |
| `tools/native.sh` build linux, install-unity linux, build windows, clippy (at b615b8f19; native unchanged since) | ok |
| `tools/native.sh test` (same commit) | 1231 passed, 0 failed, 4 ignored |
| `ffxu_` exports | 362 on Linux and on Windows, same names; the installed plug-in has the five new ones |
| `tools/unity.sh check` | ok |
| `tools/check-test-filter.py` | ok |
| EditMode, the brief's filter with the guards | 728 passed, 0 failed, 1 skipped (needs `FFX_GAME_DIR`) |
| `tools/check-privacy.py` | clean |
| Live run, `--selftest-encounters`, developer save 64, headless on x-left | PASS on the third run |

Every way out has its own test: stop, error, reload, folder gone, mod's switch, all mods off, player's switch, time over,
frontend gone, game stopped.

Live runs 1 and 2 failed at the warp asked for in a battle. Run 1 was the self-test's fault: it did not accept the native
gate's wording. Run 2 was a fault in the feature: the warp was refused, but with "there is no player character" instead of
"in a battle". That is fixed in 493458165, with a failing test first.

Lines from the run that passed:

```
ffx encounters: room 137, zone 137 352 2 13 (room, encounter map, groups, formations); game 1, booster 2, gear 1
ffx encounters: off: 600 units, ended by the check; enabled false encounters-off; game 1, off 1
ffx encounters: mod stopped: enabled true; off 0
ffx encounters: on again: 73 units, ended by battle; held 0
ffx encounters: hold: 66 units, told 1, ended by the check; label 0x1600002, 7994 ms left, battle False
ffx encounters: while it waits: warp 137 0 false cannot warp during a battle
ffx encounters: held battle: started by itself after 8.1 s, scene 0x1600002, told 1
ffx encounters: in the battle: warp 137 0 false cannot warp during a battle
ffx encounters: in the battle: warp 137 0 false in a battle
ffx encounters: in the field: warp 23 0 false room 23 is a title or opening screen
ffx encounters: in the field: warp 399 0 false room 399 triggers a soft reset instead of jumping
ffx encounters: in the field: warp 137 200 false room 137 has no entrance 200 (it has 7)
ffx encounters: warp 136 1 true: in room 136, entrance 1, /map/bika/bika01/
ffx selftest: PASS (selftest-encounters: off for a walk and back with the mod's stop, a held battle by itself, warps refused and taken)
```

## Not verified

- Story battles, forced formations and the 10 s limit are covered by native unit tests only, not in the running game.
- The hold was not tried live with a menu, a pause or a script's scene in the middle of it.
- The Windows library was built and its exports compared. It was not run.
- `encounter_roll` between two machines was not tried: the plugin that uses it is another lane.
- (Settled after review 1.) `zone`'s weights were tested on a made-up table only. The live run showed its counts for room 137 (2 groups, 13 formations),
  which I did not compare with another source.
- Three pieces have no failing run from before the code: the label lookup's first test, the archive test of room entrances
  and the docs example.

## For the lead

- **`lane/mp-battle-api` (B611, at 5506f0f85) conflicts with this lane** in `docs/modding.md`, `ffx_unity_core.h`,
  `ModManifest.cs` and `ModRuntime.cs`. Both parse `shared_battle` with the same texts. Whoever lands second keeps one field
  and one parser, and one permission check: `ModHost.SharedBattleRefusal` here.
- **`bs.begin(label, first_strike)`**: `encounters::has_label` (C#: `FfxGame.BattleLabelExists`) says whether a label exists. Its
  place is `ready` in `battle_sync/drive.rs`, which I left alone as it belongs to mp-battle-drive. That drive already owns the
  first strike.
- **A held battle still counts as a battle under way**, so `begin` is refused during a hold: let it go and share the one the
  game starts.
- The lane merged with `ffxu-dev` without conflicts when this was written. It no longer does: see "After Review 1".

## After Review 1

All seven findings are fixed, each with a test that failed first. The last code commit is 79d962d00, which extends the
live check.

| # | Commit | What changed | Failing test first |
| --- | --- | --- | --- |
| 1 | 228cc4c0a | No jump goes to rooms 393 to 398 | `no_jump_leads_to_an_eternal_calm_scene`: `Ok((393, 0))` |
| 2 | 228cc4c0a | No mod warps to rooms 0, 1 and 2, nor to 292 | `a_mod_goes_to_no_room_outside_the_game`: `Ok` value `(0, 0)` |
| 3 | e81dfe514 | `zone(room)` gives the default weights unless the game is on that map | `a_weight_is_the_default_...`: `[(4, 0), (9, 0)]`; with the real `btl.bin`: `[0, 0, 0, 0, 0, 0]` |
| 4 | 244e14bb8 | A panic in `ffxu_field_warp` answers -1 and says so | `a_panic_in_a_warp_...`: `(0, "")` |
| 5 | 48f7cc66c | "Allow network mods" names the battles and the move | `ThePlayersSwitchSaysWhatItLetsAModDo` |
| 6 | add612d53 | `enabled()` says `"game"` when a field script has battles off | `a_field_scripts_switch_...`: 1, wanted 0 |
| 7 | 19fe79b18 | The header no longer names a call that is not here | `the_header_names_only_calls_that_exist`: `["ffxu_battle_sync_drive_start"]` |

### Beyond the review, or different from it

- **Finding 1 also changes the room graph.** `check_target` refuses 393 to 398 too. So `ffxu_request_map_jump` (B66) does,
  and the graph marks these rooms as refused. The archive test no longer skips them.
- **Room 292 is refused for mods as well.** It is the game over screen, and its script leads to the title only. I found it by
  reading the names of all rooms a warp still took. The room graph can still go there.
- **Finding 6 names the switch that matters less.** No script of a playable room sets the save event's `+0x13` bit: only the
  title's and three test events do. Rooms use native 0x00aa, bit 0 of ctrl work 0's `+0x210`, in 58 events. `enabled()`
  reads both.
- **Finding 4 on the C# side:** a -1 used to throw, which would have stopped the mod. The mod now gets `false` and the reason.
  (Since review 2 that catch has its tests.)

### Weights in the shipped table

69 rooms have a group with a rate above 0. In seven of them every default in such a group is 0: 86, 87, 88, 267, 268, 335
and 344 (344 cannot be warped to). There `zone` still gives 0, as the table does. Room 223's script moves its battles to
other maps, which `zone` does not tell. `docs/modding.md` says both.

### Checks

All at 79d962d00, unless a row says otherwise. The commits were tested together, not one by one.

| Check | Result |
| --- | --- |
| New native tests before the fixes | 26 passed, 8 failed: the 7 new ones and the label test with its new weights |
| The same with every fix but finding 4's | 33 passed, 1 failed: `(0, "")`, wanted `(-1, "panic in native plugin")` |
| `tools/native.sh test linux -p ffx-unity-core --lib -- encounter map_jump` | 34 passed, 0 failed, 0 ignored |
| `tools/native.sh test linux` | 1238 passed, 0 failed, 4 ignored; no game-gated test skipped |
| `tools/native.sh clippy` | exit 0 |
| Build linux, install-unity linux, build windows | ok; 362 `ffxu_` exports on each, the same names |
| `tools/unity.sh check` | ok |
| `tools/check-test-filter.py` with the brief's filter | ok |
| EditMode `ModEncounters` before finding 5's fix | 71 passed, 1 failed |
| EditMode, the brief's filter (before the commits; no C# file changed since) | 740 passed, 0 failed, 1 skipped (needs `FFX_GAME_DIR`) |
| `tools/check-privacy.py` | clean |
| Player linux64, built on x-left | ok, with this lane's plug-in |
| `--selftest-encounters`, developer save 64, headless on x-left | PASS on the first run; no error line in the log scan |

From the live run (`20261224-215153-2970018.log`):

```
ffx encounters: in room 137: weights 137 4 3 3 1 1 1 0
ffx encounters: in room 137: weights 97 1 1 1 1 1 0
ffx encounters: in the field: warp 393 0 false room 393 is an Eternal Calm scene and cannot be warped to
ffx encounters: in the field: warp 398 0 false room 398 is an Eternal Calm scene and cannot be warped to
ffx encounters: in the field: warp 0 0 false room 0 is not a room of the game
ffx encounters: in the field: warp 1 0 false room 1 is not a room of the game
ffx encounters: in the field: warp 2 0 false room 2 is not a room of the game
ffx encounters: in the field: warp 292 0 false room 292 is the game over screen
ffx encounters: warp 136 1 true: in room 136, entrance 1, /map/bika/bika01/
ffx selftest: PASS (selftest-encounters: off for a walk and back with the mod's stop, a held battle by itself, warps refused and taken)
```

Finding 6 in the running game (developer save 7, a jump to room 21, whose own script switches battles off): `enabled()` went
from `true` to `false, "game"`. The 0x00aa bit went from 1 to 0, while `g_BattleEnable` stayed 1. The first try of this
probe asked before the field was up and showed nothing; this is the second.

### Not verified

- The Windows library was built and its exports compared. It was not run.
- Rooms 394 to 397 were refused in the unit test only, and so was the room graph's jump to all six.
- The panic was planted in a unit test. No real one was seen.

### For the lead

- **The lane now conflicts with `ffxu-dev`** (`git merge-tree`, after menu-instant-select and mod-ui-repairs landed), in
  `docs/dev-tools.md`, `ModHost.cs`, `ModManifest.cs` and `ModRuntime.cs`. In all of them both sides stay; `CurrentApi` is
  67. I did not merge.
- **Build waits:** `native.sh build linux` waited 63 minutes for a slot. Why, and an idea, are in the main tree's
  `.scratch/build-waits/mp-encounters.md`.

### Left in `.scratch/`

`fix1-*` in `.scratch/mp-encounters/` (check logs, the scripts and the probe), and the logs of three runs in `.scratch/xleft/`
(`20261224-2151` to `2153`). The run folders on x-left are emptied; the player there stays for the next review.

## After Review 2

All four findings are fixed. The last code commit is c7af2f56d.

| # | Commit | What changed |
| --- | --- | --- |
| 8 Major | c7af2f56d | No mod warps to room 365: "room 365 is a scene with no way out" |
| 9 Minor | c7af2f56d | No mod warps to rooms 230, 240, 321 and 352: "room 230 is a leftover the game never leads to" |
| 10 Minor | 1cf784316 | The reading of a warp's answer takes the native call as an argument, so a test can answer -1 |
| 11 Minor | 1cf784316 | `zone` gives `nil, why` after a native fault, and the mod runs on |

- **No list to forget:** a new test reads the script of every room a warp accepts from the player's archive. Each must have a
  map change to another room a mod may name. Before the fix it named 365, and 240 as well: that script has no map change
  either.
- **What that test cannot see:** whether the player reaches the exit. The scripts of 230 and 352 have exits, and review 2
  got no control there. Those two and 321 are refused by number.
- **The player's own room graph still goes to all five rooms.** Only what a mod names is refused.
- **`docs/modding.md`** names the five rooms. The live self-check now asks for them, and wants each refusal to be about the
  room ("room N ..."), not about the moment.

### Red, then green

| Tests | Before | After |
| --- | --- | --- |
| `a_mod_goes_to_no_leftover_room_and_to_no_dead_end` | failed: `Ok((230, 0))` | ok |
| `every_room_a_mod_may_name_has_a_way_out_in_its_script` | failed: `[(240, "mmmc0000"), (365, "maca0500")]`, 322 rooms accepted | ok |
| `AFaultInANativeZoneIsAReasonAndDoesNotStopTheMod`, the two cases with -1 | failed: `update: InvalidOperationException: panic in native plugin` | passed |
| `AFaultInANativeWarpIsAReasonAndDoesNotStopTheMod`, the two cases with -1 | failed the same way | passed |

- The first test stopped at its first room, 230. Its lines for 240, 321, 352 and 365 were not seen failing one by one.
- The warp's catch was there before this round. For the failing run I left it out of the new method, to show that the test
  notices.

### Checks

At c7af2f56d, unless a row says otherwise.

| Check | Result |
| --- | --- |
| `tools/native.sh test linux -p ffx-unity-core --lib -- encounter map_jump`, before the fix | 34 passed, 2 failed |
| The same after it | 36 passed, 0 failed, 0 ignored; 0 game-gated tests skipped |
| `tools/native.sh clippy` | exit 0, no warnings |
| `tools/native.sh build linux`, `install-unity linux` | ok |
| `ffxu_` exports after `sort -u`: Linux at c7af2f56d, Windows as last built at 79d962d00 | 362 each, the same names; no export line changed in between |
| `tools/native.sh build windows` | not run: stopped after 22 minutes in the build queue |
| `tools/unity.sh check` (started before the last commit, with the same C# files) | ok |
| `tools/check-test-filter.py` with the brief's filter | ok, selects the 1 new class |
| EditMode `ModEncountersTests`, before the fix | 75 passed, 4 failed |
| EditMode, the brief's filter | 741 passed, 0 failed, 1 skipped (`Api41EveryField...`, needs `FFX_GAME_DIR`) |
| of those, `ModEncountersTests` | 79 passed |
| `tools/check-privacy.py` | clean |
| Player linux64, built on x-left | ok, with this lane's plug-in |
| `--selftest-encounters`, developer save 64, hidden and muted on x-left | PASS on the first run; the log scan finds 0 error lines |

From the live run (`20261224-231516-1997112.log`):

```
ffx encounters: in the field: warp 365 0 false room 365 is a scene with no way out
ffx encounters: in the field: warp 230 0 false room 230 is a leftover the game never leads to
ffx encounters: in the field: warp 240 0 false room 240 is a leftover the game never leads to
ffx encounters: in the field: warp 321 0 false room 321 is a leftover the game never leads to
ffx encounters: in the field: warp 352 0 false room 352 is a leftover the game never leads to
ffx encounters: warp 136 1 true: in room 136, entrance 1, /map/bika/bika01/
ffx selftest: PASS (selftest-encounters: off for a walk and back with the mod's stop, a held battle by itself, warps refused and taken)
```

### Not verified

- The full native suite was not run again, only the filter above.
- **The Windows library was not rebuilt this round.** The one in `.build/native/windows` is from 79d962d00, so it still accepts the
  five rooms. A Windows package needs `tools/native.sh build windows` first.
- No real panic was seen. The tests answer -1 in the native side's place.
- The accepted rooms were checked by their scripts, not by going there.

### For the lead

- `IModEncounters.EncounterZone` has a second argument now, `out string why`. Another class that implements the interface has
  to follow.
- `git merge-tree` with `ffxu-dev` (f47c7f904) names the same four files as after review 1. I did not merge.

### Left in `.scratch/`

`fix2-*` in `.scratch/mp-encounters/` (logs, scripts and the tests' diff before the fixes) and the live run's log in
`.scratch/xleft/`. The run folders on x-left are emptied; the player there stays for the next review.
