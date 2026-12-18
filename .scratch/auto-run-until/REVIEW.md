land with follow-ups
reviewed head 371325d00

# B524 auto-run-until review (muse-ember, review-and-fix)

## Findings

1. **Cutscene labelled "Running…" (lead finding, confirmed by code).** The driver
   already holds its stick still while messages are up (`Messages.Count == 0` in
   its control gate, LateUpdate order 145 before the next GameHost poll), so it
   never steered through the bika00 dialogue. But the host had no scripted-scene
   fact: PollLoop treated dialogue beats as lost-control (900-update grace) or
   left the run active while Control happened to be true, and autorun.lua only
   refreshed on events, so the window kept saying "Running…" through the scene.
   The brief says a cutscene ends a run at once. This was the class bug, not a
   one-room case: talk, chests and scripted beats all run through Messages.
2. **Lost control was invisible.** A short lost-control pause neither ended the
   run (grace) nor told any mod or the window it was paused — hence the early
   "Stopped: no player control" stills (pre-grace build) and the general
   "Running…" lie. The pause state was not tracked anywhere.
3. **Stale grace timestamp across runs.** `_loopNoControlSince` was never reset
   by EndLoop/StopApi51, and PollLoop early-returned on a null owner without
   clearing it. A run ended by menu while armed would bequeath its timestamp:
   the next run's first lost control could be measured against the previous
   run's loss and end instantly. Same class as the early-stop stills.
4. **No planner tests.** The ring/leg planner lived inside the driver; the leg
   fallback (never run live) had no proof at all.
5. **Two toasts cut** ("…is running the loop", "the loop is not yours to stop…").

Control matrix audited by code:
| Situation | Driver | Host (after fix) |
|---|---|---|
| Talk / chest / scripted beat (messages up) | stick held (gate) | **ends at once, "cutscene"** |
| Movie/FMV | pauses | ends, "menu" |
| Esc PC menu / game menu / save sphere / name entry | pauses | ends, "menu" (Lua menu_open also stops own) |
| Room change | Idle at once | ends, "room change" (Lua room_enter too) |
| Battle start/return | pauses, keeps ring | pauses, reports paused/resumed, resumes |
| Game over | pauses (battle) | flows via battle-end/load paths; no dedicated code (follow-up) |
| F4 off | unaffected (hosts no AutoBattle gate) | Lua autobattle_changed stops own loop + closes window (documented Lua-side job) |
| F7 look switch | unaffected | unaffected (correct: no control loss) |
| Short lost-control flicker (trigger zones) | pauses steering | pauses; reported after 30 updates; ends only past 900 |
| Player keys/stick/pad | ends run ("player took over") | — |

## Fixes (red test first: 6 new tests failed to compile/pass on lane head)

- `9c6a7d73e` — ModState.Scripted from Snapshot.Messages (ModRuntime Read +
  every-frame Tick); PollLoop ends "cutscene" at once and start() refuses
  "in a cutscene" inside one; LoopPaused reported via state().paused and
  paired loop_changed true,"paused"/"resumed" (30-update debounce for lost
  control, immediate for battle); grace timestamp reset in EndLoop/start/stop/
  null-owner paths and re-armed if Update goes backwards (load). autorun.lua
  status reads `loop.paused` ("Paused…") refreshed by loop_changed. Planner
  extracted unchanged to FieldLoopPlanner (public, like WalkMeshNav) with
  ring/leg tests. Refusals shortened to `"<owner> has the loop"`.
- `57c60ccb5` — toast-fit entries for the shortened refusals; docs/modding.md
  API 51 rows (paused field, cutscene/paused/resumed whys, refusal wording).
- `ffc8954d2` — fix two of my own new tests (log index; leg corridor narrowed
  to 20 so no 20-radius ring fits).
- `371325d00` — merge ffxu-dev (moved to c168aef0c; docs-only, clean).

Verified sound, no change: single-owner refusals and queued-event drain
(PollLoop / after load, outside mod calls); radius clamp; capture counts —
Lua compares `arena.captures[row+1] >= arena.max` where max = CaptureMax (10),
the same native Capture record B412/B452 feed, so Captured-all stops on the
count the game uses; driver exit margin (25u, points + paths) and consecutive
FindPath; stick released on Idle/PauseSteering/EndRun/OnDestroy (no held stick
after quit/load — order 145 zeroes before the next native poll).

## Checks

- `tools/unity.sh check` → "FFXU compile ok" (twice: pre/post merge).
- Filter (`.scratch/auto-run-until/filter.txt`):
  `AutoRunUntil|Modding|LuaApi|ModWindows|SmartAutobattle|CaptureFloat|AbilitiesUnlearn|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
  check-test-filter → selects all 6 touched classes. EditMode: **543 total,
  542 passed, 0 failed, 1 skipped** (AutoRunUntilTests 22/22 incl. 6 new:
  ScriptedSceneEndsLoopAtOnceWithCutsceneWhy, ShortLostControlJustPauses…,
  GraceTimestampDoesNotCarryIntoTheNextRun, WindowShowsPausedWhileControlIsLost,
  PlannerPlansARingOnOpenFloorClearOfExits, PlannerFallsBackToALegWhenNoRingFits).
- Live rerun after fixes (player rebuilt, synced): x-boss headless devsave 62
  stamp 20261218-114801-2888463 **PASS** path=57 maxR=49 menuStopped=true
  (f4Stopped=False — the lane's known hollow leg, EditMode proves F4-off);
  ring radius 20 on bika00. x-left windowed stamp 20261218-115103-2993691
  **PASS** path=55 maxR=49. Both boxes cleaned (298M each). Owner PIDs untouched.
  (My x-left run used the self-test without --auto-run-clip, so clipFrames=0;
  stills below are from it. The lane's earlier clip evidence stands.)
- `git diff --name-only ffxu-dev...HEAD`: no picture/frame/clip/dump.

## Implementer quality (muse-ember)

Strong lane overall: host-owned single-owner API with queued events drained
outside mod calls, driver gates copied from click-to-move, honest REPORT with
known limits. Deductions: the scripted-scene class was missed end-to-end (the
900 grace papered over it while the label lied), the grace timestamp leaked
across runs, and the planner was untestable inside the driver — the exact
reason the leg fallback "never run live" also had no other proof. Event-only
Lua with no paused state made "Paused" unrepresentable. All fixed above.

## Follow-ups

- Live proof still missing (same list as REPORT, unchanged): Captured-all stop
  live, battle pause/resume live (sawBattle=False both reruns), leg fallback
  live, devsave 62 is bika00/map 129 not owner bika03/map 138, F4-off self-test
  leg hollow. EditMode pins cover all of these except leg steering live.
- Game-over has no dedicated loop end (flows through battle/load paths) —
  worth one explicit check if a game-over-under-run is ever reachable.
- B523 reconciliation (expected, trivial): lane B523 touches main.lua (+3
  lines here), mod.toml (api 51, version 1.2.0 here) and docs/modding.md;
  B523 also bumps API. On whichever lands second: reconcile CurrentApi/mod.toml
  to the higher number, keep both mods' Lua (lib/autorun.lua untouched by
  B523's rules/std files), and merge the docs API tables. My shortened refusal
  strings are in docs/modding.md API 51 rows — if B523 predates them, take
  `"<owner> has the loop"` / `"in a cutscene"` wording there too.

## Owner check paragraph

Bikanel desert, F4 on, open Auto-run Until, Start with None: Tidus runs loops
and fights. Open a menu or walk off: it stops and says so. Talk to someone: it
never steers through the scene — the run stops ("Stopped: cutscene") and the
window stops claiming "Running…"; a short loss of control (crossing a trigger
zone) shows "Paused…" instead and resumes by itself.

New stills: .scratch/auto-run-until/review-evidence/window_rem.png,
menu_rem.png, f4off_rem.png (x-left stamp 20261218-115103-2993691).
