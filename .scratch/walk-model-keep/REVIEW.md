land with follow-ups
reviewed head 674008c57

# B525 walk-model-keep — review (muse-ember-1.1)

## Findings

1. **The rule is right, and it is the old gate's replacement, not a patch.** The B483 "revert
   at the first camera cut after control loss" gate is now `IsScene(leaderMotion,
   messagesOpen) = messagesOpen && leaderMotion != 0 && MoveOf(leaderMotion) == Move.None`,
   and the walker ends only when `EndsWalker = !playerControl && !mapChange && sameRoom &&
   scene`. Each required transition checks out in code and in the event log (fixed run,
   devsave 6, `.scratch/xleft/20261218-073854-2872875.log`): talk and chest keep the walker
   (leader hidden, motion 0, `msgs=1`, `cut=False` every update; redrawn the same update
   control returns); battle return redraws; a room change keeps the walker (map 70→17,
   redrawn immediately, Stand 0x1040); F7 look switch keeps it. Moving-platform/lift beats
   read as the chest class by code (leader present on a field move or hidden, no window) but
   were not exercised live inside sins04 — no developer save exists at map 204 (see
   Follow-ups). The known trade-off class (leader hidden, or leader playing a field-table
   move with a window open) keeps the walker posed on Tidus's skeleton; no common story
   scene in that class was identified from the field/motion tables — bsil00's idle 0x10b8
   reads Move.None, which is exactly why the window AND is load-bearing. Cutscene hand-back
   is pinned by EditMode tests; the devsave-71 live run had 0 leader frames, so the live
   scene-ending path remains unexercised (its 148 scene frames drew the walker 0 times).
2. **Reason 10 is the Thunder Plains dodge only.** `IsMinigame` now excludes
   `LightningReason = 10`; reasons 1–9 (Jecht Shot raw-pad, overdrive window, booster maps
   and magic, game-clock loops, blitzball, challenge, patrol, conveyor) still hand the
   story's leader back. Verified against `native/ffx-unity-core/src/minigame.rs`: reason 10
   is set only by the ka/kami0000 and ka/kami0300 dodge loops, and the pre-fix kami03 FAIL
   log (`status=minigame` with control in the field) proves it was the Thunder Plains cause.
3. **DecideWalk is safe when the leader actor is absent.** No null path (`leader?.Motion ??
   0`), no per-frame allocation (plain bool loops over the snapshot lists), and gate state
   cannot outlive a room or battle wrongly: `_on` starts false and only control sets it,
   battle/minigame return false every frame, and the same-room test uses the level string.
   `messagesOpen` counts any State != 0 (opening/closing/unknown included); harmless, since
   a scene also needs a present leader on a non-field motion.
4. **Tests pin the rule.** The rewritten WalkModelTests do not compile against the old
   signature and cover scene-needs-both, reason 10 vs 1–9, and EndsWalker's four branches.
   The `event` self-test mode runs only behind `--selftest-walk-model=event`; zero cost in
   normal play.
5. **Mod contract holds.** The bundled mod's `main.lua` is unchanged and its status strings
   are unchanged; `minigame` simply never fires for reason 10 now, which is the intended,
   documented change.

## Fixes (reviewer commits; product gate code untouched)

- `6028d7838` merge of ffxu-dev (map-fog-walls + lua-eval lands), both sides kept.
- `1349fc276` stale Gate doc + event mode's talk/chest legs now fail soft as documented
  (a refused request logs SKIPPED instead of failing the run).
- `256666fca` + `e533d077e` walk legs tolerate a random encounter: `kept` is only judged in
  the field, and each leg waits for the field before choosing.
- `674008c57` field waits drive battles to completion with confirm taps (the previous wait
  idled 120 s in a battle; blind tapping then lost one to game over → title. Thunder
  Plains encounters remain a coin flip for this harness).

## Checks (reviewer, head 674008c57 unless noted)

- `tools/unity.sh check` — "FFXU compile ok", exit 0 (re-run after the last fix).
- `check-test-filter.py` on base ffxu-dev — ok. Final filter in
  `.scratch/walk-model-keep/filter.txt`:
  `WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
- EditMode on the merged tree (`.scratch/unity-EditMode.t8bUvdFv.xml`) — 457 total, 454
  passed, 0 failed, 3 skipped, exit 0.
- Live x-boss event run, devsave 6 (player at 1349fc276) — PASS, 58 transitions logged.
- Live x-boss cutscene run, devsave 71 — PASS: "148 scene frames (0 with a leader), 0 drawn
  as the walker".
- Sweep `7 15 27` on x-left — 3/3 PASS, exact map/update matches, 3/3 within 12/255
  (7: mean 9.182; 15: 6.888; 27: 6.681), exit 0.
- Live x-boss kami03 walk, devsave 53 jump 162,0 — **not re-passed by the reviewer**:
  five runs all died on random Thunder Plains encounters (status=battle), never on the
  gate; the last lost its driven battle to game over. Evidence stands on the implementer's
  original encounter-free PASS, the reviewer's kami03-3 legs (yuna/auron/rikku classic all
  kept=True before an encounter at a leg boundary), and the pre-fix `status=minigame` FAIL
  log that isolated reason 10. Stated plainly rather than as a pass.
- `git diff --name-only ffxu-dev...HEAD` — 8 files (REPORT/REVIEW-PROMPT, 2 docs, 3
  runtime/test sources); no picture, frame or dump. Privacy check clean before every
  commit; re-saved Settings/ProjectSettings restored each time. Both boxes cleaned
  (x-boss + x-left run folders emptied); the owner's players were never touched.

## Implementer quality (muse-ember)

Strong. The pre-fix event numbers (talk/chest updater ranges, idle 0x10b8 Move.None) settle
the rule from measurement, not taste, and the report is honest about what was not exercised
(no map-204 save, 0 leader frames in the cutscene save, the wall-mode harness artifact).
The one semantic shortcut — counting opening/closing message states as "open" — is safe by
the AND and worth no change. Minor: the lane's wall-mode failure was left as a known
artifact rather than chased (correct call).

## Follow-ups

- Owner recheck in a build: sins04 chest and moving-platform beats (no devsave at 204 to
  test with), Thunder Plains walking and lightning dodging with the custom model.
- Watch devsave-71-class scenes for the accepted trade-off (hidden leader, or field-table
  move with a window open keeps the walker on Tidus's skeleton).
- B534 (walk-model-physics-2) edits hair/cloth on the same model concurrently; keep any
  later fix on the rebuild/re-bind and scene-gate paths separate.

## Owner check

Pick Auron or Yuna as the walking model. In Sin (sins04): open a chest and ride a moving
platform, then change rooms — the custom model should stay through all three. On the
Thunder Plains: walk and dodge lightning — the custom model should stay. Then open a story
scene: it should still show the game's own leader, not your chosen model.

## Stills (reviewer runs)

- `.scratch/xleft/walk-event-shots/{event-talk-end,event-chest-end,event-battle-return,event-look,event-room-17}.png`
- `.scratch/xleft/kami03-shots/auron-room-162.png` (plus per-choice/per-look frames)
- `.scratch/xleft/cutscene-shots/cutscene-control.png`
- Lane sets remain under `.scratch/walk-model-keep/stills/` (49 PNGs).
