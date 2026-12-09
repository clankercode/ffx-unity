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

Verified statically in the ten Wakka Slots PE magic overlay DLLs (`magicFiles/FFX/magic_*.dll`) and in ported `FFX.exe`
functions (`MsSetReelResult` `0x007b1b50` in `ffx-battle/src/reel.rs`; `MsGetChrReelKind_007b19f0` `0x007b19f0` in
`ffx-battle/src/minor.rs`).

### `FFX.exe` globals

| Address | Type | Meaning |
|---|---|---|
| `0x0133c93f` | `u8` | `BWAKK_ON` draw gate (`TOBwakkStart` `0x00898dc0` sets 1, `TOBwakkStop` `0x00890f10` clears 0; `TOBtlDrawWakkaLimitWindow` `0x008974a0` draws the frame) |
| `0x00c64ca0` | `u32` | `g_MagicFile_MagicId` — loaded magic overlay ID |
| `0x00c64cac` | `u32` | `g_MagicFile_Handle` — PE image base of the loaded overlay in the Arena (`0` or `0xffffffff` when none) |
| `0x0112be80` | `4 × 4 B` | `g_BtlReelEntries` (`+0 u8 kind`, `+1 u8 hits`, `+2 u16 command`), indexed by `reel_kind` (`0..=3`); filled by `MsSetReelResult` once the reels finish |
| `0x011334d4` | `u32` | `g_BtlChrTop` — actor 4 (Wakka, `+ 4 * 0xf90`) `+0xf5c` (`u16`) holds the selected Slots command `0x3074..=0x3077` (`MsGetChrReelKind`: `cmd - 0x3074`), used during phase 1 before the overlay initializes `kinds` |

The timer is the shared limit timer (`0x0133f77c`.., 20.0 s limit).

### PE overlay layouts

The reels themselves run inside the loaded Wakka Slots magic overlay PE DLL. Per `MsGetMagicEffNum` (`0x0079d2f0`,
ported in `upstream/ffx-rust/crates/ffx-battle/src/flow.rs`), Slots commands (`+0x58` in `0x24 | 0x34 | 0x44 | 0x54`)
choose index `0` on **land** (`UNDERWATER == 0`) and index `1` **underwater** (`UNDERWATER != 0`) from a
language-specific `[land, underwater]` pair. Ten overlay IDs exist in two verified layouts (all RVAs below are added to
`g_MagicFile_Handle`):

- **Layout A** (land, `UNDERWATER == 0`, 1,372,160 bytes): `magic_0565`, `0691`, `0693`, `0695`, `0697`.
- **Layout B** (underwater, `UNDERWATER != 0`, 1,339,392 bytes): `magic_0644`, `0692`, `0694`, `0696`, `0698`.

| Language | Land — Layout A (`UNDERWATER == 0`) | Underwater — Layout B (`UNDERWATER != 0`) |
|---|---|---|
| JP | `magic_0565` | `magic_0644` |
| EN | `magic_0697` | `magic_0698` |
| DE | `magic_0691` | `magic_0692` |
| FR | `magic_0693` | `magic_0694` |
| IT / ES | `magic_0695` | `magic_0696` |

Layout B (`magic_0698`) was verified live underwater in Besaid (`--battle=3,0,0`).

| Global | Layout A RVA | Layout B RVA | Type / Meaning |
|---|---|---|---|
| `bwakk_draw` | `0x00332648` | `0x00331a58` | `u32` — 1 while the overlay's reel drawer is active |
| `bwakk_phase` | `0x0014d18c` | `0x00331a4c` | `u32` — overlay phase (`0` delay, `1` opening, `2` reel manager running, `3`/`4` teardown) |
| `kinds` | `0x0014d108` | `0x0014c640` | `u32[4]` — reel kind per spin (`0` Element, `1` Attack, `2` Status, `3` Aurochs) |
| `cur_spin` | `0x0014d118` | `0x0014c650` | `i32` — active spin index (`0..spin_count`) |
| `spin_count` | `0x0014d11c` | `0x0014c654` | `i32` — number of spins (`0..=4`, initialized to `1`) |
| `mgr_state` | `0x0014d120` | `0x0014c658` | `u32` — reel manager state (`0` init, `1` running spin, `2` dispatching `MsSetReelResult`) |
| `spins` | `0x0014cf28` | `0x0014c460` | `Spin[4]` — `0x78`-byte spin records |

A Slots window is active when `BWAKK_ON != 0 || (bwakk_draw != 0 && bwakk_phase <= 2)`. `g_BtlReelEntries[reel_kind]` is
only read once `bwakk_phase >= 3` so stale entries from an earlier turn cannot leak (`reel_phases` arm 1 sets
`mgr_state = 2` while `bwakk_phase == 2`, and `MsSetReelResult` is not called until the next frame in arm 2, after which
`bwakk_phase` becomes `3`).

### Spin record (`0x78` bytes) and reel struct (`0x1c` bytes)

At `base + layout.spins + 0x78 * spin_idx`:

| Offset | Type | Meaning |
|---|---|---|
| `+0x00`, `+0x1c`, `+0x38` | `Reel[3]` | Three `0x1c`-byte reel structs (left, middle, right) |
| `+0x54` | `i32` | `max_vel` (16.16 fixed-point, initial `0x3000`) |
| `+0x58` | `i32` | `window_x` (slide offset, initial `0x200`, settles at `0xa6`, exits toward `-231` / `0xb5`) |
| `+0x64` | `u32` | `active_reel` (`0..=3`) |
| `+0x68` | `u32` | `step_state` (`0` slide-in, `1` active/spinning, `2` result hold, `3` slide-out, `4` done) |
| `+0x70` | `u32` | `matched` (`0` or `1`) |
| `+0x74` | `u32` | `visible` (`0` or `1`) |

Each `0x1c`-byte reel struct:

| Offset | Type | Meaning |
|---|---|---|
| `+0x00` | `u32` | `strip_ptr` → `{ i32 len, u32 syms_ptr }` (`len` in `1..=12`, `syms_ptr` points to `u8[len]`) |
| `+0x04` | `i32` | `pos` (16.16 fixed-point vertical strip position; high `i16` is the top visible cell) |
| `+0x08` | `i32` | `vel` (16.16 fixed-point velocity) |
| `+0x10` | `i32` | `stop_pos` (16.16 fixed-point target stop position) |
| `+0x14` | `i32` | `shimmer` (visual offset, `-3..=3`) |
| `+0x18` | `u32` | `reel_state` (`0` stopped, `1` accel, `2` spinning, `3` aligning, `4` bouncing) |

### Center payline formula and result dispatch

The visible reel shows three rows (top, center payline, bottom). The center payline symbol is:

```text
top = (pos >> 16).rem_euclid(len)
center = (top + 1) % len
center_symbol = strip[center]
```

Verified in `magic_0697.dll` (`0x10001fc0`..`0x100020a9`, and the matching function in `magic_0698.dll` at `0x10006150`):
the overlay fills a 12-byte stack buffer with `0xff`, reads each reel's high `i16` of `pos` (`+0x06`), increments by 1
(wrapping to `0` at `len`), looks up `syms_ptr[idx]`, writes the three symbols at `symbols[3 * reel_kind .. 3 * reel_kind + 3]`,
and calls `MsSetReelResult(actor, symbols, remaining, 20.0f)`. `MsSetReelResult` iterates `e in 0..4` and writes the
spin's `(kind, hits, command)` into `g_BtlReelEntries[reel_kind]` (`0x0112be80 + 4 * reel_kind`), clearing the other
three entries to `0`.

In the `"FXOD"` v3 snapshot (`208` bytes, `kind = 4`), `Window::state` is normalized to:
- `1` opening (`bwakk_phase < 2 || spin_count == 0 || (mgr_state == 0 && spin_visible == 0)`)
- `2` slide-in (`step_state == 0`)
- `3` active/spinning (`step_state == 1`)
- `4` result hold (`step_state == 2`)
- `5` slide-out (`step_state == 3`)
- `6` finishing (`bwakk_phase >= 3 || mgr_state >= 2 || step_state >= 4`)

### Symbol IDs and reel strips

The 11 symbol IDs used in the strips and `MsGetReelResultKind_007b1710`:

| ID | Symbol | ID | Symbol |
|---|---|---|---|
| `0` | Fire | `6` | 2-Hit |
| `1` | Ice | `7` | Skull |
| `2` | Water | `8` | Hourglass |
| `3` | Lightning | `9` | Down / Breaks |
| `4` | Miss | `10` | Aurochs |
| `5` | 1-Hit | | |

The four reel strips (verified from `magic_0697.dll` `.data`):

| `reel_kind` | Overdrive (cmd) | Reel 0 | Reel 1 | Reel 2 |
|---|---|---|---|---|
| `0` | Element Reels (`0x3074`) | len 8: `[0, 1, 2, 3, 0, 1, 2, 3]` | len 8: `[3, 3, 2, 2, 0, 0, 1, 1]` | len 8: `[0, 0, 1, 1, 2, 2, 3, 3]` |
| `1` | Attack Reels (`0x3075`) | len 8: `[5, 5, 6, 6, 5, 5, 6, 6]` | len 8: `[5, 5, 6, 6, 5, 5, 6, 6]` | len 8: `[5, 4, 6, 4, 5, 4, 6, 4]` |
| `2` | Status Reels (`0x3076`) | len 9: `[7, 7, 7, 8, 8, 8, 9, 9, 9]` | len 6: `[8, 8, 9, 9, 7, 7]` | len 6: `[9, 9, 7, 7, 8, 8]` |
| `3` | Aurochs Reels (`0x3077`) | len 10: `[0, 10, 1, 10, 2, 3, 7, 8, 9, 10]` | len 10: `[0, 10, 7, 10, 1, 8, 2, 9, 3, 10]` | len 10: `[3, 10, 9, 10, 2, 8, 1, 7, 0, 10]` |

### VBF symbol texture sheets

All 11 reel symbols come from three HD `256×128` `.dds.phyre` texture sheets (named for their original PS2 `128×64`
dimensions; each is a 2×2 grid of `128×64` HD cells; overlay UV table at `0x1000eba8` uses `u ∈ {0.0, 0.5}`,
`v ∈ {0.01, 0.51}`), verified in `FFX_Data.vbf`:

- `magic_0565` and `magic_0644` (JP land/underwater): `ffx_data/gamedata/ps3data/magic/magic_{0565,0644}/tex1/d3d11/{15072,15104,15136}_19_0_0_128_64.dds.phyre`
- `magic_0691`..`magic_0698` (EN/DE/FR/IT/ES land/underwater): `ffx_data/gamedata/ps3data/magic/magic_{0691..0698}/tex/d3d11/{15072,15104,15136}_19_0_0_128_64.dds.phyre`

| VBF texture sheet | Top-left (`u=0, v=0`) | Top-right (`u=0.5, v=0`) | Bottom-left (`u=0, v=0.5`) | Bottom-right (`u=0.5, v=0.5`) |
|---|---|---|---|---|
| `15072_19_0_0_128_64.dds.phyre` | `9` Down / Breaks | `7` Skull | `0` Fire | `1` Ice |
| `15104_19_0_0_128_64.dds.phyre` | `4` Miss | `8` Hourglass | `2` Water | `5` 1-Hit |
| `15136_19_0_0_128_64.dds.phyre` | `3` Lightning | `10` Aurochs | `6` 2-Hit | — |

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
- **Slots** (Wakka in the party): Layout A (`magic_0697`) on land and Layout B (`magic_0698`) verified live underwater
  in Besaid (`--battle=3,0,0`).
