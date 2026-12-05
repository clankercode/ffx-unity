# Lane B43 `always-1x`: flickering lights stay at normal speed whatever the game speed

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). "Always 1×" is defined in `GLOSSARY.md`.

## Why

The owner, 2026-12-05 evening: "light flickering (eg in besaid temple) is distracting at higher speeds and doesn't
look great, so we should just keep it at 1x. We'll group some animations into this 'always 1x' bucket, too, as we
find them."

At ×2, ×4 or ×8 (`[` and `]`), the temple's lights flicker two to eight times as fast. Music and ambience already
play at 1× whatever the speed (lane B24, `audio-buses`); this does the same for chosen animations.

## What FFXU does now (read it first)

- **Room texture animations** (lane B19, `Runtime/TextureAnimations.cs`; tool `--selftest-room-anim`,
  `SelfTests/RoomAnimTest.cs`): which frame shows is the game's own, read once per game update
  (`FfxGame.TextureAnimationsInto`). The field code sets some layers' frames; the rest step on the game's timer. So
  they speed up with the game. Room 146 (`bsyt03`, the Monks' Chamber) has candles and lamps animated this way.
- **Above ×1** the frontend steps through the game's updates one per drawn frame (`UpdateCursor`, lane B27
  `game-frames`), and the effects blend between updates (lane B36 `smooth-3d`).
- **Other light changes** may come from the game's map light or colour animation (the room's vertex light, fog or
  ambient colour stepped by the game), or from Remastered lights following the game's (`Runtime/Look/`). Find which
  of these makes the temple flicker.
- **Developer save 8** starts in Besaid village; `docs/dev-tools.md` (`--selftest-room-anim`) walks to room 146 from
  it. The owner's temple pictures are in the main tree's `.scratch/temple-run.FAWSET/` (read-only).

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Find what flickers in the Besaid temple** at ×1 and ×4: the rooms (the great hall, the Monks' Chamber, the
   cloister's antechamber), each source (texture animation frames, the game's light or colour animation, Remastered
   lights), and what drives each (the game's timer, the field code, a script). A short table in the report.
2. **The always-1× list**: one place in the code (a small class, e.g. `Runtime/AlwaysAtOne.cs`) that lists what plays
   on the wall clock, by kind and name (a texture animation's name in a room, a light animation), with the owner's
   words as the reason. The first entries: the temple's flickering lights.
3. **Play them at 1×.** For a listed animation, FFXU plays its frames (or its light values) on its own clock at the
   game's ×1 rate, from the same data the game uses, instead of the frame the game shows:
   - at ×1 nothing changes (the frame the game shows and FFXU's own clock agree, or FFXU keeps the game's);
   - when the game sets a frame itself from a script or the field code (not its timer), that wins: only
     timer-stepped animations go on the list;
   - paused (Esc, menus) they hold as now;
   - presentation only: nothing is written to the game.
4. **A setting** if it reads well: Settings › Video (or where the speed settings are), "Flickering lights at normal
   speed", on by default (configurable, `GLOSSARY.md`).

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-room-anim` in room 146 at ×1 and ×4: listed animations change frame at the same wall-clock rate at
  both speeds (within a frame); unlisted ones still follow the game. Fails loudly, stops in about 5 s when stuck.
- A 60 fps clip of the Monks' Chamber at ×4, before and after.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed; tests for the clock maths and the list);
  - native tests and clippy if native changed, and the plug-in's export count in the report.

## Files you own

- `Runtime/TextureAnimations.cs` (its clock), the new always-1× list, and the smallest hook where a light animation
  is applied.
- `--selftest-room-anim` (`SelfTests/RoomAnimTest.cs`) and your tests.
- One settings row if you add it (`UserSettings.cs`, `UI/OptionsPanel.cs`: keep the change small, other lanes add
  rows too).

Other lanes now: first-person-turn and third-person-view (`Runtime/Cameras/`, `GameInput.cs`); resume-control (the
load path's input); shadows (light and shadow shaders; if the flicker is in a light the shadows lane also touches,
tell the lead before editing); foliage (`Runtime/Look/Foliage/`); rikku-goggles (`HiddenParts.cs`, character
materials); ctb-portraits (battle avatars); cloister-all (the cloister code); the Kiro sphere-grid job. Don't edit
their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/always-1x`, then message the lead "ready always-1x <sha>" with:
- the table from step 1;
- what's on the list and how a new entry is added;
- the self-check's numbers at ×1 and ×4;
- the clip (path);
- the checks with their numbers.
