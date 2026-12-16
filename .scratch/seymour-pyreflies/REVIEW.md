land with follow-ups
reviewed head fa5cf1217

# Review of B447 seymour-pyreflies (Opus, medium)

Merged ffxu-dev first (8fa50c01c). The table and watcher are sound, data-driven and cheap. Three real faults were
found and fixed, each with a test that failed before its fix (`review-red.xml`: 5 passed, 3 failed).

## Findings and fixes

1. **A fade-in read as a death** (44540b06f). The watcher kept the alpha of a hidden body. A body hidden at full alpha
   and then shown at a low alpha (a scene fading it in) looked like a fall of more than 0.01 and fired a burst. Now
   only alphas the game draws (`Drawn && Hidden == 0`) count; a hidden body resets the comparison. Test
   `AFadeInAfterTheBodyWasHiddenIsNotADeath` (red: 1 burst, expected 0).
2. **A Load in the same room kept the old fade going** (79871fc6e). The level string doesn't change, so `Kill` never
   ran, and the remaining bursts of the fade from before the Load still fired. The watcher now kills itself when
   `Snapshot.Update` goes back. Test `ALoadInTheSameRoomEndsTheFadeUnderWay` (red: 3 bursts, expected 1).
3. **The held body leaked** (fa5cf1217). `PyreSmoke.Kill` (room change, F7 to Classic, Dispose on quit) left
   `_heldCount` set, and the watcher never let go after its last burst. Now `Kill` calls `ForgetHeldBody`, and the
   last burst does too. Test `TheHeldBodyIsLetGoWhenTheBurstsEndAndOnKill` (red: 10 points kept, expected 0). Test
   seams `HeldBodyPoints` and `HoldBodyForTest` are internal.

## Watcher questions

- **Normal NPC fade-out:** only a (room, model) row fires; no other actor is followed. A row's own model fading
  outside its death scene would fire, but each row is one boss's end room.
- **Room change:** the level change runs `Kill()`; no row means an early return.
- **Actor despawn:** the slot is not found, so the follow is reset and the next actor with that model is picked.
- **Reloaded save in the same room:** fixed (2).
- **Battle → field:** `FadeStarts` refuses in battle. The first field frame compares against the alpha from before
  the battle, and the body must be drawn and falling by more than 0.01.
- **Twice for one death:** `_done` holds until the body is drawn whole again (alpha ≥ 0.99).
- **Leaks across a room change or a Load:** none after (2) and (3).
- **Per-frame cost in rooms with no row:** one ordinal string compare of the level, then return. `MapCodeOf`'s
  Substring runs only when the level changes. Nothing is allocated per frame.

## Held body release

Released at the fade's end (last burst), on a room change (`EffectReplacements.KillAll` → `Kill`), on F7/Classic
(`ApplySettings` with Master off → `KillAll`; the `RemasterRuntime` gate also kills the watcher), on quit
(`Dispose` → `Kill`), and on a Load (the watcher's `Kill` stops new bursts; the next fade's `_forget` drops any held
body before its first burst).

## Table

The table is data-driven: `Rows[]` plus a linear `Find(map, model)`. A new death is one row. BACKLOG follow-ups,
none added because none has been proven live; each needs a developer save at the scene plus a trace of the room
code and model:
- Seymour's first end, Macalania Temple (Seymour + Anima battle → scene).
- Seymour Natus's end, Bevelle / Via Purifico exit.
- Yunalesca's end, Zanarkand Dome (znkd).
- Jyscal's sending (Guadosalam, a fade with pyreflies in the original).

## GPU cost / allocation

The bench's "NOT within" is allocation noise, not a real allocation. B210's bench runs on devsave 7 (no table row),
so the watcher is at its early return there and the change adds no per-frame allocation. The +8.6 B/frame
(195.4 vs 186.8) is inside the bench's own segment-to-segment spread of 164-234 B. Earlier benches that reported
0.0 B were measured against a different baseline. GPU 0.985 ms for 3 bursts (0.33 ms per burst) is within the
0.5 ms per-burst gate. No rerun was needed.

## Checks

- `tools/unity.sh check`: compile ok, before and after the fixes.
- Brief filter `CutsceneDeaths|PyreSmoke|Pyrefly|PoseSelfTest|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFonts`:
  116/116 (`review-filter.xml`).
- Linux64 build (`review-build.log`): Succeeded, 0 errors.
- Live on x-left, devsave 91, on fa5cf1217:
  - Remastered (`review-live-rem2.log`): `mtgz02 m142 slot 8 fades (1.00 -> 0.97) at update 6464`, bursts 1/3, 2/3
    and 3/3, each 64 lights from 253 body points (the held body works), clip 120 frames. In the still
    `review-stills/rem-0040.jpg` (stored upside down by the clip writer), the lights leave Seymour's body.
  - Classic (`review-live-cla.log`): the fade is seen (1.00 → 0.98 at 6501), with no `cutscene death` and no
    `pyre-smoke` lines. Nothing new is drawn.
  - Both runs end `selftest pose: FAIL (timed out in phase 0)` **after** the clip. The harness causes this (see
    follow-ups), not the product.
- Sweep 7 15 27 on x-left: 3/3 PASS, 3 exact map/update matches, worst mean 9.184/255.

## Follow-ups

- **PoseSelfTest walk-before-watch (lane's harness):** with `--pose-walk=285,309`, the second walk (to 309) starts
  as soon as mtgz02 is entered. The Seymour scene then takes control, the walk never arrives, and the run times out
  in phase 0 after the clip ends. The lane's report says PASS for the same args with `--pose-clip=360`. Two
  review reruns with 120-frame clips failed the same way. Either stop the walk list at the room where the watched
  actor fades, or end the self-test with PASS when the `--pose-clip-fade` clip completes.
- The table rows above.
- The watcher fires on any drop of more than 0.01 in a row model's drawn alpha outside a battle. A scene that dims a
  boss part-way without ending them would fire it; none is known for mtgz02/m142.

## Paths

- Stills (lane): `.scratch/seymour-pyreflies/stills/` (`still-0010/0060/0120/0200/0300.png`, `seymour-fade-60fps.mp4`).
- Stills (review): `.scratch/seymour-pyreflies/review-stills/rem-0010.jpg`, `rem-0040.jpg`.
- Logs: `.scratch/seymour-pyreflies/review-*.log`, `review-red.xml`, `review-filter.xml`, `.scratch/sweep/`.
