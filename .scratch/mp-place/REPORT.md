ready 1730512e2502205c65bd3ab17c36c8af853bd178

# B609 mp-place: the game's place index for mods (API 65)

## What mods get
- `ffxu.state.place`: the index `ffxu.places.name` takes (1..1023), nil for none. Absent below API 65.
- `place_changed(place, old_place)`: once a change, nil for none. Refused below API 65.
- `docs/modding.md`, "API version 65": both, the rule, an example. Read only, no gate.

## How
- `ModPlace.Read` (ModHost.Api65.cs) replaces the body of `ModRuntime.MapName`: it writes the index and `map_name` in
  one step, so they cannot disagree. The reading moment is unchanged (at a room change, else at most every 0.25 s).
- The event is polled each frame after `scene_changed`.

## Choices
- The first place read fires `place_changed(place, nil)`, unlike `scene_changed`, which is silent for its first bits: a
  mod loaded before the game was read saw nil, so for it this is a change.
- An index past 1023 is none, and `map_name` is then "" too (before: the name lookup was tried). The game uses under 400.
- No StopApi65: the API keeps nothing on the mod.

## Tests
- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "ModPlace|ModdingTests|BattleInfoTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  554 total, 553 passed, 0 failed, 1 skipped; 7 are new. `check-test-filter.py`: ok.
- The brief's `ModStateTests` does not exist: dropped. `BattleInfoTests` added (it compares CurrentApi with the one below).
- Live on x-left, devsave 7, headless, a test mod at API 65: boot, then jumps to maps 17 and 104. Places 26, 35, 112;
  one event a change; index and name agreed at every logged point and on every update counted. No exceptions in the log.
  The run's log was not kept, so the reviewer could not check these claims (review-1.txt, F5).

## Good to know
- The game often sets the place before the room number changes: `place_changed` can come before `map_loaded`, and the
  devsave load passed through a second place (26, 25, 26). The chat plugin may want to settle for a moment before it
  tells the relay a new region. In the docs.

## Not done, not checked
- A place the game forces, a place that changes inside one room, and other text languages were not seen live.
- Windows and IL2CPP players were not built.
