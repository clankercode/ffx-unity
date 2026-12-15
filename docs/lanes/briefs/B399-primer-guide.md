# B399 primer-guide: Primer Helper shows where every primer is, with sections for the missing ones, also on the airship screen

Owner request 2026-12-15 (in chat): "the primer helper should have a guide for the locations of all the primers and
expandable sections covering any missing ones ... it can also show up on the airship screen (collapsed by default)".

Starts after B396 primer-scan-budget lands (it changes Primer Helper: on by default, bounded draw, Mods › Logs).

## What is known

- Research (glm-5.3-flash, 2026-12-15): `.scratch/research/completionist/primers.md` (main tree): each primer's region,
  spot, map, missable-until and source. Facts marked "game knowledge (unverified)" need a check against the game's
  own data where cheap (map names from the game's text, not typed in).
- Primer Helper: `unity/FFXUnity/Assets/StreamingAssets/mods/primer-helper/` (Lua, API 18; B365/B370/B396),
  `ffxu.primers` (`docs/modding.md` "Read-only Al Bhed primer state"), its window on the compilation sphere screen
  (`show = { ..., "sphere" }`).
- The airship destination screen: NavMap `hiku21`, map 382; Airship Helper already shows a window there
  (`mods/airship-helper/main.lua`, `NAVMAP_ID = 382`, `ffxu.airship.destinations()`); B380 airship-navmap.
- Collapsible sections in mod windows: `docs/modding.md` "Organized Esc › Mods menus: collapsible sections".

## Do

1. **Guide data:** a table of the 26 primers in the mod (numeral, region, spot, missable note), with place names read
   from the game's own localized text where the game has them (`ffxu` text/map APIs; add a read-only one if needed, Lua
   first: RULES). No game text copied into git beyond what the game supplies at run time.
2. **Window:** the existing readout stays; under it, one collapsible section per region holding missing primers
   (region name, count missing, then each missing primer with its spot and a "missable after ..." mark). Known primers
   don't get rows (one line "Known: 19/26" is enough); with all 26 known, the guide is one line.
3. **Airship screen:** the Primer Helper window also shows on the NavMap (map 382), collapsed by default (just its
   title + "Primers 19/26"), placed so it doesn't cover the Airship Helper window or the game's list (both looks,
   16:9 and 21:9). If both helpers show, stack them cleanly. Expanding it remembers the choice for the session.
4. Keyboard, pad and mouse can expand/collapse every section (same as other mod windows).
5. Tests that fail first: the guide's 26 entries are complete and unique; the missing-sections grouping for a known
   mask; the NavMap show rule; collapsed by default there.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|PrimerHelper|LuaApi|ModWindows|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-guide`, developer saves only (one with some primers missing,
  one at the airship): pictures of the compilation sphere window with the guide open and of the NavMap with it
  collapsed and expanded, both looks, 16:9 and 21:9. Look at every picture and say what it shows.

## Not this lane

- The general completionist checklist (B400 completionist).
