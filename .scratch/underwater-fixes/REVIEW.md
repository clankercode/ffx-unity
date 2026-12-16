land with follow-ups 0a16c93f2

# Review B462 underwater-fixes (Opus, high; review-and-fix)

Lane head reviewed: e8e839da3 (review fixes to 0a16c93f2), merged with ffxu-dev 7f80f1b32 (6a4f60e68, no conflicts).
Diff `ffxu-dev...HEAD` read
in full (25 files, C# only).

## Findings

1. **Overlay after a camera switch.** Effects use the drawn camera while KoFraming moves the game camera
   (`CameraMath.SendDrawnCamera`/`BypassVfxCull` with `framingMoves`), in Game, Free, Third and First.
   - Found: on the frame an own mode (Free/Third/First) hands back to Game, `CameraModes.Update` had asked the vfx
     bypass with last frame's `KoFraming.Adjusting` (always off in own modes). StateView3D's snapped framing had
     moved the camera since, so the overlay was one frame behind the drawn camera. Fixed (00a2c28d0): LateUpdate
     asks the bypass again with `Drawn` before syncing the own vfx camera.
   - Snap, no ease: only on `view.Cut` (set on the decode frame of a cut) or a return to the Game mode. A KO
     framing on land with no cut and no mode change still eases. The KoFraming switch tests cover both.
2. **KO drift.** Bodies follow `RagdollCurrent.Flow`, the flora's `FoliageCurrentOffset` on the same clock
   (`FoliageRuntime.CurrentClock`, with a fallback when no flora is loaded). The tether keeps them near; big hits send
   a delayed wave.
   - Allocation: none per frame (fixed arrays; `RagdollWaves` holds at most 8).
   - NaN: `RagdollGuard.Speed` rejects non-finite push/tumble; the clock falls back without flora; `Reset` clears
     waves on a room change.
   - Enemy hits: a hit on an enemy (≥1000 damage, or by an aeon) is a splash `Blast` too, so it sends a wave.
   - Land: no change. `Air` is (Water false, Flow 0, Turn 0, Tether 0), and a hit is a wave only when a body
     in water travels (`RagdollDirector.Travels`).
   - Proven by a new test (5a830fe16): all-air bodies kick at once, an empty list kicks at once, one wet body makes
     it a wave, and a wet body that is returning does not.
3. **Cost.** Not fixed; follow-up below.
   - Bodies stay awake under water by design (the lane test asserts that a body "never sleeps in the water").
   - The 12/4 solver was owner-accepted (60b45ded1).
   - No fix is both small and safe. Sleeping far or out-of-view bodies, or lowering solver iterations while
     afloat, changes what the owner sees, and needs its own pictures and a cost run.
4. **KO eyes.**
   - c103 left-only is a model fact: its rig has only `Eyelid.L`.
   - c106 has both lids. Right-only is B116's deliberate choice (the bangs cover the other eye), not a bug in the
     lid finder.
   - c107 (Rikku) uses lids L145/R146. Her HD battle model did not blink before, because the old doc's txAn
     assumption was wrong (no code drives that txAn). Blinking and shut eyes from the lids are right. The stale
     header doc is fixed (da5ce9828).
   - c043 is still unverified.
   - Found: KO eyes were also shut in the Classic look, which must keep the game's own eyes. Fixed (af5757041):
     `KoEyes.Slots` is empty under `LiveLook.Classic`, with a test.
   - Shut eases over 0.35 s (`MoveTowards(dt/0.35)`, real time), never blinks while shut, holds through pauses and
     opens on revive. Only KO'd party battlers are counted, never a living actor. Tests exist.
   - Live proof (pictures below): in every still taken while alive, on c001, c005, c102 and c121, the log reads
     KO eyes off, lid shut part 0.00 and no closed-eye frame. In every KO still, taken 1.0-2.0 s after the body
     came to rest, it reads KO eyes ON, with lids at 1.00 (c102, c121) or the closed-eye frame drawn (c001, c005).
   - The wedding Yuna (c121) census run timed out at "census: battler 1 falls" on the first try. That was the
     self-test's 12 s step limit, not the game. The log keeps printing 30 updates a second up to the give-up at
     update 946, then the game revives her and hands her back at 954. The step wait was too short once close-ups
     were added: her KO at update 587 reached the 12 s limit at 946 (359 updates), before the underwater settle
     (about 10 s) and her stills could finish. 0a16c93f2 raises the limit to 40 s with `--ragdoll-closeup`; the
     rerun passed (13/13 checks, c121 rests 11.7 off the floor, eyes shut).
5. **Afloat clip run.** Self-test only, gated behind `--selftest-ragdolls` + `--ragdoll-afloat`. Unused, it costs
   nothing (no per-frame work outside the self-test object).

## Fixes (one commit each)

- 00a2c28d0: vfx bypass asked again after the snapped framing moves the camera (one-frame overlay lag after
  Free→Game).
- af5757041: KO eyes only in the Remastered look; test `TheClassicLookKeepsTheGamesOwnEyes`. The existing test
  pins Remastered.
- 5a830fe16: test proving land is unchanged (`OnLandAHitIsAKickAtOnceAsBeforeAndOnlyABodyInWaterMakesItAWave`),
  with `RagdollDirector.Travels` pulled out.
- da5ce9828: ProceduralBlink header: c101-c108 blink through lid bones; c107 no longer described as txAn.
- 331f806c8: `--ragdoll-closeup` self-test option (close stills of each census body's head) + dev-tools line.
- 0a16c93f2: the close-ups now face the head from the front, held in the head bone's frame. Five living stills
  come before the KO and three KO stills after it. Each logs HP, the drawing-only KO bit, lid weight and the
  closed-eye frame. The census step limit is 40 s with close-ups (it was 12 s, which timed out on c121).

## Tests

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Underwater|Ragdoll|KoBody|KoFraming|KoEyes|ProceduralBlink|CameraModes|FreeCamera|ModelDetail|Foliage|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|BattleUiTests"`:
  426 total, 422 passed, 0 failed, 4 skipped. The 4 skips are the ModelDetailCensus real-model census, which
  needs the data dir.
- After 331f806c8, the same two steps were run again: compile ok, 426 / 422 passed / 0 failed / 4 skipped
  (`.scratch/unity-EditMode.OWV3czyp.xml`). The linux64 player build succeeded with 0 errors.
- After 0a16c93f2: compile ok; the filter above plus `CharacterTextureAnim`: 432 total, 428 passed, 0 failed,
  4 skipped (`.scratch/unity-EditMode.hnAE2pRC.xml`). The linux64 player build succeeded with 0 errors. On x-left,
  `--selftest-ragdolls --ragdoll-census --ragdoll-closeup` PASSED for both the default party and the wedding outfit
  (13 checks each, 0 failed).

## Cost (`--ragdoll-cost` underwater, 0.4 ms limit; mean falling / lying)

| | falling | lying |
|---|---|---|
| release 224 | 0.636 ms | 0.506 ms |
| lane | 0.645 ms | 0.640 ms |

- Lying +0.134 ms is all Physics.Simulate (0.206 → 0.340 ms): bodies stay awake to drift.
- Drift's own cost is 0.019 ms mean (p99 0.056) falling and 0.018 ms (p99 0.048) lying, 0 B.
- Over the limit before this lane.

## Follow-ups

1. Underwater ragdoll cost (numbers above). Options:
   - sleep a body far from the camera or out of view, and wake it on a wave
   - fewer solver iterations while afloat
   - or the owner raises the water limit

   Each needs its own pictures and cost run.
2. x2_c001 / x2_c026 have neither eye path; c043's closed frame is unverified.
3. Should KO eyes follow the Ragdolls setting off? Today they shut whenever the Remastered look is on.
4. Self-test timing: the census step limit is a fixed number of seconds, while the underwater settle time depends
   on the medium. Tie the limit to `Medium.Settle` plus the pictures asked for, instead of fixed numbers.
5. If the lead judges c102/c121's shut lids (lid weight 1.00 = 34°) as not fully closed, give KO its own larger
   shut angle per model (today KO shares the blink angle).

## Pictures (`.scratch/underwater-fixes/review/`)

Two x-left runs on the 0a16c93f2 player (devsave 7, `--battle=67,0,0`, `--ragdoll-census --ragdoll-closeup`),
both PASS (13 checks, 0 failed).

The census KO is drawing-only. `RagdollDirector.SimulatedKo` drops the body, and KoEyes counts it, but the game's
HP stays full. No developer path writes HP. So "HP 520/520" in a KO still is expected; each still's log line gives
both the HP and the drawing-only KO bit.

Each face still looks at the face from the front, about a third of the body's height out (5.6-6.4 units, about
0.6 m), aimed at eye height. The aim is held in the head bone's frame, so it follows the fall. Living stills are
taken 0.1 s apart before the KO. KO stills are taken 1.0, 1.5 and 2.0 s after the body comes to rest; the rest
comes about 10 s after the fall starts (under water the census waits out the drift). The eye close runs 0.35 s,
so the eyes should be fully shut in every KO still.

`faces-default/` (run 20261217-062855, default party):

| stills | model, eye path | log says |
|---|---|---|
| 01-05 face-b0-alive | Tidus c001, closed-eye frame | KO eyes off, closed-eye frame drawn False |
| 12-14 face-b0-ko | Tidus c001 | KO eyes ON, closed-eye frame drawn True |
| 15-19 face-b1-alive | Yuna c102 (HD), lid bones 128/130 | KO eyes off, lids closed 0.00, KO shut part 0.00 |
| 26-28 face-b1-ko | Yuna c102 | KO eyes ON, lids closed 1.00, KO shut part 1.00 |
| 29-33 face-b4-alive | Wakka c005, closed-eye frame | KO eyes off, closed-eye frame drawn False |
| 40-42 face-b4-ko | Wakka c005 | KO eyes ON, closed-eye frame drawn True |
| 11/25/39 census-bN-rest | each body at rest, the KO framing | - |

`faces-wedding/` (run 20261217-062944, `--yuna-outfit=wedding`): Yuna c121, lid bones 129/131.
- 15-19 alive: alive-1 has lids closed 0.19 with KO shut part 0.00. That is a normal blink caught mid-way; 2-5 read
  0.00. This is the control the lead asked for: a blink comes and goes in 0.1 s steps, a stuck KO frame would not.
- 26-28 ko: KO eyes ON, lids closed 1.00, KO shut part 1.00.

What each should show: in the alive stills the eyes are open (one c121 frame may be mid-blink); in the KO stills
both eyes are fully shut. For c001/c005 that is the game's own closed-eye texture (`_anim_n1_`) in the eye
rectangle; for c102/c121 it is the lids turned 34°, the same angle as the full blink.

The earlier half-shut Yuna shot was not a living actor. It was taken about 10 s into her drawing-only KO, with
c102's lids at their full KO weight, so it was the KO path. The log now proves the living case: every alive still
on every model has KO eyes off, KO shut part 0.00 and no closed-eye frame. If 26-28 or the wedding 26-28 still
look half shut, the lid angle (34°) is too small for c102/c121, and the fix is a larger shut angle for KO than for
a blink. That is the lead's call from the pictures; the numbers say the lids are at their full closed weight.

Framing notes:
- Wakka's KO stills look up at his face from below. He came to rest face-down (his face points -0.97 in y), so the
  front of his face is underneath him. His lowest part is 9.3 units off the floor (hips 18.4), and the camera
  sits 6.4 units out, so it stays above the floor.
- Wedding Yuna came to rest on her side (face points sideways), so her KO stills are side-on to the face.

`old-unusable/`: the first close-ups (back/top of the head, a camera inside Wakka's body), kept only for the record.

## Owner check

Underwater battle with a KO (Wakka's trial, or devsave 7 battle 67).
- The KO'd body sways and turns with the seaweed and drifts back to its spot. A big hit pushes it a moment later,
  like a wave.
- Its eyes close over about a third of a second and stay shut, including through Esc. They open on revive.
- Switch to the Free camera and back to the Game camera: the underwater tint stays on the drawn view, with no
  one-frame jump.
- Press F7 for the Classic look: the eyes are the game's own again.
- On land the KO'd body lies still, as before.
