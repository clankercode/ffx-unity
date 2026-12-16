land with follow-ups
reviewed head f0289decc

# B460 small-ui-fixes-4: review (Opus, medium)

The lane was ready at 3ca6b0f67. I merged ffxu-dev in e976eaa41 (1cb59c446, release.sh only, no conflicts) and made
one fix, f0289decc.

## Findings

### FoldMark (`Runtime/UI/FoldMark.cs`): no problems found
- **Allocation.** `Attach` runs once per label (a `ConditionalWeakTable` entry plus a delegate). `Draw` works on
  floats and `painter2D` only. `Set` and `Tint` change nothing when the state is unchanged. Nothing is allocated per
  frame.
- **Repaints.** `MarkDirtyRepaint` is called only when shown, open or the tint changes. The left padding is written
  only when it differs. `ApplyFold`, `UpdateSection`, the list update and the Esc › Mods build all go through these
  guards.
- **UI scale and both looks.** The mark is drawn in the label's local px, so the panel's scale scales it like the
  text. The colour comes from `resolvedStyle.color` or a tint, never from a look.
  - Live x-left Remastered at 1280×720: the primer window title is 52.5 px folded and 101.25 px open, the same as
    the lane's HEAD figures.
  - I did not take a Classic picture: the code has no look-dependent path.
- **Text height and clicks.**
  - The label has no child. The mark adds padding only, so the label measures its own text.
  - Title clicks stay on the Root/WindowDrag handlers, which are unchanged.
  - List rows are Buttons with the mark painted on the Button.
- **Callers.**
  - No caller still adds a child mark.
  - No C# test or self-test still builds or expects `"> "`/`"v "` (grep over Runtime and Tests).
  - primer-helper writes `▸`/`▾`.
  - No other bundled mod writes `"> "`/`"v "` row prefixes; smart-autobattle's `">"` is a comparison operator.
- **Not in scope:**
  - `SphereGridView.cs:2019` and `RoomGraphView` still put `▾ `/`▸ ` glyphs in text.
  - The Mods page cards already draw their own chevron element (`pc-mod-arrow-glyph`).
  - Listed under follow-ups.

### Airship Helper "Hide when all destinations are found": one bug, fixed
- **Fixed: a visit that began hidden never re-showed when fewer than 9 were found on the screen.**
  - Example: at 9/9 on the NavMap, load an 8/9 developer save.
  - The map ID doesn't change, so no new visit starts, and `visit_hidden` stayed true.
  - The window stayed shut until the player left the airship screen.
  - Fix: `draw` clears `visit_hidden` while on the screen as soon as `all_found` is false.
  - This only runs while hidden, and `ffxu.airship.destinations()` returns its cached table while the mask is unchanged.
- **The other edge cases are correct as written:**
  - Turning the setting off at 9/9 shows the window at once, and turning it on applies from the next visit (existing
    test).
  - Esc › Mods `toggle-window` works while hidden, because `pinned` overrides the hide (existing test, and live on
    x-left).
  - Leaving the airship screen and coming back takes a fresh decision (existing test).
  - A 9/9 save loaded while the window is open on the NavMap keeps the window until the player leaves, folded to its
    title. This is the same rule as "9/9 reached on the screen", and it matches the docs.
- **Per-frame allocation.** The mod has no `update` handler; `draw` runs only on events (`map_loaded`, `menu_close`,
  `airship_changed`, settings, actions). The new branch adds no tables or strings.

### Mod API
- The API number is unchanged. No new Lua function or field was added.
- `hide_when_all_found` is a bundled mod's own setting and `toggle-window` keeps its behaviour, so no API slot is
  needed and none of 1-37 is taken.
- `docs/modding.md` describes the fold-mark rule (`▸ `/`▾ ` rows) and the new setting. I added the re-show rule for
  fewer than 9 found.

## Fixes
- f0289decc `lane(small-ui-fixes-4): review: show Airship Helper again below 9/9`
  - Lua fix, docs line, and the new test `AirshipHelperHiddenAtNineShowsAgainWhenFewerAreFoundOnTheScreen`.
  - Before the fix the test fails: "8/9 on the screen: the helper shows again. Expected: property Count equal to 1,
    But was: 0".
  - After the fix it passes.

## Checks
- `tools/unity.sh check` after the merge: FFXU compile ok.
- `tools/unity.sh test EditMode "ModWindows|ModdingFoldView|ModActions|AirshipHelper|Modding|SafeScroll|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFontsTests"`
  on the fix: 344/344 passed, 0 failed, 0 skipped (result XML).
- Player built at f0289decc (Mono, linux64, 0 errors). Two live runs on x-left, headless, Remastered 1280×720, devsave
  108:
  - Run 1 (`--selftest-airship-helper=shot-only --airship-helper-primers`): PASS.
    - Log: "9/9 on arrival: window stays shut; opening it from Esc › Mods".
    - Primer title 52.5 px folded and 101.25 px open, the same as HEAD.
    - Picture `review/pics/titles-crop.png`: chevrons right when folded and down when open, words at one x.
  - Run 2 (`--selftest-mod-actions`): PASS.
    - Picture `05b-cheats-off-locked`: Esc › Mods section heads drawn with the chevron in a fixed box, names aligned,
      rows not clipped.
    - The full-size pictures were looked at, then deleted to keep the folder small. The crop is kept.
- Clean-up: x-left run folder removed (396 MB); x-boss had nothing.

## Follow-ups
- **Other UI that puts a fold glyph in text:**
  - `SphereGridView.cs:2019` writes "Fill Empty Node" with `▾ `/`▸ `;
  - `RoomGraphView` marks focused rows with `▸ `;
  - these could use `FoldMark` (outside B460's scope; the owner's report was about mod windows).
- **Third-party mods** that write their own `"> "`/`"v "` row prefixes still draw them as text (documented).
- **A Classic-look picture of a folded title** was not taken; the code has no look-dependent path.

## Owner-check text
> **B460 fold marks + Airship Helper hide (build after landing).**
> 1. Calm Lands, any battle: click the "Smarter Autobattle" title to fold and unfold it. The words should not move;
>    only the small chevron left of them turns from right to down.
> 2. On the airship with all 9 destinations found, open the destination screen. The Airship Destinations window
>    should not appear.
> 3. Open it by hand from Esc › Mods › "Show / Hide Airship Helper window". It should appear and work as before.
> 4. To turn the hiding off: Settings › Mods › the Airship Helper card › "Hide when all destinations are found".
>    (Corrected by the review: REPORT.md said Esc › Mods, but mod settings are on the mod's card in Settings › Mods.)
