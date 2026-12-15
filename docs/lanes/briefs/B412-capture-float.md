# B412 capture-float: "CAPTURED" over the fiend when capture-helper sees a capture (idea)

Owner idea, build 197, Remastered. Read only its text and screenshot; never load or copy a report's saves:

1. `.scratch/owner-2026-12-15e/reports/2026-12-15_2129_mtgz01_a/` (battle, Gagazet): "idea: with the capture helpers
   plugin that adds the capture badge, it'd be neat if it said CAPTURED over the center of the fiend with a similar
   effect to OVERKILL (that bossbars has), but fitting the vibe of CAPTURED more (so suitable colors and effects)".

## What is known

- capture-helper mod: `StreamingAssets/mods/capture-helper/main.lua` (`ffxu.badges.set(idx, "capture", …)`).
- The OVERKILL float: `Runtime/Modding/ModHudView.cs` (OverkillLetters, Cinzel per-letter spacing, B338/B320
  boss-bars), pinned at the fiend's head point while it dies.
- A capture is known when the fiend dies with Capture weapon hit (the badge already knows the fiend can be captured;
  find how the mod or native can tell the kill was a capture: the game's capture count per fiend).

## Do

1. A general "float word over a fiend" for mods (new Lua call, documented in `docs/modding.md` under the next API
   number; coordinate with blitz-scorers-cheat API 23 and B396 API 22: take the next free number at land time), which
   OVERKILL then uses too if that is clean.
2. capture-helper calls it on a capture: "CAPTURED" in its own style (suggest: teal/cyan with a soft ring or a net
   closing in; pick, and show 2 options as stills for the lead).
3. 0 B/frame while idle; tests that fail first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|ModHud|Overkill|Capture|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live clip at 60 fps of one capture kill and one OVERKILL (developer save with a Capture weapon),
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-float`.
