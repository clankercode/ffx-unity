# Lane B116 `hands-smooth`: smooth hands by default, high-detail cutscene models as an experiment

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout);
- B90's brief `docs/lanes/briefs/B90-model-detail.md` and its report on branch `lane/model-detail`
  (`git show lane/model-detail:.scratch/model-detail/REPORT.md`; served copy
  http://xsm:10435/ffxu/model-detail/index.html). B90 prototyped both behind flags (`--model-smooth=...`,
  `--high-poly-models=on`) on `lane/model-detail` (13a7e987); this lane ships them. Start from that branch's code
  (merge or cherry-pick what you need onto your lane, which starts from ffxu-dev), not from scratch.

Write in English. One commit per step (or more).

## The owner's decisions (2026-12-06 22:05)

On "smooth hands by default (recommended)?" and "offer the high-detail cutscene models as an experimental option?":

> "yes and yes. Note: we don't need to use high poly models in battle. The normal battle ones are fine."

## What to do

1. **Smooth hands by default** (Remastered): B90's recommended method (load-time Loop subdivision of the hands,
   `subdiv-hands`, cloth submeshes locked, UV seams welded, skin weights blended), on every party member and every
   model that uses the same `c00x` meshes, in field and battle. Classic keeps the game's own meshes. A Settings ›
   Graphics row "Smooth hands: On / Off" (default On), live (no restart) if it's cheap, else on the next room.
   Done at load on a worker thread if it costs more than a frame's slack (measure: ms per character, once).
2. **High-detail models (experimental):** Settings › Graphics › "High-detail field models (experimental)", default
   Off. When On, in **field rooms only**, party members use their `c10x` cutscene model with B90's skeleton
   retargeting. **Battle always uses the normal battle models** (the owner: "The normal battle ones are fine").
   Handle B90's three known breaks so the option is usable, or say plainly in the row's help line what's off:
   - cloth: falls back rigid (find a safe default pose so strips don't stick out, or keep `c00x` cloth parts);
   - blinking: a procedural eyelid-bone blink for `c101`-`c106`, `c108`, or say it doesn't blink;
   - `HiddenParts` mismatch on Auron, Lulu and Rikku: map the toggles, or keep those three on `c00x`.
   Cutscenes that already use `c10x` stay as they are.
3. Both rows work with live look switching (F7) and room changes without leaks (20 room changes: memory flat).

## Checks

- EditMode: subdivision keeps vertex/skin integrity (no NaN weights, welded seams, cloth untouched), the battle rule
  (high-detail never in battle), the settings rows and their old-file defaults. `tools/unity.sh check`,
  `tools/unity.sh test EditMode <your filter>`.
- Pictures, Remastered, x-left windowed: hand close-ups for all 7 party members, smooth vs. off; high-detail on/off
  in Besaid village and Kilika; battle with the option On (must show the normal models).
- Cost: main-thread, render thread and GPU (mean, p95/p99), one field room with the full party, each row on/off;
  load time per character for the subdivision.
- `tools/xleft.sh sweep 7 15 27` (Classic unchanged).

## When done

Write `.scratch/hands-smooth/REPORT.md` in the worktree, first line `ready <sha>`: what shipped, the pictures, cost,
known gaps, test totals. Commit it with `git add -f` as the last commit, and stop.
