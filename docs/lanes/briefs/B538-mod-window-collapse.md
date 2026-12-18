# B538 mod-window-collapse: collapsing a mod window shrinks it to its title bar

Owner report, build 243, Remastered, Omega Ruins. Read only its text, screenshot, `map.png` and `snapshot.txt`; never
load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1050_omeg00/`: "When i collapse the "Monster Arena" window on the
   RHS, it doesn't collapse. (Kinda pointless when it's just the contents disappearing. Who wants an empty window?"

## What is known

- Framed mod windows are drawn by the host (`Runtime/Modding/ModUi.cs`, `ModWindow*`, B464 W1-W7 window fixes,
  B506 Arena Helper's resizable window). The chevron hides the body but the frame keeps its saved height.

## Do

1. Fix it in the host so every framed mod window collapses: collapsed = title bar only (its height), the saved
   expanded size kept and restored on expand; drag/resize/close still work; collapsed state saved like the size.
   Census every bundled mod window (`StreamingAssets/mods/*`) to see none fights it (e.g. a mod setting its own
   height each update).
2. Tests that fail first: the frame's height when collapsed and after expand, per window kind; no per-update alloc
   (AllocationWindowsRuleTests).

## Checks

- `tools/unity.sh check`; check-test-filter, then EditMode with `ModWindow|ModUi|Modding|ArenaHelper|AllocationWindowsRuleTests|UiOrderTests`
  (widen as needed).
- Live on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-window-collapse`: Arena Helper window open, then
  collapsed, then expanded (stills in REPORT.md).
