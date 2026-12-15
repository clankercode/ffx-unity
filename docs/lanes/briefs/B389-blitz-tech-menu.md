# B389 blitz-tech-menu: HP and key techniques under the blitz tech menu, and a better-looking menu

One owner report, build 186, the blitz team menus (map 347 `bltz02`), Remastered. Read only its text and screenshot;
never load or copy its saves:

- `.scratch/owner-2026-12-15b/reports/2026-12-15_1523_bltz02/`: "current HP and key techniques should be drawn under the tech selection menu. also
  the tech selection menu can probably be designed a bit better. It's pretty crude in the base game."

## What is known

- The team menus and tech cards: `Runtime/UI/Blitz/` (`BlitzCards`, `BlitzState`, `BlitzAutoTechCopy`; B154, B180
  blitz-ui-3, B376 blitz-tech-colours), native reader `native/ffx-unity-core/src/blitz.rs`.
- B384 blitz-top-scorers (adds a half-time card section) and B385 blitz-skip-button touch the same screens: start this
  lane after B384 lands, and merge ffxu-dev first.

## Do

1. Under the tech selection menu, show the chosen player's current HP and their key techniques (set techs, with
   cost), read-only from the game.
2. Remastered: a redesigned tech selection menu (FFXU style like the other blitz cards: clear rows, cost, learned vs
   set, the cursor) over the game's own menu, keeping every input the game takes (keys, pad, mouse). Classic keeps
   the game's look plus the HP/techs line.
3. Tests that fail first (the reader values on a known buffer, row layout fits at 16:9/21:9/4:3).

## Checks

- `tools/unity.sh check`; native touched → `tools/native.sh`; `tools/unity.sh test EditMode "Blitz"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-menu`, developer save 24: pictures of the tech menu in
  both looks at 16:9 and 21:9. Look at every picture yourself and say what each shows.

## Not this lane

- Blitz rules, stats or the game's tech learning.
