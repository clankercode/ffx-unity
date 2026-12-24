ready a93d2d977770aaece6be863cca105c05299f174d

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
- **Room, entrance and label are checked natively** against the game's own tables. Rooms 23, 348, 349 and 399 are refused.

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
- `zone`'s weights were tested on a made-up table only. The live run showed its counts for room 137 (2 groups, 13 formations),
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
- The lane merges with `ffxu-dev` without conflicts (tried with `git merge-tree`; the merged result was not built).
