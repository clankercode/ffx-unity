# B485 jecht-sphere-ten: count all 10 Jecht Spheres, the S.S. Winno's included

Owner question, 2026-12-17 00:1x: "with the jecht sphere things, why is there 9 and not 10 locations? also one sphere
is on the ss liki, not the ss winno i think."

## What is known

- B436 (cae7305b3) and B477 (6f94da04c) count the spheres from the save's flags at ATEL storage-0 `0xa90` (`u8[2]`,
  bits 0..8), one bit per sphere a room's event script places. The census
  (`native/ffx-unity-core/src/jecht_spheres.rs`, test `nine_spheres_are_placed_by_their_rooms_scripts`) finds nine,
  one of them on the S.S. Liki deck (`slik0300`, map 154, bit 5). So the Liki sphere is counted already.
- The tenth is the sphere Auron hands over on the S.S. Winno (`swin0200`, map 94, story about 380..400). The code
  and the mod treat it as "not counted" because no script sets a `0xa90` bit for it and no worker places it.
  Players count it: it is one of the game's ten, and it can't be missed. Showing `n/9` and a note about the Winno reads
  as a bug (the owner's question).
- `0xa93` (`JechtSpheresCollected`) is written only by the nine placed spheres' memory scenes, per the census. Check
  whether the Winno scene writes anything else that the game uses for the count (another byte, the key item
  `0xa020`, Auron's Overdrive unlocks). The game's own rule for Auron's Overdrives is the ground truth for what
  "collected" means: find what it reads (ff33/ffx-rust references, the event scripts, the kernel/battle code) and
  match it.
- Mod: `unity/FFXUnity/Assets/StreamingAssets/mods/jecht-spheres/` (`main.lua`: `ACTION_TEXT`, the window, the toast,
  the marker label `Jecht Sphere n/9`; `mod.toml` line 8). Docs: `docs/modding.md` ~1880-1925 (census table, Winno
  notes, the bundled mod). `ffxu.jecht_spheres.progress()` returns `taken, total, mask`.

## Do

1. Count to 10. The Winno sphere counts as held once the story has passed its scene (use the story value at which
   the scene is over, from `swin0200`'s own script, not a guess), or by whatever the game itself reads, if step 2 of
   "What is known" finds one. Decide where it lives: native `progress()` gains it (preferred: one rule, every mod
   sees it; API version bump, keep `mask` meaning the placed bits) and the mod shows `n/10`.
2. The map markers stay the nine placed spheres (the Winno one has no place to mark). The count window, the Esc ›
   Mods action and the pickup toast all say `n/10`. Drop the "the S.S. Winno's sphere is not counted" wording;
   if a line about it stays, make it "the S.S. Winno's sphere comes with the story".
3. Name the rooms in the census table in `docs/modding.md` by area (Besaid, Thunder Plains, Moonflow, Mi'ihen,
   Luca, S.S. Liki, Mt. Gagazet, Macalania Woods, Mushroom Rock Road) and add the Winno row, so nobody mixes up the
   Liki and the Winno again.
4. Tests that fail first: native (the story rule, both sides of the threshold; the developers' saves agree), and the
   mod's Lua against a stubbed `progress()` (the `n/10` text).

## Checks

- Native: `tools/native.sh` clippy + test (`jecht`) + build + install.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "JechtSphere|ModdingApi|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/jecht-sphere-ten`, developer saves only: the count on one save
  before the Winno scene and one after it.
