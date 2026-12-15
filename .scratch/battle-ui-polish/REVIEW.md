land with follow-ups
reviewed head e925023cb

# B402 battle-ui-polish: review (Opus, high)

Lane commits 097d3ced3..17d40f139 (REPORT ca2953b93), ffxu-dev merged at f636a1719 (no conflicts), one review fix
commit e925023cb. The four product changes are right as built; the one gap the brief named (item 5: the new
self-test flags undocumented) is fixed. Nothing blocks landing.

## Findings

1. Plate/badge anchor (097d3ced3): no bug found.
   - `OverheadAnchorSmoother.StepWorld` (ModBadges.cs) is the one path for every overhead plate and badge, so
     multi-part, flying, tiny, huge and head-boneless monsters all take the same steady point: middle of x/z and
     top of y over a 1.5 s game-time window of a 64-sample ring, not only the Dark Elements.
   - A part dying or a monster turning moves the window's edges slowly; only a jump of more than 2 heights (or a
     new battler, or dt < 0 or > 1 s) resets it, so no plate snaps across the screen.
   - Easing is exponential (tau 0.15 s) on game time with dt capped at 0.25 s. It can't overshoot at ×4 and
     doesn't lag at ×1; the lane's x1/x3 track plots (`pics/i1-plate-tracks.png`) agree.
   - Classic takes the same path; its x3 run PASSes. The ring is preallocated per battler slot, so there are no
     per-frame allocations (the lane's allocation test covers it).
2. Empty-flee results skip (a4ca979d8): correct.
   - `EmptyResultsSkip` taps only while the game's own end-of-battle control waits for confirm (states 0x13 and
     0x1a). It writes no game memory and stands down while Pause or any FFXU overlay blocks input.
   - `IsEmpty` judges every results screen when it opens, not only flees. It skips only when the screen has no gil,
     no AP for anyone (which also rules out level-ups), no item or equipment, no equipment exchange, and nothing
     was gained during the battle: the inventory and gil are watched from the battle's start, so a steal or Mug
     counts. Overkill drops show up as items and AP. A won story battle, Yojimbo fight or capture fight always
     carries AP or spoils, and game over never opens the results. Once anything is seen, that screen shows to its
     end.
   - Edge case (minor, follow-up): a steal of an item already held at 99 doesn't raise the count, so `Gained`
     stays false and the results would be skipped, though the game shows "Stole X!". The status line shows it, so
     nothing is lost, but the results screen won't repeat it.
   - The B411 auto-battle-results brief doesn't conflict: B411 skips results while auto battle is on, and B402
     skips only empty flee results. B411 should reuse `EmptyResultsSkip`'s step/tap seam, not add a second tapper
     on the same states (coordination follow-up).
   - Lane live runs: flee 2/2 with `view=0, skipped=1` and 0 flash frames; Steal-then-flee showed the results
     (`results shown True, skipped 0`) in both looks, for two different steals.
3. Boss-bar blur (1399e594b): correct.
   - `HudGlassBackdrop` has its own `CausticGlass` instance and shares only the static `MaskedBlur` material. It
     never touches the menu's targets or their size.
   - Its half-size target is reallocated only when the size changes, and the content is recaptured every frame,
     so a resize, a look switch or a room change can't leave stale glass.
   - The cost claim holds on the mean: the lane's A/B runs give about +0.08 ms GPU. The p95 delta is larger,
     about +0.1-0.2 ms (follow-up: say so in the owner check). Main-thread mods cost is 0.258 → 0.302 ms mean,
     with the same allocation profile.
   - The 20-battle leak check was not run by the lane or by me. By construction there is one RT per backdrop,
     released in OnDestroy and reallocated only on a size change, but that is not a measurement (follow-up).
4. CTB portraits (7a8ea6e3d): safe; the crop rarely fires.
   - Looked at `pics/i4-portraits-before-after.png`: every portrait stays inside its circle, none is washed out,
     and the dark fiends are lifted ×1.01-1.63 (lift only below HSV value 0.45).
   - In the lane's census the crop never fired live: 12 of 13 drawn-pixel read-backs were "at the edge" and the
     13th filled 84%, both of which `PortraitCrop.For` leaves uncropped. So the crop is conservative and can't
     make a picture worse, but it hasn't been seen helping either.
   - Magic Urn B-E (devsave 82, battle 63,0,6) got no colour read-back before or after B402, so they get no crop
     or lift and stay off-centre (x -1..+0.19). This predates B402 (probably the bound-body/Map-material path or
     the 20 s wait). Follow-up.
   - Mimic: unit test only. `--portrait-until=Mimic` timed out in phase 1 live (both after and no-crop) because
     no Mimic joined in that battle. The unit case is reasonable; owner check. B419 mimic-look is the lane that
     can see it live.
5. Self-tests (17d40f139): the flags were not documented. Fixed (below).
   - `--battle-ui-command`, `--battle-ui-then-flee`, `--portrait-until` and `--no-portrait-crop` were missing
     from `docs/dev-tools.md`.
   - They fail clearly: then-flee fails on a won battle and on results shown without gains;
     `--portrait-until` fails as "timed out in phase 1", which doesn't name the battler it waited for (nit,
     follow-up).
   - Wider gap, not B402's: about 625 of 1458 command-line flags in the code are not in dev-tools.md (follow-up).

## Fixes

- e925023cb `lane(battle-ui-polish): document B402 self-test flags + docs test`
  - docs/dev-tools.md: the four flags, what PASS means for steal-then-flee, the `flee-results.png` still, the
    empty-results skip and the `view=`/`skipped=` fields of the `--rlf-mode=flee` line, and how a
    `--portrait-until` run fails.
  - `BattleUiPolishDocsTests` (4 cases): red 0/4 on the lane head (`review/docs-red.xml`), green 4/4 after.

## Checks

- `tools/unity.sh check` after the merge: FFXU compile ok (`review/check1.log`).
- Filtered EditMode (the brief's filter) after the merge: 754/754 passed, 0 failed.
- Docs test: 0/4 before, 4/4 after.
- `tools/unity.sh check` after the fix: FFXU compile ok (`review/check2.log`).
- Filtered EditMode after the fix: 758/758 passed, 0 failed (754 + the 4 docs cases).
- Live (x-boss, hidden, developer save 82, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-ui-polish-review`):
  steal-then-flee on a fresh player built from the review head (native rebuilt + installed after the merge):
  `ffx selftest: PASS (battle UI then flee: Steal used, the status line read "Steal" then "Stole Sleeping Powder!";
  fled; gained in battle True, results shown True, skipped 0; back on the field)`.

## Stills

- `.scratch/battle-ui-polish/review/runs/steal-flee/flee-results.png`: the results after a steal then flee.
  They are shown, as designed, but read "+0 gil", "No items", "No equipment" and an empty "AP earned", because
  a steal goes straight to the inventory (follow-up 8).
- `.scratch/battle-ui-polish/review/runs/steal-flee/bar-choosing.png`: the turn bar and command menu in the same
  battle. The fiend portraits sit in their circles.
- `review/runs/steal-flee/status-line.png`, `status-line-2.png`, `walk-done.png`: the other steps of the run.
- Lane stills checked: `.scratch/battle-ui-polish/pics/i4-portraits-before-after.png`,
  `pics/i1-plate-tracks.png`, `pics/i3-bar-before-top-after-bottom.png`,
  `pics/i3-glass-zoom-before-top-after-bottom.png`.

## Follow-ups

1. Magic Urn B-E get no colour read-back, so no crop or lift, and sit off-centre. This predates B402; check the
   bound-body/Map-material path and the 20 s wait.
2. Boss-bar glass: run a 20-battle leak check (RT count and resident memory), and give the owner check the p95
   cost delta (+0.1-0.2 ms) next to the +0.08 ms mean.
3. B411 should reuse `EmptyResultsSkip`'s step/tap seam, not add a second tapper on states 0x13/0x1a.
4. Steal of an item already at 99: count the steal (from the status/steal flag) as a gain so results aren't
   skipped.
5. Mimic portrait: owner check, or let B419 capture it live with `--portrait-until=Mimic` on a battle where it
   joins.
6. `--portrait-until` timeout message: name the battler it waited for.
7. About 625 command-line flags are undocumented in docs/dev-tools.md; a docs lane or a flag census test.
8. Results shown only because of a steal read as empty ("No items"). List what was stolen or mugged on the
   results (a "Gained in battle" row), or skip them as well; owner's call.

## Clean-up

- The review's box folder `/data/shared/ffxu-runs/battle-ui-polish-review` was removed (`xleft.sh clean --all`, 292 MB).
  The lane's own box folder (`/data/shared/ffxu-runs/battle-ui-polish`, used for its before/after runs) is the
  lane's to remove when it lands.
