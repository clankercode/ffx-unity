ready f40c85e30ead8d3ae1e1f6ee16b5db739cbfc1dc

B520 free-cam-nits (items 2,3,4,5,7 from the B497 review; items 1,6 are
owner decisions, not this lane). One commit per item, each test-first:

- 370cb7354 item 5: wiring seam. IFreeCamPauseHost gains HoldAll +
  BlockHeldInput; GameHost delegates to GameInput; CameraModes routes all
  hold input through it. StepBattleFreeForTest / PressPauseForTest /
  LeaveForTest drive F, battle end and game over, checking HoldAll and the
  hold together. Red: CS1061/CS1501 (red5.log). Green 25/25 (green5.log).
- 31966f884 item 1: GameHost.HoldPause takes a refused hold back itself
  (inside the 3-arg overload, no second SetPaused); 8 hand-rolled take-backs
  removed (brief named 6 holders; FoliageRuntime + ModRuntime also had one).
  PauseHoldTakeBackGuardTests source-scan fails if a holder hand-rolls again.
  Red: unity-EditMode.92u69Ejn.xml 27/28 (guard census). Green 28/28
  (unity-EditMode.GDk6Ofrc.xml, green1.log).
- 228624bff item 2: P withheld from the game while Free is drawn. CameraModes
  asks each frame; GameInput.WithholdPauseKeyNow blocks the pause scan-code in
  the next Poll until release. GameConflict now includes PauseGame, so binding
  a game action to P warns and Reset moves it off. Red: CS0117
  WithholdsPauseKey missing (red2.log). Green 43/43 (green2.log).
- faaea7026 item 3: settings strings name the bound Free key. OptionsPanel's
  Battle free camera row (via descriptionWhen) and the Controls note (refreshed
  once per Refresh when changed) use KeyName(KeyOf(_prefs, FreeCamera)).
  Red: 22/23, "the row's description follows the bound key"
  (unity-EditMode.Fx5gGAJt.xml, red3.log). Green 23/23 (green3.log).
- 94c9ffbdf item 4: CameraModes Free bullet + CameraMath.Effective summary now
  describe the current rule (field entry holds; battle holds nothing until P;
  leaving releases only its own hold). CameraSummaryGuardTests pins the old
  phrases out. Red: 0/1 "Free is not held merely by being drawn"
  (unity-EditMode.xBVBwhN4.xml, red4.log). Green 1/1 (green4.log).

Checks on the merged tree (f40c85e30 merges ffxu-dev, 33 commits, clean):
- tools/unity.sh check: ok (check.log).
- check-test-filter.py on the extended filter (adds
  PauseHoldTakeBackGuard|CameraSummaryGuard|OptionsPanelDescriptions to the
  brief's): ok, selects all 5 touched test classes.
- Filtered EditMode: 94/94 (unity-EditMode.PXsAq4dS.xml, final-filtered.log).
- Full EditMode suite (shared GameHost/GameInput changed): 5987 passed,
  0 failed, 43 skipped (unity-EditMode.yggZo5AD.xml, full.log). No flake.
- Player built (build linux64: Succeeded, 0 errors; build.log).
- Live on x-boss (--devsave=7, --mute, own run folder, now cleaned):
  --selftest-battle-free-camera PASS; --selftest-ops-cameras=quick PASS
  (live-battle.log, live-ops.log).

Honest limits:
- Item 2 press frame: CameraModes.Update runs after GameHost.Poll, so on the
  frame P is first pressed FFXU reads it the same frame; the withhold blocks
  the game from the next frame while held. If a game action were bound to P
  (default none; now warned), that one frame could reach both. Held-key
  behaviour thereafter is blocked until release.
- Item 5's StepBattleFreeForTest replicates Update's same-frame transition
  rather than driving a live frame; the live seam path is covered by the two
  self-tests above, not by an EditMode frame pump.
- No owner saves were opened; only --devsave=7. No cost measurement was run
  (changes are input routing + strings; the brief asked for the self-tests).

Follow-ups for the next lane: none blocking. The item-2 press-frame caveat
above is the only known sharp edge; fixing it needs the pause key read before
Poll, a wider change than this lane's scope.

Scratch leftovers (.scratch/free-cam-nits/, all cited evidence):
PROMPT.md, red2-5.log, green1-5.log, check.log, final-filtered.log, full.log,
build.log, sync.log, live-battle.log, live-ops.log, FloatSortGuard.lexer.txt.
Test XMLs: .scratch/unity-EditMode.{Fx5gGAJt,xBVBwhN4,W8gpHA5f,PXsAq4dS,yggZo5AD}.xml
plus earlier item runs. Run folders cleaned on x-boss and x-left.
