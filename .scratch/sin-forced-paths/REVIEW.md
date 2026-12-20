land with follow-ups
reviewed head 6b60c28b7

Review of lane B579 sin-forced-paths (glm-5.4, high), 2026-12-21. The lane's reader drew 12 one-way arrows from the
game's forced-path lines. 7 of them were scene lines, which a player crosses both ways once the scene is over. Fixed,
with two robustness bugs in the reader. 5 arrows stay, all drops: Sin `sins0200` lines 17-20 and Omega Ruins `omeg0000`
line 42; the other 135 lines draw nothing. Live pictures of the five rooms show 12 darts before and 5 after. ffxu-dev
moved (13 commits), so the branch merges it: head 2806f5e9a.

## Findings and fixes

**F1, major (the rule): 7 of the 12 arrows were not one ways.** The lane's rule followed the carry and never looked at
the line's trigger. Besaid Island `bsil0300` 18 and `bsil0700` 16 and Omega Ruins `omeg0000` 39 and 40 end their
crossing entry with `TriggerSetActive 0`: they fire once. The Farplane `ikai0100` 16, 17 and 20 are on only while story
variable v0 has one value (1132, 1138, 1154) and switch themselves off once fired.
Fix f4ed93def: the reader reads the switches too (`TriggerSetActive`, `EnableTrigger`/`DisableTrigger` of a crossing
kind, and other workers' `WorkerTriggerSetActive`). A line whose trigger is left off is undecided. A switch behind a
condition is not taken as made; an off that the same entry's straight path takes back is harmless (Omega Ruins
`omeg0000` 42, which the box trigger beside it switches off and on while its scene runs). The rule is still by data: the
reader holds no room or line number.

**F2, major (native): a request's worker number indexed the worker table directly** (`script.workers()[w]`). A short or
odd event file would panic the reader's thread, and the room would have stayed `Reading`, so the map asked again every
frame. Fix 7e8cc5bbe: `workers().get(w)`; a worker that is not a line trigger gives no line; the reader thread catches a
panic and answers "nothing". With the direct index put back, `a_request_of_a_worker_that_is_not_there_is_nothing` fails
with "index out of bounds: the len is 2 but the index is 9".

**F3, major (the rule): the reader walked a worker's code straight through.** Code after a `jmp`, a `ret` or an `end`
was read as the entry's own path, so a request in a block the entry reaches only by a jump counted as an unconditional
carry. The lane's far-scene test stood on it: its line (Besaid beach `bvyt1100` 54) carries the player only behind the
entry's first jump, and is a story scene. Fix 736ae34a3: only the fall-through and unconditional forward jumps that land
inside the entry count; the stack is saved at the jump and taken back at the landing place. Besaid Island `bsil0300`
18 then reads as a scene 221 field units away (it is also a line that fires once).

**F4, minor:** the reader's header described the trigger kinds 4-6 other than `script.md` does (4: the line crossed;
5: a touch beginning or a crossing without one; 6: after such a crossing, or a touch ending). Comment fixed in
f4ed93def.

**F5 (commit message, item 6):** 8295ad743's message names Bevelle and Omega Ruins where the rooms are Besaid Island
and the Farplane. Noted here and in the REPORT; history is not rewritten.

**Checked and fine.**
- Item 1, the native reader. It reads the game's own event files through `ffx_import::Importer::read` and writes
  nothing (the census and its disassembly go to a file only under `FFXU_FORCED_CENSUS`, in a test). Every offset goes
  through `ffx_script`'s parser or `.get`; after F2 the only direct indexes are fixed-size arrays. The ABI struct
  `FfxuForcedLine` is `repr(C)`, 16 bytes, four `int`s in the order the C# side reads a row (`worker, direction, to_x,
  to_z`). `ffxu_forced_lines` answers -1 without a game, an archive or an export, -2 while the room is still being
  read, else the count; it copies at most `cap` rows and writes nothing to a null pointer. It runs inside the plug-in's
  `catch_unwind`, so nothing unwinds across the FFI. clippy: exit 0.
- Item 2, the rule is general and spot-checks match it. Decided: Sin `sins0200` 17-20 (each crossing entry asks the
  player's worker, unconditionally, for a move to a lower floor: line 19 to y 14.1, 51.3 from the line; line 20 to y
  14.1, 22.1 from it), and Omega Ruins `omeg0000` 42 (266.2 down to 61.9). Undecided: Omega Ruins `omeg0000` 37 asks
  behind `pushv v25; pushimm 0; eq; popa_jz` (Conditional); Kilika `bsyt0001` 27 carries 27.4 to 24.2 and the player
  ends on the line's own floor (SameFloor); Kilika `kami0000` 45 reaches a map change on its straight path (Exit).
- Item 3, drawing. `MapView.PollForcedLines` asks once per room and keeps the answer (`_forced`, `_forcedRead`), into
  a reusable `int[]` (`_forcedRows`); a frame only reads the arrows made from it: no per-frame native call and no
  per-frame allocation. Arrows are discovery markers (`MarkerKind.OneWay`), hidden in unrevealed fog cells like chests
  and exits. The C# is unchanged by this review; its 29 EditMode tests pass.

## Checks (this branch, before and after the ffxu-dev merge)

- `tools/native.sh test linux -p ffx-unity-core forced_paths -- --nocapture`: 19 passed, 0 failed (the lane's 8, two
  of them re-pointed, and the review's 11).
- `tools/native.sh clippy` (`cargo clippy --all-targets -- -D warnings`): exit 0.
- `tools/native.sh build linux` and `tools/native.sh install-unity linux`: exit 0. The merge brings no native change.
- `tools/unity.sh check`: FFXU compile ok (before and after the merge).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "MapForcedLine|MapFog|RoomMap|Minimap|QuitCodes|
  SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: ok, it selects the one changed test
  class (`MapForcedLineTests`, 29 tests).
- `tools/unity.sh test EditMode "<that filter>"`, from the result XML: 233 total, 232 passed, 0 failed, 1 skipped
  (`FogVolumeGroundNdcMatchesTheCensusPixelFormula`), before the merge (7f919ff5a) and after it (2806f5e9a).
- `tools/unity.sh build linux64` at 7f919ff5a: Succeeded (0 errors).
- Census (`FFXU_FORCED_CENSUS`, `.scratch/sin-forced-paths/data/forced-census-review.tsv`): 329 rooms, 140 lines in
  57 events. 5 are decided, all drops: Sin `sins0200` 17-20 and Omega Ruins `omeg0000` 42. 135 draw nothing: 19 ask
  for nothing, 20 are switched, 36 are story scenes, 43 ask behind a condition, 11 carry to the same floor, 3 are room
  exits, 3 are scenes that take the player elsewhere. The lane's census had 12 decided and 128 undecided; no line that
  was undecided draws now.
- Item 4, `--map-fog-check` on devsave 109 is not this lane's (x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/
  review-sin-forced-paths`, removed after; developer save only, muted). This branch's player: at the start 817 cells,
  395 of 398 walkable revealed (99.2%), generation 3; after the first walk 818; the walk with the minimap hidden stays
  at 818, so it FAILs (`walk1=818 hiddenWalk2=818`). A ffxu-dev player (progress build 273, commit b2070e9b, its
  plug-in has no `ffxu_forced_lines`) on the same save: 817 and 395 of 398 at the start, 819 after the first walk,
  819 after the hidden walk, the same FAIL (`walk1=819 hiddenWalk2=819`). The save brings the room's cells (the bit set
  is at its third generation before the first step), and this lane changes no fog code: its diff of `MapFog.cs` is
  comments only. Run logs: `.scratch/xleft/20261221-005045-761489.log` (this branch) and
  `.scratch/xleft/20261221-005215-814565.log` (ffxu-dev). In the Map README's other example room, Omega Ruins
  (`--map-jump=0x102,0`), the same check passes with this branch's player: 29 cells before (11 of 446 walkable), 67
  after the first walk, 104 after the hidden walk, 104 after the reload (`PASS (level=/map/omeg/omeg00/ before=29
  walk1=67 hiddenWalk2=104 reload=104 share=0.123)`, log `.scratch/xleft/20261221-010122-1114525.log`).
- Live pictures (x-left, devsave 109, `--minimap-fog=off --map-shots`, the five rooms the lane photographed;
  `--map-shots` PASS in each, exit 0; run folders `.scratch/xleft/20261221-005834-…` to `20261221-010710-…`, pictures
  `.scratch/xleft/shotsr-{203,0x29,0x45,0x101,0x102}`; the lane's are `shots3-*`). The player's log says it without
  a picture: 4 arrows in Sin `sins02`, 1 in Omega Ruins `omeg00`, and no line for Besaid `bsil03`, Besaid `bsil07` or
  the Farplane `ikai01` (a room logs only when the reader decided a line in it). Pictures read by glm53-flash, not told
  the expected numbers, on the full room map, the lane's build and then this branch: Sin 4 and 4 (the same four spots,
  pixel-identical); Besaid `bsil03` 1 and 0; Besaid `bsil07` 1 and 0; the Farplane 3 and 0; Omega Ruins 3 and 1 (the
  dart that stays is on the first drop; the two that went lay along the corridor to the chest, the climbs 39 and 40).
  That is 12 before and 5 after, the two censuses. The legend lists "One way" only in a room that has a dart. The
  corner minimap shows none of them in Sin or Omega Ruins in these shots, in either build.
- Nothing of this review ran on x-boss: cargo and the Unity checks ran on this machine, the players on x-left.

## Fail-first (item 5)

Each rule was put back by hand, the native tests run, the file restored with `git checkout`. 19 tests each.

| rule put back | result |
| --- | --- |
| the lane's A: only the player's worker's moves are carries | 16 passed, 3 failed (a follower's walk, a far scene, a story trigger); the lane's own log: the same 3, of its 7 |
| the lane's B: the row no longer says where the carry lands | 18 passed, 1 failed (`a_decided_line_says_where_the_carry_lands`); the lane's own log: the same one |
| the lane's B in C#: `TowardsTheCarry` says no way | EditMode `MapForcedLineTests`: 29 total, 28 passed, 1 failed (`ALevelLineWhoseRowNamesTheCarrysPlacePointsThere`) |
| the switch rule is not applied | 15 passed, 4 failed |
| a switch behind a jump counts as made | 16 passed, 3 failed |
| code after a jump, a `ret` or an `end` is the entry's again | 16 passed, 3 failed |
| a forward jump's landing place is not resumed | 18 passed, 1 failed |
| the worker lookup is a direct index again | 18 passed, 1 failed |
| other workers' switches are not read | 18 passed, 1 failed |

No assertion is weakened. Two of the lane's tests changed their data points because the old ones stood on the F3 bug:
the far-scene test moves from Besaid beach `bvyt1100` 54 to Mount Gagazet `guad0500` 19, with an exact reach (127.1
within 0.5, target 4.6) where the lane asserted `reach > REACH`; the carry-place test moves from `bsil0300` 18 (now
undecided) to Omega Ruins `omeg0000` 42, with the lane's own assertion. The lane's other six tests are as the lane
wrote them.

## Fixes, as commits

- 7e8cc5bbe lane(sin-forced-paths): bound the reader's worker lookups (F2)
- 736ae34a3 lane(sin-forced-paths): read an entry's straight path only (F3)
- f4ed93def lane(sin-forced-paths): a scene's line trigger is no way (F1, F4, 11 tests)
- 7f919ff5a lane(sin-forced-paths): docs for the reviewed one-way rule (`docs/dev-tools.md`, the Map README, a
  paragraph in the REPORT)
- 2806f5e9a Merge branch 'ffxu-dev' into lane/sin-forced-paths (clean; `docs/dev-tools.md` merged by git)

## Follow-ups

1. `--map-fog-check` on devsave 109 fails on ffxu-dev too, before this lane: Sin `sins02` arrives from the save with
   395 of 398 walkable cells revealed (99.2%), so the two walks have almost nothing left (`walk1=818 hiddenWalk2=818`
   here, 819 and 819 on ffxu-dev). The check itself is fine: in Omega Ruins (`--map-jump=0x102,0`) it passes on this
   branch (29 cells before, 67 after the first walk, 104 after the hidden walk). The Map README still names the Sin
   room as the check's first example next to Omega Ruins. For the fog check's owner (B371, B397).
2. Limits of the rule, all safe (they leave a line undecided, never a wrong arrow): a `WorkerTriggerSetActive` whose
   worker argument the script computes is ignored; the undocumented native `0x307`, which Omega Ruins `omeg0000` worker
   42 calls with (41, 0) and (41, 1), is not read as a switch; a one-shot line switched off by some other means than
   its own script would still pass; any conditional request in a crossing entry makes a line undecided (43 lines),
   also where the condition is one the player meets on every visit.
3. Verdicts are static (the lane's own note): a condition on a later crossing, or a map change after the first carry,
   is not followed.
4. The message of 8295ad743 names the wrong rooms (F5).

## Owner check

Omega Ruins `omeg0000`: one dart now, on the first drop; Sin `sins02`: four darts, all for drops; Besaid Island, the
Farplane and Omega Ruins' two climbs have none. Try in a build: walk to Omega Ruins' first drop and confirm there is no
way back up across it.
