# Lane B109 `pyrefly-count`: bigger fiends release more pyreflies

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- FFXU's Remastered death effect: `Runtime/Effects/Remaster/PyreSmoke.cs` (`Bursts = 8`, `Flies = 12`, `OnEvent`,
  `Play`, `FlightScale`, the vertex/index budgets `BurstMaxVertices`/`BurstMaxIndices`), `PyreFlight.cs`
  (`Make`, `LeaveAt`: the flies leave in twos and threes), the body sampler (`_sampler.Sample`, `Radius`), and
  `RemasterRuntime.cs` (how the fiend's death event arrives);
- lane R1b `pyreflies` and lane B79 `intro-pyreflies` (`.scratch/landed/pyreflies/`, `.scratch/landed/intro-pyreflies/`):
  the look the owner approved, its cost (3.19 ms for 8 bursts) and the sandbox;
- the game's own death effect (Classic): what it draws for a fiend's death, and whether the number of its pyreflies,
  their spread or their duration depends on the fiend. Look in the effect's data and the battle's monster data (size
  class, model scale, a "big" flag, the death effect id per monster), using the repo's readers and ffx-rust/ff33
  notes (read-only).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "bigger enemies should release more pyreflies when they die. i think the game already programs this in somewhere.
> Lord Ochu didn't release that many."

Today every Smoke burst has exactly 12 flies, whatever the fiend; only its radius follows the body.

## What to do

1. **Find what the game does (with evidence):** compare the game's own death effect (Classic look) for a small fiend
   (a Besaid flan, a dingo), a medium one and a big one (Lord Ochu, Kimahri's fight is not a death; a big boss on a
   developer save, say which). Count its pyreflies per death, or find the data that sets the count or size. Say what
   you found and where. If the game scales by something (a size class, a scale, an effect id), use the same input.
2. **Scale the Smoke burst:** the fly count follows the fiend (from the game's own rule if found, else the body
   sampler's radius or the model's bounds): small fiends keep about 12, big ones get many more (say the curve, e.g.
   12 at a dingo's size to 48 or more for Lord Ochu), with the timing spread over a longer release so it reads as a
   bigger soul leaving, not a denser puff. Keep the approved look per fly.
3. **Budgets:** the per-burst arrays and the vertex/index budgets are sized for 12; size them for the new maximum
   without allocating per frame, and keep a cap so several big deaths at once stay within budget (say the cap and
   what happens past it). Measure the cost of a big death and of 8 small ones (main-thread work, render thread, GPU,
   mean and p95/p99) before and after.
4. Classic stays the game's own effect, untouched.

## Saves

Developer saves only. Devsave 7 battles (`--battle=8,0,4`, `--battle=3,0,0`) for small fiends; find a big fiend on a
developer save (Lord Ochu if one reaches it; otherwise the biggest you can reach, say which) and use the dev "Win this
battle" helper if lane B92 has landed.

## Checks

- EditMode tests for the count rule (small, medium and big inputs) and the budget cap.
- Live on x-left, Remastered: a 60 fps clip of a small, a medium and a big death, before and after, side by side, and
  the Classic death of the same big fiend for comparison. The sandbox (`--fx-sandbox` or the lane's own) with the
  three sizes.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.

## When done

Write `.scratch/pyrefly-count/REPORT.md` in the worktree, first line `ready <sha>`: what the game does (with
evidence), the rule, the clips, the cost, the EditMode totals. Commit it with `git add -f` as the last commit, and
stop. A review follows (RULES).
