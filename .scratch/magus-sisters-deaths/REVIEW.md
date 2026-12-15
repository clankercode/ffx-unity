land with follow-ups
reviewed head 7b50303cd

# Review of B428 magus-sisters-deaths (Opus, high)

Implementer reported ready at 0669cab42 (report 9c3411c55). I merged ffxu-dev (0fbc20c4d) and added one fix (7b50303cd).

## Findings

1. **Fixed: a held death outlived a revive** (7b50303cd).
   - With no cap, a held fallback death stays in `_pending` for as long as the body is drawn.
   - The game takes back a KO only in MsRelife: ffx-battle `chr_damage.rs:427` clears `+0xdcc`.
   - The native side then sends a fresh death when the monster falls again (`fxevents.rs`, `observe_boss_deaths` re-arms when KO goes 2→0).
   - Before the fix, the first death was still held, so the second fall fired two bursts. A monster revived for good would have got pyreflies and our fade over a living body.
   - The fix adds `Release(..., revived)`, which returns a new `Undone` when the snapshot lists the battler and it is no longer dead. The held death is then forgotten. `FxSelfTest` counts `Undone` as a right release and takes it off the fallback count.
   - Tests: `AHeldDeathWhoseMonsterTheGameRevivesIsForgotten` and `TheSnapshotSaysWhenAHeldDeathsMonsterLivesAgain`. Both failed before the fix (no `Undone`, no `Revived`).
2. **The class, checked against upstream and the code; no other fault found.**
   - **Body drawn forever, battle end, game over, Load from battle, room change:** `_pending` is cleared on a level change and on Classic, so a held death leaves no pyreflies behind.
     - A Load whose update goes back gives `Drop`.
     - A forced end is dropped natively (`fxevents.rs`, `forced`), so it is never emitted.
   - **Flee or escape, ejected, bribed, petrified:**
     - `observe_boss_deaths` skips escaped battlers, `kind != 1`, `look != 0` and `pattern != 0`, so these deaths are never emitted.
     - A monster that leaves the battle has `+0xdc8` cleared (`damage_end.rs:373`) and drops off `Snapshot.Battlers`. `Revived` then returns false, so its held death is not undone by mistake.
     - A held death for a body the game never drops is cleared at battle end, as above. No pyreflies are leaked or doubled.
   - **The game stops drawing the body:** still `FireAndFade` (`ABodyTheGameStopsDrawingGetsThePyrefliesAndOurFade`, `ABodyTheGameKeepsDrawingIsHeldPastAnyWait`). Live: Tros went off as FireAndFade with body drawn False (below).
   - **The B109/B210 early fade:** pyreflies fire only on the game's dissolve or on a dropped body. `YieldToGame` still lets the game's alpha decide while it dissolves, and its tests pass.
   - **Dark Magus Sisters and Sin's Magus fight:** same group flow as the Sisters (`death.rs:91`/`:534` write `0xdcc` 2/1; the group dissolves at the last death). `AGroupWhoseMembersDieApartFiresEachOneAtTheGamesDissolve` covers it, and Sin's Magus is the same monsters. Not run live: no developer save reaches either fight.
   - **B92 multipart:** a part's death has an op_et_eff part, so it is not a fallback death and is unchanged. The Multipart tests pass.
   - **Enemy aeons:** pattern 1 with no part, held until the game's departure dissolve, as B181 intended. The uncapped hold only lengthens the wait while magic 161 is pending.
   - **Ordinary fiends:** they have the game's part (`d 2a`), so they fire at once, unchanged. Live 2-fiend run below.
3. **Pre-existing, not from this lane: some boss bodies give no body points.**
   - Tros fallback death: "0 from body points", so the burst used the fallback radius (9 → 12 flies). It happened on the review head (fired at the drop, body drawn False) and also with the old cap planted (fired at +150 while drawn True).
   - So the sampler misses Tros's body whether or not it is drawn; the lane did not cause it.
   - Echuilles also had 1 of 2 native bursts without body points.
   - The self-test's `bodies` term fails both runs for this reason alone.
   - Follow-up: find why `RigView`/`ActorModel` sampling returns 0 for these bosses. A second, smaller point: once the game drops a body, `StateView3D` sets the root inactive, and `BodySampler` needs `activeInHierarchy`. A late `FireAndFade` therefore cannot sample the body even when the sampler works.
4. **lmyt01 boost:**
   - `FieldPyreflies.Boosts` has one entry, keyed to lmyt01, so no other room changes.
   - Classic is gated by `FilterOn`, and the boost allocates only at room entry.
   - The lane measured the room both looks with 0 field flies in view, so nothing was measurable. Its three FieldPyreflies unit tests pass.
   - The real farewell (story 3210) cannot be reached from developer saves, so it is unseen live (follow-up, owner check).
5. **Cost:**
   - The hold path reuses `_pending` in place (kept index).
   - `Revived` is a loop over `Snapshot.Battlers` with no allocation, run only while a death is held.
   - The lane's `--fx-cost=3` on the Magus fight: GPU +0.77 ms for three full bursts, and only from the bursts. Main and render are flat, and GC is 0 B/frame from the lane's code.
   - My fix adds only that loop, so I did not rerun the cost check.

## Self-test rule and seam

- Real Magus run (devsave 110, `--battle=84,0,7`, scratch HP mod, `--fx-events=3`): **PASS**. 3 fallback deaths, all `Fire` at the game's dissolve, 0 wrongly. Log `.scratch/xleft/20261216-054114-861003.log`.
- Planted `--fx-plant-hold-cap=150` on the same fight: **FAIL** as it should, "2 wrongly" (slots 11/12 FireAndFade while drawn). Log `20261216-054442-953693.log`.
- A run that never fires: `DeathsOk(0,0,0,0,0)` is false, and a held-at-check sister fails (`DeathsOk(0,0,3,2,0)`). Both are in `TheSelfTestPassesAFallbackDeathByWhenItWentOffNotBySkippedDraws`.

## Live runs on 7b50303cd (x-left / hidden x-boss, developer saves only)

- Ordinary 2-fiend battle (devsave 7, `--battle=3,0,0`, `--fx-events=2`): **PASS**. Deaths at updates 221/312, each taken and shown once. Log `20261216-054851-1073634.log`.
- Boss with a fallback death, Tros (devsave 7, `--battle=4,0,0`):
  - KO at 3930, event 3936, held while drawn; the game dropped the body about 4141 and it released as `FireAndFade` (body drawn False). 0 wrongly.
  - Self-test FAIL only on `bodies` (finding 3). Log `20261216-055138-1154364.log`.
  - Old-cap comparison: the same run with the planted cap failed on `wrongly` and on `bodies` (0 from body points). Log `20261216-055704-1306821.log`.
- Geneaux (devsave 15, `--battle=11,0,0`, `--selftest-timeout=900`): **PASS**, 2 native deaths (B160 made its fallback a forced end). Log `20261216-053926-807891.log`.
- Echuilles (devsave 12, `--battle=9,1,0`): FAIL only on `bodies` (finding 3). Log `20261216-055138-1154365.log`.

## Checks

- `tools/unity.sh check`: compile ok on 7b50303cd.
- EditMode `PyreSmoke|ActorFader|Multipart|AeonKoDeathTiming|FieldPyreflies|FxSelfTest|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: **132/132, 0 failed** on 7b50303cd.
- Sweep `tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS, 3 exact map/update matches**, worst mean RGB diff 9.298.
- The scratch HP mod (m289/m290/m291 HP 200/250/150) and the extracted btl.bin are deleted. Run folders are cleaned on x-left and x-boss.

## Follow-ups

1. Boss bodies with no body points (Tros, Echuilles): fix the sampler path, and let a late `FireAndFade` sample a root the game has just deactivated. This was already there before the lane.
2. lmyt01 farewell boost unseen live: needs a developer save at lmyt01/story 3210, or an owner check in a build.
3. Dark Magus Sisters and Sin's Magus not run live (no developer save); covered by the group rule test.
4. Magic 516 double pyreflies noted in the lane report: unchanged by this lane, still open.
5. Geneaux needs `--selftest-timeout=900`; the default 240 s times out before the fight ends.
