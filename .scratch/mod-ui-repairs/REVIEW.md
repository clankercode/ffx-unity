land
Reviewed at 49b3b48d3 (Opus 5.6 xhigh independent review 2)

**0 blockers, 0 majors, 4 minors.** Both majors and all 11 minors of review 1 are fixed. The lane merges into `ffxu-dev`
without a conflict, and the merged tree compiles and passes its tests. None of the 4 minors needs a fix before landing; two
of them are older than the lane.

"Run" means I ran it for this review. "Read" means from the code only. My probes are in `r2/R2ProbeTests.cs.txt`; they ran
in a scratch copy of the merged tree.

## Review 1's findings

| Finding | Verdict | What I checked |
|---|---|---|
| **M1** more than 16 windows on one anchor | Fixed | The guard now tests `holders`, which is what fills the array. Run: 17, 18 and 24 windows side by side pass. My probe with 24 windows on one spot: no exception, all on screen, none moves between frames (but N4). |
| **M2** Save Editor, quick second press | Fixed | `attr_pending` is cleared right before `ffxu.ui.window`, with no yield between. Run: a press after 0, 1, 2 and 3 slices each asks for 7118. A refused edit still clears it. |
| **m1** second mouse button | Fixed | A move without the left button counts as its release, and PointerUp always frees the pointer. Run: section, card, button, list row, with events sent through the panel. The title and grip have a similar older fault (N3). |
| **m2** password box loses the keys | Fixed | The window's root gives them back whenever anything in it lets the pointer go. Run: 11 cases, `[x]`, grip, scrollbar and chart node among them. My probes: the box also keeps the keys after a real drag of the title and of the grip; a mod's own text field keeps the keys it was given. Rename: see N1. |
| **m3** toasts stay moved | Fixed | Reset when the feed is empty and in `TurnOff`. Run: both cases. |
| **m4** chart height dropped by `ui.set` | Fixed | The asked height is kept apart from the laid-out one; `height = 0` fits the graph again. Run. |
| **m5** docs, drag rule | Fixed | Read: the text matches `OnClick` and UI Toolkit's buttons. |
| **m6** a word stopped the mod | Fixed | All five kinds answer false to a word, `true` and `nil`, and keep what they show. Run. The docs name the errors that remain. |
| **m7** panel lines cut silently | Fixed | A 17th line gives the count. Run: 16, 17 and 20 lines, table and string, with and without a final line end. |
| **m8** stepped window's `[x]` covered | Fixed | Overlap is tested on the stepped and the unstepped place. Testing both is right: the lane's mutant shows the stepped one alone puts a third low window on the second. Side effect: N2. |
| **m9** note looks like an entry | Fixed | The box is hidden on the note's line and returns when an entry takes that line. Run. |
| **m10** dev screens share the pad | Fixed | Room graph and ATEL view: the windows take nothing, and L2 still held on closing does not fold one. Run. Naming the two screens is right: the airship board captures input too, and mod windows use the pad there (read). |
| **m11** misplaced doc comment | Fixed | Read. |

**The two older tests are not weakened.** `PanelsAndLogsAreKeptSmall` still pins an exact line count and now the note's text
as well. `Api35ATableReads...` now expects `false` for a word and unchanged rows, and still expects the error for a wrong
row. Both follow from m7 and m6.

**Red runs:** I did not repeat them. The totals in `fix1-red.txt` (28 failed of 64) and `fix1-mutant.txt` (1 of 36, 7 of 63)
match their result files. The lane says itself that 3 of the 28 were mistakes in its tests.

## New findings

**N1. Minor. Rename opened with the mouse no longer selects the old name.** `NameEntryView.cs:136`. Run.
Open the box with a click on a character's row, then type B:

| | Before | Now |
|---|---|---|
| Opened by a click | `B` (the name was selected) | `TidusB` |
| Opened from code, as Enter and the pad do | `TidusB` | `TidusB` |
| After a click on an on-screen key (C) | `B` (the typed name was lost) | `TidusCB` |

The last row is a real gain, and mouse and keyboard now agree. The cost is that a mouse user must delete the old name first.
`fix-1.txt` says the rename box changed, but not this effect, and no lane test covers it. If the owner misses it, select all
once in `OpenManual`.

**N2. Minor. One doubled window shifts the whole row beside it.** `ModWindows.cs:598-601`, `docs/modding.md:294`. Run.
Windows at x = 0, 0, 210, 420, 630, each 200 wide, end at (16,16) (56,56) (266,56) (476,56) (686,56). Each steps off the one
before it, as m8 asked, and every title stays visible. But the docs say windows put side by side "stay where they are".
Fix: add "unless one of them had to step aside".

**N3. Minor, older than the lane. A title or grip drag goes on after the left button is up while another button is held.**
`WindowDrag.cs`, `WindowResize.cs` (`OnPointerMove`). Read. This is m1's cause in the two handlers m1 did not name: the drag
ends only when the last button goes up. Fix: the same `pressedButtons` test.

**N4. Minor, older than the lane. Past 16 windows on one spot, later ones can cover each other.** `ModWindows.cs:568`. Run.
Of 24 windows on one spot, five end at (56,639). Only the first 16 are kept clear of. It takes two mods, and before this fix
the side-by-side form of it threw. No action needed.

## Merge into `ffxu-dev`

- **Conflicts:** none, `git merge-tree` exit 0, 0 conflict markers. `ffxu-dev` moved during the review; I checked at
  `e04b9a475` and again at `3fe2255aa` (merge base `34592fe48`, merged tree `97ef355ba`).
- **Files changed on both sides:** `docs/dev-tools.md` only. `ui-api66-foundations` is new files, not yet wired into
  `ModHost` or `ModWindows`.
- **Merged tree, run at `e04b9a475`:** compiles; 1234 total, 1233 passed, 0 failed, 1 skipped. That covers the lane's
  tests, the four new API 66 test classes and my 13 probes. `3fe2255aa` adds only `tools/release.sh`, its test and docs.
- **Unwanted changes:** none under `Settings/*.asset`, `ProjectSettings/`, `Packages/`, `native/` or `upstream/`.

## Checks run at 49b3b48d3

| Check | Result |
|---|---|
| `git status --short` | clean, before and after |
| `tools/check-privacy.py` | clean |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 |
| `check-test-filter.py`, `filter.txt` + guards | ok, all 13 changed classes selected |
| `check-test-filter.py`, the review brief's filter | **fails**: leaves out 4 of 13 |
| EditMode, the review brief's filter | 411 total, 411 passed, 0 failed, 0 skipped |
| EditMode, `filter.txt` + guards | 1493 total, 1492 passed, 0 failed, 1 skipped |

The one skipped, in both the lane and the merged run, is `Api41EveryFieldResolves...`, which needs `FFX_GAME_DIR`.

**For the landing run, use `filter.txt` + guards and add `NameEntry|CharacterRename`.** The brief's filter misses
`AirshipFixesB572Tests` and three `ModdingTests` files, the two changed older tests among them. `filter.txt` in turn leaves
out the name box's own 21 tests, though the lane changed `NameEntryView`. The two runs above cover both sets.

## Not checked

- No player was run, by me or by the lane since review 1. Two-button presses with a real mouse, the password box, the
  toasts' place and the developer screens with a real pad are proven in EditMode only.
- No IL2CPP build, no Windows, no touch input.
- The merged run used the main tree's installed native plug-in, not one built from the merged sources.

Left in `.scratch/mod-ui-repairs/r2/`: the probe source, run scripts, logs and four result files. The merged copy is deleted.
