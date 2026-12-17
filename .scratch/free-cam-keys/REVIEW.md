land with follow-ups

# B497 free-cam-keys: review (glm-5.4, medium, 2026-12-17)

Reviewed `lane/free-cam-keys` at 198d658d4 (lane code 81670e4c4) against the owner's rule (2026-12-17): F toggles
the free camera; in the field F on holds the game, in a battle it never does; P pauses and resumes while Free is
drawn; F off lets go of Free's own hold only; other owners' holds are never touched.

**Verdict.** No pause leak on any path I could trace. The input had one leak, small (F3: FFXU's own helpers still
walked the game's lists while the camera had the keys), and two other small defects; each is fixed in its own commit
behind a test that failed first. The follow-ups are decisions and polish, not blockers.

Line numbers are those of the merged tree (d905c7b98, ffxu-dev 6547d9b57 merged) or, for lines the review added, of
its last commit. Paths under `unity/FFXUnity/Assets/FFXU/`.

**Two briefs.** I was given one (the main tree's `.scratch/prompt-review-free-cam-keys.md`) and committed a first
version of this file by it (17209b9d0). The lead then pointed me at `.scratch/free-cam-keys/REVIEW-PROMPT.md` (written
21:03 for a second reviewer, since stopped), which asks for more checks. This version covers them: the paragraphs
marked "second brief" below and the "Implementer quality" section at the end. The second reading found F3, so the
verdict now rests on three fixes instead of two. The commit that brief calls "one more test commit after the report"
(10b68f84a) is my own red step, not the implementer's.

## Merge

`git merge ffxu-dev` twice. At the start: already up to date (ffxu-dev was 89c131c26, the branch's own merge base,
merged by 81670e4c4), so there was no merge commit to make. After the fixes ffxu-dev had moved 108 commits; the
second merge is d905c7b98, clean (no conflicts). Of the files this review touches, only GameHost.cs also changed on
ffxu-dev (2 lines elsewhere in the file). The checks below were run again on the merged tree.

## What I checked

**Pause leaks.** Every path that ends Free goes through `CameraModes.Leave` (Runtime/Cameras/CameraModes.cs:764),
which asks the release only if `FreeCamPause.Holding`, sets it false, and releases `GameInput.HoldAll`:

- F off, the Mode row of the operations menu, a mode pick: all go through `Ask` (:241), and the next Update leaves
  Free (:365).
- A battle's end, a game over, leaving a battle, the option switched off while the camera is free: `BattleFreeStep`
  (:429) gives (false, false), the drawn mode returns to Game, `Leave` runs (:489).
- Field Free, then a battle the game ran into: Free is still drawn and the hold is as it was (held, until P); F
  leaves it. The battle's free camera, then the field: dropped on `!inBattle`, then `Leave`.
- A room change under field Free: Free is always effective, so the hold stays exactly while Free is drawn.
- The host stopping, or no view: the early return (:317) calls `Leave`; so does `OnDestroy` (:276).
- The game already held by another owner (the Esc menu, a minimized window): the owners are apart in `PauseHolds`,
  and Free's release removes only its own (test AnotherOwnersHoldOutlivesFOff).
- Focus loss only unlocks the cursor (:284): Free is still drawn, so its hold stays.

**`HoldPause` refusals.** Handled two ways by the lane; one finding, fixed (F1 below).

**Input.** F and P are read only through `HasInput` (:511: `FfxuKeys.HotkeysFree`, the operations menu closed, the PC
menu not blocking, name entry closed, the room map off) and `PressedFree`. F is withheld from the game.
`GameInput.HoldAll` has four writers, all in CameraModes (:502, :737, :748, :771), and each state that sets it has
its `Leave`. A held input is now also kept from FFXU's own helpers that walk the game's lists before the poll (F3).

**Cost with the option off.** `Update` reads `s.World.Battle` and F's `wasPressedThisFrame` (:332-338);
`StepBattleFree` is not called, and the old early return still fires for Asked Game and Drawn Game (:339).
`FreeCamToast.Tick` (Runtime/UI/FreeCamToast.cs:58) compares two ints and returns; its lines are rebuilt only when
`FfxuKeys.Version` changes. The caller (Runtime/UI/Ui.cs:570) allocates nothing on the way.

**RealDataIsolation.** `CameraModes.ResetForTest` (:268) resets `Asked`, `_beforeFree` and `ForcedBattleFree` (whose
setter also clears the read flag): every static the lane added. Tests/EditMode/RealDataIsolation.cs:212 calls it.

**Second brief: the pause rule on the paths it names.**

- F7 (the look switch) writes neither `GameInput.HoldAll` (four writers, all in CameraModes) nor the camera state, so
  a hold and a held input come through it unchanged, in the field and in a battle.
- The Esc menu while Free holds, a minimized window: each takes a hold under its own owner in `PauseHolds` (a set of
  owners, Runtime/PauseHolds.cs:23) and lets that go itself; Free's is not touched. F and P do nothing while the Esc
  menu is open (`HasInput`, CameraModes.cs:511).
- A room load, a cutscene: Free is drawn through both (Runtime/Cameras/CameraMath.cs:73), so F there enters Free and
  holds the game, as the Mode row always did, and F off lets go. With P the game runs on, and through a room change
  the camera stays where it was (follow-up 6). `HasInput` does not look at a load, as before the lane for the row.
- Name entry (the game's and FFXU's), a text field with the focus, the window unfocused: F and P do nothing
  (`FfxuKeys.HotkeysFree`, Runtime/FfxuKeys.cs:795, reads all three).
- `CameraModes.HoldsPause` now means "Free's hold is in force"; before the lane it meant "Free is drawn". Its only
  readers outside the cameras are the operations menu's Step and Load rows (Runtime/Operations/BuiltInRows.cs:70,
  :94), and both stay right: a game P let run is a running game.

**Second brief: the battle's free camera and its input.** Withheld only while the controls are on (`HoldsInput`,
CameraModes.cs:399, written at :502 and :737) and given back by `Leave` (:764) when the battle ends (its results),
on a game over (`LoadAvailability` 11), on leaving it (a flee is `!World.Battle`), when the option is switched off and
when the bar picks a camera (`DropBattleFree`, :476). The game itself gets no key and no pad button, mouse or stick
(Runtime/GameInput.cs:961); no body is picked by the mouse while the controls are on
(Runtime/UI/BattleMenuView.cs:1696). FFXU's own pre-poll helpers were the one leak (F3, fixed): with the controls on,
no key of the player's moves a battle list. The party Change cannot be reached while the controls are on; with them
off the menus are as without the lane. The lane's live check asserts the input held and given back
(Runtime/UI/Battle/BattleFreeCameraSelfTest.cs:165, :212); I did not run it.

**Second brief: keys.** F and P are the defaults of the two new rows only (the whole table, Runtime/FfxuKeys.cs:128)
and of no default of the game's (Runtime/GameInput.cs:841, FfxuKeys.cs:152-156). F is withheld from the game in every
mode. P is not, and as a camera-scope key its conflict rule does not look at the game's bindings (FfxuKeys.cs:203):
that matters only in follow-up 3.

**Second brief: settings.** `BattleFreeCamera` is Off by default; a settings.json saved before has no such field and
keeps that (`JsonUtility.FromJsonOverwrite`, Runtime/UserSettings.cs:429; the field :308).
`--battle-free-camera=on|off` overrides it (:578). The Game page's row is greyed while the battle camera controls are
off and has a description (Runtime/UI/OptionsPanel.cs:514-518). The two Controls rows are described by their labels.

**Second brief: tests.** The 23 tests of FreeCameraKeysTests (22 of the lane, 1 of this review) guard rules written as
pure functions (`EnterHolds`, `HoldsInput`, `ToastFor`, `BattleFreeStep`, `FreeCamPause` behind a recording host), so
each fails without its rule. The lane's tests do not reach the wiring in `CameraModes.Update`, `Enter`, `Leave` and
`StepBattleFree` (who sets `GameInput.HoldAll`, when `Leave` runs): only the lane's two live self-tests check that,
and the lane reports both PASS. One test only pins two strings (TheBarSaysFreeWhileTheBattlesCameraIsThePlayers).

## Findings and fixes

**F1 (low; fixed in 0cc5444f9): a refused hold was claimed.** `GameHost.HoldPause` (Runtime/GameHost.cs:640)
returns whether the set of owners changed, not whether the game is held, and sets `refused` when the game would not
change its native pause (it is not running; native game.rs `set_paused` fails only then). `FreeCamPause.Enter` took
that return value as "held" and `Toggle` set `Holding` unconditionally; neither looked at `refused`, and nothing took
the owner back out. After a refused ask Free showed the paused toast of a running game, the operations menu's Load
refused as if the game were held (Runtime/Operations/BuiltInRows.cs:94), and the owner stayed in
`GameHost.PauseHolds` until Free was left. Nothing stuck (the next update without a game leaves Free), but it was
not one rule, and the toast lied.

Fix: Enter, the pause key and leaving go through one `FreeCamPause.Hold` (Runtime/Cameras/FreeCamPause.cs:64): a
hold is claimed only when the game took it, and a refused hold is taken back at once. The owner is now a named
`PauseHolds.Owner` ("the free camera"), so F12's "still held by ..." and a bug report's input-state line name it
instead of "another view". The pause key's log line says when the game refused. The hold's non-refused behaviour is
unchanged (the 5 lane tests on it still pass).
Test: ARefusedHoldIsTakenBackAndNotClaimed (Tests/EditMode/FreeCameraKeysTests.cs:160), red in 10b68f84a.

**F2 (low; fixed in ffe099b9b): the battle bar lit Auto while the camera was the player's.** Render set `cam-on`
from `pick < 0`, which also holds under the battle's free camera, so "Camera · free" hung over a lit Auto.
`BattleCameraBar.AutoOn` is now `pick < 0 && !free` (Runtime/UI/Battle/BattleCameraBar.cs:236, used at :292).
Test: TheBarsAutoIsNotLitWhileTheCameraIsFree (FreeCameraKeysTests.cs:370), red in 10b68f84a.

**F3 (low to medium; fixed in 8e44dc642): keys reached the battle's list while the camera had them.** The lane keeps
the player's input from the game (`GameInput.HoldAll`) and the mouse from body picking (`BattleInputTaken`), but two
of FFXU's own helpers scanned the raw keys before each poll and acted for the player. The battle's favourites-first
Weapon/Armor list (`SyncGearNav`, Runtime/UI/BattleMenuView.cs:1157, lane B391; it reads the keys at :1176) walked
the game's cursor with FFXU's own taps, which go whatever the player's gate says, and a Confirm while that walk was
under way confirmed its row the same way (:1169); the gil entry's guard (lane B374, :1059; its Confirm read at :1089)
counted a Confirm as held back. Both took the host's `inputBlocked` (Runtime/GameHost.cs:392), which never looked at
a held input. So with the controls on over that list (F pressed while it is open), the arrow keys, or the pad's D-pad
and left stick, moved the list. On a pad that is the stick that moves the camera: the player flies and the list
scrolls. On the keyboard the arrows are not camera keys (WASD is), so it took a stray press or a rebind. It needs
that list, so it is small; but it is the one thing the brief forbad ("those keys do not reach the battle menu").

Fix: the host's rule is now `GameInput.NavigationBlocked` (Runtime/GameInput.cs:972), a pure function that also counts
`GameInput.HoldAll`. While the free camera has the keys, the helpers that take the flag stand down where they read
keys: the battle list, the gil guard, the field's list navigation (the party picker, the Overdrive page and the aeons
page, so that is new in the field as well) and the shop's favourites-first sell list. Each "blocked" branch only
resets its own state, and the poll keeps those same keys from the game (pinned in the test). Not changed: the shop's
own prompt (how many) and FFXU's other own panels (the Esc menu's Resume card, the sphere grid's fill preview) read
the keys for FFXU's own UI whatever holds the player's input, as before the lane; none of them walks a game list.
Outside GameInput.cs those two reads (`ReadHeldDirection`, `ConfirmPressedThisFrame`) have 20 call sites in 7 files:
three in the battle's two helpers, nine in the shop (its sell list, two holds that only keep a Confirm from the game,
its own prompt), six behind the field's helper, and the two own panels.
Test: HeldInputBlocksTheHelpersThatReadTheKeys (FreeCameraKeysTests.cs:384), red in 7861117b6, green in 8e44dc642.

Commits after the lane's report:

- 10b68f84a test: the two tests, red, and the seams they need (`IFreeCamPauseHost.HoldPause` carries
  `out bool refused`; `BattleCameraBar.AutoOn` is a named rule). No behaviour change.
- 0cc5444f9 fix: F1.
- ffe099b9b fix: F2.
- 7861117b6 test: F3's test, red, and its seam (`GameInput.NavigationBlocked`, the held input not counted yet).
- 8e44dc642 fix: F3. One line of code: the rule also counts a held input.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (on ffe099b9b, again on the merged tree d905c7b98, and on 8e44dc642).
- `python3 -I tools/check-test-filter.py "<filter>"`: ok; it selects both test classes with lines added on the
  branch (FfxuKeysTests +2 lines, FreeCameraKeysTests new).
- `tools/unity.sh test EditMode "<filter>"` on 10b68f84a (the red step for F1 and F2): 149 total, 147 passed, the 2
  new failed for their own reasons (the refused hold: expected [true, false], got [true]; Auto: expected False, got
  True).
- The same on ffe099b9b: 149 passed, 0 failed, 0 inconclusive, 0 skipped.
- The same on the merged tree d905c7b98: 149 passed, 0 failed, 0 inconclusive, 0 skipped.
- The same on 7861117b6 (the red step for F3): 150 total, 149 passed, 1 failed, its own test for its own reason (a
  held input blocks: expected True, got False).
- The same on 8e44dc642 (the fix of F3, the last commit with code): 150 passed, 0 failed, 0 inconclusive, 0 skipped.
- Logs: `.scratch/free-cam-keys/review-red.log`, `review-green.log`, `review-merged.log`, `review-red2.log`,
  `review-green2.log`. Each step fails loudly in them (`STEP FAIL`).
- Not run after the review's commits, as both briefs scope a review to the filter: the full EditMode suite and
  native. F3 touches shared files (one expression in GameHost.cs, a new function in GameInput.cs), but its rule
  changes value only while `GameInput.HoldAll` is set, so other callers see no difference; the lead's post-land run
  covers them.
- ffxu-dev was still 6547d9b57 after the last run (22:10), so the branch holds all of it.

Not run by me: the full EditMode suite (the lane ran it once at 81670e4c4: 5801 passed, 0 failed, 3 inconclusive
from a foreign live player, 41 skipped), native, and any player run. The fixes are behind unit tests and touch no
path a live run would exercise differently, so none was needed. The full suite and native were not run on the merged
tree either: that is the lead's post-land check.

Live runs: none by me, as both briefs say. The fixes were not seen live. F1 needs a game that is not running. F2 is
the one a player would see (Auto not lit under "Camera · free"), and the lane's `battle-free-controls-off-*.png` was
taken before it: one look at the bar in the next build confirms it. F3 is a one-line rule pinned by its test; to see
it live, open a battle's Weapon or Armor list with Favourites pinned, press F (controls on), then press an arrow key
or push the pad's left stick: the list must not move. I did not run that.

## Follow-ups

1. **Free entered in a battle by another way still holds the battle.** The rule is applied to F only:
   `EnterHolds(_battleFree)` (CameraModes.cs:395, used at :733) tests whether F entered the battle's free camera, not
   whether a battle is drawn. The operations menu's Mode row stepped to Free in a battle, `--camera=free` and a
   self-test's `Ask(Free)` hold the battle as before the lane, and Runtime/SelfTests/RagdollSelfTest.cs:593 relies on
   that for its afloat stage. If the owner's "in battle, keep it unpaused" should hold for every way in, those
   self-tests need another way to hold. Related edge: with the battle's free camera on, stepping the Mode row to Free
   makes the next F do nothing visible (it toggles `Asked` back to Game); the press after it toggles the controls.
2. **The take-back of a refused hold lives in each holder.** Census of the 9 holders in Runtime that go through
   `GameHost.HoldPause`: 6 take a refused hold back (BackgroundPower.cs:454, Debug/AtelView/AtelView.cs:251,
   Debug/StateOverlay.cs:258, StateView3D.cs:557, Map/MapView.cs:1188, and FreeCamPause now); 3 do not
   (Debug/BugReports.cs:456 stores the "changed" answer in `_held` but releases on close; BuiltInRows.cs:61-62 sets
   `_paused = on` behind an IsRunning guard; UI/PcMenuCore.cs:10 keeps no state from it). None leaves a stale owner
   today. A `GameHost.HoldPause` that takes a refused hold back itself, plus a source-scan rule test, would make it
   one rule for every holder; that touches the shared host, so it is not in this review.
3. **P is not kept from the game, and nothing checks it against the game's bindings.** In a battle with the free
   camera on and its controls off the input is not held, so P reaches the game as well as FFXU. P is a camera-scope
   key: `Conflict` does not look at the game's actions for it, and `GameConflict` does not warn a player who binds a
   game action to P (Runtime/FfxuKeys.cs:203, :239). Harmless with the game's default key map (P is nobody's); a
   player who binds P in the game's own config gets both in that one state. The smallest fix is to withhold the pause
   key while Free is drawn. The lane's report already notes that this case is covered by the code path only, not by
   a live step.
4. **Two settings strings hard-code F:** Runtime/UI/OptionsPanel.cs:518 (the Battle free camera row's description)
   and :1042 (the Controls note). Right with the default binding, stale after a rebind; the toasts and the help line
   use the bound key.
5. **Two summaries are stale:** CameraModes.cs:22-25 ("Free: the game held at its frame boundary") and
   Runtime/Cameras/CameraMath.cs:58 ("Free always (the game is held anyway)"). In a battle Free is not held, and in
   the field P lets the game run.
6. **Field Free with P letting the game run through a room change.** Free stays drawn (`CameraMath.Effective`, :73),
   the player's input is held from the game, and the operations menu's Load no longer refuses (its `HoldsPause` is
   false), so a load or a jump from FFXU leaves the camera where it was, outside the new room, until F. No leak; the
   owner may want Free to return to the game's camera there.
7. **The wiring has no EditMode test.** `GameInput.HoldAll` is written in four places and released in `Leave`; only
   the two live self-tests would notice a fifth writer or a missed `Leave`. A seam for `StepBattleFree` and `Leave`
   (as `IFreeCamPauseHost` is for the hold) would let a test drive F, the battle's end and the game over and assert
   the input and the hold together. F3's rule is pinned the same way (`NavigationBlocked`), not the helpers under it.
8. From the lane's report, unchanged: the battle free camera needs "Battle camera controls" on; P with the controls
   off was not stepped live; no Classic-look pictures of the toasts or of the bar's "free".

## Implementer quality

Good. The rules are small named functions with a test each, the hold sits behind a seam, the toast is allocation-free
on the look toast's pattern, and the report says plainly what was not checked (the Classic look, P with the controls
off, a cost lost in the battle's noise). The misses were cross-feature: a refused hold handled two ways inside one
small class; the bar's Auto lit under the free camera the same lane had taught the bar to name; and the player's
input was stopped at the game's gate only, not at FFXU's own helpers that walk the game's lists before it (F3).
Where the brief left a choice the lane picked one and wrote it down (the battle free camera Off by default, inside
the battle camera controls).
