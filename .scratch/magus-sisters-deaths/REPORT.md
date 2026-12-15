ready 0669cab42

# B428 magus-sisters-deaths: report

Branch lane/magus-sisters-deaths. It started from ffxu-dev at 88dadef9d, and ffxu-dev was merged in at 0669cab42 (89 commits, none touching lane files).

## Cause

The Magus Sisters' deaths are native fallback deaths: Event{Death, D==0} with no game effect part. For these, `RemasterRuntime.Release` held the pyreflies while the game still drew the body. That hold had a 150-update cap (`FallbackHoldCap`). The game keeps a dead sister drawn in her death pose until the group's last death, then dissolves all three with magic 516. So a sister who died more than 150 updates before the last one hit the cap. We faded her body and fired her pyreflies early, then the game drew her again for its own dissolve. That produced the hide-then-reappear in owner report 0216.

## Fixes per item

1. **A dead sister stays visible until the last death** (be1f3ac33). While the game draws the body and has not started its dissolve, `Release` returns Hold for as long as that lasts, with no time cap. `FallbackHoldCap` remains only as a constant for tests and the planted-fault seam.
2. **Each sister fades with her own Remastered pyreflies at the game's dissolve, with no hide-then-reappear** (be1f3ac33). When the game's VFX dissolve starts, `Release` returns Fire: our pyreflies come from her body, and the game's alpha does the fade. If the game simply stops drawing her, we use FireAndFade, as before. Our fade never covers a body the game is dissolving (`YieldToGame`, unchanged).
3. **The whole class** (be1f3ac33). There is one FadeActor call site, and `Release` applies to every fallback death, not only the Sisters. Any group whose members die apart is covered the same way: Dark Magus Sisters (`--battle=24,1,0` / `25,1..3,0`), Sin's Magus fight (`82,0,7`), and every enemy aeon or boss end that sends a fallback death while its body is still drawn.
4. **Tests and live checks**: see below.
   - Self-test rule (432f41c02). `FxSelfTest.ReleaseOk`/`DeathsOk` now pass a fallback death on three conditions: no early fade, no forced keep, and our pyreflies fire at the game's dissolve. Skipped game death draws no longer count; a fallback death has none, so 0 is correct.
   - Planted-fault seam (432f41c02). `--fx-plant-hold-cap=N` restores the old cap live, and that run must FAIL.
   - Fight driver (dc744627b). If auto-battle is refused (an aeon fight), the self-test presses Enter, and Down after 4 unchanged menus.
5. **Belgemine's farewell** (11ef91d1c). `FieldPyreflies.Boosts` holds one entry, lmyt01: 3 companion flies for each fly on the game's cards, placed 0.45 lower (Drop) and pulled 0.45 toward the swarm centre (Pull). Light is ×0.85 and width ×0.8. Every other room is unchanged; genk01 and the rest are untouched.

## Tests (fail before, pass after)

- `AeonKoDeathTimingTests.ABodyTheGameKeepsDrawingIsHeldPastAnyWait` and `AGroupWhoseMembersDieApartFiresEachOneAtTheGamesDissolve` failed before the fix (evidence/editmode-before.xml: 7 total, 5 passed, 2 failed) and pass after (evidence/editmode-after.xml: 7/7).
- New: `TheSelfTestPassesAFallbackDeathByWhenItWentOffNotBySkippedDraws` and `APlantedEarlyFadeOrForcedReleaseFailsTheSelfTestsRule`. The second replays the old cap over the three deaths: 2 bad releases, and the check fails.
- New FieldPyreflies tests: `OnlyTheFarewellRoomIsBoosted`, `CompanionsFlyLowerAndCloserToTheSwarmsMiddle`, and `TheFarewellRoomPlacesCompanionsBesideEachCardsFlyAndGenk01DoesNot`.
- On the merged tree (0669cab42): `tools/unity.sh check` reports compile ok. The EditMode filter `PyreSmoke|ActorFader|Multipart|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|AeonKoDeathTiming` passed **130/130, 0 failed** (evidence/editmode-merged.xml). The ModdingTests flake was not hit.

## Live evidence (x-left, developer saves only)

**How the frames were reached.** Auto-battle can't win this fight. The live frames came from the scratch HP mod `magus-low-hp` (Sisters' HP lowered, loaded with `--mods --mods-dir=<run>/testmods`) plus the self-test's fight driver. This was not real play. The command was `--devsave=110 --battle=84,0,7`.

- **Pass run**: self-test **PASS** with 0 native + 3 fallback deaths, 3 went off, 0 wrongly. The deaths were slots 11/12/13 at updates 1132/1194/1829, and each released as Fire at the game's dissolve.
  - Log: .scratch/xleft/20261216-044957-3637046.log
  - Stills: evidence/pass/ (16) and evidence/pass-sheet.jpg
  - The stills show the first two sisters held in their death poses while the third fights. All three then rise into their own pyreflies as the game dissolves them, with no early hide.
- **Planted run** (`--fx-plant-hold-cap=150`): **FAIL** as intended, "2 wrongly". Slots 11/12 went off as FireAndFade while their bodies were still drawn. Log: .scratch/xleft/20261216-045148-3690184.log
- **Cost run** (`--fx-cost=3`): PASS again, 3 fallback deaths, 0 wrongly. Log: .scratch/xleft/20261216-050411-4022482.log

**HP mod deleted.** `magus-low-hp` is gone from x-left (/data/shared/ffxu-runs/magus-sisters-deaths/testmods) and from this box (same path, x-boss runs). The scratch copies of btl.bin and mon/*.bin were also removed from .scratch/magus-sisters-deaths/data. Then `xleft.sh clean --all` ran on both hosts (695 MB and 1.3 GB removed). The mod was never installed in another lane's player folder. scripts/btl.py remains: it is a read-only encounter lister with no game data.

## Magic 516 double pyreflies (follow-up)

At the last death, magic 516 (magic-0204) draws its own pyrefly cards as well as ours, in Remastered. Its draws ran 22→124→225→325→148→72→42→21 over updates 1915-2080, and none were skipped. You can see this in evidence/r14.png against evidence/c60.png (Classic), and in pass-sheet frame 7, where the game's sparkles appear alongside ours. This lane leaves it as is, because the death itself is not ours to hide. Hiding 516's pyrefly parts in Remastered, the way native deaths hide theirs, is a follow-up.

## Item 5: the farewell

- **Unreachable from developer saves.** The farewell is story 3210, map 308. Devsave 84 is map 290 at story 2400 and plays the earlier lmyt0100 scene (Belgemine's challenge, not her farewell). Devsave 110 is map 327 at story 3210, with no Belgemine. No developer save reaches the farewell, and I did not invent a pack. Item 5 is covered by the three FieldPyreflies unit tests on the code path (boost only in lmyt01, companions lower and nearer the middle, one per card fly × 3).
- **Live check on the 2400 scene** (devsave 84 → `--farplane-warp=308 --farplane-event=lm/lmyt0100:FRAME`). Holds at frames 4406/4452/4520 (updates 4452-4566) found **0 field pyreflies on 0 cards** in every view, so the boost has nothing to add there. The earlier scene's pyreflies are not field cards in these frames. The Remastered and Classic stills match apart from the look (evidence/fw/fwc-rem.jpg, fwc-cla.jpg, fw84-*.jpg). The density and height against Classic still need checking in a real farewell (see Left).

## Cost (x-left, 1861×1024, 60 fps; ms)

- **Magus fight, 3 pyrefly bursts vs none** (`--fx-cost=3`, 5 segments each):
  - GPU 4.59 vs 3.82 = **+0.77 ms** (segment medians; 4 pairs 0.76-0.79).
  - Main work 3.77-4.12 vs 3.56-3.98 (mean +0.03 ms, within noise).
  - Render thread 0.95-1.04 vs 0.92-1.02 (flat).
  - p95 is not reported by the --fx-cost seam; it gives per-segment means.
  - GC 0 per frame from the lane's code (the 270-340 B/frame is in both columns).
  - The cost comes from the pyreflies firing at the dissolve; holding a death costs nothing.
- **Farewell room lmyt01 at update 4566, held view, mean / p95** (both looks on x-left, 0 field flies in view, so the boost adds nothing measurable):
  - Remastered: main 2.38 / 4.67, render 0.95 / 1.52, GPU 3.57 / 4.54.
  - Classic: main 1.05 / 2.87, render 0.71 / 0.91, GPU 2.08 / 1.93.
  - The gap is the Remastered look over the whole room (lights, flora, the 40 spawned battle-style flies), not this lane.
- **Within B210?** The fight's +0.77 ms GPU for three full bursts is in line with B210's death64 0.71 ms. At the farewell the boost adds up to 3 companions per card fly, all under the existing `Capacity`, so it can at most multiply the field-pyrefly draw by 4 within that cap. lmyt01 runs 11-12 cards per update in fp5/fp8. This could not be timed live (see Left).

## Left

- The farewell boost (density and height) has not been seen or timed in the real farewell. No developer save reaches story 3210. It needs a developer save at lmyt01/3210, or the owner to check it in a build (an owner-check item).
- Magic 516 double pyreflies in Remastered (above): hide 516's own pyrefly parts at a fallback group's end, the way native deaths hide theirs.
- `FallbackHoldCap` is now only a test and seam constant. A body the game never dissolves and never stops drawing would be held forever, which matches the game.
