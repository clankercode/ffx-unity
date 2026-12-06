ready 5f8edea7

# Lane B128 `selftest-stall`

One shared stall rule now covers all 48 self-tests (47 in `Runtime/SelfTests`, plus water): `SelfTestProgress`
reports a step and a motion value, fails after 5 s without either changing (`--selftest-stall=S` overrides),
allows per-step long waits, and leaves `--selftest-timeout` as the last resort. `Boot.IsSelfEndingArg` is the one
self-ending flag list; `FpsHud`, `GameHost` and `SetupDiscovery` call it, with the `--selftest-firstrun` exception
only where it is needed. The hidden `--selftest-plant-stall` proves the rule.

## Census (before: all ran to the overall timeout except the three with their own 5 s rule)

| Test(s) | Steps and motion; long limits | Before |
|---|---|---|
| AlBhed | line, game update; 5 s | own `StallSeconds` 5 s |
| AspectShots | stage, version; per-stage (90 s initial) | 90 s timeout |
| Background | stage, version; per-stage (60 s) | timeout |
| Bench | scene, game update; 30 s | timeout |
| Besaid | map/models, update; scene load/import 60 s, then 5 s | 180 s timeout |
| Boot | phase, update; developer save 30 s | timeout |
| ButtonPrompt | step, serial; boot 60 s, touch 15 s, others 30 s | own `StallSeconds` |
| CameraCull | where, version; boot 120 s | timeout |
| Controls | step, serial; boot 60 s | timeout |
| CutsceneSkip | step, state hash; 5 s | timeout |
| DevSaves | phase; 21/8/10 s (its 20/6/3 s checks report first) | timeout |
| Display | phase, frame count; resize 15 s | timeout |
| Effects | battle/beach phase; 30 s | timeout |
| FocusAudio | field 60 s; audio source/output counter 5 s | timeout |
| Formation | step, serial; boot 90 s | timeout |
| HostCost | stage, version; per-stage (60 s) | timeout |
| HotkeyCapture | step, serial; boot 60 s, per-step | timeout |
| LoadHold | step, motion; per-step (60 s) | timeout |
| Media | audio frames 5 s; movie frame 60–1200 s, movie phases 30 s | timeout |
| MenuOver | phase; boot 60, choice 30, menu/toast 10, saves 15 s | timeout |
| MessageFade | phase, version; 5 s | timeout |
| ModelDetail | phase, motion; 5 s | timeout |
| MovieClose | movie wait 240 s; movie/frame max(30, unfocus+10) s | timeout |
| MsgSkip | phase; ready 150, warp 60, talk/open 10, dialogue 120, verify/post 30 s | timeout |
| NameEntry | step, hash; special steps 12 s | timeout |
| OpsCamerasQuick, OpsCameras, OpsLayout | where, version; boot 120 s | timeout |
| PcMenuBench | step, frame count; cold room map 15 s | timeout |
| Pickup | phase, motion; boot 60 s | timeout |
| PopIn | stage, version; per-stage (60 s) | timeout |
| Pose | phase, game update; 5 s | timeout |
| Ragdoll | step, motion; 5 s | timeout |
| Resize | stage, version; per-stage (60 s) | timeout |
| ResultsLoadFlash | field 60, battle update 12, room change 30 s | timeout |
| ResumeControl | field 60 s | timeout |
| RoomAnim | stage, version; per-stage (60 s) | timeout |
| SaveGuard | phase; per-phase `StallLimit` | 420 s timeout |
| SavesMenu | elapsed phase; per-phase (5 s menu, 150 s field, 25 s play, 135 s quit) | 420 s timeout |
| Save | phase; boot/title 30, loaded 15, other 10 s | 85 s deadline |
| Shop | boot 30, field 60, warp 16 s; step/serial 5 s | 280 s timeout |
| SkipFmv | settings 60, movie start 25, movie frames 5 s | timeout |
| SkyToggle | what, serial; 5 s | timeout |
| SphereGrid | phase/update and walk best-distance; 5 s | timeout |
| TitleReload | phase; 15–90 s per phase | timeout |
| TutorialText | step, game update; 5 s | timeout |
| UiSelfTest | phase/page/parameter; Ux 5 s (6 s phases 4/13/14), menu 15 s, battle 20–30 s, loads 60 s | Ux own 5 s; menu/battle/title/speed 100 s timeout |
| Water | stage, version; reach 120 s, other stages per-stage/default | timeout |

## Results

- Full EditMode: **1911 total, 1904 passed, 0 failed, 7 skipped**. `SelfTestProgressTests` 11/11; flag/FPS/setup
  tests 50/50. `tools/unity.sh check` and `tools/unity.sh build linux64` pass.
- x-boss hidden: battle **PASS 22 s**, water **PASS 22 s**, menu **PASS 16 s**, O'aka item shop **PASS 24 s**;
  x-left O'aka weapon shop **PASS** (both looks). Planted stall: exit 1 after **5 s** with
  `PlantedStall stalled for 5 s in step planted: waiting for the planted stall to clear`; `--selftest-stall=1`
  fails after **1 s**.
- `--selftest-ux` **FAIL** at phase 2 in 20 s: pointer/click injection never moves the save-sphere choice cursor.
  This is the known pre-existing environment issue (BACKLOG B98), reproduced headless and windowed on x-left and
  hidden on x-boss; the old `UxStalled` had the same 5 s condition. It now reports in 5 s instead of the 100 s
  timeout.
- Release matrix on the final SHA: cameras, smoke, overdrive, walk, menu-open all **PASS** (208/67/31/19/19 s).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, exact map/update matches; mean RGB 9.249/6.896/6.667. The first
  post-migration sweep caught save 27 at the 5 s Besaid load; adding the 60 s scene-load limit made it pass in
  20.9 s.
- Both boxes' lane run folders and players removed.

[STEERING steer-5a17c6f5-bf8d-4eef-953e-3e2904d67cf1: committed the helper, flag list, and self-test batches after checks; verified EditMode, build, live checks, release matrix, and the exact sweep]