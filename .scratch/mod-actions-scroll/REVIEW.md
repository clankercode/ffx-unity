land with follow-ups
reviewed head 5c46b7a73

# B446 mod-actions-scroll: lead review

Reviewer: the lead (Opus is at its cap and GLM is paused).

## Findings
- **Up/Down moving one row:** sound. The cursor jumped back because UI Toolkit sends a PointerEnterEvent when the
  list scrolls a new row under a pointer that has not moved. Rich rows and inline buttons now pick on
  PointerMoveEvent, and only for the mouse. A rebuild back to row 0 re-scrolls to row 0. Tests:
  FourDownPresses (rich and plain), AListRebuiltWith…, ARebuildKeeps…; each fails before the fix (lane report).
- **Fixed-height description and status line:** the lane held their height by shrinking the text to 13 and 12 px.
  In after/05d-spheres-granted at 1280×720 both read badly. The owner asked for a fixed height, not smaller text.
  **Fixed in 5c46b7a73:** the description is 16 px in a 44 px box (two lines, wraps, ellipsis); the status line is
  15 px in a 22 px box (nowrap, ellipsis). The stylesheet test now asks for at least 15 px, a box at least 1.3 lines
  high (2.6 lines for the description), and no larger than the rows' type (17 px).

## Checks
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "ModActions|MessagePages|SaveEditor|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  83/83 passed (`.scratch/unity-EditMode.Fb1qUpS8.xml`).

## Follow-ups
- The lane's stills predate the size fix. The owner check covers how the new size looks in a build.

## Owner check
Esc → Mods → a mod with many actions (Save Editor › Ronso Rages): hold the pointer over the list and press Down
several times. The cursor moves one row each press and never jumps back. The description and status lines under
the list keep their height whatever they say, and their text is as easy to read as the rows.
