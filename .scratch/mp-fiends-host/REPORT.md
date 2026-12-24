ready 96f29cd3c75f84e0a418a79f5979c3003e2fe226

# Lane mp-fiends-host: walkable floor and fiend figures (mod API 68)

## Commits

| Commit | What |
| --- | --- |
| `5a132cd80` | `Field.WalkMeshFloor`: floor, nearest place and step on a walk mesh, in the game's coordinates |
| `895e79e39` | `ffxu.field.floor`, `floor_nearest`, `floor_step`; `CurrentApi = 68` |
| `2bd04d3ef` | `ffxu.field.figure{ fiend = N }` |
| `6b43858a7` | `docs/modding.md`, API version 68, with an example a test runs |
| `21fede30b` | a borrowed stance is played only on bones in its owner's order (found by looking at the live picture) |
| `96f29cd3c` | a fiend in its rest pose stands on the ground (found the same way) |

`ModHost.cs` is not touched: the new calls join `ffxu.field` through one line in `ModHost.Api38.cs`, where that table is
built.

## Red, then green

| Step | Red | Green |
| --- | --- | --- |
| Floor sampler, against a stub (scratch harness outside Unity) | 18 of 20 failed | 20 of 20 |
| Floor sampler, in the editor (21 floor tests and the allocation rule's one) | - | 22 of 22 |
| Lua calls and fiends, against stubs (editor) | 31 of 38 failed, 6 passed, 1 skipped | in the full run below |
| Bone order (`AStanceIsOnlyPlayedOnBonesInItsOwnersOrder`), against a stub (editor) | 1 of 14 failed, 12 passed, 1 skipped | in the full run below |
| Rest pose on the ground (`AFiendAtRestStandsOnTheGroundAndNotInIt`), against a stub (editor) | 1 of 15 failed, 14 passed | in the full run below |

Of the six that passed red, two say an API 67 mod sees nothing new and four say a wrong argument is an error, which the old
code also said.

## Checks

Run on the content of `96f29cd3c`, with the game folder set:

| Check | Result |
| --- | --- |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/unity.sh test EditMode "<the brief's filter>"` | 1021 total, 1019 passed, 0 failed, 2 skipped, exit 0 |
| `tools/check-test-filter.py`, both filters | ok, all 5 changed test classes selected |
| `tools/check-privacy.py` | clean |
| `tools/unity.sh build linux64` (Mono) | Succeeded (0 errors) |

The two skipped are `WalkModelHairTests`, which need `FFXU_HD_CENSUS_DIR`. The test that reads the game's archive ran.

## Decisions to know about

- **The class name.** `Rooms3D.WalkMeshFloor` already exists (it publishes the mesh in Unity's space for cloth). The new one is
  `Field.WalkMeshFloor`, as the brief names the file; the two are in different namespaces.
- **`floor` answers `nil, false, why`** where there is none, so `y, ok` works as asked and the reason is there too.
- **Cliffs.** Some rooms' files link the ground above and below a cliff, and the game's own climb limit (300 units) does not
  stop that. A step refuses ground steeper than about 72 degrees that rises more than 10 units in one go. Both numbers are
  my choice, picked by a census of all rooms. In two of 278 rooms (`bjyt02`, `genk09`) this splits the largest walkable part.
- **A fiend plays its standing motion while it moves.** The monsters' files name no walk. It slides rather than steps.
- **Borrowed motions.** 99 of 341 monster models have motions of their own; 316 name a stance, often another model's. The
  native reader answers only for a model's own, and `native/` was off limits, so `FiendStance` reads the name from the player's
  archive in C# (read-only, on a worker). A native export would be the cleaner home later. 25 parts and props have no stance and
  stand in their rest pose.
- **Three stances do not fit.** `m248` borrows from `k004`, `m249` and `m250` from `k014`, and their bones are in another order,
  so the clip twisted their limbs (seen live). They stand in their rest pose now, raised so that
  their lowest point is on the ground (the origin of that pose is at the hips). The rule compares the bones' parents as the
  native reader gives them; run over every monster's file (scratch tool) it refuses these three and no other: 97 stances are the
  model's own, 216 borrowed ones fit. How the game itself poses these three was not looked into.
- **Flyers** play their stance at ground height, so a bird (`m028`) flaps on the sand. A mod lets it hover by posing it more
  than 4 units over the floor; `docs/modding.md` says so.
- **An unknown model** is a ring on the ground with the tag; the call itself succeeds, because the model is read later.
- **Limits:** 16 fiends a mod, 24 in all, counted apart from the party's 8 and 16.

## Checked on the game's own rooms (scratch tools, nothing committed)

278 rooms with a walk mesh, 552,600 random steps, 495,662 taken: every one ended on floor, none jumped a cliff. 3 had no
way straight back and 17 came back at another height. In the slowest room a step took about 27 us and a nearest search 37 us
(.NET on this machine under load, not Unity's Mono). The slowest room took 109 ms to prepare, on a worker in the game.

## Live

Hidden on x-boss, developer save 7, Besaid beach (room 70), Remastered unless said otherwise. The pictures are in
`.scratch/mp-fiends-host/live/` (not committed: they show the game).

- **Floor:** under the leader it is 9.5e-07 units off the game's own height. 324 steps in 16 directions; 14 ended at an edge.
- **Fiends:** `m001`, `m009` and `m016` look right and stand on the ground, in Classic too; `m009` also while moving. `m053` and
  `m028` draw in both looks (close to the camera, so the worm's foot was not in the picture).
  `m998`, which the game does not have, is the ring with its tag, and the log says so once.
- **Limit:** 16 fiends of one mod at once, ten of them in the picture; the 17th is refused with "too many figures".
- **A flyer** posed 14 units over the ground hovers.
- **Rest poses:** `m248`, `m249` and `m250` stood in the sand to the waist and now stand on it, whole. 21 of the 25 models that
  name no stance were asked for too:
  - `m257`, `m260` and `m261` stand on the ground, but their tag hangs over the body instead of the head. Not fixed.
  - `m267` and `m268` are very large chained bodies, hanging head down.
  - `m143`, `m146`, `m149`, `m161`, `m255`, `m272` and `m274` show their tag and no model. Why was not looked into.
- No exception in the player's log in any of the four runs.

The floor, `m009` moving and the first fiends were seen in the build of `6b43858a7`, the pack, the hovering bird and Classic in
that of `21fede30b`, the rest poses in that of `96f29cd3c`.

## Not verified

- The frame cost of 16 to 24 fiends was not measured.
- Hiding in a battle, a cutscene and on a room change was not looked at live; the rules are the party figures' own and tested.
- An IL2CPP player was not built, nor a Windows one.
- Switching the look (F7) while fiends are shown: my key tap did not switch it. Classic was checked in a run started in it.
- Most of the 341 models were not looked at.

## Merging

Trial merges (`git merge-tree`, nothing changed; not compiled or tested merged):

- `ffxu-dev` at `71a035a77`: clean.
- `lane/mp-encounters` (not landed): one conflict, in `ModHost.Api38.cs`, where both lanes add a line at the same place. Keep both.

## Left in `.scratch/mp-fiends-host/`

`live/` (scripts, answers and pictures cited here) and `logs/` (the runs cited here). The game data read for the
censuses is deleted. The four live runs' own folders (24 MB, player logs) are still in the lua-eval tool's shared run folder:
`20261224-234559-1053051`, `20261225-020025-1408436`, `20261225-020154-1507001`, `20261225-023051-633214`.
