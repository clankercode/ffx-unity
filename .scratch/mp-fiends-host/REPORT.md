ready 590f2db7ad71aabd22e22a2d0a61b20747a4b85f

# Fix round 1 (review 1)

| Commit | What |
| --- | --- |
| `62b50a3cd` | the ground, the tags, the cap on models, the code comments, tests |
| `590f2db7a` | `docs/modding.md` |

**1. Ground (major).** `Field/FiendSeat.cs` finds the lowest drawn point over the stance, or of the rest pose, with a skin or
without, and raises the model by it. One that is over the ground is left there. No list of models. It looks at 24 poses, not 3:
three miss the lowest point of `m035` to `m038` by 4.5 units, 24 miss no model's by more than 0.24.

Measured in Unity over every frame of all 340 monsters that have a mesh (313 in a stance, 46 without a skin):

| | Round 1 | Now |
| --- | --- | --- |
| More than 0.5 units in the ground | 136 | **0** (deepest: `m035`, 0.22) |
| Over the ground of themselves, left alone | 14 | 14 |

Before any raising it is 154, 114 of them more than 3 units. Review 1 counted 76 because it left out models without a skin
and those not in the cache.

| Model | Lowest, round 1 | Lowest now | Tag, round 1 | Tag now |
| --- | --- | --- | --- | --- |
| `m028` | -18.8 | 0.0 | 8.7 | 32.6 |
| `m035` | -18.4 | -0.2 | 16.4 | 40.0 |
| `m006` | -9.7 | 0.0 | 10.6 | 24.9 |
| `m031` | -10.4 | -0.1 | 6.8 | 23.4 |
| `m044` | -10.0 | 0.0 | 15.5 | 25.6 |
| `m115`, `m123` | -3.7, -3.8 | 0.0 | 5.4, 5.1 | 12.0, 11.4 |
| `m130` | -65.4 | 0.0 | 26.5 | 91.9 |
| `m001`, `m009`, `m016`, `m112` | -0.1 | 0.0 | 12.6, 10.9, 12.3, 20.5 | 12.7, 11.0, 16.8, 20.5 |
| `m248`, `m249` (rest) | 0.0 | 0.0 | 18.7, 17.3 | 18.7, 17.3 |
| `m257`, `m260` (no skin) | 0.0 | 0.0 | 2.2 | 4.4 |
| `m191` (no skin) | 0.7 | 0.7 | 1.0 | 45.9 |
| `m050` (flyer) | 13.6 | 13.6 | 42.4 | 43.7 |

**2. Tags.** The same look gives the height, parts without a skin included; `HeightOf` counts them too. A mesh 27 tall is 27.

**3. Imports.** `Field/FiendModels.cs`: 4 models read at once, 32 kept (those being read included), the longest unused dropped
first, never one a figure shows. All are given back when the last figure goes. They are copies of their own (`ClassicLibrary.LoadOwn`): the
library's are shared with battles and previews, so unloading those would break them. A monster in a battle and shown by a mod
is therefore in memory twice.

**4. Docs and comments.** Findings 2, 5 and 6 corrected, and the old claim about feet at the root is gone.

## Checks, on the content of `590f2db7a`

| Check | Result |
| --- | --- |
| New tests against stubs with round 1's behaviour | 32 run, 16 failed as expected |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/unity.sh test EditMode "<filter>"`, with the game and the monster models | **242 total, 242 passed, 0 failed, 0 skipped** |
| `tools/check-test-filter.py`, the brief's filter | **fails**: it leaves out `ModdingTests` (`ModFiendsHost*Tests.cs`) |
| The same with `ModFiendsHost` added, which is the filter I ran | ok, all 8 selected |
| `tools/check-privacy.py` | clean |
| `tools/unity.sh build linux64` (Mono) | Succeeded (0 errors) |
| `git merge-tree` with `ffxu-dev` `d2199ceb3` | clean (not compiled merged) |

Changed in the tests after the red run: `MakingAndRemovingAFiendInTurnReadsNoMoreAtATime` was added (never seen red), and the
census got more leeway for floating (0.01 to 0.5 units) and for the tag (0.75 to 2 under the top, 0.01 to 0.5 over it), because
the seat's poses lie between the whole frames the census reads. Its limit for the ground stayed at 0.5.

The census needs `FFXU_HD_CENSUS_DIR` with `mNNN.glb` files and the game. **Without them it is skipped**, so an ordinary run does
not repeat it. The synthetic tests of the same rules always run.

## Live

Hidden on x-boss, save 7, Besaid beach, Remastered. No exception in the log. Pictures in `fix1/`, each looked at:

- `seat1.png`: `m028`, `m035`, `m006`, `m031` are whole and out of the sand; `m112`, `m009` and `m248` stand as before. `m257`'s tag
  is over it, moved up with its line. The tags of `m035` and `m009` are not in the picture: their heads are at or past its edge.
- `seat2.png`: `m044`, `m058`, `m001`, `m250` stand on the ground, and `m260`'s tag is over its head. `m130` and `m053` are too close to
  the camera to judge, and `m123` is not in the picture; the census covers them.
- `hover.png`: posed 12 units up, `m009` hovers.
- `all.png`: one fiend was sent through all 346 numbers, a new one each frame, and then every fifth. The last, `m028`, came.

## To know

- **A model is raised once, by the lowest point of the whole loop.** One that reaches down only for a moment is over the ground the
  rest of the time: `m035` by up to 15 units (its wings), `m053` 8, `m278` 43.
- **Cost of the look**, once a model: 0.25 ms a pose at the median, single poses up to 15.6 ms (in the editor, on a loaded machine).
  The stage stops for the frame after 2 ms, but one slow pose is not split.

## Not verified

- Frame cost of 16 to 24 fiends, and memory in a player: the caps are proven by tests, not by a live figure.
- Classic was not looked at again. No IL2CPP or Windows build.
- One test run's `unity` CLI did not exit after its results were written, and the watchdog of `tools/unity.sh` was stuck in a pipe
  read. I ended both, my own, by PID; the slot was held about 8 minutes too long. Worth a look by the script's owner.

Left in `.scratch/mp-fiends-host/fix1/`: the pictures, Lua scripts, tables before and after, results and logs cited here. The
imported models and the live run's folder are deleted.

---

The report of round 1 follows. Where it speaks of flyers at ground height, tags over the body of `m257`, `m260` and `m261`, files
that name no walk, or blank models of unknown cause, the above replaces it.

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
