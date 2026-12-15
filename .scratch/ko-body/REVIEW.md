land with follow-ups
reviewed head 02ef34b2f

# B425 ko-body: review and fix (Opus, high)

The lane was ready at 57f5e16d2. I merged ffxu-dev into it (fdfc9d217), then made three review commits on top. The ragdoll
changes hold for every party model and costume, and KoFraming only ever moves FFXU's own idle shot. Two live self-test
failures (Tidus's grip and a shove) are timing flakes: release 203 fails the same checks, and they come and go with
`--ragdoll-shots` and with the framing setting.

## Fixes (each with a test that failed before it)

| Commit | Fix | Test |
|---|---|---|
| 0ad9bf26a | **Reviving the last KO'd body jumped the camera.** When the last lying body got up (revived or swapped out), `Gather` found no points. The battle cameras stopped being read, the shot no longer counted as FFXU's own, and `Back`/`Wider` were set back to the game's camera in one frame: a jump of up to 3 body sizes. Now the cameras stay read while the framing is still adjusting, and it eases out at `EaseOut`. A camera the game moves, the battle ending, or turning the setting off still hand the shot back at once. | `KoBodyTests`: eases back after the last body gets up. Before the fix it was all the way back after one frame. |
| 02ef34b2f | **A whole party KO'd left parts out of the framing.** `Points` was a fixed 64-entry buffer, two capsule ends per part. Three 15-part bodies need 90 entries, so the third body's last parts were silently dropped. The buffer now holds 96 entries (three full bodies) and grows once, never per frame, if more ever lie. | `KoBodyTests`: three real rigs gather all 84 points. Before the fix it gathered 64. |
| 18446cd37 | **Tests for the lane's open questions (no code change).** `KoFramingFitTests` answers the Fit/HUD-corner question. `KoBodyCensusTests` builds the ragdoll plan on every party model. | Both described below. |

## Findings

### Ragdoll plan: cloth weightless, knee/elbow helpers folded in, `HeaviestEnd`

- **Census of all 16 party models** (`KoBodyCensusTests`, run with `FFXU_HD_CENSUS_DIR` set; classic c001-c008 and HD c101-c108):
  - Every model builds a plan, with 12-15 bodies.
  - With cloth weightless, every battle model keeps at least as many bodies as with cloth weighed (c001 15 vs 14, c007 15 vs 13), and at least two limbs that bend.
  - No limb is left unweighted.
  - The HD models (c10x) are used only outside battle; c107 drops from 15 to 13 bodies there, which is allowed because they never fall.
- **FFX-2 Yuna and Rikku** (x2_c001 and x2_c026, retargeted, on x-boss): x2-low census PASS 13/13.
  - Both lie seen and on the floor.
  - Rikku's low-HP fall: the lowest part is 0.00 above the floor and the trunk bends 21°, not curled.
- **Auron's elbow (minor):** c003 has 3 middle joints against 5 for c001, so one elbow is a stiff trunk joint. He still lies right in every census.
- **B345/B278 fixes:**
  - The flat and slope censuses (`lies on the floor`, `on the floor`) all pass.
  - No crash on any model (the census builds every rig).
  - The underwater rule is unchanged.
- **Wake rule:**
  - Bounded: at most `MostWakes` = 8 wakes per fall, and only while a body sleeps off the floor.
  - Every live census shows `woken 0`, because bodies reached the floor without needing a wake.
  - Cost stays flat with 3 bodies. It is one loop over the parts per lying body per physics step, with no allocation.

### KoFraming

- **Only FFXU's idle shot.**
  - `OwnShot` requires all of: a battle; Game camera mode; no close-up; a valid camera record; a learned idle-shot index (`showing >= 0`); nothing moving; nothing pending; and no acting actor.
  - So it is off during actions, scripted cameras, summons and Overdrives (all of them move the shot or have an acting actor).
  - The game's camera is never written; only the drawn Unity camera moves.
  - With the B52 camera bar off, the HUD still reads the camera record (`WantsCameras`), but read-only. Nothing is picked.
- **Eases in and out.**
  - In at `EaseIn` 3/s, out at 6/s.
  - It lets go at once when the game moves the camera or the battle ends: `on` is false outside a battle, so `Back`/`Wider` reset.
  - Before fix 0ad9bf26a, a revive jumped the camera back. It now eases.
- **Fit and the HUD corners** (the lane's open question; `KoFramingFitTests`):
  - Fit is checked against a brute-force search of every step back and widening.
  - Covered corners are the bottom HUD panels.
  - Cases: 4:3, 16:9 and 21:9, at UI scale 1 and 2, 2400 bodies in all.
  - Result: none missed and none framed wrong. Fit does not call a body unreachable when it can be framed.
- **Live, all PASS:**

  | Run | Aspect | UI scale | Back | Widen | Reachable | Bodies |
  |---|---|---|---|---|---|---|
  | flat-219-ui1 | 21:9 | 1 | 47-50 | ×1.00 | yes | seen |
  | flat-219-ui2 | 21:9 | 2 | 49.6 | ×1.689 (limit) | no | seen |
  | flat-43-shove | 4:3 | 1 | 28-57 | ×1.00 | yes | seen |
  | flat-169-ui2-shove | 16:9 | 2 | 50-65 | ×1.69 (limit) | no | seen |

  - At UI scale 2, the bottom panels cover so much of the frame that the framing runs at its limits. The bodies are still seen by the census check (part centres in frame and clear of the panels).
  - The 21:9 stills (`.scratch/xleft/flat-219-ui1/`, `flat-219-ui2/`) look right.
- **Allocation:**
  - None per frame. `Points`, `Covers` and `KeepOuts` are static and preallocated.
  - The flat runs report 5-12 KB over the last second. That is the pre-existing ragdoll first-fall warm-up (B133 follow-up); the revive runs report 0 B.
- **On by default:** it fits the owner's report.
  - The report (build 198) asks for the camera to pull back when a KO'd body is out of view.
  - The framing does nothing unless a body lies under FFXU's own idle shot. Its limit is 3 body sizes back and 15° wider.
  - It never fights a game camera.
  - The Options › Game row and `--ko-framing=off` turn it off.

### Live checks that failed, and why the lane didn't cause them

- **Revive scenario** (devsave 12, battle 34,0,0): Tidus's sword grip check failed in all three `--ragdoll-shots` runs.
  - The lane runs gave 2.2° and 6.5°, grip 0.51/1.51 against a 0.5 limit.
  - Isolated with controls:

    | Build | Framing | Shots | w004 angle | Result |
    |---|---|---|---|---|
    | lane | on | yes | 2.2° / 6.5° | FAIL |
    | lane | on | no | 1.3° / 2.5° | FAIL |
    | lane | off | yes | 2.5° / 1.4° | FAIL |
    | lane | off | no | 0.3° / 0.6° | PASS |
    | release 203 | on | no (×2) | small | PASS, PASS |
    | release 203 | on | yes | 5.0° / 12.0° | FAIL (grip 1.15 / 2.77) |

  - Release 203 fails the same check, worse, once a screenshot hitch is added.
  - Cause: the gap between the drawn hand and the game's matrices at the fall frame depends on frame timing. It is not the plan or the framing.
- **Shove check** ("other characters' bodies shoved it: 0 contacts"): failed in revive-end-2 and in lane framing-off with shots. It passed in the other revive runs, including framing on without shots. Timing again; not the lane.
- **Boss** (Sinspawn Echuilles, devsave 9): the c005 under-water census failed.
  - c005 (battler 4) is not on the field; the game placed it at (0,0,0).
  - The census KO's it in the drawing only, so it falls at the arena's centre, out of view.
  - The rule is B345's (6d916c0e2), not this lane's. c001 and c002 lay as expected.
- **Calm Lands slope:** 16/16 PASS. The battle floor there is flat (floor 0.00 for every body), so it says little about real slopes.

### Cost

- Live revive runs: lane 0.12-0.14 ms per frame over the last second, 0 B; release 203 0.15-0.38 ms, 0 B.
- The lane's own exclusive measurement (REPORT): falling 0.401 ms against base 0.365 ms. That is flat within noise, which the brief allows.

## Checks

- `tools/unity.sh check`: FFXU compile ok, on the code of 02ef34b2f.
- `tools/unity.sh test EditMode "KoBody|KoFraming|Ragdoll|BattleCamera|HudAvoid|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 115/115 passed, 0 failed, 0 skipped (on 02ef34b2f's code).
- Each fix test failed before its fix: test6 and test8 exited with code 8 before; test7 and test9 passed after.
- Live, x-left, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ko-body-review`:
  - census: flat 4:3, 16:9 and 21:9 at UI scale 1 and 2, plus the Calm Lands slope;
  - revive with battle end (body down at the end);
  - boss (Echuilles);
  - FFX-2 models (x-boss).
  - Results are above.
- Sweep 7 15 27 on x-left: 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255 (median 6.893, worst 9.263).

## Follow-ups

1. **Self-test timing flakes**, both in the revive scenario and both present in release 203:
   - the grip check compares the drawn hand with the game's matrices on the fall frame;
   - the shove check counts contacts.
   - Fix: measure the grip a settled frame after the fall, or loosen the limit for screenshot hitches.
2. **Echuilles census**: skip off-field fighters in the census. An actor at (0,0,0) without a battle slot falls in the arena's centre, out of view (B345 rule).
3. **UI scale 2 (and 162%)**: the framing hits its limits (×1.69 wider, reachable false). Bodies stay seen in the runs, but larger HUD scales leave little frame. A HUD-aware limit, or letting the camera rise, could follow.
4. **Calm Lands slope**: the battle floor is flat there. A real sloped battle floor is untested.
5. **Auron's elbow**: c003 has one stiff elbow (3 middle joints against c001's 5). Minor.
6. **First-fall allocation** (5-12 KB in the first second): pre-existing, B133.
