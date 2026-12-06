# Lane B99 `click-props`: clicking a prop an NPC holds talks to that NPC, never sends the player elsewhere

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the brief and report of lane B70 click-to-move (`docs/lanes/briefs/B70-click-to-move.md`), then
  `Runtime/Field/ClickToMove/` (`ClickToMoveController.cs`, `WalkMeshNav.cs`): how a click picks a character
  (the outline, the hit test, the worker the game picks for talk), how a click on nothing walks to a floor point;
- the outline and picking code lanes B28/B85 use (target outlines, hidden parts, held props), and how a held
  prop is drawn: a separate model (weapon/prop slot) parented to a hand bone, or part of the NPC's own model.

Write in English. One commit per step (or more).

## The bug (owner, 2026-12-06)

> "with the click to talk stuff, NPCs in kilika often have hammers, and the hammer is outlined so can be clicked.
> But when you do, it routes you to another room or like a default location or something else (not the hammer, and
> not the npc holding it)."

Kilika's workers (maps 43/46/53, `ptkl01`/`ptkl13`/`ptkl03`) hold hammers. The hover outline lights the hammer, so
the player clicks it; the walk then goes somewhere unrelated (another room's exit, the origin, a default point).

## What to do

1. **Find the cause with evidence.** Log what the click resolves to (the object hit, its owner worker, the target
   point, the path) for a click on the hammer, on the NPC's body, and on the floor beside them. Candidates, not
   conclusions: the prop is its own object with no owner worker, so the click falls through to "walk to a point"
   with a point at the prop's local origin (0,0,0 or the room origin); the prop's position is in the hand bone's
   space, not world space; the prop maps to a different worker id (a map object, or an exit trigger); the nearest
   walk-mesh point to the prop is on another floor piece that leads to an exit.
2. **Fix it:** a held prop belongs to its holder. Hovering it outlines the holder (the whole character, prop
   included); clicking it talks to the holder (the B70 rule: only if the game would pick that worker), or walks to
   the holder when out of reach. A click on anything with no owner and no floor under it does nothing (no walk to a
   default point), and logs once why.
3. Check other held props: weapons in towns (guards), Kilika's hammers and planks, Besaid's tools, a carried item in
   a cutscene (no click while the player has no control).

## Saves

The owner's save 79 (Kilika residential area, map 46 `ptkl13`, workers with hammers) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-79/ffx_079-kilika`; saves 71/72 (the dock) are in
`.scratch/owner-2026-12-06/kilika-71-72/` (all read-only; copy into your own run folder for `--loadpack=`, never
write or commit them, delete your copies when done). Developer saves for Besaid.

## Checks

- EditMode tests for the rule (a prop hit resolves to its holder; no owner and no floor gives no walk).
- Live on x-left: on save 79, a hover picture of the hammer (the holder outlined), then a click on the hammer that
  talks to (or walks to) the worker, before and after (60 fps clip of each), and the log lines.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` (RULES: test only what you touched).

## When done

Write `.scratch/click-props/REPORT.md` in the worktree, first line `ready <sha>`: the cause (with log lines), the
fix, the clips, the EditMode totals. Commit it with `git add -f` as the last commit, and stop. A review follows
(RULES).
