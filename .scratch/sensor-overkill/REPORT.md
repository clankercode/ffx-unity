ready 162710673

# B319 report

**Rule** (in the `sensor.rs` header). The threshold is the monster record's `overkill` word (actor
`+0x5a4`). `MsCalcCommand` (`0x007892e0`) resets the counter `+0xf60` to it for each target of each
command, `after_damage_process` (`0x0078f060`) takes the action's damage off, and
`ms_damage_check_death` (`0x0078c740`) makes a rewarding death an overkill when the counter is
`<= 0` and `NO_OVERKILL` (`0x0112a914`) is 0.

**The line** shows the threshold, `Overkill 188`, not the counter, which is reset per action and
between actions holds the last action's leftover. Same visibility as HP; blank when `NO_OVERKILL` is
set or the word is 0. Plain digits, like HP (the brief's `1,234` was not followed: a separator would
change HP too). It is the Sensor panel's first row, kept whenever Sensor info shows, so the box
keeps its size while the aim moves (388x62 without Sensor info, 388x85 with). Scan's popup gets
`OVERKILL` beside STR and MAG; text is built only when the number changes.

**Files:** `sensor.rs`, `ffx_unity_battle.h` (header 61 bytes), `SensorModel.cs`, `SensorView.cs`,
`ffxu-battle.uss`, `SensorSelfTest.cs`, `SensorTests.cs`, `SensorOverkillLayoutTests.cs`, the UI
`README.md`, `docs/dev-tools.md`.

**Tests:** native 4 new, 1 extended; C# 9 new: unpacking (short buffers refused whole), text with 0
and hidden cases, zero allocation on a steady aim frame, real Yoga layout (box size with and without
a number), the kernel record's key. Every mutation tried failed a new test: 7 native, 7 C#.

**Checks:** clippy, `native.sh test linux` (726 passed, 0 failed), `build linux`, `install-unity`,
`unity.sh check` compile ok, EditMode `Sensor|BattleMenu|BattleHud` 24/0, `build linux64` 0 errors.

**Live** (x-left, own build; `logs/final.log`; pictures here, unread): Sensor self-test PASS in
Remastered and Classic: without Sensor the Dingo shows no HP and no line; with Valefor
`line='Overkill 188'`, `kernel=188`. Scan PASS in both looks: popup `line='Overkill 924'`, then
aiming at the Larva `kernel=924`. `kernel` is read from the game's files by the enemy editor's
reader, so the equality proves the line carries the record's value.

**Sweep** 7 15 27: 3/3 PASS, 3 exact map/update matches.

**Lua:** nothing exposed (B48's C#/USS); follow-up `ffxu.state.battlers[i].overkill`, hidden like
`hp`. A pack that edits a monster's `overkill` fails the kernel check. One early run stalled in the
self-test's Summon step on a busy box; six passed.

Owner check: try in build NNN: with Sensor on, aim at a fiend: the box above the commands shows
`Overkill <n>`, Scan's popup shows OVERKILL beside STR and MAG, and the box keeps its size between
fiends.
