ready 25dee3e86

# B240 hall-talk-all: report

Built: talk-all logs every walk, counts a talk only on arrival, and reaches c005 by an order rule that holds in any
room; the camera self-test's window line says where a frame's work goes. The runs used player `db43e8b21`; HEAD adds
one stamp-only commit (the cloth's `write` now starts after the job; below it is the logged value minus the job).
Logs: `.scratch/hall-talk-all/logs/hall-v5-{third,first}.{log,out}`.

## Walk log: findings
- **(9, -115).** The game hands the control back for three event frames between two parts of the event. A walk started
  then stops at once (`ControlLost`, 0.0 s). B239 counted its Confirm. Now a talk counts only when the walker confirmed
  or the stick walk arrived in range; the character stays un-talked (three of the last six runs).
- **(-9, -64).** The path's first corners lie 3.4–4.3 units from Auron (c006), inside the 8.5-unit circle the game keeps
  about a standing character. The walker steers at the corner round and round: 15 s, `Stuck` never fires, 2 units net.
- **Final runs.** No walk stuck. c005 is reached from beside c003, (21, -110): 1.8 s, 78 units, confirmed.
  `PRO_us.webm` opens at 123.8 s (Third run) and 134.3 s (First run).

## Order rule (`NextTalkTarget`)
1. A failed walk (15 s, or under 1 s ended by the walker itself) is made again only over a clear path and from more
   than 15 units from where it ended; farthest first.
2. Else the farthest un-talked character over a clear path: no path corner within `AvoidRadius` (9.5) of a standing
   character that is not the target.
3. No clear path: a talked-to character beside whom (the first path point in its talk range) an un-talked one's path is
   clear; the nearest that leads to the farthest, each once.
4. Else the farthest un-talked all the same (never failed first); standing by a failed walk's end, first away to a
   talked-to character. talk-all never stands still while somebody is un-talked.

## The table
x-left, ×1, windowed 1861x1024, other players 0.8% of the GPU in both runs. Mean / p95 / p99 (worst frame), ms.

| run | camera | scene frames | work | render | GPU | own − Game, work mean / p95 |
|---|---|---|---|---|---|---|
| third | Game | 3310 | 5.51 / 9.37 / 10.50 (58.7) | 1.12 / 1.41 / 1.59 (4.8) | 4.68 / 5.35 / 5.68 (7.1) | |
| | Third | 907 | 7.00 / 10.01 / 10.63 (13.0) | 1.22 / 1.52 / 1.83 (2.8) | 4.80 / 5.28 / 5.54 (5.7) | +1.49 / +0.64: mean over |
| first | Game | 3035 | 5.35 / 8.99 / 10.09 (33.7) | 1.11 / 1.41 / 1.61 (2.4) | 4.66 / 5.31 / 5.43 (7.0) | |
| | First | 1652 | 6.28 / 9.72 / 11.33 (18.9) | 1.20 / 1.51 / 1.86 (2.8) | 4.20 / 4.89 / 5.29 (6.0) | +0.93 / +0.73: within |

Like for like: a window is about 2 s (120 frames) that one camera drew. Consecutive windows in a 3D scene with the
game holding the control (control 100, scene frames above 0) form a segment; a segment counts when both cameras drew
windows in it. Means are frame-weighted; p95 and p99 are the means of the windows' own.

| run | camera | windows / frames | work | render | GPU | own − Game, work mean / p95 |
|---|---|---|---|---|---|---|
| third | Game | 14 / 1675 | 5.42 / 8.30 / 9.42 (58.7) | 1.11 / 1.40 / 1.54 | 4.60 / 4.91 / 5.11 | |
| | Third | 7 / 838 | 6.99 / 9.95 / 10.36 (13.0) | 1.21 / 1.54 / 1.72 | 4.80 / 5.15 / 5.17 | +1.57 / +1.65 |
| first | Game | 16 / 1918 | 5.34 / 8.45 / 9.16 (12.2) | 1.11 / 1.40 / 1.53 | 4.70 / 5.05 / 5.18 | |
| | First | 13 / 1558 | 6.31 / 9.15 / 10.19 (18.9) | 1.21 / 1.54 / 1.79 | 4.19 / 4.47 / 4.67 | +0.96 / +0.69 |

## Where Third's extra goes (like for like, ms a frame)
| run | camera | frame/late | render/frame | cloth | rest | actors shown |
|---|---|---|---|---|---|---|
| third | Game | 2.53 | 2.38 | 0.36 | 0.51 | 6.4 |
| | Third | 3.77 | 2.62 | 1.46 | 0.60 | 8.1 |
| first | Game | 2.47 | 2.37 | 0.37 | 0.51 | 6.8 |
| | First | 3.30 | 2.44 | 1.13 | 0.57 | 7.2 |

Third's +1.57 is `frame/late` +1.23, `render/frame` +0.24, rest +0.09. Inside `frame/late`, cloth is +1.10 and the
camera's own code +0.11. The cloth is B194's C# cloth for characters the game camera does not draw; under Game it
never runs. The cost follows what is ticked (about 0.1 ms a frame plus 18–20 µs a surface), not a dearer character.
One camera a frame under both; a release player keeps no draw, batch, setpass or triangle counters.

| camera | C# cloth a frame | cloth ms | pose | job | writes | upload |
|---|---|---|---|---|---|---|
| Game | 0 surfaces | 0.36 | 0 | 0 | 0 | 0.03 |
| Third | 55.3 surfaces, 2,521 vertices | 1.46 | 0.21 | 0.60 | 0.27 | 0.05 |
| First | 34.2 surfaces, 1,570 vertices | 1.13 | 0.15 | 0.44 | 0.17 | 0.04 |

No small general fix: the job is the solver itself (56% of Third's C# cloth), pose and writes are main-thread work per
surface. A cheaper solver or a distance rule changes how cloth moves: the owner's call.

## BACKLOG-ready
- **C# cloth under FFXU's own cameras** (B194, lane B240; x-left, player db43e8b21, Great Hall, like for like): Third
  costs +1.57 ms of main-thread work over Game (First +0.96); +1.10 (+0.76) of it is `ClothView.Tick`, 1.46 ms against
  0.36. The C# cloth steps 55 surfaces of 2,521 vertices a frame under Third (34 of 1,570 under First), 13–72 surfaces
  (one to 3,478 vertices) in the windows where the own camera draws people the game camera hides; where it draws none,
  cloth equals Game's. A surface costs 18–20 µs: job 11 (6 iterations a step), pose 4 (bone matrices read a surface at
  a time), writes 5. Directions: fewer iterations or a half-rate step far from the camera; bone matrices once a
  character; the texels written in the job. Third's mean was over 1 ms with three players (+1.67, +1.44, +1.48 ms);
  p95 +1.10, +0.69, +0.64.
- **The walker** (`ClickToMoveController`): a path corner within `AvoidRadius` (9.5) of a standing character that is
  not the target is never reached; the walker circles it and `Stuck` (1.1 s without 1.5 units of progress) never
  fires. Such a corner should count as passed, or stuck should mean no progress toward the corner. talk-all avoids the
  walk (`PathClear`).

## Changes
- `Runtime/SelfTests/CameraCutsceneSelfTest.cs`: `TalkCounts` :495, `RetryFromElsewhere` :499, `TriedSeconds` :504,
  `TalkFailed` :513, `NextTalkTarget` :537, `NextStone` :588, `EscapeStone` :619, `FailedNear` :643, `PathClear` :671,
  `StandingAt` :706, `StandingAlong` :721, `StoneLeads` :742, walk lines :886, :894, :938, failure rule :951, cameras
  a frame :1411, cloth :1427 and :1556, `FrameMarks` :1585.
- `Runtime/Effects/ClothView.cs`: cloth's parts :335–338, stamps :683, :730, :734, :806, upload :542, :569.
- `Runtime/Field/ClickToMove/ClickToMoveMath.cs:63`: `AvoidRadius` named.
- `Tests/EditMode/CameraCutsceneTests.cs`: :482, :496, :576, :635, :665, :718.
- `docs/dev-tools.md:98`.

## Checks
- `tools/unity.sh check`: `FFXU compile ok` (11 runs, last on HEAD's files).
- `tools/unity.sh test EditMode "Camera|BoxHold"`: 138/138, 140/140; with `Cloth`: 190 passed, 2 skipped, 0 failed
  (192) at db43e8b21 and on HEAD.
- `tools/unity.sh build linux64`: 8 builds, `Succeeded (0 errors)`. `python3 -I tools/check-privacy.py`: clean each time.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hall-talk-all SYNC=1 .scratch/hall-talk-all/table.sh -v5`: `hall-v5-third`
  selftest FAIL (Third's mean over the limit), `hall-v5-first` PASS; both played the FMV.

## Known gaps
- Third fails the rule on the mean; its table's player is one stamp-only commit behind HEAD.
- c004 is next after c005 in the Third run; the proposal scene takes the control first.
- Characters on the C# cloth are not counted, only their surfaces.
- Left in `.scratch/hall-talk-all/` (8.8 MB): `logs/` (the runs, checks and builds behind the tables; the hidden x-boss
  runs are not frame-time evidence), the scripts that read them and `PROMPT.md`. Run folders removed on x-left and
  x-boss (`xleft.sh --host <box> clean --all`), the save copy deleted.
