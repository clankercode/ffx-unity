# B376 blitz-tech-colours: the mark screen's tech list loses the game's "learnable in blue"

Owner report 2026-12-14 23:15, build 179, Remastered, blitzball team menu (`bltz02`), Set Mark: "Pretty sure that
the techs in the bottom left should show when we already have one or if one can't be learnt." Read only the text
and screenshot: `/data/projects/ffx-unity/.scratch/owner-2026-12-15/reports/2026-12-14_2315_bltz02/`. Never load
or copy a report's saves.

## What is known

- The screenshot: Set Mark on Zamzi Ronso; bottom left lists his techs ("Grip Gloves", "Anti-Wither") in plain
  white, while the game's own help line in the same screen says "Players can only learn Techs highlighted in blue."
  So the game colours each tech by whether the marking player can learn it (and, likely, greys ones already known);
  FFXU's drawing of that list drops the colour.
- FFXU draws blitzball menus in `Runtime/UI/Blitz/` (`BlitzCards.cs` B180, `BlitzState.cs`); the game's text may
  carry colour codes per line that the text path strips, or the game sets a per-line palette the reader ignores.

## Do

1. Find how the game marks each tech line (colour code in the text, palette per line, or a learnable/known flag in
   the blitz player data); read-only sources: ffx-rust, `upstream/`, the game's own scripts.
2. Fix the class: every FFXU-drawn blitzball list that the game colours (Set Mark techs, Tech Copy, the player's
   tech equip lists, scouting) keeps the game's colours: learnable blue, known/unlearnable as the game shows them.
   Census the blitz screens and say which lists carry colours.
3. Tests that fail first: a learnable, a known and an unlearnable tech each get the game's colour.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-colours`, developer saves with blitzball unlocked: the
  Set Mark screen with a learnable and a known tech; look at the picture yourself if you can read images, otherwise
  log the colour each line is drawn with.

## Not this lane

- Blitzball rules, which techs can be learnt.
