# Lane B126 `indoor-tufts`: no grass or ferns growing out of indoor paving, by one rule for every room

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance": one rule, checked by a census over every room, no room lists.
- `docs/lanes/BACKLOG.md`, the entry "B113 relief-strength follow-ups" (`FloraJointPlants` still scatters grass and
  fern tufts indoors: 56 in klyt10, 1209 in bsyt00).
- The code: `Runtime/Look/Flora/FloraJointPlants.cs` (tufts, moss cushions and crevice ferns in path joints, from
  lane R12 `kilika-woods`), `Runtime/Look/Foliage/FoliageRuntime.cs` (the worker that computes them, around
  `FloraJointPlants.ComputeData`, and the room facts it already has: `IndoorFactor` from
  `PathPavingRules.ComputeIndoorFactor(hasSky, ceilingCoverage)`, and `FloraMoss.IsNaturalRoom(...)`, which keeps moss
  out of towns, ships, lobbies and temple interiors), and `Runtime/Look/Flora/PathPavingRules.cs`.
- R12's review `.scratch/landed/kilika-woods/REVIEW.md` and B113's `.scratch/landed/relief-strength/REVIEW.md`
  (main tree) for how the joint plants were judged.

Write in English. One commit per step (or more).

## The problem

The owner sees grass and fern tufts growing on indoor paving: the Besaid temple (`bsyt00`) and the Kilika cloister
(`klyt10`). Moss already follows a rule (`IsNaturalRoom`), but the joint plants don't: they grow wherever a paved
path has joints.

## What to do

1. **One rule for every room**, from facts the worker already has: no joint plants (tufts, moss cushions, ferns)
   where the room is indoors (`IndoorFactor`) or not natural (`IsNaturalRoom`), and fewer as a room gets more
   enclosed, if a partial step looks better than on/off. Decide whether a covered spot inside an otherwise open room
   (under an awning or an arch) should lose its plants too, using the same ceiling cells `MarkCeilingTriangles`
   finds; do it if it is cheap and the pictures show it matters.
2. **A census** over every room the cache holds: tufts, moss cushions and ferns per room before and after, with the
   room's `IndoorFactor` and natural/not. List every room that changes, and flag any outdoor natural room that loses
   plants (that would be a regression).
3. Keep Kilika's woods and road, Besaid's village paths and the Mi'ihen road exactly as they are now.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'` with tests for the rule (indoor, town,
  natural outdoor, partly covered).
- Pictures on x-left windowed, Remastered, before and after, same spot: `bsyt00`, `klyt10`, one more indoor room the
  census finds, and two outdoor rooms that must not change (Kilika woods `klyt00` or `klyt01`, Besaid village).
- `tools/xleft.sh sweep 7 15 27` stays exact; the joint plants' build time on the worker before and after (it should
  only drop).

## When done

Write `.scratch/indoor-tufts/REPORT.md` in the worktree, first line `ready <sha>`: the rule, the census, the
pictures and the test totals. Commit it with `git add -f` as the last commit, and stop.
