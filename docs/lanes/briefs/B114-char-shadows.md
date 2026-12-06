# Lane B114 `char-shadows`: the party's shadows in the Remastered field

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; "Fix the general problem, not the one room" applies);
- R7's brief `docs/lanes/briefs/R7-shadows.md`, `Runtime/Look/Shadows/README.md`, `ShadowView.cs`
  (the shadow light follows the room's key light; `_FfxuShadow` strength by `ShadowRule.Strength`), `ShadowSettings.cs`
  (casters: who casts, map casters trimmed), `ShadowRule.cs`, the shaders `ClassicSurface.hlsl` / `Shadows.hlsl`;
- B57's blob shadows: `Runtime/Look/GroundShadows/GroundShadowView.cs` (drawn in Classic and in Remastered only while
  Shadows is Off) and B65's notes in `docs/lanes/BACKLOG.md`.

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06 22:05)

> "shadows seem not to work in remastered gfx mode for the player characters, or they're hard to see in some
> lighting at least. they do work a bit (like battle)."

## What to do

1. **Measure first, across rooms (RULES).** For the party leader in the field, Remastered, Shadows High and Low: is
   the leader a caster this frame, is the shadow map drawing them, what `ShadowRule.Strength` gives the room, where
   the light comes from (key-light direction vs. the ground: a near-vertical or near-horizontal light gives a tiny or
   very long faint shadow), and how dark the shadow under the leader is on screen (ground luminance in the shadow vs.
   just outside it). Do it as a census over every room the developer saves and `--warp` reach (field rooms; battle as
   a comparison): a table of rooms where the leader's shadow is missing or reads less than a set contrast.
2. **Fix the causes for every room**, for example: characters always cast in the field (not trimmed with props), a
   floor for the character shadow's strength so it's visible in dim or flat-lit rooms (a contact-shadow minimum),
   the light's elevation clamped to a readable range, a shadow distance and cascade split that keep the leader in the
   sharpest cascade at third-person zooms, depth/normal bias that doesn't detach feet. If real-time shadows can't
   read well in a room (no clear key light), fall back to B57's soft blob under the character in that room instead of
   nothing. No room lists.
3. Battle stays as it is unless the census shows the same problem there.
4. Cost: main-thread, render thread and GPU (mean, p95/p99) in two rooms, before and after, Shadows High and Low.

## Checks

- EditMode: the strength floor and elevation clamp rules (`ShadowRule`), the fallback choice.
  `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.
- Pictures, Remastered, x-left windowed, before and after at the same view: Besaid beach and village (daylight),
  Kilika residential at night-ish lighting, the Kilika woods (under trees), one indoor room (Besaid temple), one Luca
  room; Game camera and Third person. Leader standing still and walking (one short clip, 60 fps).
- `tools/xleft.sh sweep 7 15 27` (Classic unchanged).

## When done

Write `.scratch/char-shadows/REPORT.md` in the worktree, first line `ready <sha>`: the census table (before/after),
the rules, the pictures, cost, test totals. Commit it with `git add -f` as the last commit, and stop.
