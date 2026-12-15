# B441 battle-small-4: target names not cut off; KO framing not pulled back so far

Owner reports, builds 202/204, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0553_stbv01/` (Bevelle, Seymour Natus, the Target list): "Target names shouldn't be cut off like
   this" (screenshot: "Seymour Na..." beside "HP 22001 / 36000").
2. `.scratch/owner-2026-12-16c/reports/2026-12-16_0831_nagi00_a/` (Calm Lands, Earth Eater, two party members KO'd): "The camera pulled back after
   tidus ragdolled, but it is pulling back too much I think. Like we have a lot of room around the character bodies."

## What is known

- The Target list is drawn by `Runtime/UI/BattleMenuView.cs`; the name shares a row with the HP text.
- B425 ko-body added the KO framing (`Runtime/Cameras/KoFraming.cs`); its review raised the party framing buffer
  64→96 points and noted "framing runs at its limits at UI scale 2" (BACKLOG B425 follow-up (c)).

## Do

1. Target names are shown whole for every enemy and party name, all languages, UI 85/100/150%, 16:9 and 4:3: give the
   name the room (wrap the HP under the name, shrink the HP text, or widen the panel) rather than an ellipsis. Census
   the longest names in each language with a test that fails first.
2. KO framing keeps the bodies and the standing fighters in shot with a modest margin, not a wide pull-back. Pick the
   margin from the bodies' real bounds; a test on the framing maths that fails first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleMenu|KoFraming|KoBody|Ragdoll|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-small-4`, developer saves only: the Target list with
  a long name, and a KO framing shot before and after.
