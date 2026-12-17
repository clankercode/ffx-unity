# B533 fiend-plate-entry: boss-bars fiend plates start at the fiend, never at the top of the screen

Owner report, build 236, Remastered, ×2. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-18b/reports/2026-12-18_0129_maca00_a/` (Lake Macalania battle: Snow Wolf, Ice Flan,
   Mafdet): "when entering this battle, the ice flan fiend bar (bossbars plugin) appears at the top of the screen for a
   few seconds before floating down." The shot (a few seconds in) shows all three plates over their fiends.

## What is known

- Bundled mod `StreamingAssets/mods/boss-bars/main.lua`: fiend plates are head-anchored groups (`follow = slot`,
  ~line 833) with `snap = snap_fiend` on a new group or wave. The host side is the HUD follow code
  (`ModHudView` / the mod HUD anchor that turns a battler's head into a screen point). Lanes: B320 boss-bars, B338,
  B429 boss-bars-aeons.
- Likely cause: on entry the head point is not known yet (model not posed, or the screen point invalid for the first
  frames), so the plate is placed at the anchor's fallback (top), and when the point arrives the plate smooths down
  from there; the snap was spent on the frame with no point. Only some fiends do it (the Ice Flan, not the others).

## Do

1. Fix the class in the host, so every mod using `follow`: a followed group is not drawn until its target has a valid
   screen point, and the first valid point snaps (no smoothing from a fallback). Same after a wave change, a target
   that leaves view and comes back, and a battle loaded mid-fight.
2. Tests that fail first (EditMode): a follow group with no valid point on frames 0-N draws nothing and then appears
   at the point with no travel.
3. Numeric live check (no picture reading needed): log the plate's first drawn y and the head's screen y for each
   fiend on entry of 3 battles incl. a flan (devsave with a Macalania or similar encounter); first drawn y must equal
   the head point within a pixel.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py`, then `tools/unity.sh test EditMode` with the
  filter it accepts (Mod|BossBar|Hud + `AllocationWindowsRuleTests|UiOrderTests`).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fiend-plate-entry`, developer saves only; save stills of the first
  frames for the lead to look at.
