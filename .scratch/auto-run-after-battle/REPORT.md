ready 3e8e5b06a

# B553 auto-run-after-battle

Owner bug (build 246, nagi05): auto-run died at the first won battle. Cause: the results page is message windows, so the host read it as a cutscene and ended silently; second live find: the battle flag falls while the level is still /btlmap/..., so room tracking read the battle tail as a room change.

Fix (the class):
- One shared `SceneHold.BattleResultsOpen(s)` (results screen open + results form, gear-exchange excluded) feeds `ModState.Results`, both `ModState.Menu` sites (results is no menu),
  host `PollLoop` (Battle||Results pause branch FIRST — battles also raise messages), `LoopStart`
  refusal, and the driver control test. Skipped or waited-for, the results page pauses and resumes.
- New `SceneHold.RoomAdvance`: room tracking freezes on any non-field level (/btlmap/ included);
  the returned-to field compares against the pre-battle room. A genuine different field room still
  ends the run.
- Every non-plain end logs `ffx auto-run: ended (<why>) for <owner>` and toasts `"Auto-run Until:
  stopped (<why>)"`; the mod status follows from `loop_changed`. Docs in modding.md (API 51).
- Leader lookup (`Actor.Player`) already agreed; walk retargets are view-side. Self-test: 3 resumed battles + genuine-end restart.

Checks:
- `tools/unity.sh check` → "FFXU compile ok" (twice; first placement failed CS0122, moved to SceneHold).
- `tools/unity.sh test EditMode "AutoRun|FieldLoop|ModHost|Modding|WalkModel|AutoBattle|AllocationWindowsRuleTests|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard"` → 534 total, 531 passed, 0 failed, 3 skipped (`.scratch/unity-EditMode.uPqjHTFb.xml`); includes `BattleMapTailIsNotARoomChange`, `BattleThenResultsPauseThenResumeNeverEnds`, `EndReasonReachesTheModWindowAndToast`.
- `tools/unity.sh build linux64` → Succeeded (0 errors); synced to x-left (92342c4ca).

Live (x-left, devsave 64 = bika02, `--selftest-timeout=620`):
- Walk off: PASS — `battles=3 resumedBattles=3 restarts=0 loopActive=True`; log: `pausing update=508 battle=True` → `battle_end won` → `battle 1 resumed (path 646)`, ×3; no `ended (` line.
- Walk on (`--mods-dir` with walk-model enabled=true): PASS — same counts (path 1662), `[mod walk-model] loaded`, `retarget c001 -> c002` per battle, no end line.
- Stills: `shots-off/window_rem.png` (1.64 MB) Auto-run window, leader Tidus; `shots-on/window_rem.png` (1.64 MB) same, leader Yuna — the retarget difference. `menu_rem.png` both legs: Esc menu over bika02 (run stopped). `f4off_rem.png`: window closed after F4 off.
- Earlier legs found the `(cutscene)` end on devsave 62 (now logged; its ring saw 0 battles, hence 64) and the /btlmap/ room-tail end, now fixed.

Known not working: results-skip OFF live leg not run (pause rule is setting-independent and unit-tested); chest gear-exchange still ends as cutscene by design. Leftovers: logs/XMLs/stills in `.scratch/` (untracked). Lane head `3e8e5b06a` (merge of ffxu-dev; B553 files unchanged by the merge; compile rechecked at merge head).
