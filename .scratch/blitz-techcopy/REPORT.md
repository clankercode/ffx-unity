ready b04628735

# B283 blitz-techcopy: auto Tech Copy

## The window and the rule (`bltz0000`, 41 workers; `bltz0002` numbers shift n>40 → n−1, n>106 → n−2)

Asm: `.scratch/landed/blitz-ui-3/asm/bltz0000.asm` (main tree), lines given.

- **Opens**: worker 24 entry 7 (asm line 1224812), requested when an opponent uses a technique. If `v141` (the
  number of our swimmers who could learn it, listed in `v140`) is not 0 and the user `v142` is an opponent (slot
  ≥ 8), it sets `v144 = 1` (window open), `v599 = -50` and `v219 = 1` (first half). It also shows the "Techcopy!"
  banner, sprite 127: `Native_SpriteShow` 0x0085c370, `SpriteSetScale` 0x0085cde0, a slide-in with `SpriteSetPos`
  0x0085cc50.
- **How long**: worker 36 entry 6 (worker 36 at line 1289821, e6 at 1290134, window block near 1335840; the
  swimmers run copies of it). If `v199[v25] >= 8` it requests w24 e7, then `WaitFrames(16)`, `v219 = 2` (second
  half), `WaitFrames(16)`, `v144 = 0`, `v219 = 3`, w24 e9 (banner away, SpriteHide 127). That is 16 + 16 game
  frames.
- **Which button**: worker 33 entry 1 (line 1289259) runs each tick while `v253 == 0`. While `v144 == 1` and
  `PadIsHeld(5) == 1`, it sets `v139 = v219` (the half), `v144 = 0` and requests w24 e8. PadIsHeld is func 0x004c
  `Native_004c_PadIsHeld` at 0x0085e130; bit 5 of the mapped held buttons (0x20) is Confirm, C on the keyboard by
  default.
- **What decides success**: worker 24 entry 8 (line 1224859).
  - `v139 != 2` (a press in the first half) fails at once.
  - In the second half a learner is drawn, `v143 = v140[Random(v141)]`, and the levels compared (`v8[v173[…]]`):
    - a learner below the user learns with `Random(10) < 2`;
    - an equal one with `Random(10) < 5`;
    - a higher one always.
  - `v600 = 1` is a copy: the "learns a new tech" message (window 6, only while `v214 == 0`) and bit `v111` set in
    `v97[v143]` (ids ≤ 30) or `v98[v143]` (`v111 − 30`).
- **What a miss does**: `v600 = 0`. The "Techcopy failed" message shows (only while `v214 == 0`), nothing is
  learned and play goes on. No press at all lets the window close at `v219 = 3` with nothing.

So a press only works in the window's second 16 frames, and even then the level roll can fail.

- **Who can copy (the marks)**: worker 2 entry 18 (worker 2 at asm line 20951, e18 at 23995, the list from line 24117)
  builds the learner list before w24 e7. It sets `v111` = the technique, `v142` = its user, `v141 = 0`. Then for each
  slot 0..15 where `v14[slot] == v142` (the swimmer's **mark** is the user) and the tech bit is not yet in `v97/v98`
  but is learnable (`v99/v100`), it adds the slot to `v140` and sets `v280[slot] = 1`. `v14` is never written in
  bltz0000 (read 179 times). The half-time Set Mark menu sets it (bltz0200 messages 37/39; FFXU's `BlitzState.Mark`
  decodes it from record bytes 508+). So a swimmer with no mark never gets a window, and a match warped in from a
  developer save has none.

## The change

- **Native** (`native/ffx-unity-core/src/blitz_techcopy.rs`, new; hooks in `game.rs`, `platform.rs`, `blitz.rs`):
  - An update observer reads `v144`, `v219`, `v111`, `v140/141`, `v173` and `v97/98` through `blitz::MatchVars`. It
    is read-only and never writes guest memory or learned-tech flags.
  - With the setting on it holds C (DIK 0x2e, the game's Confirm) in the keyboard state the game polls
    (`input_state`'s HELD overlay, the same path a player's key takes). It holds from the first update that sees
    `v219 == 2` with the window open until the game takes the press (the window closes), at most 24 updates. It
    never presses in the first half or outside a window.
  - Speed: it works per game update, so ×1/×2/×4 all press inside the same 16 game frames.
  - It counts chances, presses, taken presses, copies (a new learned bit for a candidate after a taken press) and
    misses (none within 90 updates, or an early press). The counts go into the FXBZ record, bytes 788..800, and
    into `ffxu blitz techcopy: uN …` log lines.
  - `--blitz-techcopy-watch` (dev) counts with the setting off and presses nothing.
- **C#**:
  - Settings › Game gets a **Blitzball** SectionHeader with "Auto Tech Copy: Off / On" (default Off, saved in
    `UserSettings.BlitzAutoTechCopy`) and the note "Presses Tech Copy for you when the chance comes; the copy can
    still fail."
  - `--blitz-auto-techcopy=on|off`, or the bare flag for On, overrides it for one run and greys the row with
    "(command line)" through B285's `commandLine:` guard.
  - `Ui` pushes the state to native on change. A toast "Tech Copy: <technique>" (the name from the game's dictionary
    27) or "Tech Copy missed" shows after each result while the setting is on; Off shows nothing new.
  - Files: `BlitzAutoTechCopy.cs`, `OptionsPanel.cs`, `UserSettings.cs`, `Ui.cs`, `BlitzState.cs`,
    `FfxGame.Blitz.cs`, `GameHost.cs`, `docs/dev-tools.md`.
- **Self-test fix** (38e709f31): the blitz self-test left the half-time Set Techs/Set Marks lists only by a last row
  "OK". The English list ends in "Done", so the first ×4 run looped at half-time from u~2500. It now recognises the
  lists by the game's message number (`BlitzState.MessageIn`), in any language. Match lines also log the Tech Copy
  counts.
- **Off is today's behaviour**: the observer returns after one atomic load (plus a LIVE flag swap), with no guest
  reads and no key; the record bytes stay 0. The C# result tracker returns null unless the record's bit 0x04 (on)
  is set.
- **Dev only, `--blitz-mark-all`** (9778246e8, with `--selftest-blitz`): at the first half-time the self-test walks
  the game's Set Mark menu so player row p marks opponent row p. It is off by default and never in Settings. The live
  runs use it to get Tech Copy windows at all. The walk is a small struct (`BlitzSelfTest.MarkAllWalk`) with an
  EditMode test, and it is documented in `docs/dev-tools.md`.
- **Other blitz rows**: no other Settings row belongs to blitzball. "Lightning dodge" just above is the Thunder
  Plains mini-game. Blitz rows elsewhere (Graphics/Controls) were not moved.
- **Why not Lua**: the press must reach the game's own input poll at the update boundary, in the same keyboard state
  a player's key uses, and the window lasts 16 frames at up to ×4. That is native input-layer work. The
  Settings/toast parts follow the existing C# settings pattern (B281, B285). The counts could later be exposed to
  `ffxu.blitz.state` for mods.

## Live counts

All on x-boss (hidden, local tmc), developer save 24, warped into the match (`--blitz-warp=62,0
--blitz-warp-story=440`), `--blitz-mark-all`, player built from 9778246e8. Counts are the native log lines
`ffxu blitz techcopy: …` and the match record's `techcopy c/p/k/m` (chances/presses/copied/missed).

| Run | Stamp | Marks | Chances | Presses | Taken | Copied | Missed | Result |
|---|---|---|---|---|---|---|---|---|
| ×4, setting On | 20261214-005340-1958284 | 6/6 (8..13) | 0 | 0 | 0 | 0 | 0 | PASS, flags 0x4 (On reached native) |
| ×4, Off + watch | 20261214-005340-1958283 | 6/6 (8..13) | 0 | 0 | 0 | 0 | 0 | PASS, no press |
| ×1, setting On | 20261214-005626-2039677 | 6/6 (8..13) | 0 | 0 | 0 | 0 | 0 | PASS, flags 0x4, log-scan 0 errors |
| ×4, setting On, #2 | 20261214-010003-2137251 | 6/6 (8..13) | 0 | 0 | 0 | 0 | 0 | PASS, flags 0x4, log-scan 0 errors |

Why 0: in all four marked second halves, no opponent used a technique. The match text shows only passes, shots, "on
defense" and goals. The one technique the opponents have, Venom Tackle, appears only on the half-time screens (Set Mark
card, "learned technique"). A window opens only when an opponent *uses* a technique a marked swimmer can learn (w2 e18 →
w24 e7), so these matches had no chance. The observer was live: On set the record's bit 0x04 in every On run, and the
earlier unmarked runs (before 9778246e8) counted 0 for the other reason: there were no marks.

**Live gap**: no opponent used a technique in 4 marked second halves (×1 On, ×4 On twice, ×4 Off + watch). So there
are no live chance/press/copy/miss counts and no ×4 copy picture. As the lead agreed, I stopped live runs there and did
not hunt for a devsave. Marks can't be set at kickoff because the game offers Set Mark only at half-time, so only
second halves count. The proof of the press is the rule with addresses above, the native rule tests and their
mutations (a press only in the window's second half, Off never presses, copy = a candidate's new learned bit, miss,
early press, hold cap) and the C# tests. The owner check below covers the live copy.

## Tests (each fails without its change)

- `tools/native.sh test`: 24 blitz tests pass, including 6 new rule tests (`logs/test2.log`). `tools/native.sh
  clippy` is clean (`logs/clippy3.log`).
- Native mutations (`native-mut.py`, `logs/native-mut2.log`): each of the 6 fails its test.
  - press in any phase → `presses_only_in_the_windows_second_half`;
  - Off presses → `off_never_presses`;
  - any new bit counts as a copy → `a_copy_is_the_learned_bit_of_a_candidate`;
  - miss dropped → `no_new_bit_is_a_miss`;
  - early press not counted → `a_players_early_press_is_counted…`;
  - no hold cap → `the_hold_is_capped…`.
- `tools/unity.sh check`: ok (`logs/check4.log`).
- `tools/unity.sh test EditMode "Blitz|OptionsPanel|UserSettings"`: 53/53 (`logs/em2.xml`).
- C# mutations, each failing its target (`logs/mutA.xml` and `logs/mutB.xml`, 6 tests each run):
  - UserSettings override removed → `SettingDefaultsOffPersistsAndTheCommandLineOverridesIt`;
  - row not guarded by the command line → `TheCommandLineGreysTheRowAndKeepsTheSavedValue`;
  - the result tracker ignores the On bit → `ResultsShowOneLinePerNewResultOnlyWithTheSettingOn`;
  - record decode at the wrong offset → `TheMatchRecordCarriesTheTechCopyCounts`;
  - Blitzball header and row removed → `GamePageHasTheBlitzballRowThatToggles`;
  - the result line ignores the technique → `TheResultLineNamesACopyAndSaysAMiss` (and Results).
- `--blitz-mark-all`: `MarkAllWalkMarksOpponentRowPForEachPlayerRowP` passes (Blitz filter 42/42, `logs/em-markall.log`).
  It fails when the walk always picks player row 0 (`logs/em-markall-mut.log`, 0/1).
- After merging ffxu-dev 9a8d44f1f: `Blitz|OptionsPanel|UserSettings` matched 3358 tests: 3320 passed, 0 failed,
  37 skipped, 1 inconclusive. The inconclusive one is B286's `RealDataIsolation`: another player wrote the real data
  folder while the tests ran. That is expected and not a failure.
- After merging ffxu-dev a065dc3c8 (merge b04628735): `tools/unity.sh check` ok (`logs/check5.log`), and
  `Blitz|OptionsPanel|UserSettings` 49/49 passed, 0 failed (`logs/em5.log`).
- Tests hold no game text or technique names (stand-ins only).

## Cost

- Off and not watched: one atomic load per update, plus a swap that is false after the first.
- On, outside a match: `MatchVars::find` reads one byte (`BLTZ_FLAG`) and returns.
- On, in a match: a handful of variable reads per update, and no allocation (the Sample is on the stack).
- C#: a bool compare per frame. `Results.Step` returns at once unless a match record is active, and allocates only
  the toast line on a result. Nothing per frame.

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-techcopy tools/xleft.sh sweep 7 15 27` on x-left, player 9778246e8
(`logs/sweep.log`): 7, 15 and 27 PASS with the checkpoint matched. 3/3 are exact map/update matches and 3/3 are within
12/255. Mean RGB difference: median 6.888, worst 9.221. The setting is Off by default, so this is the Off path.

## Owner check

Auto Tech Copy (B283). In a blitzball match, turn on Settings › Game › Blitzball › "Auto Tech Copy" (or start with
`--blitz-auto-techcopy`). When an opponent uses a technique your swimmers can learn and the "Techcopy!" banner slides
in, FFXU presses Confirm for you in the banner's second half. Watch for the game's own "learns"/"failed" message and
FFXU's toast "Tech Copy: <technique>" or "Tech Copy missed"; a lower-level swimmer still fails often (the game's
roll). Turn it Off: the banner comes and goes with no press unless you press C yourself. Try at ×1 and ×4.

The banner only comes when one of your swimmers has **marked** the opponent who uses the technique (half-time › Set
Mark) and can learn that technique. So in a real match, mark an opponent who has a technique you lack, play the
second half, and wait for him to use it. The live runs never saw an opponent use a technique, so this is the first
live copy check.
