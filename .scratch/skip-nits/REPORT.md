ready 7a6e998f

**1. Cutscene skip nits** (51d85454, 50988e27)
- A hand-picked ×8 did not stay: `Cancel` restored the old speed whatever the player chose since. `NoteHandSpeed` marks it and `Cancel` keeps it (`CutsceneSkip.cs:156,325,338`).
- Unfocused, ×8 ran on with no taps: the hold now freezes taps and clock (`CutsceneSkip.cs:161,346`), with the notice `PauseView.cs:116,672`. Four tests, `AHandPicked…` and `AnUnfocused…`.
- Follow-up (lead): `ProgressKey` hashed `World.EventFrame`, so the 10 s stall could not fire in a ticking tutorial. Now text bytes, `Picked`, `World.Event`; `EventFrame` only with no window open (`:374,380,416`); the stall test advances `EventFrame`, `ProgressKeyIsTheTutorialStateNotAClock` pins it.

**2. klyt00 set-up cost**
- The rules add nothing reproducible. On/off, one player, first room, ms: klyt00 44.2/41.5, bsil00 39.5/49.0, kino02 27.6/34.5, mihn00 47.6/48.9, nagi01 26.8/37.5 (first player +0.9/−2.3/+4.0/+9.7/−5.5). The +13-23 ms of the B100 note did not reproduce.
- The mesh read left the main thread, every room (`FoliageMeshCopy.cs:53,92,146`, `FoliageRuntime.cs:1730,1755,1191`); the live check caught a `baseVertex` fault (f78ef9aa).
- Old → new player, single runs: 43.6/36.8/44.8/63.5/30.0 → 39.1/39.0/32.3/49.3/29.6. Same player, main against worker read, three interleaved rounds: the read step 8.9/3.2/4.7/15.0/2.5 → 1.5/1.6/1.5/1.7/1.6, the five rooms' set-up 222.0 → 208.9. One room varies 3-10 ms a run; the total is the weaker number.
- 7-13 ms a room lies outside the timed steps (reveal frame 2.6-3.6, wait frames 1.2-5.4), probably other room-load work: not the collector (nagi01: 0 stops, 7.3 ms), not the release (0.5-1.8 ms), older than this lane. Follow-up: time those frames.
- Arrival is unchanged (klyt00 626-746 ms after, 641 before).

**Checks on 7a6e998f** (ffxu-dev e5452066 merged; native rebuilt): `tools/unity.sh check` ok; `tools/unity.sh test EditMode "CutsceneSkip|Speed|Flora|Foliage|GcPauseWatch"` 161/161; live mesh check 209 meshes, 0 differ; census hashes equal; foliage self-test 5/5; cutscene self-test PASS; `tools/xleft.sh sweep 7 15 27` 3/3 exact. Steady state (klyt00, rules off, before → after): main-work 2.52 → 2.49 ms (p95 5.08 → 4.95), render 0.96 → 0.95 (1.47 → 1.45), GPU 2.95 → 2.92 (4.11 → 4.13).

**Owner check**: 1. Skip a scene and pick ×8 by hand meanwhile: ×8 stays when it ends. 2. Skip a scene and leave the window: "Skipping… waits while the window is unfocused", and it resumes on return. Rooms: nothing to try.

Known not to work: nothing. **Other lanes**: `CloisterView.cs:255`, `MinigameSpeed.cs:53` restore by value: a speed picked by hand is lost there too. My 17:16 native rebuild may have hit release 123's native tests.

Evidence: `.scratch/skip-nits/` (`editmode-diag.log`, `build-diag.log`, `sweep-final4.log`, `runs/`).
