# Lane B122 `fire-sizes`: every Remastered fire sized by its own Classic draws, not by hand

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance".
- Lane B110's brief `docs/lanes/briefs/B110-kilika-road.md`, its review `.scratch/landed/kilika-road/REVIEW.md`
  (main tree), and the fire code it landed: the fire catalogue (78 rules in 41 rooms), `FireDetector`
  (`MeasureEffect`, already used for the opening campfire), the game's fire table reader (`g_FpData`).
- `docs/lanes/BACKLOG.md`, the entry "Fires, after B110 `kilika-road` landed 665d66dc".

Write in English. One commit per step (or more).

## The problem

Fires follow the game's own fire table (`g_FpData`) one for one, but the catalogue is hand-typed: 68 rules have
their own `scaleMul` and 50 their own `offsetYMul`. That is per-room tuning, which RULES says to replace with a rule.
The owner has seen fires too big or too small in some rooms.

## What to do

1. **Size each fire from its own Classic draws**, keyed by its owner entry: measure the game's own effect for that
   fire (`FireDetector.MeasureEffect` does this for the campfire) once per visit, and set the Remastered fire's
   size and height from it. Drop the per-rule `scaleMul` and `offsetYMul`.
2. **A native test** that walks every `mapout.vpa` field-program table, checks each rule's `ExpectedCount`, and lists
   fire-like programs not in the catalogue (needs a fire-program signature, such as its effect textures).
3. From the review, check and fix or list:
   - 17 catalogued rooms were never reached live, including the battle stage `azit03_a`: check `g_FpData` holds the
     battle stage's table during a battle;
   - `Fp_End` (`run + 0x1d`) is not read, so a fire a script ends burns on until its part stops: read it;
   - `rd + 0xb6` (set when an effect is Z-clipped in the Game camera) is never cleared after a camera switch: check
     other effect types after switching to Third or First person;
   - the white-cone rule also turns off shadow casting for the shadow-only floor blockers in guad07, klyt05 and
     klyt11: check Remastered still has its shade there;
   - azit03's 24 fires (each with a light): measure their cost.

## Checks

- Native tests (`tools/native.sh test`, clippy clean), `tools/unity.sh check`, `tools/unity.sh test EditMode <your
  filter>`.
- A census over every catalogued room: the old hand size vs the new measured size for each fire, flagged where they
  differ by more than 25%. Pictures (x-left windowed, Remastered next to Classic, same spot) of the five biggest
  changes and Kilika's road.
- `tools/xleft.sh sweep 7 15 27` stays exact; cost on x-left `--exclusive` in azit03 and Kilika (main-thread work,
  render thread, GPU, mean and p95/p99).

## When done

Write `.scratch/fire-sizes/REPORT.md` in the worktree, first line `ready <sha>`: the rule, the census, the pictures,
the cost and the test totals. Commit it with `git add -f` as the last commit, and stop.
