# Lane B139 `cloister-stuck`: after "complete it manually", Esc, M and Start stop working

An owner bug (2026-12-07, build 084), fixed during the pause at the owner's request.

**What happened.** In the Kilika Cloister of Trials (`klyt10`, room 108), the owner chose "complete it manually" at
the cloister offer. Walking still worked, but:
- Esc did not open the PC menu;
- Start showed the game's own "Cutscene paused" panel;
- M did not open the room map.
It felt stuck in some state. Opening `~` (the debug launcher), then the room map from it, then closing the map
with M brought everything back.

**The save.** The owner's save 95, at that point in Kilika. The lead copied it (owner's permission) to
`/data/projects/ffx-unity/.scratch/owner-2026-12-07/save95-kilika-cloister.bin`. Use it with `--loadpack=PATH`
through a copy in your run folder. Never commit it, never copy it elsewhere in the repository, and delete your
copies on both boxes when you finish.

**What the owner's log shows** (lead's reading; confirm it yourself):
- the same session had skipped Kilika once (with the prize) and come back;
- the offer was shown again ("visit 7") and the player chose manual;
- a few frames later Unity began logging "Layout update is struggling to process current layout ...
  PanelRootElement" every frame, about 4,700 times, until the log ends. It never appears before the choice;
- the formation screen opened and closed after that, and the launcher → room map was used later.

**Where the lead looked (not yet the cause):**
- `PauseView.cs:607-608` shows "Cutscene paused" whenever the game reports `World.Paused` while the PC menu is shut.
  So Start reaching the game's pause is normal. Esc not opening our menu is not.
- Esc opens the menu through `PauseView.ReadOpenInput` and `PcMenuRouting.Route`. That path is blocked by:
  - `host.Captured`;
  - `PcMenuRouting.Claimed`;
  - `FfxuKeys.TextFieldFocused()`;
  - `FfxuKeys.IsKeyBlocked(Escape)`;
  - `CloisterView.ReadInput` returning true;
  - an active cutscene skip eating Esc;
  - a nonzero `Menus.MainMask`.
- M (`MapView.ReadInput`) is blocked by:
  - `HotkeysFree` (focus, captors, the PC menu, name entry, a focused text field);
  - `available`: the field, `World.PlayerControl`, `MainMask` and `SaveState` all zero, `!World.Paused`, and
    `!menu`, which is `ui.Pause.Blocking` or `Menus.EscMenu`.
- `CloisterView.PickChoice(2)` hides the panel and logs. Nothing else. Its input path calls
  `GameInput.BlockHeldInput()` and `WithholdUntilReleased(...)`.
- Why the launcher and map recover it is the best clue: what does opening a capturing view, or the map's
  `_state.Open()`/`Close()`, reset that nothing else does?

## What to do

1. **Reproduce it first, on a hidden x-boss run or x-left, with the owner's save.** Reach the cloister offer.
   It shows again on entry if the trial isn't done. The launcher's Cloisters tab can warp there; see
   `--selftest-debug-launcher`. Choose manual the way the owner did: keyboard `↓` to the third row and `Enter`,
   and try the pad and a mouse click too. Then press Esc, Start and M through a virtual keyboard and pad. Log
   every gate above, once a second while it's stuck: `host.InputState()`, `TextFieldFocused`, `Claimed`, the
   blocked keys, `MainMask`, `World.Paused`, `PlayerControl`, `_skip.Active`, the cloister state.
   Find which gate is stuck and why. Find the cause of the layout warning too: is a panel toggled every frame?
2. **Fix the class, not the instance** (RULES). Whatever state the offer's choice (or any FFXU overlay that
   withholds keys, captures or claims Escape) leaves behind, it must be cleared on every way out:
   - choose any row;
   - Esc;
   - a room change;
   - a battle;
   - the panel hidden by the game.
   Check the other overlays that use the same calls (B41's E/Q at the offer, the formation screen, the shop, the
   save screen) for the same leak, and fix them the same way. Fix the layout warning at its cause.
3. **A self-test** that fails before the fix and passes after: `--selftest-cloister-manual --loadpack=SAVE` or a
   developer save that reaches a cloister offer (prefer a developer save, so the release checks can use it, if one
   reaches an offer: check the Cloisters tab's warps). It chooses manual with the keyboard, then requires that:
   - Esc opens the PC menu, and a second Esc closes it;
   - M opens the room map, and a second M closes it;
   - there is no layout warning in the log.
   It fails after 5 s without progress. Add EditMode tests for any rule you change.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'Cloister|PauseView|PcMenu|MapView|FfxuKeys|GameInput'`.
  If you change `GameInput` or `FfxuKeys` (shared input code), run the full EditMode suite once.
- The new self-test PASS on x-boss hidden and on x-left. The existing cloister checks still pass:
  `--selftest-debug-launcher --devsave=7 --launcher-cloisters=kilika:no-sphere`, plus the B33/B38 cloister
  self-tests named in `docs/dev-tools.md`.
- `tools/xleft.sh sweep 7 15 27` stays exact.
- Cost: nothing new per frame while no offer shows (main-thread work, ms).

## When done

Write `.scratch/cloister-stuck/REPORT.md` in the worktree, first line `ready <sha>`. Include:
- the cause, with file:line;
- which gate was stuck and why the launcher → map cleared it;
- the fix and the other overlays checked;
- the self-test before and after;
- the checks with their numbers.
Commit it with `git add -f` as the last commit. Delete your copies of the owner's save, clean your run folders on
both boxes, and stop.
