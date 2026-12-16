# B485 jecht-sphere-ten: count all 10 Jecht Spheres (the tenth: most likely Lake Macalania's), a found/missing
# checklist, and the count window off by default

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
4. **A checklist of which spheres you have** (owner, 2026-12-17: "a checklist of which spheres you have and don't
   have in the mod settings/ui"). One row per sphere, all 10, named by area (the names from step 3), each marked
   found or not found from the save (the placed bits, and the tenth's story rule). The rows stay in a fixed story
   order. Show the area only, not how to reach the sphere.
   - Where: the mod's own card in **Settings › Mods**, and the Esc › Mods action (which today only toasts the
     count) opens the same list as a window over the Esc menu (`show` with `"pc_menu"`, `closable = true`, the
     `"table"` item). Settings rows today are only `bool`/`choice`/`int` (API 14). If the card can't show a list
     or open a window, grow the Lua API: a read-only list row, or a button row that runs a mod function. Lua first,
     per RULES. Bump the API version and document it in `docs/modding.md`.
   - With no game running, it says so instead of showing an empty list.
5. **The count window is off by default** (owner: "that needs to be default off but the user should be able to
   enable it"). Today Settings › Mods › Count window (`count_window`) defaults to `true` and shows the folded
   "Jecht Spheres: n/9" window bottom left. Make the default `false`. Keep the row, so a player can turn it on.
   - Check how a player's saved choice in `<data>/mod-settings/jecht-spheres.toml` behaves. A player who never
     touched the row must get the new default (off). A player who turned it on keeps it on.
   - Update `mod.toml`'s header comment, the setting's description and `docs/modding.md` to match.
   - The pickup toast and the map markers are unchanged.
6. Tests that fail first:
   - native: the story rule, both sides of the tenth's threshold, with the developers' saves agreeing;
   - the mod's Lua against a stubbed `progress()`: the `n/10` text, and the checklist rows, which are found and
     which are not, for a few masks plus the tenth on and off;
   - the count window's default is off;
   - any new settings-row kind: an EditMode test that it renders and runs.

## Checks

- Native: `tools/native.sh` clippy + test (`jecht`) + build + install.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "JechtSphere|ModdingApi|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/jecht-sphere-ten`, developer saves only: the count on one save
  before the tenth's scene and one after it.
