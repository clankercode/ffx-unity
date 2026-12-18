# B554 completionist-regions: the NavMap "Left in <region>" list names each item plainly and covers every place

Owner reports, build 244, Remastered, airship destination screen (`hiku21`). Read only their text, screenshots,
`map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18g/reports/2026-12-18_1245_hiku21/`: "completionist says Tidus (named Tribus) is left to do
   in Zanarkand Ruins, but that's unclear. what is left to do for tidus?" (Screenshot: "Left in Zanarkand Ruins ·
   Tribus · Dark Bahamut".)
2. `.scratch/owner-2026-12-18g/reports/2026-12-18_1245_hiku21_2/`: "also calm lands completionist should include stuff
   for Cavern of the Stolen Fayth".
3. (Context, handled by B537 arena-region-counts) `..._1244_hiku21/`: "The completionist plugin says nothing is left
   to do in sin, but i haven't caught 10 of every species".

## What is known

- Completionist mod (B400): `StreamingAssets/mods/completionist/main.lua` (`label_for`, `region_name`, `in_also`,
  `DEST_NAME`), host API `ffxu.progress.read()` (docs/modding.md, the progress section: `{ id, done, missable, region
  }`, `also`). The member labels for party members are their names only, so "Tribus" says nothing about what is left
  (most likely his celestial weapon, Caladbolg, whose trial is in Zanarkand's cloister/Dome).
- The Cavern of the Stolen Fayth (`nagi05`…, Yojimbo, its chests and fiends) is reached from the Calm Lands but is not
  listed under that region's row.

## Do

1. Every member line says what is left, not only whose: e.g. "Tidus: Caladbolg (Celestial Weapon)", "Dark Bahamut
   (Dark Aeon)", "Yojimbo (Aeon)". Fix the class: every group's label rule, every region; a census table
   (group × member → line) in the REPORT shows each line once.
2. Place rule: a member belongs to every NavMap row it is reached from. Sub-places reached through another area
   (Cavern of the Stolen Fayth from the Calm Lands, Remiem Temple from the Calm Lands, Omega Ruins, Baaj, etc.)
   count under that area's row. Derive the place → row map from game data (room/area tables, the B535 region
   census), not hand-picked; list any it cannot place.
3. Monster Arena captures: if B537 has landed, use its one region rule ("done = every fiend at its arena max") for
   the arena lines here too; if not, coordinate (B537's brief points at Completionist).
4. Tests that fail first: a label per group on number-only fixtures; the place → row rule for nagi05 → Calm Lands.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` then
  `tools/unity.sh test EditMode "<filter>"` (start from
  `Completion|Progress|Modding|ArenaHelper|AllocationWindowsRuleTests|UiOrderTests`).
- Live hidden on x-boss, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/completionist-regions`, a developer save at the NavMap:
  stills of the window on Zanarkand Ruins, Calm Lands and Sin. Describe each in REPORT.md.

## Not this lane

- Arena Helper's own region counts and area names (B537).
