land with follow-ups
reviewed head 992781846

# Review of lane B373 menu-page-glitches (glm-5.4, medium)

Branch `lane/menu-page-glitches`. The lane's head was `94765f735`. `ffxu-dev` was merged first (`2397c9bad`, 77
commits, no conflicts). The review added two commits: `74045fe4e` (the storm check) and `992781846` (docs). No
product code was changed by the review.

## Findings

1. **The live tab storm could pass after a pick reached the game. Fixed in `74045fe4e`.**
   `TabStorm` flagged a pick only by the control states 0x13, 0x14, 0x1b and 0x1c, and only in the frame where
   the state changed. In `tk.rs` a Confirm on an ability row passes 0x13 inside the same update (`ask` sets
   0x15 for the yes/no or 0x14 for the notice), and a Confirm on a stat row sets 0x1b for one update, then 0x1d
   or 0x1c. The storm reads the state once a frame, so at ×2/×3 it never sees 0x1b, and 0x15 and 0x1d were not
   in the list. With that yes/no up the page takes no tab click (`ClickTab` refuses `Where == Dialog`), the
   stray Confirm had left at a state that reads as a wait (so it was not counted a stray), and after the 60 s
   deadline the step passed with nothing failing.
   This is not a product bug today: the driver sends a Confirm on a list only for a row click, and a tab goal
   sends a Cancel from a view. It was a hole in the check that guards ×3, so a later driver change could have
   broken the owner's report 2251 again without the check noticing.
   Now `AfterPick` takes every state after a pick (0x13-0x17, 0x1b-0x1f) and `PickFault` fails the storm on
   such a state or on the game's yes/no or notice window, on every frame. The storm is skipped under the story
   tutorial, which drives the Aeons steps itself (a note in the run).

2. **The docs did not say what the checks do. Fixed in `992781846`.** The `--selftest-aeon-pages` entry in
   `docs/dev-tools.md` had no tab storm, and `--selftest-status-page` (lane B162, plus this lane's Next Page
   walk) had no entry at all.

3. **The hold timer is not reset by an unchanged frame. A note; not fixed.** In
   `ExtraStyledPage.RenderCore` a frame whose key equals the last drawn key returns before `Held()`, so
   `_holdSince` keeps the start of the earlier in-between spell. Drawn at X, in-between (timer starts), back
   to X with the same key (timer kept), more than 0.25 s at X, in-between again: that first in-between frame is
   drawn unheld. I found no game sequence that returns to the same record after an in-between state (a Cancel
   from a view goes to the roster or the tab bar, Next Page goes to another page, `Show(false)` resets), so
   there was no failing test to write. Follow-up 1.

## What was checked and holds

- **Never a lost or doubled input.** A click starts a goal at once; its taps go out only when the situation is
  ready, and outside the tutorial ready means the game's own wait state of that place (`AeonWaits`). So a tap
  made between waits is sent once at the next wait, never dropped for being early. It is dropped on purpose
  when another click replaces it, the player acts, the page is blocked or closed, the record is not the
  Aeons section (`Where == Other`), 5 s pass since the click, more than 80 taps were sent, the walk
  goes the wrong way, or the game does not answer the same tap again after 6 retries.
  It cannot be sent twice: 5 game updates between taps (`SettleUpdates`), a 1 s hold after every Confirm or
  Cancel that ends only when the game is settled somewhere new, one Confirm for a row click, and the view's
  opening Confirm is sent again at most 3 times and only while the game stays settled at 0xd with the tab
  cursor on the target.
  The hold cannot stick: if the game never settles the goal clears after 5 s; a closed page or menu clears it
  (`Show(false)` also resets the driver); the settle counts game updates and the hold wall-clock time, so ×1,
  ×2 and ×3 behave the same. The player's own Cancel key is raw game input and closes Aeons as before; FFXU's
  Back is one Cancel at the next wait.
- **The held frame.** `Show(false)` hides the layer at once and resets `_drawn` and `_holdSince`, so no stale
  page stays over the main menu or the field when the page or the menu closes inside the 0.25 s window.
  Status holds only while `st.ChrId == _model.ChrId`, and L1/R1 changes the member only at the settled state 4,
  where nothing is held: the new character's page is drawn at once.
- **The class.** Items and Equipment take input only at their control's wait state with the window up
  (`InputReady`), draw settled state only, and every goal clears at its own Confirm or Cancel, so nothing is
  drawn or tapped on an in-between state there. Overdrive sends one pending tap, only at `InputReady`.
- **Cost.** The hold path reads three fields and the stopwatch and returns: no allocation, no layout, since
  the frame is not rebuilt. Status's hold block is the same. This was read, not measured (follow-up 4).

## Tests that fail first

- The lane's new tests on ffxu-dev's runtime files (scratch commit `26deeaf14`: ffxu-dev's `AeonsPage`,
  `ExtraMenusDriver`, `ExtraStyledPage`, `StatusPage` and the two self-tests; `StatusOverdriveState.cs` kept
  because `Settled` is API only): 12 cases, 6 failed: `TheAeonPlacesTakeInputOnlyAtTheGamesWaitStates`,
  `TheAeonsPageKeepsItsLastFrameWhileTheGameMovesBetweenPlaces`,
  `TwentyFastTabSwitchesSendNoInputTheGameDoesntWaitFor(6,1)` and `(6,3)`,
  `NextPageKeepsTheSubPageOnTheGamesInBetweenStates`, `StatusPanelKeepsItsSizeOnEveryFrameAcrossNextPage`.
  The 6 that passed: the four storms with lag 0 or 3 (the old driver fails at lag 6, the ×3 case),
  `OverdriveKeepsItsBodyOnTheGamesInBetweenStates` (Overdrive was already right; the test pins it) and
  `TheStatusPagesSettledStatesAreTheGamesWaits` (it reads the kept API).
- The review's storm tests on the old check (scratch commit `abacf9732`, the old list moved into a helper):
  4 of 4 failed. ×1: "the ability pick's yes/no (0x15)"; ×2 and ×3: "the stat pick's yes/no (0x1d)"; and a
  yes/no over the stat list gave no fault.

## Fixes

- `74045fe4e` lane(menu-page-glitches): tab storm sees a pick's yes/no at x2/x3. `AeonPagesSelfTest`:
  `AfterPick`, `PickFault`, the storm uses them on every frame and is skipped under the tutorial. Tests in
  `AeonsPageTests`: `TheStormCheckSeesAPickOnAListAtEveryGameSpeed` (×1, ×2, ×3) and
  `TheStormCheckFailsWhileTheGamesYesNoOrNoticeIsUp`; the scripted game gets the yes/no path of a pick.
- `992781846` lane(menu-page-glitches): docs: tab storm, --selftest-status-page.

## Checks at 992781846

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode` with the prompt's filter
  (`FieldMenu|StatusOverdrive|AeonsPage|StatusPage|AeonPage|Input|TriangleHeader|ExtraMenus|Overdrive|CharacterRename`):
  259 of 259 passed (the lane's 255 plus the 4 new).
- `AeonsPageTests` with `TheStormCheck`: 32 of 32.
- `tools/native.sh build linux` and `install-unity linux` (the merge brought 5 native files): built at
  `992781846`. `tools/unity.sh build linux64`: Succeeded (0 errors).
- Live on x-left, developer save 109, player synced from `992781846`, windowed:
  `--selftest-aeon-pages --language=en --assume-focus` at ×1: PASS (aeons=10 readback=10 customize=True),
  storm 20 clicks, 21 taps, 0 stray; with `--speed=3`: PASS, storm 20 clicks, 21 taps, 0 stray (its log:
  `x3.00 folds the ticks as the booster does`; every tap in both runs is at a wait state). Both logs:
  `tutorial=False`, log-scan ok, no FAIL line.
- Not run by the review: the sweep `7 15 27` (no product code changed; the lane's was 3 of 3 exact) and
  `--selftest-status-page` (untouched by the review; the lane's runs at ×1/×3 passed with 0 odd frames).

Evidence: `.scratch/menu-page-glitches/review/` (`red.*`, `red2.*`, `green-storm.*`, `check.log`, `editmode.*`,
`native-build.log`, `build.log`, `live-*`). The x-left folder `/data/shared/ffxu-runs/menu-page-glitches-review`
is removed (276 MB, the player with it). x-boss was not used.

## Follow-ups

1. `ExtraStyledPage.RenderCore`: reset `_holdSince` when the frame's key equals the last drawn key (finding 3).
   One line; needs a test that reaches the sequence.
2. Pictures: this review cannot read images. Someone should look at the lane's Next Page frames
   (`04-next-*.png`) and `tab-storm-end.png`: each page keeps its own size, and Aeons stays open on Attributes
   with no notice.
3. `AeonWaits` is not applied under the story tutorial (B196's design). The tutorial's own steps have no
   wait-state gate; if a tutorial ever misfires a tap, look there first.
4. The hold path's cost was read, not measured. One `--aeon-cost` and `--status-cost` run at the next build
   would pin "no allocation" with a number.
5. `TabStorm` waits up to 60 s when the driver never settles. The other steps fail after 5 s without progress;
   the storm could use the same rule.
