land with follow-ups
reviewed head a1b247d0e (lane a3544acd0 + subtitle confirm test 054582e4c + ffxu-dev 8e0d32680 merged)

# B280 ui-scale-2: independent review (Opus high)

The earlier review is REVIEW-1.md (round 1, Opus high, on 1afc4bbed). This file is the final review, done on the reported
head. Fix commit: 70f1a1584.

## Findings

1. **Fixed (70f1a1584). Boxes were sized from the saved setting, not the drawn one.** `ScaledBox.Grow()` read
   `UserSettings.Current.UiScale`, but `Ui` draws at `_scaleSetting` (the last `Ui.SetScale`). Several self-tests scale
   the panel with `SetScale` and never save: PcMenuBench `open_scaled`, GameStopped `--stop-ui-scales`, PortraitSelfTest,
   and RonsoHint. In those runs the Esc shell, the battle status line and the dialogue width cap were sized for 100%
   while the panel drew at 125% or 150%. The fix adds `Ui.ScaleSetting`, which is the last `SetScale` or else the saved
   setting, and `Grow()` now reads it. Test: `BoxesFollowTheScaleTheUiDrawsNotOnlyTheSavedOne`.
2. **Owner question, kept open.** Enter or the pad's South on the Interface scale row resets it to 100%, and since this
   lane the same Confirm dispatch also reaches Subtitle size (pinned by the lane's uncommitted test, committed as
   054582e4c). One stray press loses the user's size. This is left for the owner to decide.
3. **Note, not a bug.** The loading screen stops at panel scale 1, and its reference stays fixed at 1280×720. In
   portrait that differs from `Ui` (`SafeArea.Reference` 960×1280). This predates the lane; it is follow-up (a).
4. **Note.** Two added lines are over 120 characters. Not changed.

## Checked and fine

- **Range.** I recomputed it from `PixelsPerUnit`. Floor: 40% at 720p, 27% at 1080p, 20% at 3440×1440, 14% at 4K, 36%
  at 1080×1920. Top: 162% landscape, 121% at 9:16. The stored clamp is 5-162% and runs once in
  `UserSettings.Sanitize`. Each window shows the setting held to its own range (`Shown`) without writing it back, so a
  bigger window gets the saved value back and nothing loops on resize. `Tick` only refreshes the row.
- **The drag.** A held drag only shows each stop (knob and value, 0 B per frame). It applies after a 0.2 s rest or on
  release. Keys, pad and wheel apply at once. I checked the ways a drag can end without a normal release:
  - Esc during a drag closes the menu, and `OptionsPanel.Tick(false)` calls `Release()`, which applies the stop shown.
  - Losing focus or releasing outside the window is caught by the open tick's `PointerHeld()` (mouse, touch or pen).
  - Closing Settings mid-hold is the same path as Esc.
  - `Release` frees pointer capture, `_retake` and `HoldForTest`. No state is left half-applied.
  - The bench suppresses saves during its drag and restores `UiScale` (round-1 finding 4 is fixed).
- **Views.** I looked at the esc-menu, settings-interface, battle and dialogue sheets myself at min/100/max on five
  windows. Nothing clips, overlaps or goes off-screen. The portrait Esc shell fits at 121%. The battle help box sits
  flush at the top-left corner at every size with its border intact; that placement predates the lane. The views left
  unscaled on purpose (dev overlays, state overlay, movie, setup, mod panels) are right to be, for the reasons in the
  report.
- **Merge with B287.** `LoadingScreen.LateUpdate` updates the scale first and then calls B287's `Tick`. The
  `GameStopped`/`Clear` path is unchanged. `GameStoppedClearsShownScreenAndAllHolds` and
  `GameStoppedClearsPlainRoomChangeScreenWithoutLoadCover` both pass.

## Checks (run by me)

- `tools/unity.sh check` on a1b247d0e: FFXU compile ok.
- `tools/unity.sh test EditMode "InterfaceScale|SubtitleScale|OptionsPanel|LoadingScreen|PcMenu"`: 144/144 on a1b247d0e.
  After the fix (70f1a1584): compile ok, 145/145.
- **Mutation (mine).** Confirm on the row made a no-op (`row.Change` d == 0 → nothing). Result: 1 of 47 InterfaceScale
  tests fails, `TheSettingsRowStepsResetsAndShowsWhatIsDrawn`; the sources were restored afterwards. The lane's
  mutation sets A-E (mutations.md) cover the rest.
- **Sweep.** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale-2-review tools/xleft.sh sweep 7 15 27`, x-left, player
  built from a1b247d0e (`build linux64` Succeeded, `xleft.sh sync`). Result: 3/3 PASS, 3 exact map/update matches,
  median/worst mean RGB 6.897/9.366. The fix changes nothing at the saved 100% setting, so the sweep was not rerun for
  it.
- Privacy: clean. Both boxes cleaned (x-left removed 292M; x-boss had nothing).

## Follow-ups

- (a) The loading screen's reference resolution: use `SafeArea.Reference` so portrait matches `Ui`, or lay its list
  box out in panel units so it can follow the full range.
- (b) A live pointer-drag self-test that drives a real drag through the player. EditMode covers the row logic and the
  screen-x seam, but not the UI Toolkit event path.
- (c) Wrap the two lines over 120 characters.

## Owner check

Settings › Interface › Interface scale:
1. Drag the slider. The % and the knob follow each stop. The menu resizes when you pause for about 0.2 s or let go,
   and it never jumps between two stops.
2. Press Esc while still holding the drag. The menu closes, and on reopening the size is the stop you were on.
3. Left/Right, the pad and the wheel each step once and apply at once. The "100%" button resets.
4. **Question:** Enter or the pad's South on the Interface scale or Subtitle size row also resets it to 100%. Keep it,
   or make confirm do nothing on these rows?
5. The top is 162% (landscape) or 121% (portrait). The floor is 27% at 1080p and 14% at 4K. Check that the text there
   is still readable for you.
6. An old 400% settings file opens at 162%. A file saved on a 4K window at 14% opens on a 1080p window at that window's
   floor (27%) and goes back to 14% on the 4K window.

## Left in .scratch/ui-scale-2/

- REVIEW-1.md: the round-1 review. review/: gate, test, mutation, build and sweep logs plus their PID files, the
  evidence for the checks above.
- The lane's own pictures, sheets and logs, as the lane left them (938 MB, mostly pics/). The lead may prune pics/
  after landing.
