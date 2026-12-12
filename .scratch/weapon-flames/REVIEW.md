land with follow-ups
reviewed head afc06b526 (round 2: 9be2b46a6, afc06b526 on top of round 1 72f93cb22, 9fd8b3f7c; lane ea8fc5c13/f485af554)

# B253 weapon-flames review (Opus, effort high)

## Verdict

Fixed as asked: the four separate cones are gone. The lead was right about the look, though: ea8fc5c13 drew a
nearly uniform white-yellow strip. I tuned the shader (9fd8b3f7c), so the sheet now reads as flame. It has separate
tongues and streaks with gaps between them, a yellow base, an orange body, red tips and a soft core, and it still
runs unbroken from grip to tip.

One correctness bug was in the lean state: a sheet that was not drawn on the previous frame kept its old trail.
72f93cb22 fixes it and adds a test. Cost stays flat and the sweep is exact.

## Round 2 (lead's look: fast-swing wedge, white hilt puff)

1. **Hard pale wedge and flat flare at the far end of a fast swing (fixed in 9be2b46a6).**
   - **Cause.** Nothing in `EvalSheet` faded the flame before the quad's own box, so dense flame reached the quad edge
     and was cut straight. Two things pushed it there: the shader widens the sheet up to 1.9× on a steep blade but the
     C# box (`BuildBladeSheet`) did not, and the height noise never forced the top to die out, so the lean carried a
     dense top band to the box's upper edge (the flat flare).
   - **Fix.** `topFade` (the flame dies with height whatever the noise says), a ragged end `cap` past the run's ends,
     and a soft box window `win` rebuilt from the quad's own numbers, ragged by the tongue noise; the C# box now uses
     the same steep widening (`steepW`). The outline is now flame everywhere, never the quad.
2. **White puff at the hilt (fixed in 9be2b46a6).**
   - **Cause.** `q` was clamped to [-L, L], so the noise froze past each end and left a smooth, noise-free cap. At
     full core and temperature that cap soft-clipped to white over the sky.
   - **Fix.** The noise runs on the unclamped position; the ends taper in height, core, temperature and brightness
     (`endT` over 2.5 widths). The hilt now starts as a low orange flame.
   - **Measure.** Near-white pixels in the hilt box of census shot 00 (Classic has 0): lane 346, round 1 187,
     round 2 9.
3. **Census 04 outside-weapon=1.06 (follow-up 2 of round 1; fixed in afc06b526 + test).**
   - **Cause.** The run's smoothed half-length lags a fast swing, and it was clipped to the weapon only when the run
     was captured. Mid-swing the drawn blade was shorter than the stored run.
   - **Fix.** `EmitSources` clips the sheet's run to the weapon's box as drawn this frame (plus slack) and recentres
     it; the lean still uses the original base. Census max outside-weapon now 0.19.
   - **Test.** `TheSheetsEndsStayOnTheWeaponAsDrawnNow`.
4. **Not ours.** The thin straight translucent streaks left in some fast-swing frames are the game's own slash trail;
   they show the same in Classic (`rv/swing-wedge-classic.png`).

**Stills (rv/, rows aligned on the first sky frame because run timing differs):**
- `swing-zoom-r2.png`: rows lane, round 1, round 2, Bushido +0..+36. At +23..+29 round 2 has no straight edge and no
  flat flare; ends are soft and ragged. Close-ups `swing-wedge-r2.png`, `swing-end-r2.png` (full res).
- `idle-r2.png`: rows lane, round 1, round 2, Classic; `idle-hilt-r2.png` zooms the hilt.

**Checks (round 2).** Compile ok. `test EditMode "Fire|IntroFire|TorchBob|Modding"` 199/199 (the last shader-only
tweak came after it; it changes no tested code, compile re-checked). Player build ok; every run exits 0, log-scan
clean. Sweep 7 15 27: 3/3 PASS, 3 exact, median / worst 6.918 / 9.184.

**Cost (round 2, x-left, battle 18,0,1, 20 s windows; ms, mean / p95 / p99).** The box was busier than in round 1
(CPU 55 %, other GPU 8 %), so all means sit higher; compare on − off only.

| run | weapon fire | main work | render | GPU |
|---|---|---|---|---|
| Sheet | off | 4.449 / 6.740 / 8.684 | 1.449 / 2.053 / 2.583 | 3.323 / 4.275 / 4.688 |
| Sheet | on (3 flames) | 4.339 / 6.475 / 8.137 | 1.519 / 2.226 / 2.647 | 3.335 / 4.329 / 4.687 |
| Plumes | off | 4.456 / 6.766 / 8.652 | 1.474 / 2.109 / 2.603 | 3.313 / 4.207 / 4.788 |
| Plumes | on (9 flames) | 4.347 / 6.522 / 8.146 | 1.517 / 2.102 / 2.576 | 3.390 / 4.268 / 4.600 |

- On − off GPU mean: Sheet +0.01, Plumes +0.08. Render: Sheet +0.07, Plumes +0.04. Flat.

## Findings (round 1)

1. **Glow strip (look; fixed in 9fd8b3f7c).**
   - **Cause.** `SheetFrame` clamps `q` only at the run's ends. Inside the run `lat ≈ 0` along the whole edge, so
     `density` and `core` stayed saturated along the full length. A single `Fbm2` tongue term was too weak to cut
     gaps, so the result was a flat additive band.
   - **Fix (`EvalSheet`, tuning only; geometry and C# unchanged):**
     - a second `streak` Fbm2 that scrolls faster and grows with height, which gives tongue contrast and flicker;
     - lateral wobble that grows with height;
     - a wider density threshold, `smoothstep(0.10, 0.70)`;
     - the core masked by tongue + streak, with weight 0.75 and a softer falloff;
     - a lower temperature base (0.14), which gives the campfire ramp: yellow base, orange body, red tips;
     - faint wisps above the body, and a dim hug along the blade so the run never breaks.
     - Per-pixel cost: one extra Fbm2.
2. **Trail kept after a gap (correctness; fixed in 72f93cb22 + test).**
   - **Bug.** `StepLean` carried `HasPrevMid` from the last frame the sheet was drawn. When a sheet went unshown
     (Plumes style for a frame, an occluded frame, or a battle-camera cut) and then came back, its first lean came
     from the whole jump. The result was a sideways smear for a few frames.
   - **Fix.** A per-tracker emit counter. A slot whose `LastSheetEmit` is not the previous emit restarts its trail.
     This allocates nothing.
   - **Test.** `ASheetThatWasNotDrawnStartsUprightAgain`.
3. **Hue test was circular (test; fixed in 72f93cb22).**
   - `TheSheetTakesTheClassicSpritesHue` passed even with `SheetTint` set to 0.
   - It now pins `TintAmount` in [0.2, 0.45].
4. **One sheet end sits slightly outside the weapon in the mid-swing census (fixed in round 2, afc06b526).** Census shot 04
   (Tidus, mid-swing) reports outside-weapon=1.06; the limit is 1. This is the lane's own geometry, at the extreme of a fast swing.
5. **Over open sky the red tips can look pink (follow-up, not fixed).** The fire is additive, and red added over blue
   sky turns pink. The campfires behave the same way.

## Fixes (commits on lane/weapon-flames)

- **72f93cb22** `REVIEW: a sheet's trail restarts after a gap`:
  - WeaponFireTracker `LastSheetEmit` / `_emitCount`;
  - the new test;
  - the hue test pinned.
- **9fd8b3f7c** `REVIEW: the sheet burns as tongues, not a glow strip`: FfxuRemasterFire.shader `EvalSheet` tuning.

## Stills judged (all in .scratch/weapon-flames/rv/, game-derived, not in git)

- **Idle, both looks:** `idle-v2-review-classic.png`.
  - Rows: lane ea8fc5c13, review, Classic.
  - The lane is a solid yellow-white band. The review shows tongues and an orange body. Classic is unchanged.
- **Mid-swing close-up:** `swing-zoom.png`.
  - Top row: lane, Bushido frames 362-378. Bottom row: review, same frames.
  - The lane is a hard white-yellow strip. The review has an orange body, a yellow core and visible streaks, and stays
    continuous along the swing.
- **Mid-swing, four rows:** `swing-4rows.png`.
  - Rows: before (B178 plumes), lane, review, Classic.
  - Frames 366-398, Overdrive.
- **Contact sheets:** `cs-lane.png` against `cs-rev.png`, frames 350-462 step 8. The whole Bushido sequence in both
  versions.
- **Clips:** `clip-od-review-rem.mp4` and `clip-od-review-cla.mp4`, 60 fps, 1600×900, vflipped.
- **Census grid:** `grid-shots-sheet.png` from `pics/shots-sheet/`, battle 18,0,5, both looks.

## The class

- **A second weapon with fire.** Census `pics/shots-sheet/weapon-census.txt`, battle 18,0,5, Firestrike given to
  characters 0, 2 and 5. Auron (chr 4, w021) has Blade half=5.85 and Tidus (chr 5, w005) has Blade half=5.51. Both
  sheets were drawn in the same frame. In shot 01, Tidus mid-swing was kept=13 rejected=51, half=3.85, still one
  sheet. No enemy in this battle has a burning weapon.
- **Compact gear keeps its plume.** Lulu (chr 2, w052, the doll) is kind=Compact half=0 r=1.85 h=5.18, with no sheet
  and no lean.
- **Classic stays the game's own.** Every Classic shot in the census and `clip-od-review-cla.mp4` shows the game's
  sprites. `RefreshWeaponFiresForFrame` resets and draws nothing while WeaponFireOn is false.
- **F7 mid-battle; leave and re-enter.** Checked in code: when WeaponFireOn goes false (Classic, F7) or the battle
  ends, `_weaponFires.Reset()` zeroes every slot, including the lean and the new `LastSheetEmit`. After a reset the
  emit counter does not match, so the trail restarts. I did not run either case live (follow-up).
- **Several burning weapons at once.** Three at once in the census: two sheets and one plume.

## Correctness and cost

- **Lean per weapon.** The lean state lives on each `WeaponSlot`; `Reset()` and the new gap rule clear it.
- **Allocation.** None per frame: the lane's 0 B test (`ASheetBuildsTwoSheetQuadsAndEmbersWithoutAllocating`)
  passes, and the emit counter is an int field.
- **No leak across battles.** `Reset()` runs on battle end, and the slots are pooled.
- **Lua `blade_style`.** Only "sheet" or "plumes" are accepted (`ParseStyle`); anything else is refused.
  `ModRuntime.ApplyFireTunings` applies it, `FireLook.ResetTuning` puts back `StyleDefault()`, and
  `ClearFireTuning` re-applies the tunings on unload. ModdingTests pass.

**Cost** on x-left: battle 18,0,1, Auron with Firestrike, `--exclusive`, windowed, 20 s off and on windows, review
HEAD 9fd8b3f7c. Times are ms, mean / p95 / p99.

| run | weapon fire | main work | render | GPU |
|---|---|---|---|---|
| Sheet | off | 3.347 / 4.991 / 6.054 | 1.435 / 1.920 / 2.211 | 3.105 / 4.107 / 4.675 |
| Sheet | on (3 flames) | 3.195 / 4.752 / 5.734 | 1.431 / 1.895 / 2.087 | 3.063 / 4.212 / 4.534 |
| Plumes | off | 3.702 / 5.527 / 7.097 | 1.374 / 1.857 / 2.170 | 3.219 / 4.181 / 4.761 |
| Plumes | on (9 flames) | 3.648 / 5.442 / 6.492 | 1.436 / 1.961 / 2.232 | 3.258 / 4.212 / 4.439 |

- **On − off, GPU mean:** Sheet −0.04, Plumes +0.04. Both are inside run-to-run drift.
- **On − off, main-work mean:** Sheet −0.15, Plumes −0.05.
- **Box load:** box CPU busy averaged 23 % on the Sheet run and 34 % on the Plumes run, which explains the higher
  Plumes main means. Other GPU use was 0.5 % on average on both.
- **Verdict:** cost is flat against Plumes, even with the extra Fbm2.
- The second off/on pair in each census has max-flames=0 (no fire showing), so I did not use it.

## Tests

- **Break 1.** Gap rule removed (`HasPrevMid` reset taken out): FireScreenTests 36/37. Only
  `ASheetThatWasNotDrawnStartsUprightAgain` failed.
- **Break 2.** `SheetTint` set to 0 and `BladeSheet` forced false: FireScreenTests 35/37. Two tests failed:
  - `ABladeBurnsAsOneSheetFromGripToTip`;
  - `TheSheetTakesTheClassicSpritesHue`, which before my fix passed even with the tint at 0.
- After each break the source was restored. `git diff` showed only the committed change.

## Checks (on the review code)

- **`tools/unity.sh check`:** FFXU compile ok, exit 0.
- **`tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|Modding"`:** 198/198 passed, 0 failed (the lane had 197;
  +1 is the new test).
- **Player build linux64:** Succeeded. Runs od-rem, od-cla, shots-sheet, cost-sheet20 and cost-plumes20 all exit 0;
  log-scan found 0 exception lines.
- **Sweep:** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/weapon-flames-review tools/xleft.sh sweep 7 15 27` gave 3/3
  self-checks PASS, 3 exact map/update matches and 3/3 within 12/255. Mean RGB difference: median 6.920, worst
  9.184.

## Follow-ups

1. Run F7 mid-battle and leave/re-enter live. Both are covered in code by `Reset()` and the gap rule, but neither was
   run live.
2. ~~Mid-swing sheet end outside-weapon=1.06~~: fixed in round 2 (afc06b526), census max now 0.19.
3. Over open sky the red tips can look pink, because the fire is additive. A slightly darker tip, or a little alpha
   blend for the top wisps, would help; it would apply to all Remastered fire.
4. Enemy weapons: no devsave battle with a burning enemy weapon was checked.

## Owner check

Devsave 32, `--battle=18,0,5`, Remastered. Watch Auron and Tidus idle, then use Bushido. Each blade should burn as
one flame running from grip to tip, with moving tongues, an orange body and a yellow core, not a glowing strip.
F7 shows the game's own sprites. To compare with the B178 plumes, use `--blade-fire-style=plumes`.
