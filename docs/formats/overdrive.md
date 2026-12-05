# Overdrive screens: the game's state (lane B28)

What the game keeps while a character's Overdrive mini-game runs, so FFXU can draw each screen from the game's own
state and leave the input, the timing and the result to the game. Addresses are `FFX.exe`'s (Steam, as in
ffx-rust's `symbols/ffx.sym`). Sources are named per fact:

- **ported**: ffx-rust ports the function (`upstream/ffx-rust/crates/...`), so its behaviour is the original's
  instruction for instruction;
- **live**: seen in the running game (ffx-rust's `docs/harness.md` or this lane's checks);
- **inferred**: read off names or neighbouring code only; to be checked before it is relied on.

## The flow every mini-game shares

1. The Overdrive command's effect reaches `MsEffectLimitCheck` (`0x007afc90`) and `MsEffectLimitStart`
   (`0x007afd30`, ported: `ffx-battle/src/effect.rs`), which sets the actor's `+0xd24` to 1 and, for Tidus, Auron
   and Lulu only, calls the window's init and open functions. The effect then waits while `MsEffectLimitSync`
   (`0x007afde0`) returns -1, i.e. while `+0xd24` is set.
2. `TOControlBtlWindow` (`0x0089ae20`) runs, every battle frame, the shared timer `TOBtlCtrlLimitTimer`
   (`0x00891ac0`) and each window's control function (below). The window draws itself through the game's own
   battle UI.
3. At its end a window calls `MsMenuLimitSet_007b0470(kind, result, time left, time total)` (`0x007b0470`, ported:
   `ffx-battle/src/limit.rs`): the result goes to the actor (`+0xd28` the count, `+0xd2c`/`+0xd30` the two times),
   `+0xd24` is cleared, and `MsMenuLimitSet` (`0x007afe00`) shares the hits out among the targets (the miss or hit
   sub-commands, `MsCalcDamage` for each).

**The game reads the player's presses itself** (`TkGetControlerTrigHist`, `0x00888e80`, and the pad word at
`0x025d09d4`), at its own frame rate, through the same input FFXU already feeds it. So an FFXU screen only has to
draw: it must not take the presses away from the game, and it must not write the result.

## The shared timer

Ported (`ffx-system/src/btl.rs` `mod limit`, `TOBtlCtrlLimitTimer`; `docs/formats/system.md`, "Overdrive (limit)
windows"):

| Address | Type | Meaning |
|---|---|---|
| `0x0133f77c` | `u8` | 1 opened, 2 running |
| `0x0133f788` | `f32` | frames counted while running |
| `0x0133f78c` | `f32` | the limit, seconds |
| `0x0133f790` | `f32` | time left: the limit less frames / 30 (25 in PAL mode); 0 when up |
| `0x0133f794` | `f32` | the time shown: the time left with a random hundredths digit (it flickers by design) |

## Tidus: Swordplay

Ported: `TOBtlInitTidusLimitWindow` (`0x00898180`) and `TOBtlOpenTidusLimitWindow` (`0x00898ca0`) in
`ffx-system/src/tolib.rs`; `TOBtlCtrlTidusLimitWindow` (`0x00892320`) in `ffx-system/src/btl.rs`.

The window record, from `0x0133d734`:

| Address | Type | Meaning |
|---|---|---|
| `0x0133d734` | `i16` | state (below) |
| `0x0133d736` | `i16` | the bar's start (x, UI-remapped from a constant) |
| `0x0133d738` | `i16` | (y) |
| `0x0133d73a` | `i16` | the bar's length |
| `0x0133d73c` | `i16` | the hit zone's first point |
| `0x0133d73e` | `i16` | the hit zone's last point (inclusive) |
| `0x0133d740` | `i16` | the hit zone's width (table A) |
| `0x0133d742` | `i16` | the marker's position |
| `0x0133d744` | `i16` | the marker's step per frame (table B; negated at each end) |
| `0x0133d6f3` | `u8` | the result: 1 hit, 0 missed |

The level is the command's kind: 0x20, 0x30, 0x40, 0x50 (Spiral Cut, Slice & Dice, Energy Rain, Blitz Ace) give
levels 0..3. `NkzTidusLimitTableB` (`0x00a5cb80`) gives the step: 11, 12, 13, 14. `NkzTidusLimitTableA`
(`0x00a5cb30`) the zone's width: 24, 20, 20, 18, centred on the bar. `g_NkzTidusLimitTime` (`0x00c86bf0`) the time:
3, 3, 3, 2 seconds.

States, one a frame:

| State | What happens |
|---|---|
| 1 | result 0; the `btidu` scene starts |
| 2 | waits for the scene |
| 3 | the timer stops (it is started again in 4) |
| 4 | the bar runs: the timer runs; time up is 7; a confirm press (bit 0x20, this frame's or the held presses) with the marker inside the zone is 5; a press outside it plays click 3 and puts the marker back at the start, moving forward; otherwise the marker moves by its step and bounces at both ends |
| 5 | hit: the timer stops, result 1, the `bgood` scene and click 0x68 |
| 6 | waits for `bgood` to end |
| 7 | time up: the timer stops, result 0 |
| 8 | the scenes stop |
| 9 | one more frame |
| 10 | `MsMenuLimitSet_007b0470(0, result, left, total)`; the timer is reset; state 0 |

The zone test uses the marker's position **before** that frame's step. Live (ffx-rust `docs/harness.md`, the
Swordplay replay at 1280×720, level 0): the marker moves by 11 from 118 over a length of 275, and the zone is
243..267. A press injected at update U is tested against the marker two steps on.

The result's use (ported, `limit.rs` `hit_command`): with a count of 0 the targets get the miss command, with 1 the
hit command: kinds 0x20, 0x30, 0x40 (Spiral Cut, Slice & Dice, Energy Rain) take 0x30eb/0x3060, 0x30ec/0x3061 and
0x30ed/0x3062. Blitz Ace (kind 0x50) has no row there; inferred: it keeps its own command whatever the result.

**For FFXU's screen:** the state, the bar's start, length, zone and marker, and the time left and limit are all
plain values in the game's memory. A snapshot of them each update is enough to draw the bar in both looks, with
the marker at the game's own position. Nothing is written back.

## Auron: Bushido

Ported (`ffx-system/src/btl.rs`, `TOBtlCtrlAuronLimitWindow` `0x00890f70`): state `i16 0x0133d6f4`, result
`0x0133d6f2`, the place reached in the sequence `i16 0x0133d6fc`, the sequence's buttons (`u16`s, pointer at
`0x0133d704`) and its length `i32 0x0133d700`. Sequences from `g_NkzAuronLimitButtons` (`0x00c86b70`); times
from `g_NkzAuronLimitTime` (4, 4, 4, 3 s). In state 4 each button pressed (`u16 0x025d09d4`) must be the next of
the sequence, else click 0x69 and back to its start; all of it is state 5. The result goes to
`MsMenuLimitSet_007b0470(2, ..)`. The states otherwise match Tidus's, with the `bauro`/`bauro2` scenes.

## Lulu: Fury

Ported (`ffx-system/src/btl.rs`, `TOBtlCtrlLuluLimitWindow` `0x00891b80`, run twice a frame): state `i16
0x0133d708`, the gauge `i16 0x0133d71c` and its width `i16 0x0133d70e`, the turns counted `u8 0x0133d71e`, the
level `u8 0x0133d71f` (at most 16), the directions so far from `0x0133d721` (their count `i8 0x0133d731`), the
level table `g_BtlLuluLimitTbl` (`0x0133f798`). With a stick, the four corners (thresholds 0x60/0xa0) five in a row
either way make a turn; with keys, one left and one right (`setLuluODKeyboardInput`, flags `0x0133c928`,
`0x0133c92c`). The level is the number of hits: `MsMenuLimitSet_007b0470(5, level, ..)`.

## Wakka: Slots

Partly found. The draw gate is `0x0133c93f` (`TOBwakkStart` `0x00898dc0`, `TOBwakkStop` `0x00890f10`); the
frame is drawn by `TOBtlDrawWakkaLimitWindow` (`0x008974a0`); the timer is the shared one (20 s). **The reels
themselves run in the effect program `magic_0697.dll`, not in `FFX.exe`: where each reel's symbol and stop state
live was not found** (ff33's notes record a live search that came back empty). The result reaches the game through
`MsSetReelResult` (`0x007b1b50`, ported: `ffx-battle/src/reel.rs`) into `g_BtlReelEntries` (`0x0112be80`). An FFXU
Slots screen needs the reels' state first: lane B28 reports it as not found rather than guessing.

## Kimahri, Yuna, Rikku

No mini-game window: `MsEffectLimitStart` opens one only for Tidus, Auron and Lulu (ported, `effect.rs`).

- **Kimahri (Ronso Rage)**: the Overdrive is picked from the battle command list FFXU already draws (lane B21).
- **Yuna (Grand Summon)**: no screen of its own; `MsLimitCommandProcess` (`0x007b03e0`) sets `g_BtlSummonLimit`
  (`0x0112ca03`) for its command (inferred: 0x3118), and the summoned aeon's gauge is filled
  (`MsSummonLimitSave`/`Load`).
- **Rikku (Mix)**: the two-item pick is the battle list of window kind 0x14 (`TOWaitBtlWinPrepare` `0x008a8ac0`),
  which FFXU's command list draws; `MsSetRikkuLimit` (`0x007b0520`) spends the items and sets the mixed command.

## How this was checked

The addresses and state machines above were read in ffx-rust's ported functions (named per section) at the pinned
`upstream/ffx-rust` commit, and the Swordplay timing in its harness notes, taken from the running game. Then lane
B28's self-check, `--selftest-overdrive[=tidus|auron|lulu]` (`Runtime/UI/Battle/Overdrive/OverdriveSelfTest.cs`),
drove each window on test-box through the game's own input, reading the native record (`ffxu_battle_overdrive`,
`native/ffx-unity-core/src/overdrive.rs`) each update:

- **Swordplay** (developer save 7, battle 6,0,0): the marker from 118 by 11 over 275 and the zone 243..267, as
  ffx-rust's replay saw it. A press is read 2 to 4 updates after it is queued, and the window runs once or twice
  in an update (the marker then moves two steps), so a timed press may need a second try. A hit is result 1 at
  state 5/6, and the game then runs Spiral Cut's hit command 0x3060.
- **Bushido** (developer save 12, Auron in the party, battle 34,0,0): Dragon Fang's sequence read as eight pad bits
  (down, left, up, right, L1, R1, cross, circle), the place moving on with each right press; the whole of it is
  result 1 at state 6, then command 0x3065.
- **Fury** (developer save 12, Lulu in the party, battle 31,0,3): with the keyboard (control mode 0) Left and Right
  in turn count as presses, and the level rose 1 to 4 in the four seconds; the game hands the level on at state 7
  and runs 0x3079. The stick's quarter turns were not driven.
