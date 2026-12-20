ready 403dcbccc

# B579 sin-forced-paths: one-way arrows on the room maps

**What.** A one-way event line trigger draws a small cornflower dart on the minimap and the room map, the way the
player may pass. A discovery marker under the fog, like chests and exits; legend "One way".

**Reader.** `native/ffx-unity-core/src/forced_paths.rs`, modelled on the Atel readers, reads each event line's
trigger entries. The crossing entries ask the player's worker (the one calling SetPlayer) to move; a line is decided
when every unconditional carry lands within 100 units of it and its floor is 1 unit clear of both ends.
`ffxu_forced_lines` exports worker, direction and the first carry's landing place (x, z in thousandths) per decided
line.

**Census: 140 lines, 57 events, 329 rooms** (`data/forced-census.tsv`). 12 decided, in 5 rooms: Sin `sins0200`
lines 17-20 drop; Besaid `bsil0300` 18 and `bsil0700` 16 drop; Farplane `ikai0100` 16, 17, 20 climb; Omega Ruins
`omeg0000` 39, 40 climb and 42 drops. No arrow for 128: 33 nothing, 28 story, 41 conditional, 19 same floor, 3 far
(`genk0100` 15, `guad0500` 19, `bvyt1100` 54), 4 exits (`bsil0300` 17, `kami0000` 45, `ikai0000` 16, `lchb0301` 44).

**Choices.** Field y points down: a carry to greater y is a drop. The map probes the walk mesh 12 units across the
line; three lines lie level, so there the dart points at the carry's place in the row. Nothing is guessed.

**Checks, on 403dcbccc with ffxu-dev 4ec9852db merged.** Native `forced_paths` 8/8, clippy, build, install. Fail
first: without the crossing rule 3 of 7 native tests fail; without the carry place 1 of 8 and its EditMode test fail
(28/29). Unity check ok; filter ok; EditMode 553: 548 passed, 0 failed, 5 skipped (29 `MapForcedLineTests`);
`build linux64` ok. Live on x-left, devsave 109, three heads: sins02 4 darts, bsil03 1, bsil07 1, ikai01 3,
omeg00 3.

**Pictures**, read by glm53-flash: all darts on the full maps, legend right; the corner minimap confirms them only
in ikai01 (elsewhere too small or out of view).
`.scratch/xleft/shots3-{203,0x29,0x45,0x101,0x102}/{minimap,room,room-above}.png`
and `.scratch/xleft/fog3/before-{classic,remastered}-{minimap,room,esc}.png`.

**Known.**

- `--map-fog-check` fails on devsave 109 (`walk1=818 hiddenWalk2=818`): the room starts 99.2% revealed, so no cell
  is new. Not this lane's code.
- Verdicts are static: conditions and map changes after the first carry are not followed.
- Commit 8295ad743's message says Bevelle and Omega Ruins where the rooms are Besaid Island and the Farplane.

**After the review (2026-12-21, `REVIEW.md`).** 7 of the 12 arrows above marked scene lines: their crossing switches
the trigger off once fired, or the room's start switches it on only in one story state. The reader now leaves them
out. 5 stay, all drops: Sin `sins0200` 17-20 and Omega Ruins `omeg0000` 42; 135 draw nothing. The commit message of
8295ad743 names Bevelle and Omega Ruins where the rooms are Besaid Island and the Farplane.

**Evidence** in `.scratch/sin-forced-paths/`: `native-fail-first.log`, `mutate.sh`, `mutate-native.log`,
`mutate-editmode.xml`, `chain5-*.log`, `editmode-merged.xml`, `live-lines.txt`.
