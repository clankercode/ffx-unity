# Lane B30 `menu-blur`: the Esc menu's blur behind the game's own field menu

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05: "the blur effect from pause menu, let's also show such an effect when opening the triangle
menu." The Triangle menu is the game's own field menu (Items, Abilities, Equip, the Sphere Grid entry and the
rest), opened with V on the keyboard. `docs/lanes/BACKLOG.md`, "UI polish", has the entry.

## What exists

- `Runtime/UI/PcMenuBackdrop.cs`: the Esc menu's backdrop. It captures the world camera's picture once
  (`CapturePass`, `WantsCapture`), then shows it as a still, blurred ("Blur") or under the caustic glass ("Glass",
  the default, lane R3), with a 0.2 s eased fade (`FadeSeconds`, `Step`, `Ease`). Settings › Graphics › "Menu
  background" picks Glass, Blur or Dim (`MenuBackgroundSettings`, `Resolve`).
- `Runtime/Look/` (R3's README): the glass and the masked blur, about 0.43 ms GPU per application on the test box.
- The game draws its field menu itself; FFXU sees it in the snapshot as `s.Menus.MainMask != 0` (see
  `Runtime/UI/PcMenuRouting.cs` and `Runtime/Cameras/CameraModes.cs` `MenuUp`). The game's menu windows are drawn by
  FFXU's UI layer above the world (`Runtime/UI/`), so a blur under them must sit between the 3D world and those
  windows, never over the windows or their text.

## What to do

1. While the game's field menu is open (and in the Remastered look), show the same backdrop as the Esc menu, by the
   same "Menu background" setting: the world captured once as the menu opens, then blurred or under the glass, with
   the same fade in and out. The menu's own windows and text stay sharp on top.
2. Reuse `PcMenuBackdrop` (a second use of it, or a small shared part); don't copy its shader or passes.
3. Leave out: battle menus, shops, save screens and the sphere grid's own board, unless the code makes them the same
   case for free (say which). The Classic look keeps the game's plain menu.
4. The Esc menu opened on top of the field menu must still look as it does today (one backdrop, not two stacked).

## Checks

- EditMode tests for the rule (which game menu states show the backdrop) and for the fade.
- On the test box (`tools/xleft.sh`, developer save 7, Besaid; open the field menu with a tap of V, scan code 0x2f):
  pictures before and after in each menu background mode (Glass, Blur, Dim) and both looks, and a 60 fps clip of
  the open and close. Look at them yourself and describe what you see.
- The 3-save sweep (7, 15, 27) stays exact at ×1.
- Cost: the backdrop's own cost while the field menu is open, measured with the GPU to yourself
  (`tools/xleft.sh --exclusive`, at most 300 s); about the Esc menu's 0.43 ms is fine.
- Gates before you say ready: `tools/native.sh test` (if native changed), `tools/unity.sh check`,
  `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

`Runtime/UI/PcMenuBackdrop.cs` (the field-menu use only; keep the Esc menu's behaviour), a new file under
`Runtime/UI/` if you need one, the wiring in `Runtime/UI/Ui.cs` that turns it on for the field menu, and your
tests. Lane B29 `message-text` also edits `PcMenuBackdrop.cs` (it dims the game's windows under the Esc menu) and
`Ui.cs`: merge `ffxu-dev` before you start and again before you say ready, and keep your changes small and apart
from theirs.

## When done

Commit on `lane/menu-blur`, then write `.scratch/menu-blur/REPORT.md` in your worktree: what you changed (files),
the checks with their numbers, the pictures and clip paths, and anything left over. The lead reviews and lands it.
