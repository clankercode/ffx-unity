# B358 sphere-stock: counts for every sphere you hold in the sphere grid's top bar

Owner idea 2026-12-15: "we should show counts for the other spheres in the inventory where these red boxes (top
right) are: so like special spheres, skill, blk magic, lv. 1/2/3/4, hp/mp/luck, return/friend/teleport, etc (and any
that I didn't list). That way it's easy to tell at a glance everything you have (as a player)."
The owner's picture (game screen, not for git): `.scratch/sphere-stock/owner-red-boxes.png` in this worktree: a
second row of chips under the existing `Pwr / Mna / Spd / Abl / Frt` chips, right-aligned, beside the stats row.

## What is known

- `Runtime/UI/SphereGridView.cs`: the top bar's stock chips are `StockChip`s for the five basic spheres only
  (`BasicSphereItems` 0x2046-0x204a, `BasicSphereTags`, `BasicSphereColors`, `HeldCountOf`, `RenderHeader` near the
  `_stockChips` loop; the redraw key mixes their counts). The "Use Sphere" panel already lists the special spheres the
  player holds with their counts and names (read that code for how it finds and names them).
- This worktree starts from B348 sphere-grid-labels' reviewed head (54402050b, not yet landed), which reworked this
  view's layout. Merge `ffxu-dev` once B348 lands (soon) and before you finish.

## Do

1. A second chip row (or the same row wrapping) showing every other sphere item held, count > 0: the special
   spheres (Special, Skill, Wht/Blk Magic, Master), the key spheres (Lv. 1-4), the attribute spheres (HP, MP,
   Strength, Defense, Magic, Magic Def., Agility, Evasion, Accuracy, Luck), the movement spheres (Return, Friend,
   Teleport, Warp) and the clear sphere, and any other sphere item: find them all from the game's item data by their
   kind (the sphere item range / category), not a hand list, so none are missed. Names short and from the game's
   text at run time (abbreviated like the basic chips; full name + count in a tooltip on hover); nothing derived from
   the game goes in git beyond item ids.
2. Group and colour: same colours as their nodes on the board (as the basic chips do), grouped special / key /
   attribute / movement in a stable order; zero-count spheres hidden (or dimmed if the row looks better with fixed
   slots: pick one and say why). Never overlap the stats row, the party pills, the Use Sphere panel or the zoom
   toolbar at 16:9 and 21:9 and at 1280x720; wrap or shrink before overlapping (use the view's existing layout
   rules from B348).
3. Updates live as spheres are used (the redraw key includes the new counts); no per-frame allocation (cache the
   strings as `StockChip` does).

## Tests that fail first

- EditMode: the list of shown spheres comes from item data (a table of item kinds → chip group), zero counts hidden,
  order stable, counts update the key; layout: chips never overlap the other header parts at 1280x720, 1920x1080 and
  2560x1080 (extend B348's `SphereGridLabelLayoutTests`).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock`, developer saves only, one far into the game
  with many sphere kinds; say which): the sphere grid open at 16:9 and 21:9, both looks; use a sphere and see its
  count drop. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-stock tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/sphere-stock/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; which sphere items are shown and how they
are found; layout at each size; tests (fail before / pass after); pictures; an owner-check line. Commit it last with
`git add -f`. Never commit the owner's picture.
