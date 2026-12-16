# B443 speed-fixes: back to ×1 really is ×1; cutscene skip taps Confirm; smooth animation at high speed

Owner reports, builds 202/203, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0528_bvyt11/` (Bevelle Trials, a cutscene): "for some reason, changing the game speed back made
   it like 0.25x or something super slow"
2. `.scratch/owner-2026-12-16c/reports/2026-12-16_0723_dome04/` (Zanarkand Dome, a cutscene): "when skipping a cutscene, it goes faster if i mash
   confirm button. so we should probably like do that as part of the cutscene skipping."
3. `.scratch/owner-2026-12-16c/reports/2026-12-16_0726_dome06/` (Yunalesca battle): "when running through ynalesca fight at high speed, some of the
   animations look much framier instead of smooth and sped up."

## What is known

- Speeds and hotkeys: B318 speed-16x (`{0.25 ... 16}` list, `SpeedIndex`/`StepSpeed`), B333 double-input-speed,
  B418 (the Triangle menu runs at ×1 and restores the speed when it closes), B43 always-1x. Item 1 may be a
  restore that lands on the wrong index (0 = ×0.25) or two restores racing. Read `player-log-tail.txt` for the
  speed changes.
- Cutscene skip: B344 cutscene-skip-fast. Its brief asked for virtual Confirm presses, and no such code exists today.
- Smooth animation above ×1: B27 game-frames (update cursor + GPU effect blend), B36 smooth-3d, B195
  cutscene-smooth. Some models or effects in the Yunalesca fight step at game updates when sped up.

## Do

1. Find the path that leaves the game at ×0.25 after "back to ×1" and fix every restore path (menus, skip, battle
   end, hotkeys); tests that fail first.
2. While the skip runs, tap Confirm to advance waiting dialogue and choices that are safe to advance, the same way
   the owner's mashing does. Never answer a real choice; B344's refusals still hold. Test the tap rule.
3. Find which Yunalesca-fight animations step at ×2-×16 and blend them like the rest; census other bosses.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Speed|CutsceneSkip|GameFrames|Smooth|PauseView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Native, if touched: `tools/native.sh clippy`, `test linux`, `build linux`, `install-unity linux`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-fixes`, developer saves only: a skip with and without the
  taps (time it), a 60 fps clip of a boss at ×4. Sweep `7 15 27`.
