ready 05d35eec4

# B460 small-ui-fixes-4: report

Branch `lane/small-ui-fixes-4`. Commits:
- 1526ad5db: the lane's work.
- 05d35eec4: merge of ffxu-dev at 3d44170fb, which brings in B436 jecht-sphere-map. The merge was clean.

## What changed

### 1. Fixed-width fold marks (owner, Calm Lands, "Smarter Autobattle")
- **New `Runtime/UI/FoldMark.cs`.** The fold mark is a chevron that the label paints itself, through its `generateVisualContent` with `painter2D`, in a fixed box over the label's left padding.
  - Folded, it points right. Open, it points down.
  - The label's text no longer carries a glyph, so the words start at the same x either way.
  - The chevron takes the label's text colour by default, or a tint for rows that change colour.
- **Every fold row in a mod window uses it** (`ModWindows.cs`):
  - foldable window titles (box 18 px);
  - `section` heads (15 px, tinted to the section colour or muted when disabled);
  - list rows that start with `▸ ` or `▾ `. Those two characters become a chevron, the rest of the row is the text, and the box is 24 px.
- **Esc › Mods** (`ModActionsView.cs`) uses it too: section headers, and action labels that start with `▸ `/`▾ ` (Primer Guide regions).
- **primer-helper** now writes `▸ `/`▾ ` in place of `> `/`v `.
- **Self-test check.** `ModRuntime.DrawnFold` lets `AirshipHelperSelfTest` check the drawn mark instead of the "> "/"v " text.
- **Docs.** `docs/modding.md` describes the fold-mark rule for mod authors (lane B460).
- **First try, found in the live picture.** The chevron was first a child element inside the Label. A child stops a Label from measuring its own text, so the title row shrank to 32 px, the words were clipped, and the body overlapped the title. The EditMode tests did not catch it.
  - It is now painted with no child.
  - The title test checks that the label has `childCount == 0` and that its content height is at least the text height.
  - The live window heights are back to 52.5 px folded and 101 px open; HEAD gives the same.

### 2. Airship Helper: "Hide when all destinations are found" (owner, airship bridge)
- **Setting.** New bool setting `hide_when_all_found`, on by default (`mod.toml` + `main.lua`).
- **9/9 on arrival.** If all 9 destinations are found when the player arrives at the NavMap or password screen, the window does not show itself. The decision is made once per visit, at entry.
- **9/9 reached on the screen.** The window stays, folded to its title as before, until the player leaves. The next visit keeps it shut.
- **Opening by hand.** Esc › Mods › "Show / Hide Airship Helper window" (`toggle-window`) still opens and closes it.
- **Changing the setting.**
  - Turning it off shows the window at once if it was hidden this visit.
  - Turning it on takes effect on the next visit.
- **Self-test.** `AirshipHelperSelfTest` shot-only, on a 9/9 save:
  - it now checks that the window stays shut on arrival;
  - then it opens the window through `toggle-window`, which checks the by-hand case live.
  - Before this change, the self-test waited for the window to open by itself, and it failed on devsave 108 with the new default.
- **Older test.** `ModdingApi17Tests` turns the setting off for its older walk test.

## Tests
- **Compile.** `tools/unity.sh check` reports compile ok, before and after the merge.
- **EditMode, lane filter** (`ModWindows|ModdingFoldView|ModActions|AirshipHelper|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`):
  - final code before the merge: 318/318;
  - after the merge, with `|JechtSphere` added: 327/327.
- **Fails first.** I ran the new tests against HEAD's runtime, Lua and toml, with the new tests in place:
  - `AirshipHelperStaysShutOnArrivalWhenAllNineAreFound`, `…ReachingNineOnTheScreenStaysUntilThePlayerLeaves` and `…WithTheSettingOffShowsAtNineAsBefore` fail on HEAD:
    - the setting index is 0, not 1;
    - "the next visit with 9/9: Expected <empty>";
    - Expected True but was False.
  - `SectionHeadsAndFoldListRowsKeepTheirWordsStill` fails on HEAD: the section head's words are not drawn alone.
  - `AFoldableTitlesWordsStayAtOneXFoldedAndOpen` fails on HEAD: the words start at x 987.00 folded and 986.00 open, because '>' and 'v' have different widths in a fixed-width window anchored top right.
  - All of them pass on the lane code.
- **Airship-helper Lua tests.** They are the three `AirshipHelper*` EditMode tests above, which load the shipped `main.lua`. They are included in the counts.
- **Live on x-left.** `--selftest-airship-helper=shot-only --airship-helper-primers --devsave=108 --mods --look=remastered`:
  - log line: "9/9 on arrival: window stays shut; opening it from Esc › Mods";
  - result: PASS;
  - log scan: 0 exceptions.

## Pictures (looked at)
All of these are in `.scratch/small-ui-fixes-4/pics/`.
- `old-both-crop.png`: HEAD from the primer-guide evidence, with the text marks `> `/`v `.
- `both-crop.png`: the first try. The chevron was a child element, and the title rows were clipped. Not shipped.
- `new-both-crop.png`, from `new-01b-primers-folded.png` and `new-01c-primers-open.png`: the final code, live on x-left at 1280×720 Remastered.
  - Al Bhed Primers folded and open, with Airship Destinations beside it.
  - The chevron points right when folded and down when open, and "Al Bhed Primers" starts at the same x both ways.
  - The "Omega Ruins (1 missing)" row has its own chevron.
  - Row heights match HEAD.

## Follow-ups
- **Other font glyphs.** Other UI outside mod windows that still uses a glyph as a fold mark could use `FoldMark`. I found none in the mod paths. I did not survey the whole game UI.
- **Third-party mods.** A mod that writes its own `> `/`v ` prefixes still draws them as text. Only `▸ `/`▾ ` become chevrons. `docs/modding.md` says so.

## Owner-check text
> **B460 fold marks + Airship Helper hide (build after landing).**
> 1. Calm Lands, any battle: click the "Smarter Autobattle" title to fold and unfold it. The words should not move; only the small chevron left of them turns from right to down.
> 2. On the airship with all 9 destinations found, open the destination screen. The Airship Destinations window should not appear.
> 3. Open it by hand from Esc › Mods › "Show / Hide Airship Helper window". It should appear and work as before.
> 4. To turn the hiding off: Esc › Mods › Airship Helper › "Hide when all destinations are found".

## Clean-up
- x-left: `tools/xleft.sh clean --all` removed `/data/shared/ffxu-runs/small-ui-fixes-4` (260 MB).
- x-boss: there was nothing on the box.
- The scratch backup tar and the patch script have been deleted.
