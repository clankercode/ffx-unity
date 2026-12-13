land with follow-ups
reviewed head 3b69f9bbd

Lane code reviewed at 49f9e1cfb (report; code b04628735). After it: 262430db6 (header comment fix, mine) and
3b69f9bbd (ffxu-dev merge, docs only). Built, tested and swept at 49f9e1cfb; the later commits change no code.

# B283 blitz-techcopy: independent review (Opus, high)

## Findings

1. **The rule matches the game (checked in the asm, both scripts).**
   - `bltz0000` w24 e7 (asm 1224812): `v141 != 0 && v142 >= 8` → `v144 = 1`, `v599 = -50`, `v219 = 1`, sprite 127 in.
   - w36's window block (asm 25128-25145 and 5 copies): `WaitFrames(16)`, `v219 = 2`, `WaitFrames(16)`,
     `v144 = 0`, `v219 = 3`, w24 e9, `SpriteHide 127`.
   - w33 e1 (asm 1289259): while `v253 == 0`, every tick: `v144 == 1 && PadIsHeld(5) == 1` → `v139 = v219`,
     `v144 = 0`, req w24 e8. `PadIsHeld` = bit `i` of `AtelGetControlerT` (0x0086af30, the mapped held word), and bit 5
     is Confirm. The C key (DIK 0x2e) is Confirm in the game's default table, the same key B41/B70 already send as
     Confirm (`GameInput.ConfirmAction`).
   - w24 e8 (1224859): `v139 != 2` → `v600 = 0` (l212, no message), otherwise a learner is drawn and the levels
     decide: lower 2/10, equal 5/10, higher always. On a copy the learned bit goes into `v97[v143] |= 1 << v111` (≤30)
     or `v98[v143] |= 1 << (v111-30)` (asm 1225470-1225490), then `WaitFrames(30)` and `SpriteHide`.
   - `bltz0002`: the same code with the shifted numbers. w33 reads `v142`/`v217`/`v137`, e8 reads `v139`/`v138`/
     `v141`/`v171`, and the learned arrays are `v95`/`v96`, which equals `Layout::number` (n>40 → n-1, n>106 → n-2)
     for v144/v219/v139/v140/v141/v173/v97/v98. `MatchVars::find` accepts only `Layout::First|Later` and goes through
     `Vars::get` → `Layout::number`, so the observer reads the right variables in both scripts.
   - Press policy: `should_press(enabled, open, phase==2)`. The hold lasts from the first phase-2 update until the
     window closes (the game took it), capped at `MAX_HOLD = 24`. It never presses in phase 1, phase 3, or with the
     window closed. The game reads Confirm once per tick inside the 16-frame second half, so ×1/×2/×4 all land.
2. **Read-only, and Off is today.**
   - `blitz_techcopy.rs` only reads (`MatchVars::get`, `rd`), with no writes to guest memory or learned flags.
   - With Off and no watch, the observer does one atomic load plus a `LIVE.swap` that is false after the first
     update.
   - `held_key()` is only `Some` while FFXU holds. The platform ORs 0x80 into the copied key array (`s[k] |= 0x80`),
     so it never masks or fakes a player's own C press, and a player's own press still works when FFXU isn't holding.
   - The overlay can't stick:
     - Turning the setting off makes the next update's `!on` branch release the key.
     - Leaving the match makes `MatchVars::find → None` release it.
     - Game stop calls `blitz_techcopy::reset()` from `Game::stop`.
     - The hold cap still lets go if the game never closes the window.
     - During a pause (no updates) HELD can stay set, but the game isn't polling, so it is harmless.
3. **Record and ABI.**
   - Bytes 788..800 were the reserved tail of the 800-byte v2 record. VERSION and BYTES are unchanged (2 / 800), and
     the C# decoder still checks both.
   - Header, `encode_v2` and `BlitzState.Decode` agree byte for byte: u16 ×4 LE, then tech, player, state, phase.
   - One doc nit, fixed: the header said the bytes are "zero while it is off", but `last_player` (797) is 0xff then,
     as the encoder test pins.
4. **Settings and UI.**
   - The Blitzball `SectionHeader` sits after Lightning dodge on the Game page. "Auto Tech Copy" Off/On, default Off,
     has the note text from the brief.
   - The row uses B285's `commandLine:` guard. `UserSettings.ResolveForRun` applies `--blitz-auto-techcopy[=on|off]`.
   - The toast is "Tech Copy: <name>" with the name from the game's dictionary 27 at run time (the same id scale as
     `BlitzCards`'s techs), or "Tech Copy missed". It shows only while the record's On bit is set, so Off adds nothing.
   - The code has no game text, and the tests use stand-ins only. Both looks use the same `Notice` path; I didn't
     check them visually (no live chance to show).
   - `RealDataIsolation.cs` +2 lines: it resets the new `OptionsPanel.BlitzAutoTechCopy{Arg,Flag}ForTest` statics
     between tests, the same as the AP-share and Sensor rows above it. That adds isolation and doesn't weaken the
     guard.
5. **Nits (no change).**
   - `Tracker::settle` on a new window drops a copy that is still pending, and the new window's baseline would come
     from the old technique's bits. Neither can happen in the game: w2 e18 lists only swimmers who lack the technique,
     and w24 e7 can't run until e8 (learned bit, then `WaitFrames(30)`) ends.
   - In an Off match, `blitz::observe` takes the tracker mutex once per update for `counts()`. That is uncontended
     and negligible next to the record's own reads.

## Fixes (commits)

- 262430db6 `ffx_unity_blitz.h`: bytes 788..800 while off are 0 with last_player 0xff (comment only).
- 3b69f9bbd: merged ffxu-dev cf043962c (docs only, no conflicts).

## Checks (all run by the reviewer)

- `tools/native.sh clippy`: exit 0 (`review/clippy.log`).
- `tools/native.sh test`: ffx-unity-core 580 passed / 0 failed / 2 ignored, other crates ok, exit 0. All 6
  `blitz_techcopy` rule tests pass (`review/ntest.log`).
- `tools/unity.sh check`: "FFXU compile ok" (`review/check.log`).
- `tools/unity.sh test EditMode "Blitz|OptionsPanel|UserSettings|RealData"`: 3382 total, 3345 passed, 0 failed,
  37 skipped (`review/em.xml`).
- Native mutation (mine, not one of the lane's six): a natural close (phase 3) counts as a taken press →
  `off_never_presses` FAILED, 5/6 others pass (`review/mut-native.log`). Reverted.
- C# mutation: `TechCopyFlags` decoded from byte 797 instead of 798 → `TheMatchRecordCarriesTheTechCopyCounts`
  FAILED, 5/6 others pass (`review/mut-cs.xml`). Reverted.
- Plug-in rebuilt from the head and installed: 3 `techcopy` exports (`nm -D`), 6 log strings. The player was built
  `--full` and synced to both boxes (49f9e1cfb).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-techcopy-review tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact
  map/update matches, all within 12/255, median / worst 6.896 / 9.220 (`review/sweep.log`).
- My one live try: x-boss, devsave 24 warp, `--blitz-match-speed=2` (×2),
  `--blitz-mark-all --blitz-auto-techcopy=on`. Marks 8,9,10,11,12,13 were set, the record state was 0x4 (On reached
  native), chances/presses/copies/misses 0/0/0/0, self-test PASS, log-scan 0 errors (`review/live-x2.log`). No
  opponent used a technique again. No dev flag forces one (none in `docs/dev-tools.md`'s `--blitz-*` list), so I
  stopped there.
- Both boxes cleaned (`clean --all`, x-left 292M, x-boss 296M).

## Follow-ups

- Live proof of a copy at ×4 is still the owner's check below. If a dev path to force an opponent technique is
  wanted, that is its own small lane: a dev-only request of w2 e18 with a fixed user/technique, never in Settings.
- Optional: expose the Tech Copy counts in `ffxu.blitz.state` for Lua mods (the lane's note).

## Owner check

Auto Tech Copy (B283). Start a blitzball match, and at half-time use Set Mark so one of your swimmers marks an
opponent who has a technique your swimmer lacks. Then turn on Settings › Game › Blitzball › "Auto Tech Copy" (or
start with `--blitz-auto-techcopy`). In the second half, when that opponent uses the technique and the "Techcopy!"
banner slides in, FFXU should press Confirm for you in the banner's second half. You should then see the game's own
"learns"/"failed" message and FFXU's toast "Tech Copy: <technique>" or "Tech Copy missed". A lower-level swimmer still
fails often (the game's own roll). Try at ×1 and ×4. With the setting Off, the banner should come and go with no press
unless you press C yourself.

## Left in `.scratch/blitz-techcopy/review/` (13 MB)

Gate logs, EditMode XMLs, mutation logs, sweep log and the ×2 live log cited above.
