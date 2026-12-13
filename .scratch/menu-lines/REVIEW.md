land with follow-ups
reviewed head 5a260b476

# B293 menu-lines: independent review (Opus, high)

The lane reported ready at 9e33686be. I reviewed it merged with ffxu-dev at 22e02489c (merge d8ccf0000) and found three
real bugs, all fixed below. Two of them were things the lane's own tests could not see.

## Findings

1. **Headers: the census measured lines, not overflow, and only in English.** The Yoga census
   (`TriangleHeaderLayoutTests`) builds every Triangle header with the English labels, so all rows were short enough
   to stay on one line even with `flex-wrap: wrap` put back. With the wrap rules reverted (mut1) only the text check
   `TriangleMenuHeaderStyleRulesForbidWrapping` failed; every layout case still passed. So the lane's
   "6/7 tests fail" mutation came from the stubbed nav, not from the layout tests catching a wrap.
   A long-label case (German/French-length invented labels ×1 and ×3, at 27%, 100% and 162% across all viewports)
   found a real overflow on the head: the Overdrive tab bar kept `flex-shrink: 0` on its buttons, so at 4:3 27% tab 1
   ended at x 2840 against a 2540-wide bar, off the right edge of the safe area. The census also never tried the
   real low end of the Interface scale (the setting clamps to 5-162%; the census ran 30-200%). Fixed in 4e27d33fb.
2. **Navigation: Confirm during a walk picked the wrong mode.** `FocusMode` / `PartyPickerDriver.Focus` walk the game
   cursor one tap at a time while the page already lights the target. Confirm pressed before the walk finished went to
   the game unchanged, so it equipped (or picked) whatever mode the game cursor was passing through, not the one the
   player saw lit. Fixed in 51376ba44: while a walk is in flight, Enter, numpad Enter, the bound Confirm key and pad
   South are taken from the game (`GameInput.WithholdConfirmPress`, held until released) and turned into the driver's
   click goal for the lit target (`ClickMode` / `Click`), which walks there and then confirms once.
3. **Party picker: arrows ignored the centred short last row.** `.picker-cards` centres each row, so a short last row
   is drawn shifted right by half a card per missing card, but `ResolveGridMove` gave it left-packed x. Down from the
   middle card of a full row went to the wrong card. Fixed in 8c2762d28 (x = column + 0.5 × missing cards; ties go to
   the lower index, as everywhere else in `MenuLayoutNav`).

Checked and fine (no change):

- **`SuppressDirectionalInput` never sticks.** It is set only from `SyncHorizontalNav` while the page is open and
  input-ready, and it is reset on every exit: leaving the page, Esc/Back, the menu closing, battle or cutscene
  (blocked transitions), F7 (rebuild runs the same reset), focus loss (the poll is skipped and the flag is re-derived
  next frame) and `RealDataIsolation` between tests. A release barrier keeps an arrow held across the
  reset from leaking into the next screen. It covers only the directional scans and the pad d-pad/stick bits, so
  other screens' arrows are untouched. The per-frame path allocates nothing (fixed arrays, no LINQ, struct enumerator).
- **The `RealDataIsolation.cs` line** only resets the new static to false between tests; it does not weaken the
  real-data guard.
- **Edges stop**, in both FFXU's layout and the game's cursor; mouse `ClickMode` clears a running `FocusMode`;
  mixed mouse and keyboard keep the cursor in step (the walk target is re-derived from the live cursor each frame).
- **Other `nowrap` header children** that do not shrink (titles, badges, counters) carry fixed FFXU text or numbers,
  not game names, so they cannot grow with a translation.

## Fixes (commits)

- 51376ba44: Confirm mid-walk confirms the drawn highlight (Overdrive + party picker), with tests.
- 4e27d33fb: Overdrive tabs shrink and ellipsize long labels; long-label census ×1/×3 at 27/100/162%.
- 8c2762d28: picker arrows follow the centred short last row; test expectations updated.
- 62346b0b0: live self-test presses Confirm mid-walk and checks the equipped mode.
- de5ff2d2f: merge of ffxu-dev d4b181130 (B291 capture-helper, B303 build-waits); clean.
- 5a260b476: merge of ffxu-dev 783a1322c (B289 arena-ui, B301 cloister-shiva); `Runtime/UI/README.md` conflict,
  both sections kept (B293 and Monster Arena). Arena never sets `SuppressDirectionalInput` (only the picker and
  Overdrive do), so the two do not interact.

## Checks

- On 5a260b476 (final head), after rebuilding and installing the native plug-in: `tools/unity.sh check`
  `FFXU compile ok` (`review/check7.log`); the filter below plus `NativeExports|Arena`: 3440 total, 3403 passed,
  0 failed, 37 skipped (`review/test6.xml`). The live run and sweep below are from de5ff2d2f, which differs from the
  final head only by that ffxu-dev merge.

- `tools/unity.sh check` on de5ff2d2f: `FFXU compile ok` (`review/check6.log`).
- `tools/unity.sh test EditMode "FieldMenu|Overdrive|InterfaceScale|MenuList|TriangleHeaderLayout|SphereGridView|PartyPicker|UssStyleSheet|RealData"`:
  plus `NativeExports`, on de5ff2d2f after rebuilding and installing the native plug-in for the merged B291 exports:
  3425 total, 3388 passed, 0 failed, 37 skipped (`review/test5.xml`). Before the native rebuild the only failure was
  `NativeExportsTests` (4 new B291 exports missing from this worktree's old plug-in), not a menu-lines issue.
- Mutations (each run with only that change reverted; XMLs in `.scratch/menu-lines/review/`):
  - wrap rules reverted on the lane head (mut1): only the style-rule text test fails; the layout census passes. This is the
    blind spot in finding 1.
  - wrap rules reverted with the new census (mut3): `HeadersWithLongTranslatedLabelsStayOneLineInsideTheScreen(3)` and
    the style-rule test fail.
  - long-label census on the lane head without the USS fix (long2): `(3)` fails on the Overdrive tabs; with the fix
    (long3) 43/43.
  - picker centring reverted (mut4): `WrappedMultiRowPartyPickerUsesSharedLayoutNavAndFocusesWithoutConfirming` fails
    (40/41).
  - Confirm-mid-walk tests: they call the new API (`TakeConfirmDuringWalk`, `Click` on the focused row), so they cannot
    pass without the change; I did not run a separate mutation for them. The live self-test step below covers the
    real input path.
- Live `--selftest-menu-lines --devsave=95 --menu-lines-overdrive` from de5ff2d2f on x-boss (hidden, 1280×720):
  PASS, 0 exceptions (`review/live1-player.log`). Sphere Grid header, party pills, stock chips and stats one line in
  both looks; Overdrive title, gauge and tab rows one line; Tidus 6/17 walk 9/9 (two edge stays); Confirm pressed
  during a Down×2 walk (`walkInFlightAtConfirm=True`) equipped Slayer, the lit target, not a mode the game cursor passed on the way;
  page cost mean 0.0088 ms, p95 0.0259 ms over 158 frames. I looked at all four pictures (`review/shots/`):
  every header line is single and inside the panel, the tab bar sits inside the frame, learned modes are lit in
  their drawn slots.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-lines-review tools/xleft.sh sweep 7 15 27` on x-left from de5ff2d2f:
  3/3 PASS, 3 exact map/update matches, median / worst mean RGB 6.891 / 9.218 (`review/sweep-report.md`).
- Both boxes cleaned (`--host x-left clean --all`, then `--host x-boss clean --all`); `.build/player` removed.

## Follow-ups

- The live Overdrive cost sample's `gc_bytes` counts everything allocated in the frame, not just the page, so it is
  an upper bound. A page-scoped counter would make it a real check.
- The census keeps the 30-200% range for its main sweep; only the long-label test covers 27%. A census at the true
  5% floor needs a design call (at 5% nothing is readable), so it is left out.
- Pad repeat for held arrows on the Overdrive grid follows `MenuLayoutNav`'s repeat; it was not live-tested with a
  physical pad.

## Owner check

- Overdrive › Set Mode with a member who knows only some modes: press Down twice quickly and then Enter (or pad A)
  straight away. The mode that is lit when you press Enter is the one that gets set, not the one between.
- Party picker with a short last row (for example 5 or 6 members): the last row sits centred; Down from a card in the
  row above goes to the card drawn below it, or the nearest one.
- Any Triangle page in German or French (if a translation is loaded) at a small Interface scale: header tabs stay on
  one line inside the screen, and long names end in "…".
