# B359 hold-repeat: holding Up/Down in menus scrolls too slowly

Owner report 2026-12-15: "holding down (or up) on like shop menus is kind of slow, should be faster. maybe a side
effect of the double-input fixes recently (or other input stuff)."

## What is known

- B333 double-input-speed (landed 20786ae5e, 2026-12-14) moved the game's own repeat timers onto a real-time clock
  (`native/ffx-unity-core/src/input_timing.rs`): `TOGetPadStatus` 0.2333 s / 0.100 s, `Pad_RepeatButton`
  0.400 s / 0.1667 s (field menus), `TOMenuGetPadStatus` 0.4667 s / 0.1667 s (stick menus),
  `InputManager_UpdateHoldTimers`, and a Sphere Grid `AbmapReadPad` pacer. It also added a 1-poll press/release
  latch in Bridge (`platform.rs`, ae0b80458). Before, these ran on game time, which at ×2-×8 made holds repeat 2-8×
  faster. So the owner, who plays sped up, may simply be feeling the game's true ×1 repeat rate now; or a timer
  may be slower than the game's own at ×1 (a wrong constant, or the latch delaying each repeat by a poll).
- FFXU draws many menus itself (`Runtime/UI/FieldMenu/*`, the shop B102, `MenuListWindow.cs`
  `RepeatInterval = 0.11`, Settings, Operations `RepeatDelay .4 / RepeatEvery .11`), some driving the game's cursor
  underneath. Each has its own repeat or reads the game's.
- B343 (ops-tap-regression) also touched input (single tap `\`, pad sub-frame withhold).

## Do

1. Measure first: for each menu kind (shop buy list, Items, Abilities, Equipment, Sphere Grid list, Settings,
   battle command/target lists, the name entry grid), the delay before the first repeat and the repeat rate while
   holding Down, at ×1 and ×4, on HEAD and on the commit before B333 (`20786ae5e^1`). Use a scripted hold
   (`--auto-input` or the input trace in `input_trace.rs`), not a human. Table it in the report.
2. Find the cause: which menus got slower than before, and whether HEAD at ×1 is slower than the game's own ×1
   (compare with the game's constants above and with the original's behaviour at 30 fps).
3. Fix the class, one rule for every menu: holding a direction moves at least as fast as the game's own ×1 repeat,
   and accelerates on long holds (e.g. after ~1 s of holding, step twice as fast; lists over a screen long may page).
   Put the rate in one shared place used by FFXU's menus and by the native repeat pacer (no per-menu constants).
   Keep B333's fix: a single tap still moves one row at every speed (×1-×16), and a press still never registers
   twice.
4. A Settings › Controls row for the repeat speed if it fits naturally (Normal / Fast / Fastest, default Fast),
   as a button group (`ChoiceRow`, see B357's rule).

## Tests that fail first

- Native: the pacer's first-repeat delay and rate at ×1/×4/×16 on a real clock; acceleration after a long hold;
  a single tap gives exactly one step; the Bridge latch adds no more than one poll to the first repeat.
- EditMode: FFXU's list menus share the rate; hold Down 2 s in a 50-row list moves the expected row count.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/unity.sh check`,
  `tools/unity.sh test EditMode "Input|Menu|Shop|FieldMenu|Options|Repeat|Operations"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat`, developer saves only): the shop
  (O'aka or a Kilika shop) and Items, hold Down 2 s at ×1 and ×4; rows moved before and after; single taps at ×8
  still one row each. A 60 fps clip of the shop hold, after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hold-repeat tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/hold-repeat/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the measured table (before B333, HEAD,
after the fix); the cause; the rule; tests (fail before / pass after); an owner-check line. Commit it last with
`git add -f`.
