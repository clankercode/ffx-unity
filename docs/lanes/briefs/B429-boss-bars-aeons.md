# B429 boss-bars-aeons: Overdrive gauges stay during aeon summons and attacks; no odd blur in the Delta Attack

Owner reports, build 201, Remastered, ×2, Belgemine's last challenge (`lmyt01`). Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0205_lmyt01_a/`: "bossbar: the overdrive gagues disappear during aeon summonings and attacks. the
   gagues should stay visible, though."
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0213_lmyt01_a/`: "the blur on the bars when transparent can sometimes show a weird effect when in
   this overdrive scene (delta attack)"

## Added 2026-12-16 (owner reports, build 201, Remastered, ×3)

3. `.scratch/owner-2026-12-16b/reports/2026-12-16_0222_zkrn02_a/` (Zanarkand Ruins overpass, a Dark Flan): "the badge
   and bossbar attachment point still moves around a bit too much with this dark flan".
4. `.scratch/owner-2026-12-16b/reports/2026-12-16_0231_omeg00_a/` (Omega Ruins, Black Element): "the Black Element
   health bars here move around a LOT still. Also, the name should squish a bit or the bar can expand a bit when the
   name is too long (and would otherwise be truncated). we want to avoid truncation."

Do for 3-4: the anchor of bars and overhead badges follows a smoothed, bounded point (a body bone or bounds centre
filtered over a few updates, not the raw idle-wobbling bone); fix it for every floating/amorphous fiend class, not
these two (census the bar anchor's per-frame motion over the boss and multipart battles on developer saves and give
a max px/frame before/after). Long names: squeeze the name (letter spacing/scale down to a floor), then widen the
bar up to a cap; never truncate. Tests that fail first for the anchor filter and the name fit.

## What is known

- Boss bars are the Lua mod `StreamingAssets/mods/boss-bars/` (B320 boss-bars, B338, B402 put them on the menu's
  soft glass blur). The 0205 screenshot shows Sandy's bar with an orange gauge line under it; the report says the
  gauges vanish during summons and aeon attacks (likely hidden with other HUD during the game's camera/script
  phases).
- The 0213 screenshot: during Delta Attack the screen is a full-screen effect; the sisters' bars sit over it and the
  blur shows bright round blobs (white glow discs) where the effect lights the frame; the glass blur samples the
  effect layer.

## Do

1. Overdrive gauges (and the bars they belong to) follow the bars' visibility rules, not a separate hide: visible
   whenever the bars are.
2. The glass blur under transparent bars looks right over full-screen overdrive and summon effects (sample order,
   clamp, or a plain tinted fallback during those scenes); check other big overdrives.
3. Tests that fail first for the visibility rule; pictures for the blur.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Mod|Lua|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/boss-bars-aeons`, developer saves only: pictures during a summon,
  an aeon attack and an aeon overdrive.

Runner: agy Neon or glm54 for 1 (no pictures) + agy for 2; one lane.
