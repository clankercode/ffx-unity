# B445 room-flags: a closed Via Purifico gate, and a tool to set room flags

Owner report, build 202, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0546_bvyt09/` (Via Purifico, map 198 `bvyt09`): "when revisiting this room, the initial gate can
   be closed (which i think happens if you try to go backwards maybe) but now I can't get in. It would be neat if we
   could address this and/or have a dev tool or plugin to control flags in the room for stuff like gates being up or
   down." (The hair part of this report is B442.)

## What is known

- Room warps (B66) and load-anywhere (B148) can put the player somewhere the story did not walk through; the gate's
  state is likely a story or room flag that FFXU's route skipped or set.
- The Save Editor mod (B416, API 26) already edits chests and abilities; Atel view (B68) shows workers.

## Do

1. Find what closes the gate and whether the game itself can leave it closed (then it is the game's behaviour). If it
   comes from an FFXU path (warp, load, skip), fix that path for every room.
2. A room-flags page: list the current room's known gate, door and lift flags with their state and let the player set
   them, as a Save Editor section or a dev-panel page. Start from the flags the room's scripts read. Mark it as a
   cheat (`cheats = true`).
3. Tests that fail first for the flag table and the edit.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SaveEditor|Modding|RoomWarp|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`; native checks if
  touched.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/room-flags`, developer saves only: the gate opened from the page.
