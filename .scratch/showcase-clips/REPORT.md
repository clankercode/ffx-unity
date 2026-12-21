ready 8812c315a

# B588 showcase-clips — REPORT

## Shots

Masters in `/data/progress/ffxu/showcase/<NN>-<slug>/` (H.264 CRF 14, AAC 256k, poster, NOTES.txt); previews
(CRF 23) in the gallery http://x-boss:10435/ffxu/showcase/index.html. Every published take passed check_take.py
and was looked at on a 1 fps sheet first (`takes/<take>/LOOKED`).

| NN | slug | res | s | camera | audio | take | status |
|---|---|---|---|---|---|---|---|
| 01 | besaid-beach-vista | 2560×1440 | 12 | third-person follows a 60-unit walk onto the shore | lockstep | r2 | published (r1 replaced) |
| 02 | look-switch-besaid | 2560×1440 | 14 | free push, F7 at 5/10 s | real-time take | batch 1 | published |
| 03 | kilika-sunset-docks | 2560×1440 | 12 | eased path out over the sunset water | lockstep | r2 | published (r1 replaced) |
| 04 | kilika-flora-wind | 2560×1440 | 12 | free push | real-time take | batch 1 | published |
| 05 | kilika-temple-fire | 2560×1440 | 10 | free orbit | real-time take | batch 1 | published |
| 06 | ab-kilika-woods | 2560×1440 | 12 | game camera, Classic at 6 s | lockstep | r1 | published |
| 08 | macalania-woods | 2560×1440 | 12 | rising crane | lockstep | r1 | published |
| 16 | free-camera-fly | 2560×1440 | 14 | Thunder Plains long push and turn | lockstep | r2 | published |
| 07 | moonflow-fog | 2560×1440 | 12 | third-person follow up the genk16 forest road (devsave 47, jump 97,0, no encounters), 100-unit pre-walk | lockstep | r4 | published (r3 replaced: its low branch filled the frame 1.8-2.5 s; r1-r2 rejected at the look) |
| 09 | macalania-lake-ice | 2560×1440 | 10 | third-person follow, 40-unit walk then a held stick through the ice canyon (302 units) | lockstep | r3 | published (r1 left the room, r2 dark sphere close-up) |
| 10 | farplane-pyreflies | 2560×1440 | 12 | game camera at the foot of the Farplane stairway (devsave 49, jump 257,0) | lockstep | r2 | published (r1 painted room, rejected) |
| 11 | underwater-baaj | 2560×1440 | 12 | game battle camera, devsave 7 battle 67,0,0, boost noenc,super, auto, clean | lockstep | r3, **r4** | r4 PUBLISHED: r3 had a green dotted turn ring over the active battler (follow-up (e)); named by --showcase-fx-list uv/tech = technique 2 on bat_eff 15456_19, UVs in the atlas row v 0.501-0.530 (bubbles on that texture stop at v 0.500, sparks start at 0.594); hidden under --showcase-clean (baf623dd1, ShowcaseMath.IsTurnRing + test). r3 frame 360 has it, r4 frame 360 and all 1 fps frames do not. The lead's a1c6a8a85 near-camera FloraUnderwater mote is a separate thing (not seen in r4's frames) |
| 12 | shadows-ssao-kilika | 2560×1440 | 12 | low eased free-camera orbit (42,16, yaw 95-110) after a 15-unit walk up the Kilika woods path (devsave 15) | lockstep | **r2** | r2 PUBLISHED (replaces 12-shadows-ssao-luca r1, whose master and preview are deleted): dappled sun on the paving, clear contact shadows under Tidus and Wakka, AO at the tree base and undergrowth, no sphere; gap 173.7 ms. r1 (yaw 110-125) REJECTED: blue sky gap top right from mid-clip |
| 13 | hd-models-closeup | 2560×1440 | 12 | close free orbit round Tidus, Kilika docks at sunset (devsave 13), 205-250° r18 h9 look-up 13 | lockstep | r1-r4, **r5** | r5 PUBLISHED: no dock post or crate in any frame, headroom above his hair; backlit as the sun sets behind him, turns to his lit face, torches enter right from 6 s; gap 80.5 ms. Scouts: s13d (r24 240-320°: the post slides to centre, the lead's 'continue the arc' fails), s13e (r24 full circle: post or crates in front for most of the turn), s13f (r18 205-250°: clean, hair touched the top at look-up 11). r4 (r24: post sharp in the right sixth, lead's look) replaced; r1 (his back), r2 (crate + post), r3 (post to 5 s, head cut) REJECTED |
| 14 | third-person-walk | 2560×1440 | 12 | third-person follow up the Besaid hillside (devsave 10, map 67), boom 0.55 (`--showcase-zoom`), 40-unit pre-walk | lockstep | r1-r3 | r1 REJECTED (boom far back, sphere in frame, stopped at 5.9 s); r2 REJECTED: check PASS but the running stick (0,0.5) reached the exit margin in 4.25 s (let go at frame 255, 24.7 units from an exit) and he stands still 4.25-12 s; r3 = the same at a walking stick (0,0.4), queued. Scouts s14b (boom 0.7) and s14c (0.55, picked); r3 REJECTED: stick 0,0.4 still runs (~19 units/s), let go at frame 316 (5.3 s), 24.7 units from an exit; s14d (0.3) and s14e (0.22) moved 0 units. Cause, from the code: FFXU passes the stick linearly (GameInput.StickAxis, native forwards XInput unchanged); the game maps it to byte 128+trunc(127a) and treats an offset <= 48 (a <= 0.378) as zero, with speed linear above that from 0.38 of a run (ff33 analog-steering research), so no stick value walks. Fallback: r4 = s14c's framing (stick 0.5, 15-unit pre-walk, ran 78.6 units, never near an exit) at 8 s instead of 12, queued  r4 PUBLISHED (8 s fallback, s14c framing): runs 78.6 units in 8 s, no stop or exit; sphere at the right edge 0-3 s |
| 15 | first-person-walk | 2560×1440 | 10 | first-person walk up the Moonflow forest road (devsave 47, jump 97,0), stick 0,0.45 | lockstep | r1 | published: eye level, dappled sun on the dirt road, no party or HUD in frame; walked 60.2 units, pace 300/300, audio gap 78.9 ms |
| 17 | battle-garuda | 2560×1440 | 16 | game battle camera, auto-battle; Sinspawn Geneaux, Kilika woods (devsave 15, battle 11,0,0) | lockstep | r3 published | r1 REJECTED: tutorial Garuda (intro, Wakka lines), badge in frame; r2 REJECTED: no boss bar (the boss-bars mod needs --mods), camera mostly behind the shell; r3 LOOKED (--mods): boss bar with tentacle sub-bars all 16 s, party panel, damage numbers, no badge |
| 18 | battle-speed-x1-x4 | 2560×1440 | 15 | devsave 7 battle 6,0,0 (Water Flan, Besaid road), x1 then x2 at 5 s, x4 at 10 s | lockstep | r1 (earlier failed run not kept) | published: 30/60/120 updates/s steady, pace 1048/1048, no badge; first run failed "off pace" (fixed by 13dcc0ba5); check_take.py frames.csv rule now allows 2 updates a frame from a timed x4 on; caption gives the switch times (x2 at 5 s, x4 at 10 s) for edit labels: the only on-screen speed sign is the booster badge, which clips hide (it also lists the capture aids No encounters / Auto battle) |
| 19 | battle-drops-3d | 2560×1440 | 20 | game battle camera, auto-battle; Mushroom Rock Road (devsave 79, battle 24,0,5), the fight runs 24 s off camera (`--showcase-wait=24`) | lockstep | r1-r4, **r5** | r5 PUBLISHED: Auron's overkill on the last fiend and pyreflies 0-6 s, then the results screen: +270 gil, Ability Sphere ×6, the Flametongue turning as a 3D model in its tray (crops at 12/15/18 s). r1 devsave 7 no win; r2 Luca Garuda no win in 22 s; r3 `--battle-win` is END_FORCED=2 and skips the results screen; r4 right fight, 2 of 3 dead at 22 s |
| 20 | battle-mouse-menu | 2560×1440 | 12 | game battle camera, Thunder Plains (devsave 12, battle 34,0,0: Larva + Gold Element), `--showcase-wait=6` | lockstep | **r1** | PUBLISHED: the pointer glides Attack, Special, Item, back to Attack, clicks; the Larva gets its target outline, a click, Tidus strikes (234, Immune); gap 90.3 ms. SHOTS.md said "Mi'ihen": the log's battle map is btlmap/kami/kami00_a, caption fixed. An earlier run (wait 3) failed the audio gate in the battle-entry transition |
| 22 | ragdoll-kill | 2560×1440 | 12 | Mi'ihen battle 57,0,1 (devsave 82), auto, clean, `--showcase-wait=6`; party with Rikku after B589 | lockstep | r1, **r2** | r2 PUBLISHED (replaces r1): opens straight on the mech fiend's ragdoll and pyrefly trails, Rikku in the party, Tidus slash and Lulu cactuar close-ups, horned bone fiend close-up at the end; gap 97.0 ms. Two retakes at wait 3 failed the gate (322, 327 ms): the clip began inside the battle-entry shatter, room load and HD model build; wait 6 starts after them. r1 (Rikku in reserve, wide camera) replaced |
| 23 | esc-menu | 2560×1440 | 12 | game camera, Kilika docks at sunset (devsave 13), Escape then pointer glides | lockstep | **r1** | PUBLISHED: FFXU's Paused menu over the blurred scene, the pointer glides Saves, Special features, Settings, the click opens Settings > Display; gap 97.0 ms. Nit: a second lighter row (Change parameters) shows at 1 s before the pointer enters (hover state from the parked pointer) |
| 26 | room-map-fog | 2560×1440 | 12 | game camera, Kilika woods (devsave 15), `--minimap=on`, M at 2.5 s | lockstep | **r1** | PUBLISHED: minimap top right, then the room map over the held game (paths, both exits, sphere, party marker); gap 169.4 ms. No fog shows (the woods are already explored on this save), so the caption does not claim it; the map is static for its last 4 s |
| 31 | uw-thunder-plains | 3440×1440 | 12 | free camera, slow eased push and turn past the lightning tower (devsave 51) | lockstep | **r2** | PUBLISHED: night fog, white and red bolts across the wide sky at 0-1, 8 and 11 s |
| 32 | uw-calm-lands | 3440×1440 | 12 | free camera, eased quarter orbit at the auto radius (181.6) from Rin's agency out over the plain (devsave 82, jump 223,0) | lockstep | **r2** | PUBLISHED: no draw or fog cut; r1 rejected |
| 33 | uw-gagazet | 3440×1440 | 12 | free camera orbit 200,80 yaw 65-100 over the Gagazet trail (devsave 91, jump 244,0) | lockstep | r1, r2 | NOT PUBLISHED (see "Shot 33" below). r1 (devsave 90) REJECTED: closed trail between rock walls; r2 (wait 10) passes the gate (126 ms) but a black near rock spire sweeps across the right third at 7.5-8.4 s, REJECTED |
| 35 | wedding-train | 2560×1440 | 12 | free camera, slow eased orbit round Yuna on the airship bridge (devsave 107), walk-model mod yuna-wedding | lockstep | **r1** | PUBLISHED: the HD train drapes and pools on the deck 0-8 s; last 4 s the train is behind her and Wakka's back fills the left third; gap 99.7 ms. Caption first said "Bevelle wedding": fixed to the airship bridge |

Scouts for 12-15 (720p, 6 s, `takes/s1*`): s12a devsave 24 never gives control (cutscene save); s12b devsave 26 = Luca sea-front square at dusk (map 88), standing; s13a devsave 13 orbit = Kilika docks at sunset (map 43), good light, Tidus small at radius 55 (take at ~30); s14a devsave 10 = Besaid hillside (map 67), stick barely moves him, save sphere in frame (pre-walk 20+ up the path); s15a devsave 15 = jungle path with the party ahead (map 18), the walk runs into the party and the game cuts to a Lulu close-up (event trigger: walk the other way or another save). s15b (stick 0,-0.6): the walk let go after 29 units (25 from an exit) and Wakka, following, fills the right third of the first-person frame from 1 s; shot 15 needs a longer open path or a solo save. s15c (Macalania woods, devsave 55, map 221): not first person at all: a story event takes control about 1 s in ("First person gives way to the game's camera: no leader", c003 Wakka and others load), so the frames are the game's scene cameras with Wakka and Auron; leader moved 0.0 units. s15d (Moonflow forest road genk16, devsave 47 + jump 97,0, 60-unit pre-walk, stick 0,0.45) PICKED: eye-level winding road, no party in frame, leader moved 199.8 units in 8 s with no let-go; full take 15-r1 queued after 14-r3.

Shot 22 (ragdolls): r1 fought without Rikku while HD Rikku's KO ragdoll was broken (B589); r2, after B589
landed, has her in the party (`--party=00060504ff010302`).

### Shots not published

- **21, 24, 28, 29, 30:** not scouted. The time went to the retake gate (each re-shoot waits for a quiet x-left)
  and to the UI shots, which needed scripted pointer actions first.
- **25 (airship map):** dropped (lead). Devsave 108 is the deck; the navmap opens only after a talk to Cid.
- **27 (3D room graph):** not shot; see "Launcher keys in lockstep" below.
- **33 (Gagazet, 21:9):** dropped after the last try (lead's rule), see "Shot 33" below.
- **34 (FSR 3 movie):** realtime capture cannot hold 60 fps (see Limits).

### Shot 33: Gagazet slow window (lead asked for this note)

- Push takes from the game camera (s33e-s33l) failed the audio gate or showed a slow window: updates 181-190 of the
  clip (t 3.0-6.7 s) ran long, worst frame gap 500 ms, audio gap 475.7 ms.
- The hitch log names the game's CPU field-particle draw (`yiCallFieldParticle` → `pppDrawShapeCameraDisPos`) in
  mtgz01. The camera barely moves in that window, so it is a timed emitter burst, not emitters entering the
  frustum. Lead put a BACKLOG item on mtgz01's field-particle draw cost.
- r2 with `--showcase-wait=10` starts after the burst and passes (126 ms), but its orbit passes behind a near rock
  spire: a black wedge across the right third at 7.5-8.4 s. That was the agreed last try.
- A yaw 65-85 retake (r35.sh) was approved and then withdrawn by the lead once the lane was ready. Its run was
  stopped by PID before any frames were kept, and x-left was cleaned again. 33 stays dropped.

## Tooling commits

- d2563ba84 showcase capture mode (q97/png frames, wav, path camera)
- 69fdbbe32 lockstep clip clock, pace check, audio take
- c99302187 lockstep audio pulled per frame, pre-clip walk
- f3f5fcef0 walk waits for control, leader-only distance
- b9c995e61 idle loop driver clears only its own stick (B524 class bug)
- 4b3335cdc walk waits for room holds, times game updates
- 145f0ff97 walkers wait for the game to run; cap fails (five self-test walkers + AutoRunUntil stickFree)
- (review 018831382, fix 4a5400250: game-running count restarts after a load; landed on ffxu-dev 4b921db51)
- 70e141247 --showcase-boost (game boosters held: no encounters, supercharge, auto-battle)
- 30a6efb17 --showcase-fx-list (names every effect draw at chosen clip frames)
- 6cb1cbde1 walks let go short of exits (MapExit.KeepClear shared with FieldLoopPlanner); fail names its cause
  (delta review asked)
- baf623dd1 clean mode hides the battle turn ring (fx-list uv/tech/rgba; IsTurnRing test)
- 030d939d9 --showcase-zoom=Z sets the third camera's boom for a clip (0.45..10, not saved; ParseZoom test; filtered EditMode 163/163)
- 13dcc0ba5 booster badge hidden while a clip runs (BoosterView.ShowcaseHide); a clip with timed speed changes is judged on what each frame owed (ShowcaseMath.PaceHoldsOwed; 2 tests; compile + filtered EditMode exit 0)

## Bugs found

- Gallery dropped retakes 07, 09-13 (04:1x fix): they were published with an empty GROUP and a plain NOTES_ARG, and
  build_gallery.py lists shots by group, so the page showed 8 shots, not 14. Republished all six with group +
  "title | scene | notes"; publish.sh now refuses an unknown group or a non-pipe note; long captions wrap (≤120).
- **Every scripted stick was zeroed since B524.** `FieldLoopDriver.Idle` wrote `GameInput.SyntheticStick = 0`
  every LateUpdate, so any walker that set the stick from a coroutine lost it before the game polled. Fixed in
  b9c995e61: the driver remembers whether it steered (`_steered`) and only `ReleaseStick()`s its own stick.
  Live before/after, WalkModelSelfTest wall (devsave 67, x-left): up 0.0 → 91.0 units, right 0.0 → 4.2,
  down 0.0 → 106.5, left 0.0 → 33.5; FAIL "never moved 2 units going up" → PASS. Full list:
  `.scratch/showcase-clips/class-walkers.md`.
- **Reveal and load holds stop the game right after control returns.** A walk started on `PlayerControl` fell on
  a paused game for up to a few seconds. Shared gate `WarpWait.HoldsClear` + `WarpWait.GameRunning` (3 advancing
  updates), and `WarpWait.UntilGameRunning(host, onCap)` whose cap must fail the caller (source-scan test).
- **SHOTS.md devsaves were wrong for several places:** 51 is the Thunder Plains (not the Moonflow), 96 is a painted
  backdrop, 6 is Besaid's shore (not underwater; 104 is Baaj), 22 is indoors, 47 is djyt01 (Djose, not the
  Moonflow: the Moonflow is reached by `--showcase-jump=105,0` genk01 or `99,0` genk00), 50 is a painted
  pink-shell room. The brief's "save 210" for the Farplane was an owner save, not a developer save (developer saves
  are 1-110): refused; the Farplane is reached from devsave 49 + `--showcase-jump=257,0` (ikai01) or devsave 51 +
  `193,0`.
- **A held stick walked out of the room.** Scouts s07b and s09b walked backward into an exit mid-clip; the room
  load stalled the lockstep steps and the pull, and the take failed its sync gate (right, but late and confusing).
  Fixed in the tooling (see Decisions, the walk's exit stop): the pre-walk and every clip `stick=` action let go
  within 25 units of an exit line they are walking toward. The failure message now also names the cause ("late
  steps", "off pace", "audio not in step") instead of always "short".
- **Random battles and game overs end clips.** 07-r3 (genk16 forest road) walked 21.9 units, then a random
  encounter started mid-clip: the battle swirl stalled the lockstep pull (audio_retries 1, gap 338 ms) and the take
  failed its sync gate. 11-r3 (devsave 7, battle 67,0,0 under water) lost the staged battle at 6.8 s: game over.
  Fix: `--showcase-boost=noenc,super` taps the game's own boosters (F3 encounters, F2 supercharge) until its state
  reads no encounters / supercharge, and fails the clip if they never hold (test
  `BoostersReadAndTapUntilTheGameHoldsThem`).
- **A remote build replaces the run player mid-run** (`FFXU_UNITY_HOST=x-left` builds into the same folder the
  runs use). It survived once; rule kept: no build while takes run.

## Decisions

- **Lockstep clock.** The clip holds the game and steps 30 × speed updates per second of clip, one batch per
  captured frame (`Time.captureDeltaTime = 1/60`, `GameStateView.ClipAlpha` for the draw blend). Every frame is
  drawn at its own moment. A pace check fails the clip if the update count is not the clip's length of game time.
- **Route A audio (lead approved).** At ×1 the clip pulls the game's mix itself on the main thread, one
  frame's share (800 frames at 48 kHz) per captured frame. The native feeder only mixes while something pulls,
  and the time-stretch is bypassed at ×1, so the mixer moves with the frames. The queue's lead at clip start
  (less one update) is trimmed. The clip fails if any pull came up short, if pulls were more than 240 ms apart,
  or if there was an underrun. Other speeds, and `--showcase-audio-take`, use a separate real-time take after
  the frames. Movies use `--showcase-realtime`.
- **Game units.** Distances are game units, not metres. A character is about 18 units tall, and the game camera
  sits 80-100 units away.
- **`--showcase-walk=X,Y,S[,MAX]`: direction and distance.**
  - Direction: the left stick is held at X,Y through `GameInput.SyntheticStick`, camera-relative as a pad's stick
    is: Y=1 walks away from the game camera the save frames, Y=-1 toward it, X sideways. The shot picks it by
    looking at the room (a 720p scout take when the way out is not known).
  - Start: after `PlayerControl`, the leader drawn, and `WarpWait.GameRunning` (no load/reveal hold, game not
    paused, 3 advancing updates).
  - Distance: it stops at S seconds of game time (game updates / 30) or MAX units of the leader's horizontal
    movement (30 without MAX), whichever comes first. A wall-clock cap of 4 × S fails the clip if the walk is
    still short then (the game stopped). Under 1 unit fails ("the stick never reached the game"). A room change
    fails ("left the room (an exit)"), so a shot never walks through an exit silently.
  - Exit stop: before the walk the room's exit lines are read (`MapData.Exits`, as ClickToMove and the field
    loop do). The walk stops when the leader is within 25 units (the field loop's `ExitMargin`) of an exit line
    and nearer to it than where the walk began, so a walk that starts by a door and leaves it is not stopped.
    A clip's `stick=` action has the same stop every frame (the stick is let go, the clip goes on). Test:
    `AHeldStickLetsGoShortOfAnExitButWalksAwayFromOne`. A room change stays a failure for anything that still
    gets through (an exit the map data does not list).
  - The walk runs before the clip; the camera (free or third-person) is placed after it.
- **Stick under the free camera.** The free camera holds all input (`GameInput.HoldAll`). A clip may lift that
  hold only when all three hold:
  - it is a showcase run (`ShowcaseClip.WantedFor`: dev build and `--selftest-showcase=DIR`);
  - the camera is scripted;
  - the clip has `stick=` actions.

  The hold is restored when the clip ends. A normal launch never creates the clip. Test:
  `TheFreeCameraPassesTheStickOnlyInAShowcaseClip`.

## Retracted finding: "shot 33 picture upside down" (no bug)

- I reported Gagazet frames drawn upside down outside a room's seal and blamed B120's horizon fill. The lead briefed
  B591 horizon-fill-flip on it. That was wrong, and B591 is withdrawn.
- Cause: on Vulkan, FrameClip's raw frames are bottom-up. frames.csv's first line says so
  (`# rows from the top: False; Vulkan`), and encode.sh vflips them.
- Every "flipped" sample came from a run that failed the selftest gate (s33g, s33j, 22-r2, 33-r1). A failed run is
  never encoded, so I read its raw frames as they were. Every "upright" sample came from an encoded take (s33k, s33l).
- Proof: s33j's raw frames with a vflip are upright. The lead checked the same with raw/22-ragdoll-kill frame 59.
- **Pitfall:** never judge orientation from `raw/` frames. Look at the encoded take, or apply the vflip the csv line
  asks for. shot.sh takes its stills from the encoded mp4 for this reason.

## Launcher keys in lockstep (shot 27)

- 27-r1 pressed DownArrow through the debug launcher. In lockstep a `key=` action is held 6 captured frames, about
  0.32 s of real time, while the launcher's menu repeat (MenuRepeatState, real time) starts after 0.233 s. Every
  press repeated, the cursor wrapped, and Room graph never opened: 12 s of the Debug list. REJECTED.
- Not a game bug: a held key repeats as it should. A clip must reach menus that repeat on real time by pointer
  (rows take hover and click) or by a key tap shorter than the repeat delay.
- The Room graph row is below Room map, past the bottom of the launcher's scroll view at 720p and 1440p.
- Scouts s27c (720p, `wheel=-20`) and s27d (1440p, `wheel=-240`, pointer over the rows) did not scroll the list:
  Room map stays the last row shown. The clip's synthetic wheel does not reach the launcher's ScrollView (UI
  Toolkit takes its wheel from its own event system). Tools are frozen, so 27 is NOT SHOT. A fix would be a
  `choose=<entry id>` clip action (DebugLauncher.Choose, as RoomWarpSelfTest uses) or a short key tap.

## Audio gate under load

- Lockstep audio is pulled one frame's share per captured frame. A clip fails if two pulls are more than 240 ms apart.
- Passing takes show gaps of 80-225 ms.
- While a Unity editor build ran on x-left (Unity + 3 UnityShaderCompiler at 70-85% CPU each), every take failed:
  gaps of 275-490 ms.
  - Gagazet scouts s33g-s33j failed this way.
  - The 22 retake failed twice (322 and 327 ms), and the 33 push once.
  - This happened even with the 1-minute load under 6, because that average lags behind a build that just started.
- Fix in the run scripts (tools unchanged): each take waits for no Unity process on x-left AND load < 6 (r28.sh).
- A failed gate never makes a take. The published take stays until a retake passes and looks better.

## Incident: two runs overlapped (about 07:2x)

- Two of my runs (the s27c scout and the 20 retake) were launched in the background and I recorded the wrapper's PID, not
  the script's. The "wait for the previous run" check passed at once, so both ran for about a minute alongside the
  start of shot 35.
- I stopped them by exact PID (checked with `ps`) and deleted their run folders. Shot 35 still passed its gate, and no
  published take was affected.
- Fix: later runs are chained in one script, and each wait uses the script's own PID, checked with `ps` before waiting.

## Limits found

- **Realtime capture cannot hold 60 fps on x-left at any showcase size.** The 1080p movie scout s34c reached 32.3 fps
  (204 of 480 frames). 1440p reached 19.4, 720p 48.6. Lockstep needs a stepped game, and a movie is not one.
  Shot 34 (FSR 3 movie) is therefore not shot; recording the movie in the windowed player at its own speed with an
  external recorder would work.
- **Ultrawide (31-33, 3440×1440):** fine in lockstep. 31 and 32 are published. 32 uses `--showcase-orbit=auto`,
  whose radius is 1.3 × the game camera's distance (no fog or draw cut at 220).
- **UI shots need scripted pointer actions** (`mouse=`, `glide=`, `click=`, `key=`). The pointer is drawn into the
  frame (the cursor overlay). Coordinates are fractions of the frame, read off a scout sheet (`ui-coords.md`).
  - The debug launcher and the Esc menu dock on the side away from the pointer. Park the pointer first
    (`mouse=.9,.9` or `.70,.70`), or the panel swaps sides mid-shot.
  - Automated runs hide the room map unless `--minimap=on` (MapView `_automated`).
  - Glide nit (lead review of 2d576f3ac): a glide starts from the last `mouse=` point (`MouseAt(to)`), so the first
    glide of a clip does not move. Every take puts a `mouse=` action before its first glide.
- **Shot 25 (airship map) dropped.** Devsave 108 is the airship deck. The navmap opens only after a talk to Cid,
  which the scripted inputs cannot reach reliably (scout s25a).
- **Statics note (review):** `EffectDrawView.HideTurnRing` and `BoosterView.ShowcaseHide` are static flags. Only a
  showcase clip sets them (dev build + `--selftest-showcase`). They are cleared when the clip's frames end
  (ShowcaseClip.cs:566) and again in `Finish` (:905), which every PASS/FAIL path calls before the player quits. So a
  failed clip never leaves them set. A crashed player takes its statics with it. Checked by source-scan tests in
  ShowcaseClipTests (`ShowcaseHide = false` ≥2, `HideTurnRing = false` ≥2).

## Final checks (on 8812c315a, the ffxu-dev merge)

- `tools/unity.sh check` (x-left): FFXU compile ok.
- `tools/unity.sh test EditMode 'FrameClip|ShowcaseClip|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|SelfTestRates|AutoRunUntil|WarpWait'`: 170/170 passed, 0 failed.
- ffprobe of all 26 published masters: 2560x1440 (31, 32: 3440x1440), 60/1 fps, AAC audio present, 8-20 s.
- `tools/xleft.sh clean --all` on x-left (19 GB removed) and x-boss (empty); scout and failed raws deleted.
