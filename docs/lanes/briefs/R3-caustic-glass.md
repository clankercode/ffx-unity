# Lane R3 `caustic-glass`: a reusable caustics source and blur-from-caustics, first behind the Esc menu

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`, sections 7 (looks: Classic and Remastered) and 14;
- lane B7's Esc menu: `unity/FFXUnity/Assets/FFXU/Runtime/UI/PauseView.cs`, `PcMenuBackdrop.cs` (the captured,
  quarter-size, two-pass blurred still behind the menu today), `OptionsPanel.cs` (its pages and rows) and
  `UserSettings.cs`;
- `ClassicPost.cs`, where B7 enqueues the backdrop's capture pass;
- `Runtime/Effects/README.md` and `Runtime/Effects/Remaster/` (lane R1's replacement seam and its VFX Graph assets:
  the style of FFXU's own effects).

Write in English.

## Why

The owner, 2026-12-04: "add a tasteful glassy bg blur to the pause/esc menu when it's open. or maybe kinda
glassy, but we could make it kinda watery too. maybe like have a watery caustics texture be the input to blur, so
where it's bright (less common) it's not very blurred, and where it's not bright (more common) have more blur. Or
maybe the inverse (have a toggle in a new 'dev settings' menu to toggle which polarity the blur-from-caustics effect
is. Also I have high hopes for blur-from-caustics as an effect, so we can use the pause menu bg as like a
prototype, but if it goes well, we'll want to reuse it elsewhere i think, so it should be a general component
that's quite flexible. (The caustics input texutre/method is probably good to make reusable too because we might
want it in other effects)"

FFX is a game about water. A frosted glass with light moving through it, the way sunlight ripples on the bottom of
a pool, fits it better than a plain blur. The Esc menu is the prototype; the parts are built to be reused.

## What to build

Three parts, each usable on its own.

1. **Caustics source (`Runtime/Look/Caustics/`).** One component that produces an animated caustics field: a
   single-channel texture (R16 or R8) of bright, thin, connected filaments over a darker field, the pattern of
   light through a rippling water surface.
   - Procedural and FFXU's own: no texture from the game, nothing downloaded. Good methods are layered Voronoi
     cell-edge distance with domain warping, or a few octaves of the classic "water caustic" iteration; pick what
     looks most like real pool caustics at speed, and say why.
   - Parameters: scale, speed, sharpness (filament width), brightness, contrast, distortion, two layers drifting
     at different speeds and angles, and a seed. Bright regions are the minority (the owner's "less common").
   - It renders into a texture you ask for (resolution and update rate chosen by the user of it), and is also
     available as an HLSL include (`Caustics.hlsl`, a function of UV and time) for shaders that want it inline.
   - It animates on unscaled real time, so it moves while the game is paused, and holds steady at any frame rate
     (30 to 240+ fps: no stepping, no per-frame randomness).
   - Cheap: a 512x512 update at 60 Hz costs under 0.1 ms on the GPU.

2. **Blur-from-mask (`Runtime/Look/MaskedBlur/`).** A general render-graph pass: blur a source texture by an amount
   that varies per pixel, driven by a mask texture.
   - Inputs: a source (any texture, e.g. the camera colour or a captured still), a mask (the caustics, or any other
     texture: a vignette, a UI shape, a depth range), and settings: minimum and maximum blur radius, mask contrast
     and bias, **polarity** (bright = sharp, or bright = blurred), mask scale and offset, and a tint, brightness and
     saturation for the result.
   - Quality: a mip or dual-Kawase pyramid built once, then sampled per pixel at the mask's level with trilinear
     blending, so the blur changes smoothly with no banding or halo at the mask's edges. Optional chromatic offset
     and a slight refraction (the mask's gradient bends the sample position) for the glassy, watery look; both off
     by default and both settings.
   - A plain C# API another feature can call (`MaskedBlur.Record(graph, source, mask, settings, destination)`),
     plus a small ScriptableRendererFeature wrapper for full-screen use. No allocation per frame; textures from the
     render graph or cached RTHandles.
   - Cheap: at 1080p, under 0.5 ms on the GPU with the defaults.

3. **The Esc menu's backdrop** uses both. While the menu is open, the world camera keeps drawing the paused frame
   (the game is held, so the picture is still), the caustics animate, and the masked blur turns it into moving
   frosted water glass behind the menu's panels. Tasteful first: low contrast, slow, mostly soft. The menu's
   text stays readable over the brightest region (check the contrast).
   - If keeping the camera drawing costs too much, render the paused world once into a still (as B7 does today)
     and run only the masked blur each frame over that still. Measure both and pick; say which in the report.
   - Opening and closing fade the effect in and out over about 200 ms, on unscaled time.
   - The old fixed blur stays as the fallback when the device can't run the new one.

## Settings

- **Interface → "Menu background":** Glass (the new effect, default), Blur (B7's still), Dim (no blur).
- **A new "Developer" page** in the Esc menu's options, shown only in dev builds (`BuildFlavor.IsDev`), with the
  caustic-glass settings live: polarity (bright = sharp / bright = blurred), minimum and maximum blur, caustics
  scale, speed, sharpness and contrast, refraction, chromatic offset, tint. Each change shows immediately behind
  the menu. A "Reset to defaults" row, and a "Copy as JSON" row that writes the current values to the log, so the
  owner can send a look they like.
  - The developer page is a general place: later developer switches go there too. Build it so a feature adds a
    row with one call.
- Settings go through `UserSettings` (new keys, defaults that match the owner's first ask: bright = sharp).

## Reuse

Write `Runtime/Look/README.md`: what each part does, its parameters, the cost, and two short examples (a
full-screen water-glass transition; caustics projected onto a floor in a shader through `Caustics.hlsl`). Later
uses the owner may want: underwater scenes, the save and load screens, the welcome, transitions, and battle
menus. Don't build those now.

## Checks

- **EditMode tests:** the settings round-trip; the developer page appears only in dev builds; the caustics
  function is deterministic for a given seed and time; no allocation per frame in the blur's C# path
  (`Is.Not.AllocatingGCMemory()`, since `GC.GetAllocatedBytesForCurrentThread` reads 0 in our players).
- **Pictures** in `.scratch/r3/` (never committed), with `--language=en` at Besaid (`--devsave=7`):
  - the Esc menu over the same frame with Glass (both polarities), Blur and Dim;
  - three frames of the caustics a second apart, to show the motion;
  - a crop at 3x of the menu text over the brightest region.
  For GPU-true pictures use the isolating-gui-runs skill's Agent desktop; Xvfb is fine for layout.
- **Cost:** GPU time of the caustics and the blur at 1080p, and the frame rate with the menu open, on the real
  GPU through the isolation script. The game must stay above 100 fps with the menu open.
- **Builds:** Unity check and test, the Linux build, the privacy check.
- **Classic is unaffected:** the menu effect is a UI backdrop, not part of the world's look. Nothing changes with
  the menu closed; run `--selftest-devsave --devsave=7`.

## Files

You own:
- `Runtime/Look/` (new): the caustics, the masked blur, their shaders, the README;
- the developer page and the menu-background setting;
- `PcMenuBackdrop.cs`, once B7 has landed: until then, build the reusable parts and a test scene, and wire the
  menu after B7 lands.

Small, named changes are fine in:
- `ClassicPost.cs` (enqueuing the pass, next to B7's capture);
- `OptionsPanel.cs` (the page and rows);
- `UserSettings.cs` (the keys).

Lane B15 (classic-fidelity) owns `ClassicPost`'s colour path, and lane B11 (viewport, later) its targets: keep
your change there to enqueuing your pass. Report problems in other files instead of fixing them.

Commit in your worktree, `lane(caustic-glass): ...`. When a slice is green, ask the lead to land it. Report at
most 400 words.
