ready af89e13f4

# B525 walk-model-keep

Owner (build 231): in sins04 the walk model changed back to Tidus at chests, moving platforms and room changes; on the Thunder Plains custom models never applied at all.

## What changed (0e3e66e82, merged ffxu-dev at af89e13f4)

- `WalkModel.cs`: the B483 "revert at the first camera cut after control loss" gate is replaced by a scripted-scene rule. `IsScene(leaderMotion, messagesOpen)` needs BOTH a window open AND a present leader playing a non-field motion (`MoveOf`); `EndsWalker` also requires no control, no map change, same room. `IsMinigame` excludes native reason 10 (LightningReason): reasons 1–9 still draw the story's leader, reason 10 is plain field walking.
- `StateView3D.Walk.cs` `DecideWalk`: feeds the gate the open-message flag and the leader's motion even when the leader actor is absent (at chest/talk beats the game hides the leader, motion 0, so the gate never reads a scene and the walker waits it out).
- `WalkModelSelfTest.cs`: new `event` mode — per-transition log (control, cut, messages, motion+move, drawn model) through talk (worker 7), chest (worker 16), battle, look switch and room change; fail-soft per leg.
- `WalkModelTests.cs`: gate/scene/minigame tests rewritten and extended. `docs/modding.md`, `docs/dev-tools.md`: rule and `event` mode documented. Bundled mod `main.lua` unchanged (status meanings unchanged).

## Numbers that settled it (pre-fix, devsave 6 bsil00, 58 transitions)

Talk (upd 1944→1973) and chest (2040→2092): control drops, leader hidden (motion 0), `msgs=1`, `cut=False` at every update; walker redrawn the same update control returns. Idle motion `0x10b8` is `Move.None` by the field table — poison for a motion-only rule, neutralised by the AND. Battle: never drawn, back on return. Room change: back same update.

## Checks

- `tools/unity.sh check` — "FFXU compile ok".
- `check-test-filter.py` with the brief filter — ok (selects WalkModelTests 23).
- `tools/unity.sh test EditMode "WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` on the merged tree — 450 total, 447 passed, 0 failed, 3 skipped (`.scratch/unity-EditMode.fsRcSLOt.xml`). Wrapper exit 123 was `xargs` on the absent grep match, not a test failure: XML `result="Failed"` count 0.
- Live (fixed player, x-boss): event mode devsave 6 PASS (57 transitions, walker survives talk/chest/battle/look/room); walk mode jumps 70→162 (kami03) and 70→140 (kami00) PASS "still drawn as c003", 4 choices × 3 looks each (pre-fix kami03 FAILed with `status=minigame`); cutscene mode devsave 71 PASS ("158 scene frames, 0 drawn as the walker"); walk jump into sins04 (204) PASS "still drawn as c003".
- Sweep `7 15 27` on x-left — 3/3 PASS, exact map/update matches, 3/3 within 12/255.

## Census / known-not-working

- Mini-game reasons 0..10 pinned in a test: 1–9 suppress, 10 does not. The native raw-pad census found loops only in Jecht Shot rooms (swin00/swin02, reason 1) and kami00/kami03 (reason 10), so the fix is reason-based, not a room list.
- No developer save exists at map 204 (census of all 110 in `.scratch/walk-model-keep/devsaves.txt`; 51→140, 53→162): sins04 chest/platform beats inside 204 were not exercised live; the chest-beat class is proven on bsil00 and 204 entry/draw by jump.
- Cutscene devsave 71 had 0 leader frames, so the gate's scene-ending path was not exercised live there; EditMode `IsScene`/`EndsWalker` tests cover it.
- Wall mode into sins04 FAILed on "never moved going left" (0.0 units; up/right/down 129.1/75.0/49.7 with the walker drawn) — a jump-placement artifact in B514's harness, not this lane.

## Stills (`.scratch/walk-model-keep/stills/`, 49 PNGs)

Key: `walk-event-shots/{event-talk-end,event-chest-end,event-battle-return,event-look,event-room-17}.png`, `kami03-shots/auron-room-162.png`, `kami00-shots/auron-room-140.png`, `sins04-shots/auron-room-204.png`, `sins04-wall-shots/wall-end.png`, `cutscene-shots/cutscene-control.png`, plus per-choice × per-look and `mod-off.png` in each room folder.

## Follow-ups for the next lane

- Owner recheck: sins04 chest/platform beats and Thunder Plains walking in a build.
- A cutscene beat where the leader is hidden or plays a field-table move with a window open keeps the walker posed on Tidus's skeleton — accepted trade-off; watch devsave-71-class scenes.
- B534 (walk-model-physics-2) edits hair/cloth concurrently; no conflicts on this merge.
