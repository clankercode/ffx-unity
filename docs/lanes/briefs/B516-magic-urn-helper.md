# B516 magic-urn-helper: show which Magic Urn is the right one, only in Magic Urn battles

Owner idea, build 183, Remastered. Read only its text; never load or copy a report's saves.

1. `.scratch/owner-2026-12-15/reports/2026-12-15_0040_nagi05/` (Cavern of the Stolen Fayth, `nagi05`): "Idea: magic
   urn helper/cheat plugin. if we know which one is the right one, it should show an indicator. should only show up
   when a magic urn is in the battle (and not if Evrae is being fought, for some reason a magic urn might be in those
   fights)"

## What is known

- The urn fights: formations `nagi05_06` (3 urns) and `nagi05_50` (4 urns) in the Cavern of the Stolen Fayth: Magic
  Urn m202 plus Magic Urn m255 copies (999999 HP each), all targetable props (ff33
  `research/ffx/2026-11-28-hidden-enemy-actors.md` §3.1-3.2, read-only). Evrae's airship fight (`hiku15_00`) carries a
  never-targetable Magic Urn m255 (its formation script clears slot 22's cursor flag): the helper must stay off there,
  and in any battle where no urn can be targeted.
- "The right one": find out from the game's own data what decides it (the monster scripts of m202/m255 and the
  formation scripts of `nagi05_06`/`nagi05_50`: which slot is the real one, when it moves, what the eye/opening state
  is). Read them with the repo's script tools (`ffx script` in ffx-rust, read-only) and write down the rule with
  script offsets. If the rule depends on a value the game holds per battle (a random pick, a timer), read that value
  live; never guess.
- Lua mods: `ffxu.state.battlers`/`enemies` carry `monster_id` (`0x1000 + mNNN`), `targeted`, `x`/`y` head points
  (docs/modding.md ~l.300-310, 864); `ffxu.data.monster(id)`. Bundled mods live in
  `unity/FFXUnity/Assets/StreamingAssets/mods/` (capture-helper, boss-bars and jecht-spheres are small examples). A
  helper that reveals hidden information is a cheat mod: `cheats = true` in its mod.toml, off by default.
- Lua first, grow the API (RULES): if the rule needs a value Lua can't read, add the smallest read to the API. The
  Lua API on ffxu-dev is at 42; 43-45 are taken by lanes in flight. Take **46** only if you need it, and say so in
  docs/modding.md.

## Do

1. Write the rule down (`.scratch/magic-urn-helper/RULE.md`, then a short section in the mod's README): which urn is
   right, how the game decides it, script offsets.
2. A bundled cheat mod `magic-urn-helper`: in a battle with at least one targetable Magic Urn, a small marker over
   the right urn (follows its head point, smooth at any speed), updated when the right one changes. Nothing at all in
   other battles (Evrae's included) or in the field. Zero per-frame allocations when idle.
3. Tests that fail first: the pure Lua rule (which slot, given a battle snapshot; the Evrae case off; no urns off),
   and the API read if you add one (EditMode, plus a native rule test if native changes).

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|LuaApi|ModWindows|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (add your classes) and `python3 -I tools/check-test-filter.py` on it. Native changes: `tools/native.sh clippy`,
  `test linux`, `build linux` + `install-unity linux`, in this worktree.
- Live, hidden on x-boss with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/magic-urn-helper`, developer saves only (one in
  or near the Cavern of the Stolen Fayth; `--battle=` with the urn formation if no save is close): the marker on the
  right urn (log lines naming the slot the rule picked and the slot the game treats as right), and an Evrae or ordinary
  battle with no marker. Pictures for the lead (you don't read them yourself).

Runner: DeepSeek-Flash (trial); glm54 or Opus-medium review.
