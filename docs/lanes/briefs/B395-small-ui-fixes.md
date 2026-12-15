# B395 small-ui-fixes: intro logo flash, UI scale slider, airship helper collapse, upscaling on the airship screens

Owner reports, build 193/194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15c/reports/2026-12-15_1716_znkd06/` (the opening, Zanarkand, cutscene): "when the FFX full logo/title comes up in intro, there is
   sometimes a flash of like bg-white for 1 frame behind it (just over that image's bounds) ... 5-10s after it starts
   fading in maybe."
2. `.scratch/owner-2026-12-15c/reports/2026-12-15_1801_bjyt02/`: "when changing interface scale slider with the mouse, it can update prematurely which causes
   the slider to change from under the mouse and update again."
3. `.scratch/owner-2026-12-15c/reports/2026-12-15_1748_hiku21/`: "once we've unlocked all airship destinations, the airship helper plugin should collapse (can
   still be expanded with a click). Maybe just \"Airship Destinations (9/9)\" and that's the collapsible heading".
4. `.scratch/owner-2026-12-15c/reports/2026-12-15_1750_hiku21/`: "I think FSR might be active on the airship screens? if it is, it shouldn't be. I get little
   artifacts when moving the cursor up/down."

## What is known

- 1: the opening title (B59 intro-fire's Ui2d overlay, the game's logo draw); a one-frame white behind the logo's
  bounds points at a render target/clear or a texture's first-frame state.
- 2: `Runtime/UI/PcMenuScaleRow.cs` (pointer-up applies; something applies early mid-drag, the layout rescales under the
  pointer). Fix the class: every slider whose change rescales the layout must apply on release (or keep the thumb
  under the pointer).
- 3: bundled Lua mod `StreamingAssets/mods/airship-helper/main.lua` (B355; windows have `collapsed`).
- 4: `Runtime/Look/Upscale/` (B45/B55 upscalers): the airship NavMap (room 382) is mostly 2D UI; check whether FSR/
  the upscaler runs there and on other 2D/menu rooms; if so, run at native resolution (no upscale) on those screens,
  as a named rule.

## Do

Fix each with a test that fails first where it can; say the cause for each in the REPORT.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "IntroFire|PcSettings|InterfaceScale|Modding|Airship|Upscal"`.
- Live (developer saves): the opening logo (frame log around the fade, 0 white frames), the slider drag, the airship
  helper at 9/9, NavMap pictures with and without the fix. Sweep 7 15 27 exact.
