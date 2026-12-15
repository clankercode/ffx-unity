ready 8bc39bf07

**Cause.** C# makes a method's closure on entering the method, whichever way the call goes. Eight per-frame methods held a lambda that took a parameter or local of the call: 48-176 B a frame for work that starts on a few frames.

**Fixes** (the lambda moved into a small method made only when that work starts; 0 B a call now):
- 70506d618: `AutosaveKeeper.Tick`, 48 → 0 B.
- 9859ef8b7: `SaveController.Tick` 96 → 0 B; `CameraModes.EnsureWalk`, `ClickToMoveController.EnsureNav`, `BattlePortraits.Probe`, each 48 → 0 B; `LoadingView.WantSpare` and `Choose`, 176 → 0 B (`PickHeld`).
- 8bc39bf07: `CtbBar.Get` 48 → 0 B; `MessageView.Separate` 176 → 0 B (an insertion sort; its two result arrays, 96 B a call, are no closures).

**Failed first** (least bytes over 4096 calls; all EXIT 8): red 196608 B; red2 196608 B ×5, 720896 B, 393216 B; red3 196608 B and 1114112 B beside 393216 B for those arrays.

**Census.** All 28453 Runtime methods were read from the IL (that found `CtbBar.Get`: lambda in an `else` branch, closure on the entry line). Of 948 frame-named methods: entry closure 25 → 23 (3 production, none steady; 20 self-tests), deeper inside 6 (2 production, made only where work starts), no closure 25 (6 production, each with where its delegate is made). Entry closures of any name: 207 → 203, each with caller and why: `census/CENSUS.md`.

**Pictures.** None: no behaviour changed.

**Cost.** 2 h of one glm-5.4 lane (12:56-14:5x); no subagents, no player run.

**Checks.**
- `tools/unity.sh test EditMode <filter>`: red, red2, red3 EXIT 8; green EXIT 0 (710: 689 passed, 0 failed, 21 skipped); green2 EXIT 8 (800: 778/1/21, one line of mine 121 chars); green3 EXIT 0 (800: 779/0/21).
- `tools/unity.sh check`: EXIT 0, `FFXU compile ok` (14:03, and 14:35 on the last fix).
- Whole EditMode suite (saves are shared): EXIT 0, 4330: 4291/0/39 before the last two fixes; EXIT 0, 4332: 4293/0/39 on 8bc39bf07.
- Rescan: nine fixed methods left the entry list, five helpers joined; all rows classified.
- Privacy clean before each commit. Not run: player runs.

**Kept in `.scratch/tick-closures/`:** `PROMPT.md`, `REPORT.md`, `census/`, `evidence/`, `logs/`, scripts.

**Outside this lane (read, not measured):** `EnsureNav` restarts the walk-mesh parse each active frame in a room without one; `AutosaveKeeper.Tick`'s twice-a-second check makes a `FileInfo`; `SaveWrite` runs only in a player (EditMode proves the idle frame only); `CutsceneSkip.Tick` makes a delegate a call on its tutorial-stall way.
