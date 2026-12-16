# B485 jecht-sphere-ten: count all 10 Jecht Spheres (the tenth: the story sphere, most likely Lake Macalania's)

Owner question, 2026-12-17 00:1x: "with the jecht sphere things, why is there 9 and not 10 locations? also one sphere
is on the ss liki, not the ss winno i think."

## What is known

- B436 (cae7305b3) and B477 (6f94da04c) count the spheres from the save's flags at ATEL storage-0 `0xa90` (`u8[2]`,
  bits 0..8), one bit per sphere a room's event script places. The census
  (`native/ffx-unity-core/src/jecht_spheres.rs`, test `nine_spheres_are_placed_by_their_rooms_scripts`) finds nine,
  one of them on the S.S. Liki deck (`slik0300`, map 154, bit 5). So the Liki sphere is counted already.
- Which sphere is the tenth is not settled. The code says the S.S. Winno recording (`swin0200`, map 94, story about
  380..400). The owner (2026-12-17): "I think people usually count the 10th as the macalania one that you always get
  right?" That fits the scripts: all nine placed spheres stay hidden until `story_progress > 1450`, the Lake
  Macalania scene, where Auron gives Tidus Jecht's sphere (key item `0xa020`; the census says no script grants it,
  so find out how the game does).
  So the "always get" tenth is most likely that Macalania scene, not the Winno one. Settle it first, from the game's
  own data, and say which in REPORT.md:
  - find the room and event script that run at the 1450 gate (the scene that unlocks the others), and what it plays
    and writes (`0xa93`, `0xa020`, Auron's Overdrives, any other byte);
  - find what the Winno scene writes;
  - the tenth is the one whose scene the game itself counts (its rule for Auron's Overdrives, or `0xa93`); if both
    are counted nowhere, take the Macalania one, as players do. Don't count both.
- `0xa93` (`JechtSpheresCollected`) is written only by the nine placed spheres' memory scenes, per the census. Check
  whether the Winno scene writes anything else that the game uses for the count (another byte, the key item
  `0xa020`, Auron's Overdrive unlocks). The game's own rule for Auron's Overdrives is the ground truth for what
  "collected" means: find what it reads (ff33/ffx-rust references, the event scripts, the kernel/battle code) and
  match it.
- Mod: `unity/FFXUnity/Assets/StreamingAssets/mods/jecht-spheres/` (`main.lua`: `ACTION_TEXT`, the window, the toast,
  the marker label `Jecht Sphere n/9`; `mod.toml` line 8). Docs: `docs/modding.md` ~1880-1925 (census table, Winno
  notes, the bundled mod). `ffxu.jecht_spheres.progress()` returns `taken, total, mask`.

## Do

1. Count to 10. The tenth (see "What is known": most likely the Lake Macalania scene) counts as held once the story
   has passed its scene (the story value at which the scene is over, from that room's own script, not a guess),
   or by whatever the game itself reads, if "What is known" finds one. Decide where it lives: native `progress()`
   gains it (preferred: one rule, every mod sees it; API version bump, keep `mask` meaning the placed bits)
   and the mod shows `n/10`.
2. The map markers stay the nine placed spheres (the tenth has no place to mark). The count window, the Esc ›
   Mods action and the pickup toast all say `n/10`. Drop the "the S.S. Winno's sphere is not counted" wording;
   if a line about the tenth stays, make it "<the area>'s sphere comes with the story".
3. Name the rooms in the census table in `docs/modding.md` by area (Besaid, Thunder Plains, Moonflow, Mi'ihen,
   Luca, S.S. Liki, Mt. Gagazet, Macalania Woods, Mushroom Rock Road) and add a row for the tenth (and a note on
   the Winno recording if it is not the tenth), so nobody mixes up the Liki, the Winno and Macalania again.
4. Tests that fail first: native (the story rule, both sides of the tenth's threshold; the developers' saves
   agree), and the mod's Lua against a stubbed `progress()` (the `n/10` text).

## Checks

- Native: `tools/native.sh` clippy + test (`jecht`) + build + install.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "JechtSphere|ModdingApi|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/jecht-sphere-ten`, developer saves only: the count on one save
  before the tenth's scene and one after it.
