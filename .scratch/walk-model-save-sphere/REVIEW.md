land with follow-ups
reviewed head d0704192a

## Findings

### The gate (brief item 1)
- Leader-by-last-slot (`StateView3D.Walk.cs` DecideWalk): when the Player flag clears (every control-taking event does), the actor on the slot last flagged Player is used. Correct and matches the census (35 interactions, none cut/faded).
- "A scene is a camera cut or a fade without control, 15 game updates on" (`WalkModel.IsScene` + `Gate`): counts `s.Update` deltas, so 15 updates is the same at x1/x2/x4 (gap>60 clamp to 1 is the only distortion, after loads/pauses — safe direction).
- **Fade-tail bug found live by the reviewer (fixed):** the confirm counted down even after the fade ended. On x-left (stamp 20261218-154328-390608) the sphere talk was requested on the room-entry fade's last-but-one update: upd 1944 no-control `fade=True` (1 update), upd 1945 `fade=False`, upd 1970 (15 no-control updates later, mid-window) `shown=c001 status=story key=c001` — the walker handed back inside the talk (3005 hand-back frames). The gate's own doc promises "a fade that gives control back at once is no scene", but the code also fired when the fade simply ended and 15 no-control updates passed. Fix: a fade must last — still fading when the confirm expires; a cut keeps onset+confirm semantics. Red test `AShortFadeTailAtTheStartOfATalkDoesNotHandBack` added first.
- "A fade that ends in a room change is an exit": carried by `_exit`/`_carry` (ExitTicks=90); tested (`AWalkedExitKeepsTheWalkerIntoTheNextRoom`).
- Misfires checked:
  - Story scene starting with no cut and no fade under script control: KEEPS the walker. Known gap (REPORT admits it); unchanged class vs B525. Follow-up.
  - Short cut inside a talk: once pending starts on a cut/fade onset, `_on` goes false after 15 no-control updates even if the cut never repeats (`_cut` only governs exit-carry). Census found 0 cuts in 35 interactions, and requiring a second cut would break cut-only scenes with long first shots (the devsave71 scene itself only faded). Kept implemented semantics; short-cut-in-talk misfire risk recorded as follow-up.
  - Party swap during an event: `_leaderSlot` follows the last Player-flagged actor; a swap needs control/menu, which re-arms the gate. No issue found.
  - Load: fresh Gate (`_on=false,_armed=false`, `_update=0`) — first Step gap clamped to 1 tick; safe.
- `EndsWalker` is now a tested rule helper only (docs/tests); Gate doesn't call it. Acceptable, but note for cleanup.

### The stills (brief item 2)
- Lead's finding CONFIRMED: `stills/final-sphere-1-touch.png` (implementer's) shows Yuna in wedding dress in Besaid village, temple ahead, NO save sphere, NO window. The capture fired on the first no-control frame, before the sphere window opened.
- Reviewer fix 71a26de0f: `Follow` now shoots on window-open first (NoControl>60 only as fallback)... plus 9d485385e guards the fallback against fade/map-change black frames.
- Reviewer retake (x-left, stamp 20261218-153149-4104623): `sphere-1-touch.png` came back completely black (foliage reveal hold overlap); superseded by the re-run after 9d485385e — see Checks.
- Reviewer retake 2 (stamp 20261218-153916-212869, PASS 990/990): `sphere-1-touch.png` still showed no window (shot on the first window frame, pre-fade-in). Fixed by 8f82e83ab (1 s realtime wait before the shot).
- Reviewer retake 3 (stamp 20261218-154328-390608, pre-gate-fix): `sphere-1-touch.png` shows **Tidus** (blond, yellow jacket, back to camera) in Besaid village with the sphere window's text legible at the bottom ("I heard the Sin toxin got to you. Took your memory, eh?") — proves the window renders and the delayed shot works, and evidences the fade-tail bug.
- Reviewer retake 4 (stamp 20261218-162928-2280588, POST-fix, PASS): `sphere-1-touch.png` shows **Yuna in her wedding dress** (brown hair in a bun, white strapless gown with the floral bouquet on her back, seen from behind in Besaid village with the temple ahead) AND the sphere window's text legible at the bottom ("I heard the Sin toxin got to you. Took your memory, eh?") — the walker stays drawn with the open window on screen. `sphere-3-end.png` (same stamp, event over, control back): identical composition, still Yuna, no window text. Both viewed by the reviewer.
- Implementer stills, described in words:
  - `final-sphere-1-touch.png`: Yuna from behind in wedding dress, Besaid village, temple + palms; no sphere/window (mislabelled).
  - `final-sphere-3-end.png`: same spot after the event, control back, still Yuna; no window.
  - `final-cutscene-control.png`: Bevelle interior after the scene, Auron standing by the doorway with control; "Key bindings are corrupt!" toast top-left.
  - `final-event-talk-end.png`: Auron in shallow water at Besaid beach after Keepa's talk.
  - `final-event-chest-end.png`: Auron at the same spot, "Antidote x2" toast.
  - `final-event-look.png`: Auron mid-stride in the shallows.
  - `final-walk-yuna-wedding-remastered.png`: Yuna in wedding dress wading in Besaid shallows.

### Tests (brief item 3)
- New EditMode tests call the real `WalkModel.Gate`/`IsScene`/`EndsWalker` (no copies of the rule). Fail-first evidence: implementer's `ATyF6qMQ.xml` (2 run / 0 passed / 2 failed). Caveat: old `IsScene(uint,bool)` signature differs, so new tests can't compile verbatim against old code.
- No allocation per update in the new gate: pure ints/bools + one string compare on level (pre-existing pattern); DecideWalk's extra `view.Actors()` scan only runs when no Player-flagged leader, over the cached per-frame list. No `Allocations.LeastBytes` assertion added for the gate — noted as a gap.
- Slot-lookup logic (`_leaderSlot`) has no EditMode test; live-covered by census/sphere self-tests only.

### Harness bug found by the reviewer (fixed)
- `WalkerDrawn()` compared the pool key against `ShownModel` itself (tautology): it passed on the previous choice (c002, still loading) before the chosen c121 was ready. On x-left the sphere talk was then requested mid-load-in: 91 tally frames counted the held c002 as hand-backs and the run FAILed, while the product gate itself never handed back (key `c001>c121` for the whole event, 2699 walker frames, no cut/fade). Fixed in 9d485385e: requires the chosen visual's key (`WalkerKey(l)`).

## Fixes
- ca8ac057c: merge ffxu-dev (B538 mod-window-collapse) into the lane, clean.
- 71a26de0f: the touch picture waits for the window (Follow shot trigger).
- 9d485385e: WalkerDrawn checks the chosen model; touch-shot fallback skips fade/map-change.
- 8f82e83ab: the touch picture lets the window fade in first (1 s wait before the shot).
- d0704192a: a fade must last to count as a scene (fade-tail bug, red test first; docs/dev-tools.md + docs/modding.md aligned).

## Checks
- `tools/unity.sh check`: FFXU compile ok, exit 0.
- `check-test-filter.py --base ffxu-dev "<filter>"`: ok (selects WalkModelTests, +135 lines, 29 tests pre-fix).
- EditMode full filter (`WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`) pre-fix: 515 run / 512 passed / 0 failed / 3 skipped (XML NfO2YlAQ). WalkModelTests-only baseline: 29/29/0/0 (OUYwCjWe).
- x-left sphere pre-gate-fix: run 2 PASS (990/990 walker frames, handBack=0, stamp 20261218-153916-212869); run 3 FAIL exposed the fade-tail bug (handBack=3005, stamp 20261218-154328-390608).
- Post-fix (gate fix d0704192a): red test first (WalkModelTests 29/30, `AShortFadeTailAtTheStartOfATalkDoesNotHandBack` failed at tick 14, XML hHEhGhPh), then green 30/30 (XML 02v6qGRK); full filter 516 run / 513 passed / 0 failed / 3 skipped (XML JAnBuGi8).
- Post-fix live (x-left, player built from d0704192a): sphere PASS, walker stayed through all 2112 frames, handBack=0 (stamp 20261218-162928-2280588; this run had no fade/no-control overlap — the fade-tail class is covered by the red/green EditMode test and the pre-fix live FAIL it reproduces); census PASS 21/21 kept, 0 handed back (stamp 20261218-163145-2377400); cutscene (devsave71) PASS, 182 scene frames, 0 drawn as the walker, then drawn with control (stamp 20261218-163435-2491792).
- Sweep `7 15 27` (x-left, post-fix player): 3/3 PASS, checkpoints matched, 3 exact map/update matches, within 12/255.

## Implementer quality (glm-5.4)
Strong on diagnosis: the census-first approach found the real cause (flag-clearing, not motion/window), and the gate landed with game-update counting rather than frames. Fail-first XML supplied. Weak points: the mislabelled still was never viewed before reporting ("not viewed by me" — but the REPORT still asserted what it "should show"); the WalkerDrawn tautology in the new self-test harness; no allocation assertion for the gate; `EndsWalker` left as dead-ish helper. The REPORT's known-gaps section is honest (omeg00 sphere, save screen, no-cut/no-fade scene).

## Follow-ups
1. Story scene with neither cut nor fade keeps the walker (owner's earlier bug class) — needs a census of such scenes before a rule change.
2. A single short cut/fade onset inside a talk hands back after 15 updates even without a second cut — census says it doesn't occur in 35 interactions; watch for owner reports.
3. Add an EditMode test for the leader-by-last-slot lookup, and an allocation guard for the gate.
4. Owner's omeg00 save sphere with the walker (not reached by dev saves).
5. Save screen with the walker open was not shown live (sphere self-test confirms through windows but GameMenu never opened in the reviewer's run).

## Owner check
In a build: pick a walking model, touch a save sphere — the walker should stay through the sphere window and the save screen. Talks, chests, shops and signposts should keep the walker; story scenes should hand back to the game's model. Worth trying: the Omega Ruins save sphere from the original report, and any story scene that starts without a camera cut or fade (known gap above).

## New stills
- .scratch/xleft/sphere-1-touch.png (post-fix retake 4, stamp 20261218-162928-2280588: Yuna in wedding dress from behind in Besaid village, temple ahead, sphere window text legible at the bottom — "I heard the Sin toxin got to you. Took your memory, eh?")
- .scratch/xleft/sphere-3-end.png (same stamp, event over: same spot, still Yuna, no window)
