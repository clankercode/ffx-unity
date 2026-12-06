# Lane B87 `portrait-outline`: CTB avatars outlined from what is drawn, not by colour

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/UI/Battle/BattlePortraits.cs` (the avatars' texture `Texture`, `DrawCell`, `Outline`, `Backdrop`,
  `OutlineWidth`, `--no-portrait-outline`, `--no-party-outline`) and `Runtime/UI/Resources/PortraitOutline.shader`;
- `Runtime/UI/Battle/PortraitFraming.cs`, `PortraitElement.cs` and `PortraitSelfTest.cs` (lanes B37 and B28);
- the classic character shaders the avatars are drawn with (how they write colour, alpha and depth; alpha test).

Write in English. One commit per step (or more). Works in both looks.

## The bug (owner, 2026-12-06)

> "in lulu's avatar on CTB bar, her hair pins are sometimes detected for outline and sometimes not. We want it to be
> consistent and accurate. If need be we should render her (maybe all player characters) at 2x, but there might be a
> better technical solution too (in which case we should do that)."

Lead's reading, to confirm with evidence first: the outline tells model from ground by colour. `PortraitOutline`
marks a pixel as model when its colour differs from the slot's flat backdrop by more than
`.004 + .06 * max(backdrop)` (`step(...)` on `d.r + d.g + d.b`). Thin, dark or backdrop-coloured parts (Lulu's hair
pins, shadows, dark cloth) fall under that threshold on some frames, as the pose and the light move. A second cause
may add to it: a part thinner than a pixel at the avatar's size is drawn on some frames and not on others
(rasterization), and then no mask built from the picture can be steady.

## Steps

1. **Evidence first.** Capture Lulu's avatar over many frames (at least 120 in a row, battle idle) on a developer
   save with Lulu in the battle party (find one; say which), and the owner's save 69 if needed (below). For each
   frame, record: are the pins' pixels in the colour picture, and does the outline mask hold them? Say which cause it
   is (the colour key, sub-pixel drawing, or both), with numbers (frames where the pins show / are outlined).
2. **Fix: a real coverage mask.** Build the mask from what the avatar's draw itself covered, not from its colour.
   Candidates, measure and choose:
   - the avatars' own **depth** buffer (the texture has 24-bit depth; the slot is cleared, so model pixels are the
     ones with depth written; alpha-tested parts that `clip` write no depth; check transparent parts);
   - **alpha** or **stencil** written by the draw (a texture format with alpha, or the stencil bits), if depth
     doesn't cover it.
   The mask follows the body's own vertex path for free (cloth, hidden parts, alpha cut), because it comes from the
   same draw. Keep the outline's look (colour, width) the same.
3. **If sub-pixel drawing is a cause:** make thin parts steady. Try, in order, and measure each: MSAA on the
   avatars' texture (coverage from the resolved samples), then drawing the avatar at 2× and filtering down (the
   owner's suggestion), for the party only or for all. Pick the one that holds the pins on every frame at the lowest
   cost; say the cost of each.
4. Fiends and aeons use the same mask (a fiend's outline must stay at least as good as today: check Klikk, a Sinscale,
   Sin's fin, Valefor).

## Checks

- An EditMode test for the mask rule (the new mask's inputs; the colour key gone or kept only as a fallback).
- Pictures (zoomed crops) of Lulu's avatar before and after on 4 frames apart, both looks, and a strip or count over
  120+ frames showing the pins outlined on every frame. All four battle party members on screen, plus two fiends.
- Cost before and after: the avatars' render on the render thread and GPU (mean and p95/p99), per frame (RULES:
  frame time is work, not the gap).
- `tools/unity.sh check`, `tools/unity.sh test`. No sweep needed unless you touch shared code (say why not).

The owner's save 69 (a party with Lulu and Kimahri, Sin's fin) is at
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/sin-fin-69/ffx_069-sin-fin` (read-only; copy it into your own run
folder for `--loadpack=`, never write or commit it, delete your copies when done). Prefer a developer save; use the
owner's only if no developer save has Lulu in battle.

Lane B85 `battle-menu-ux` (running) changes the battle's target outlines (`BattleTargetOutline`), not the avatars;
keep the two apart. Merge `ffxu-dev` often.

## When done

Write `.scratch/portrait-outline/REPORT.md` in the worktree, first line `ready <sha>`: the cause (with the numbers),
the fix and the options measured, the pictures (paths), the cost, the EditMode totals. Commit it with `git add -f` as
the last commit, and stop. A review follows (RULES).
