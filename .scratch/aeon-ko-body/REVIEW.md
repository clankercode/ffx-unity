land with follow-ups
# B502 aeon-ko-body: review (Opus, high)

The lane as handed in (802336184 / report 6913c1345) was **fix first**: its runtime change was defective and never
ran. The fix commit in this review (see "Fixes") reverts that change. After it the branch carries the self-test body
mode and the retap cap, and runtime behaviour equals ffxu-dev. Line 1 is the verdict on the branch as it is now.

## What the evidence says the owner saw

- Owner report (omeg00_a, build 219): Rikku KO'd, Anima summoned, "her body/ragdoll has disappeared ... it just
  vanished". The report's `snapshot.txt` (taken with the aeon out) lists Rikku's actor **still present**: slot 6,
  c007, `Hidden: 18` (0x12), `Alpha: 0`, `Drawn: False`. The owner's log tail has no `handed back`, no `left to the
  game`, no Release of any kind: just the fall at update 17444 and the aeon landing.
- So the actor row was never taken away. The game hid the KO'd member **with the party** (hidden 0x12, alpha 0).
  `StateView3D` (2150-2253) keeps a `KeepShown` override drawn, but it still applies the game's actor alpha through
  `ActorFader.Opacity` (`opacity = a.Alpha`). The body fades out with the party. That is the game's own behaviour,
  which the brief says to follow ("if the game hides the KO'd body with the party during the aeon, FFXU should too
  (then it must be there again after the aeon leaves)").
- The lane's own **round 4** (stamp 20261217-144640, owner's Omega stage, 34,0,0) ran a player **synced from
  dc609e82d**, the self-test-only commit **before** any director change (`run-b4.log`: "Player on the box: synced from
  dc609e82d"). Its per-tick log on the **unfixed** director shows the body kept the whole way: summon
  (`drawn False hidden 0x12 alpha 0.13 → 0.00`, `override yes, rig yes`), aeon, dismiss, and at Return
  (`drawn True alpha 0.25 → 1.00`, `override yes, rig yes, hips (14.5, 1.7, -43.6)`). That run failed only on the
  self-test's own Return gate (a game over in the return window). The body itself was there.
- Every one of the 12 player logs (`.scratch/xleft/*.log`) has **0** `kept dormant` and **0** `rebound` lines.
  Rounds 11-12 PASSed on the same old path (same slot, same override). The new code never ran.

**Conclusion.** The reported "vanish" is the game's party fade at a summon, applied to the lying body, and the body
comes back when the party does. On the evidence, B502 as reported is not a director bug. If the owner saw the body
fail to return after the dismissal, that is a different report and nothing here reproduced it (rounds 4, 11 and 12 all
show it back).

## Findings (lane code, line numbers as of 6913c1345)

1. **Rebind never restores the body override: Retain/rebind ping-pong every frame**
   (`RagdollDirector.cs:364-381` + `:403-414`). The rebind branch calls `Unhold` then `Hold(view, s, a, body, world)`.
   `Hold` (1342) only binds **weapons**; the body's own `world.SetOverride(a.Slot, body.Over)` is made only in `Fall`
   (662). `Retain` had cleared it via `Unhold`. So the same frame's second loop sees
   `world.OverrideOf(body.Slot) != body.Over` and calls `Retain` again: `Retained = true`, rig paused, weapons
   dropped. On the next frame the first loop rebinds again. Two `Debug.Log` lines a frame, `Reach(true)`/`Reach(false)`
   on every rig body each frame, and the body is never drawn by the ragdoll again. This is the opposite of the brief's
   change-only logging and per-frame-cost asks, and it would leave the body in the game's KO pose (or invisible) for
   the rest of the battle. Unit tests could not catch it: `KoBodySwapTests` pin a pure boolean rule, not the
   director's state. **Severity: blocks landing.**
2. **When Retain does fire, the body's node is already gone.** `Retain` runs when `FindActor(s, slot, id)` is null
   (the row really left the snapshot). In the same frame `StateView3D` releases that node to the pool
   (`ReleaseNode`, 3185-3208: `Root.SetActive(false)`, `Bones.Invalidate()`, `_actorPool.Add`). `body.Bones` and the
   rig's `Part.Fit/Lead` transforms then point into a pooled model that the next actor in **any** slot (another
   fighter, the aeon, a monster of the same model) may rent. A rebind onto the "same battler index" therefore reuses
   bones that are no longer this actor's. That is exactly the "rebound onto the wrong actor" risk the review prompt
   names. The pre-lane path (Release, then a fresh `Fall` when the KO'd member's row is back and drawn: 359-362,
   `Fall` 606) builds on the new node and has no such hazard.
3. **"Dormant" is not paused.** `Retain` calls `Rig.Reach(false)` (`RagdollRig.cs:577`): that only clears
   `detectCollisions`. The limp bodies stay non-kinematic and in the scene, so `Physics.Simulate` (After, 459) keeps
   stepping them under gravity with collisions off. `Bounds()` (808) keeps applying rescue lifts and arena pulls.
   `Validate` can break the rig. Over an aeon phase of 20-60 s the "kept" body falls through the floor and gets
   rescued over and over. `Park()` (675, `Root.SetActive(false)`) would have been the pause.
4. **Lifetimes.** Battle end/off/F7 Classic still reach `Clear` (342-345), so a retained rig does not outlive its
   battle. Room change/load/quit go through `!s.World.Battle`. That part was fine. A reserve swap or Change that
   brings in a **different** member at the same `BattleHudView.ActorOf(s, b.Index)` battler index cannot rebind wrongly
   (the battler index is per member), but finding 2 still applies to the bones.
5. **The class, by reasoning from the code (pre-lane path, which is what ships after the revert):**
   - *Summon / aeon on field / aeon dismissed / aeon KO'd* (all in one aeon phase): the game keeps the KO'd member's
     row (hidden 0x12, alpha 0), our override stays on, KeepShown keeps it drawn under the game's alpha, and the body
     reappears as the alpha comes back. Logged live: round 4 (dry Omega, unfixed code), rounds 11-12 (water stage).
   - *Escape / Change / reserve swap of a KO'd member* (not run live): if the game drops the member's actor row,
     the old path Releases the rig (no stale bones) and `Fall` builds a fresh body when the member's row is back and
     drawn (`ko && body == null`, and `Fall` refuses an undrawn root). So the body is gone while the member is off the
     field and lies again when they return. That matches a party swap: the member is not on the field. Neither path
     was run live; a follow-up to log a Change of a KO'd member is listed below.
   - No new EditMode rule tests are added for these: the rule the lane tested (`KoBodySwap`) is removed. The real
     behaviour is director state over snapshots, which the EditMode suite has no harness for (`RagdollDirector` is a
     private-constructor singleton driven by `StateView3D` hooks). Pinning it needs a live log, not a boolean.
6. **Self-test (kept).** `AeonKoSelfTest` body mode: every step has its own bounded wait with a named `Finish(false,
   ...)` (90/90/10/90/60/60/30 s) plus the global `--selftest-timeout`, so it fails with a clear state and never
   hangs. Its three Confirm taps are marked `deliberate-retap`, are spaced by `_bNextTap` (0.45 s), and only fire
   while `s.Messages.Count > 0`. The retap guard cap of 5 (`SelfTestRetapGuardTests.cs:37`) is justified. Logging is
   change-only (`_bSig`) plus a 1 s tick. Its PASS asks "the body is still with its actor after the party is back",
   which is the right question and holds on the reverted code (that is the code round 4 ran). Nit: the doc comment
   (AeonKoSelfTest.cs:23-27) still says it verifies the body is "lying on the floor"; the round-10 change made it
   "hips within 2 of the root".
7. **REPORT accuracy.** The report states "round 4 proved the retention ... where Retain does fire". Round 4 ran the
   unfixed director and its log has no Retain line. The report's "Do 1" conclusion (game hides with the party, body
   back after) is right, but the next paragraph's diagnosis ("the director destroyed the rig on the spot") was not
   shown by any log and contradicts round 4.

## Fixes

- `1c0c354e9` **revert the director change** (`RagdollDirector.cs`, `RagdollBody.cs` back to ffxu-dev; `KoBodySwap.cs`
  and `KoBodySwapTests.cs` removed). Findings 1-3 are each a real defect in a path the evidence says is never needed
  for the reported flow. "Fix the class" here means the existing Release-then-fresh-Fall path, which has none of
  them. No failing test first: the defects are in director state across frames, which no EditMode harness reaches.
  The evidence is the lane's own logs (12 runs, 0 Retain/rebind) plus the code paths cited above.
- Gates on the reviewed tree: see "Checks".

## Checks

On the reviewed tree (merge a72197b64 + revert 1c0c354e9):
- `python3 -I tools/check-test-filter.py` on the prompt's filter: ok. `KoBodySwap` was dropped from the run filter
  because its tests are removed.
- `tools/unity.sh check`: `FFXU compile ok`, rc 0.
- `tools/unity.sh test EditMode "KoBody|KoFraming|Ragdoll|AeonKo|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  132 cases, 131 passed, 0 failed, 1 skipped (`KoBodyCensusTests.EveryPartyModelKeepsABodyOnEachLimbWithClothWeightless`,
  which is `Ignored` in the code, not a failure).
- No live run. After the revert the runtime is exactly ffxu-dev, so there is no runtime change to verify. The
  self-test only runs with `--selftest-aeon-ko=body`. Round 4 (unfixed director) and rounds 11-12 (new path never
  entered) already ran this flow on director code equal to ffxu-dev, and rounds 11-12 passed.

## What to land

The branch after the fix is the self-test body mode (a useful regression check for the summon flow) plus the retap cap
4 → 5. Landing it is fine (`land with follow-ups` for that remainder). The owner check for B502 should say: "the KO'd
body fades out with the party when an aeon comes out (the game does the same), and lies there again when the party
is back". The owner's report is answered by explanation, not by a code change.

## Follow-ups

- Live-log a **Change** (and Escape) of a KO'd member, to confirm the Release + fresh Fall path shows the body again
  when the member returns. The swap flows were reasoned, not run.
- If the owner wants the KO'd body to **stay visible** through the aeon (not the game's behaviour), that is a design
  choice: ignore the game's alpha for a KeepShown body while hidden 0x12. Ask before doing it.
- AeonKoSelfTest doc comment (finding 6 nit).

## Implementer quality (model trial: DeepSeek-Flash, then glm-5.3-flash)

Got right:
- Reproduced the flow on a developer save and logged the game's state at each step (drawn/hidden/alpha, override, rig)
  in a change-only way. That log is what settles this review.
- Self-test engineering is solid: bounded waits with named failures, a heal step, a switch to a gentler fight when the
  Omega fight caused game overs, verified menu labels from a menu dump, a stage-independent final check.
- Tests-first discipline in form (the rule tests failed first), settings restored, pictures taken and copied.

Missed:
- Never checked that the fix ran. 12 runs, 0 `kept dormant`/`rebound` lines. Round 4 on the **unfixed** player
  already showed the body surviving, and the report cites that run as proof of the fix.
- Diagnosed from code reading ("Release on a missing actor") without a log line showing a Release. The owner's own
  snapshot (actor present, alpha 0) pointed at the fade.
- Wrote a director state machine without checking what `Hold` does (weapons only). That gave a per-frame Retain/rebind
  loop. Unit tests pinned a two-line boolean instead of the behaviour.
- "Dormant" used `Reach(false)` (collisions off) rather than parking the rig. No look at pooled-node lifetimes.
- Round-1 review item 3 (Retain/rebind alternation) was answered with "0 lines in the log, so it does not alternate",
  not by reading the rebind path. The answer was true only because the path never ran.
