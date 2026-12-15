# B440 primer-navmap-complete: no Primer Helper window on the airship destination screen once all 26 are known

Owner request 2026-12-16 (in chat): "when we have 26/26 primers, the window should not show in the airship
destination selection."

Runner: glm-5.3-flash (owner's pick). A small Lua change with one test.

## What is known

- The mod is `unity/FFXUnity/Assets/StreamingAssets/mods/primer-helper/main.lua`.
- `draw()` (around l.212) opens the window on the NavMap (`NAVMAP_ID = 382`, hiku21) whenever
  `ffxu.primers.known()` returns a mask. It does this even when `guide.count(known) == 26`; the title then reads
  "Al Bhed Primers 26/26".
- Tests for the NavMap window are in `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModdingApi27Tests.cs` (around
  l.400-470: map 382, folded by default, remembered).

## Do

1. On the NavMap, when all 26 primers are known, show no window. If one is open, close it, e.g. when the 26th primer
   is found while the screen is up.
   - Outside the NavMap nothing changes. The pinned window and the Compilation Sphere still show "All 26 primers
     known."
   - Esc › Mods still shows "Known: 26/26".
2. If the count drops below 26 (another save is loaded), the NavMap window comes back as before.
3. Write a test that fails before the fix, in `ModdingApi27Tests.cs` beside the NavMap tests:
   - With a 26/26 mask on map 382, no window opens.
   - With 25/26, it opens, folded, as now.
   - Going from 25 to 26 while on the NavMap closes it.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "ModdingApi27|Primer|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- No live run is needed. The tests cover it. If you do one, use developer saves only.
