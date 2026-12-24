land

# Review 2: mp-fiends-host at `10bb47036` (code `590f2db7a`, base `0ac05e973`)

All six findings of review 1 are closed, and I found no fault in the new code that should hold it back. **It no longer merges by
itself:** `ffxu-dev` moved to `62e4849bc` during this review, and two files now conflict (finding 1). Resolve those by hand,
then compile and test the merged tree, which nobody has done yet.

## Findings

| # | Severity | Where | What |
| --- | --- | --- | --- |
| 1 | minor | `docs/modding.md`, `ModHost.Api38.cs` | Merge conflicts with `ffxu-dev` `62e4849bc` (`mp-encounters`, `menu-instant-select-lists`). |
| 2 | nit | `RemoteFigureStage.cs`, `DrawFiend` | Four models reach past the box they are culled by. |
| 3 | nit | `FiendSeat.cs`, `docs/modding.md` | One lift for the whole loop leaves some models well over the ground most of the time. |
| 4 | nit, older than this lane | `RemoteFigureLabel.cs:89` | The line from a moved tag is drawn past both its ends. |

**1. Merge.** Keep both sides in both files, with one trap:
- `ModHost.Api38.cs`: keep the `Api63Field` line and the `Api68Field` line.
- `docs/modding.md`, first conflict: the closing `end)` and code fence after the conflict are shared by both sides. Deleting only the
  markers leaves the new API 67 example open, and it swallows the heading "API version 68". Add `end)`, a closing fence and
  a blank line before that heading.
- `docs/modding.md`, second conflict (Checks): keep the new `ModGameMenuTests` entry from `ffxu-dev` and this lane's API 68 entry; drop
  this lane's old copy of the `ModGameMenuTests` entry.
- `CurrentApi` merges to 68 by itself.

**2. Culling.** The box comes from the bind pose plus padding. In their stance `m278` reaches 21 units past it, and `m085`, `m086` and
`m307` reach 9, so they could vanish at the edge of the picture while a part is still in it. Computed from the files for 254 fully
skinned models, not seen live. Round 1 used the same box.

**3. Hanging.** Computed from the lane's own census: `m035` and its seven copies are 7.5 units over the ground at the median
and 15.5 at most, `m278` 11.5 and 43. The report says so. The docs' "just over the ground" is generous for these. Following the lowest point each
frame would make the body bob, so I would keep it as it is.

**4. Tag line.** In `seat1.png` the line of `m257` should end at row 328, just over the head (336). It goes on at half strength to
row 376, through the doll to its feet, and starts above the plate. The marks fit a 1 px element stretched to 95 px
with its soft edge stretched too. The lane does not touch this file, so it belongs to a ticket of its own.

## Review 1, one by one

| # | Was | Now |
| --- | --- | --- |
| 1 | major: fiends in the ground | **Closed.** My census run: 143 of 319 models were more than 0.5 units in the ground, now 0; the deepest is `m035`, 0.22. |
| 2 | minor: "no walk" | **Closed** in the docs, the stage's header and the report: `m112`, `m124`, `m250` are named. |
| 3 | minor: tags of models without a skin | **Closed.** `m257` and `m260` 4.4, `m191` 45.9. `HeightOf` counts such parts too. |
| 4 | minor: unlimited imports | **Closed.** 4 read at once, 32 kept, see the audit. |
| 5 | nit: motion `0x10` | **Closed.** The six models are named. |
| 6 | nit: blank models | **Closed.** All nine are in the docs. |

## `FiendSeat`, read line by line

- **Which way.** `Raise` is never negative, so a flyer is not pulled down. There is no list of models.
- **No double lift.** The height is assigned, not added, and it is measured before the model is moved. Figures of one kind share the
  result, and one that is dropped half way is carried on by the next.
- **Nothing to measure.** An empty model, a missing mesh, a part that is off, and NaN or infinite points give a lift of 0 and a height of 1.
- **Order.** Bones and the bases of rigid parts are attached before the first look. The model is shown only after the last.
- **The 2 ms are a limit between poses, not a hard cap.** One pose is never split: the slowest took 27 ms in my run and 15.6 ms in the
  lane's (editor, loaded machine). The code comment and the report say this.
- **Independent numbers.** Unity's lowest points agree with the lane's separate numpy census to 0.01 units on all 319 models. I
  compared with its saved results and did not rerun it.

## `FiendModels` and `LoadOwn`: memory safety

- **Copies.** `LoadOwn` never enters the library's table, so `Dispose` reaches only its own meshes, materials and textures. The
  test with real files shows it: the copy's mesh, material and texture are destroyed and the battle's three are alive.
- **Shared state left alone.** Eviction does not unregister the model's bounds, which a battle may be using. The stage now takes them from the
  instance, so a cleared registry does not matter either.
- **A shown model is pinned.** A figure holds its model until its instance is destroyed; one still being made holds it until that ends.
- **Late arrivals.** A read that ends after `Dispose` is given back on the main thread. A cancelled or failed one disposes itself.
- **Static caches.** Those keyed by mesh or texture are weak, pruned, or written only for refused swaps. Library copies are left out of
  `PollHair`, which is harmless: no monster has a hair profile.
- **Fuzz.** I compiled the lane's `FiendModels.cs` unchanged against stubs: 3,000 random runs, 1.2 million frames, 253,539 changes
  of model, with failing, cancelled and late reads and both orders of shutdown. At most 32 alive and 4 in flight; no shown model
  destroyed, none disposed twice, none left behind; every wanted model came within 53 frames once the changes stopped.

## Pictures (`fix1/`, looked at directly and enlarged)

| Picture | Seen |
| --- | --- |
| `seat1` | `m028`, `m035`, `m006`, `m031` whole and out of the sand. They are flying or leaping poses and hang a little over it. `m112` and `m248` stand on it. `m009` is cut by the edge, its visible foot on the sand. |
| `seat1`, `m257` | Its tag is **not** directly over the head: it was moved about 100 px up, with a line (finding 4). Probably it makes way for the leader's head; I did not prove that. |
| `seat2` | `m044` with its feet just over the sand, `m001` and `m250` on it. `m260`'s tag is right over its head. |
| `hover` | `m28 +0` has its claws at the sand, `m9 +12` hovers, `m9 +0` stands. The birds posed 3 and 12 units up are not in the picture. |
| `all` | `m28 last` is there, whole, after the run through all numbers. |

The log of that player run has no line with "exception".

## Checks

| Check | Result |
| --- | --- |
| `git status --short`, before and after | clean |
| Scope | C#, docs, tests and `REPORT.md` only; `ModHost.cs`, `native/`, `Settings/`, `Packages/`, `upstream/` untouched |
| `tools/check-privacy.py` | clean, exit 0 |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/check-test-filter.py`, the brief's filter | ok, all 8 selected |
| `tools/unity.sh test EditMode "<the brief's filter>"` | 242 total, 241 passed, 0 failed, 1 skipped (the census, which needs `FFXU_HD_CENSUS_DIR`), exit 0 |
| The census alone, on the 319 monster models cached on this machine | 1 passed, exit 0 |
| `git merge-tree --write-tree ffxu-dev HEAD` | clean at `d2199ceb3` when I began; **2 conflicts** at `62e4849bc` |

`FiendStance`, `ModHostApi68`, `ModHostApi60` and `ModDocsTests` in the filter match no test name. The tests they mean run under
`RemoteFigure` and `ModFiendsHost`.

## Not verified

- The merged tree: not resolved, compiled or tested.
- Frame cost of 16 to 24 fiends, and memory in a player. Still open from review 1; it needs an `--exclusive` run on x-left.
- I started no player. The live evidence is the lane's own run, in one room, in Remastered.
- 21 of the 340 models are not in the caches here; for those I rely on the lane's census.
- `m053`, `m123` and `m130` cannot be judged in any picture, only by the numbers.
- No IL2CPP or Windows build.

My logs, test results and the fuzz program are in `/tmp/mp-fiends-r2.NoUEkv9i/`.
