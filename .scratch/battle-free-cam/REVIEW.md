land with follow-ups
reviewed head 59baa1e5c

Lane B528 battle-free-cam, reviewed by a glm-5.4 reviewer (review and fix). ffxu-dev had not moved past the lane's
merge-base (4107758f6), so nothing was merged. Five fix commits on top of the reviewed head, each with its test:

| commit | fix |
| --- | --- |
| 9c1d3ab6a | the bar's Free button takes no keyboard focus |
| 18c135692 | an F refused for the run (--battle-free-camera=off) says why |
| 1691c7c2d | the bar's Free button does what F does (one rule) |
| 3995c872f | test: the bar's Free key cap follows a rebind |
| 91df51d00 | docs and comments say what the button is |

## Findings

1. The Free button took UI Toolkit's focus (fixed, 9c1d3ab6a). The lane set `focusable = true`, `tabIndex = 0` and
   `:focus` styles so that "the bar's keyboard/pad cursor" reaches the button. B52's bar has no cursor: it opens by
   hovering or clicking and its other buttons are not focusable (B52's rule: the command window keeps its keys). So
   the focus was nominal, and it was a hazard: UI Toolkit clicks a focused Button on NavigationSubmitEvent, so once
   the focus was on the Free button, every confirm of the battle's command window (key or pad) would have toggled the
   free camera. The test that "proved" reachability asserted only `focusable == true`. The button is now a normal bar
   button: mouse to click, the key on its cap for the keyboard. Not reproduced in EditMode: that a mouse click leaves
   the focus on a focusable button (my pointer-down/up simulation dispatched no click); that part is Unity's
   Clickable behaviour, read from its source, and it no longer matters because the button cannot be focused.
2. A silent refusal was left (fixed, 18c135692). With the controls on and the run started with
   `--battle-free-camera=off`, F did nothing and said nothing. The lane chose that on purpose (REPORT: "only the
   controls-off case names a setting"), against the brief's "no silent refusals". The toast now names the command
   line in that case.
3. The button was a copy of F's battle step, not F (fixed, 1691c7c2d). Where a Free asked in the field is still drawn
   when a random encounter finds it (B497's case), F leaves Free. The button left Free too, but then turned the
   battle's free camera on with its controls, and let go of the field hold in the same click. `FreeKeyIsTheFields`
   is now the one rule Update and the button ask.
4. The label followed a rebind but nothing pinned it (fixed, 3995c872f). The lane's test checked only the default F.
5. Docs and comments were stale after the setting was dropped (fixed, 91df51d00): BattleCameras.md, dev-tools.md,
   FfxuKeys.cs, the ForcedBattleFree summary and the self-test header still described "Battle free camera", the
   keyboard cursor and the old toast.

## Checked and found right

- Item 1, default and migration. The lane chose DROP over a default flip: `UserSettings.BattleFreeCamera` is gone,
  its only consumer was `BattleFreeAvailable`, and the battle camera controls gate everything now. There is no
  migration, so there is nothing that can run twice or undo a later choice: an old settings.json loads (JsonUtility
  ignores the unknown field) and the user is left with the controls setting they already had. I agree with the
  choice: a migrated `false` would have preserved the state that caused the bug. The command line still wins for a
  run (`ForcedBattleFree` null unless `--battle-free-camera=on|off` or the self-test flag). Not exercised in
  EditMode: the command-line parse itself (the tests set `ForcedBattleFree` directly).
- Item 2, other silences. Controls off: toast names Settings › Game › Battle camera controls. Esc menu, FFXU's
  pause, name entry, the room map and key binding: F is not read (`HasInput`), which is the hotkey rule for every
  FFXU key, the same as F in the field; not a refusal of F-in-battle. Cutscene: F works (the bar hides, the key
  does not). Paused by the field's Free: F leaves Free. Classic look: same code, `cam-classic` styles only.
- Item 3, lit state. `cam-on` is set while battle free is on; it goes with Auto (`DropBattleFree`), a step, the
  battle's end, leaving the battle and F7 (`cam-on` + `cam-classic` are toggled together in Render).
- Item 4, cost. `Render` returns before any work when the bar is hidden (in the field, the Esc menu, a cutscene).
  Drawn: the class toggles run only inside `shown != _shown`; the key cap is re-read only when the bound key
  changes (`KeyOf` is an array lookup); `FreeText` builds a string for tests only. Nothing new per update.
- Layout: no change by this review (the lead's pictures stand). Only the `:focus` rules left the stylesheet.

## Tests: red before, green after

- The lane's own red evidence was compile-red only (`red-check.log`, 60 `error CS` lines): the tests did not exist
  as failing assertions on the old code.
- Mine, on the lane's runtime: `review-red1a.xml` 13/15 on `BattleCamerasTests` (the focus assertions failed:
  `focusable` was true and `Focus()` took the focus). `review-red2.xml` 44/48 on
  `BattleCamerasTests|FreeCameraKeysTests`: 4 failed, one per fix: `TheBarsFreeButtonNeverTakesTheKeysFocus`,
  `TheBarsFreeButtonTogglesLightsAndRefuses` (focusable), `FForcedOffForTheRunIsRefusedAndTold` (the toast was
  empty), `TheBarsFreeButtonIsFWhereAFieldFreeIsDrawnInABattle` (Asked stayed Free). `TheBarsFreeButtonFollowsARebind`
  passes on the lane's code: it pins behaviour that was already right.
- Two earlier red runs were my own errors, not evidence: `review-red0-my-test-compile-error.log` (CS0272 in my
  test) and `review-red0b-compile-blocked.log` (the test assembly compiles whole, so my test could not name the
  rule function before it existed; I parked that file for `red1a`).

## Checks (on the final tree, 91df51d00's content)

- `tools/unity.sh check`: `FFXU compile ok`, 0 `error CS` lines (`review-check.log`); 270 s slot wait.
- `python3 -I tools/check-test-filter.py "<filter>"`: ok, selects all 3 classes.
- `tools/unity.sh test EditMode "<filter>"`: 126 run, 126 passed, 0 failed, 0 skipped (`review-editmode.xml`): the
  lane's 115, my 4 new tests, StaticTablesGuard.
- Filter: `FreeCameraKeysTests|BattleCamerasTests|OptionsPanelDescriptionsTests|BattleMenuListFitTests|LiveLookTests|PauseHoldTakeBackGuard|FreeCam|CameraSummaryGuard|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`; 750 s+ slot wait (logged in `.scratch/build-waits/`).
- One hidden x-boss run as the lane ran it (`--selftest-battle-free-camera --devsave=7 --battle=6,0,0
  --assume-focus --look=remastered`, developer save only): exit 0, self-test PASS, log-scan 0 exception lines
  (`.scratch/xleft/20261218-053226-1752430.log`). Verdict line now reads "the bar: Free button present (True),
  takes no focus (True), unlit (True)".
- The five fix commits were split from one verified tree. Only the final content was compiled and run; the four
  intermediate commits were not compiled one by one (they compile by reading: each adds only symbols that exist at
  that point).
- Pictures: not redone (no layout change).

## Implementer quality (muse-ember-1.1 trial)

Well:
- A clear REPORT that states the item 1 choice and its reason, and what was not done.
- Picture round 1: of the lead's four problems it root-caused the first properly (the "unlit" still was the re-lit
  frame, because the shot was taken in the frame of the toggle), fixed the cap-over-label layout the way B52 lays
  out its own caps, and added stills at the owner's size.
- Picture round 2: it did not stop at its round-1 guess for the bar-over-turn-order problem; it measured and found
  the real bound (the `ctb-name` tag that sticks out left of its row) and kept the before-shots.
- Honest about its own limits: it says in the REPORT that the layout census never went red.
- Cost-aware and small: one early return, class toggles on change, a test-only string.

Badly:
- A focusable button in a bar that must not take focus, with a test asserting the property it had just set rather
  than the behaviour the brief asked for.
- The button was a copy of F's step under a comment that said "exactly what F does".
- A silent refusal, chosen deliberately against the brief.
- Tests never failed on old code: red was a compile error; `TheBarsFreeButtonTogglesLightsAndRefuses` checks a click
  and the unlit state only: no lit state, no refusal, although its name says both; the census could not fail in LayoutHost (it says so, but shipped it
  as the guard anyway).
- Stale docs and comments after removing the setting; the self-test verdict printed "focusable (True)" as a pass.
- The first "unlit" picture was not unlit, and only the lead's look found it; the lane had reported it as evidence.
- `tools/unity.sh check` was not run (it starved in the lock and was stopped; mine got through in 6 minutes).
- No live picture of the refused-F toast (EditMode only).

Overall: usable result after two rounds of lead picture review and this review; the model works fast and explains
itself well, but takes the brief's words literally where the words and the existing design disagree, and its tests
describe its code rather than the rule.

## Follow-ups

1. Keyboard and pad have no way to reach the bar's Free button, and B52 never gave them one. A real path needs a
   design decision: a pad binding for Free camera (L3 already steps), or a cursor for the bar. Owner's call.
2. The "Battle free camera" setting is gone, so a player who wants the bar but not F in battle has only
   `--battle-free-camera=off`. Owner's call whether that is acceptable.
3. The bar-clear-of-turn-order rule rests on live stills: the census cannot fail in LayoutHost (the bar lays out
   narrower there than in the player). A self-test verdict on the real panel at 1280x720 would pin it.
4. B497's decision is untouched. With a field Free carried into a battle, the camera is the player's while the
   indicator and the Free button show the game's camera (the button unlit, the badge "Camera · auto"). F and the
   button now agree, the label is still wrong there.
5. The refused-F toast has no live shot; `--battle-free-camera` parsing has no EditMode test.
6. Free camera has no pad binding by default (`Always(FfxuAction.FreeCamera, ..., Key.F)`), so Settings ›
   Controls lists no pad key for it and the bar's cap shows a key only.

## Owner check (in the next build)

In a battle with Settings › Game › Battle camera controls on: press F. The camera is yours (badge "Camera · free"),
the battle is not held, F gives it back; Auto and F7 do too. Hover the top indicator: the bar shows "Free F",
unlit; click it: lit, the camera is yours; click again: back. Click Free, then confirm a command in the battle
menu: the free camera must not toggle. Turn the controls off and press F in a battle: a line names Settings › Game
› Battle camera controls, and the bar is gone. Rebind Free camera to another key: the bar's cap follows. At
1280x720 and at your 2738x1338 with UI scale 85%, both looks: the lit bar is clear of the turn order's name tags.
Start once with `--battle-free-camera=off` and press F: the line says the run was started with it off.
