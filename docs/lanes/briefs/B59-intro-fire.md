# Lane B59 `intro-fire`: the opening's black fade, and fires that stay smooth

Read `docs/lanes/RULES.md` first. An agy lane. One commit per step. Examine before you build: write what you found, then the fix.

## Why

The owner, 2026-12-06, on the opening (the campfire they are gathered around, map `0x15d`):

- When it first loads there should be a black overlay, with title-card credits on it, which then fades. FFXU has no black at all.
- Remaster that fire so it looks much better, and the same kind of fire elsewhere.
- Speeding up animated textures makes them step and flash instead of moving smoothly.
- The opening's pyreflies should be the ones we already shipped (`PyreSmoke`), not the game's cards.
  Classic keeps the game's. Side-by-side 60 fps clips, on a page the lead opens. Don't design a new pyrefly.

## What to do

1. **The black.** Find what the game draws over the opening (a screen fade, `ScreenFadeView` / `ScreenFilterView`, or a layer) and why FFXU never shows it. Put the black back, on the game's timing, fading out as the game does, with the credits the game draws on it. A picture of the black, and one of it halfway gone.
2. **The flash.** Animated textures jump a frame when the game speed is above ×1, so a fire flashes. Blend between frames (or sample a smoothed clock) so ×2 and ×4 stay smooth. Do not hide this by adding the campfire to `AlwaysAtOne`: that freezes it at ×1, which is not the ask. A 60 fps clip of the fire at ×1 and at ×2.
3. **The look.** In Remastered, that campfire and the same kind of fire (braziers, big additive flame cards) should look clearly better: softer, no hard card edge, light on the people near it if that is cheap. Classic stays the game's own. One look, not a gallery. `--fire=off` for the before picture. Temple candles already on `AlwaysAtOne` stay as they are unless the same draw helps them for free.
4. **The pyreflies.** The opening's pyreflies, in Remastered, use the landed `PyreSmoke` look. Don't design a new one. Classic keeps the game's. Two 60 fps clips of the same moment, side by side, on `~/served-html/ffxu/intro-pyreflies/`. Write `.scratch/intro-fire/PYREFLIES-URL` with the page URL when it is up. If the hook is `EffectDrawView.cs`, report the one line; don't edit it.

## Checks

- The opening, from a new game with skip-intro off, or the campfire path `MediaSelfTest` / `SaveTest` already know (map `0x15d`). No owner save.
- EditMode: the fade is black when the game says so, and a sped-up texture animation does not pop to a later frame in one draw.
- The 3-save sweep (7, 15, 27) stays exact.
- `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed).
- Cost: one exclusive run, the work not the gap (RULES). Report it. Don't spend rounds cutting it.

## Files you own

`ScreenFadeView.cs`, `ScreenFilterView.cs`, `TextureAnimations.cs`, new files under `Runtime/Look/Fire/`, a new native file if the fade isn't in the snapshot, and their tests.

Don't edit `EffectDrawView.cs`, `EffectRenderPasses.cs` or `battle.rs` (the underwater review has those). If the fade needs a one-line hook there, report it. Don't edit `Foliage/`, `Upscale/`, `Shadows/`, `FieldMenuBackdrop.cs`, `MapMarkers.cs`, `CutsceneSkip.cs`, `GameInput` or the Controls page.

Other lanes now: underwater review (R8), flora (R9), upscale-check (B55), menu-flash (B56), blob-shadows (B57), map-chests (B58), controls-extra (B54), battle-cameras (B52), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks: restore them before committing.

## When done

Write `.scratch/intro-fire/REPORT.md`: what the black was, the flash fix, the fire look, the pictures and the clip, the cost, and the checks with their numbers. Commit on `lane/intro-fire`.
