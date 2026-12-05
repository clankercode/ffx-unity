# Lane B11 `viewport`: any aspect, ultrawide UI, and no black flash on resize

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 7, 8.2, 12);
- `Runtime/StateView3D.cs` (the camera);
- `Runtime/ClassicPost.cs` and its shader (the intermediate targets);
- `Runtime/UI/Ui.cs` and `ffxu.uss` (the UI root and PanelSettings);
- `Runtime/Setup/` (the welcome);
- `Runtime/Effects/` (screen effects);
- `Runtime/Media/MovieView.cs` (movies);
- `Runtime/RoomSideFill.cs` and `Runtime/MapLayers.cs` (lane B51 room-aspect, landed 178f763: 2D rooms already);
- `Runtime/UI/Battle/BattleLayout.cs` (`battle-safe`, the battle's container, made to be sized by a safe area);
- ffx-rust's `docs/formats/render.md` (the game's projection and its 2D layers).

Write in English.

## State on 2026-12-06 (read this first; the brief below is from 2026-12-03)

Parts of this lane landed elsewhere. Don't redo them; build on them:
- **2D rooms wider than their painting:** B51 room-aspect (178f763, owner check 43) fills the side strips
  (`RoomSideFill`) and keeps the 3D projection Hor+ (`MapLayers` notes). Check it still holds at 32:9 and 1:2.
- **The battle's container:** `BattleLayout.Container` (`battle-safe`) fills the panel today. Size it from the
  safe area; the battle HUD, status line, CTB bar and results already lay out against its edges.
- **The UI panel:** `Ui.cs` uses `ScaleWithScreenSize`, reference 1280×720, `Expand`. `MovieView` has its own panel
  (`ConstantPixelSize`) and sizes its picture through `UpscaleSettings.MovieTargetSize` (B45/B55 upscalers).
- **The window:** display-saves (9793947) saves a settled resize and handles Wayland's size bounce. Keep that.
- **Lanes R1, B7, B8, B9 and B10 are closed.** You may edit their screens directly to move roots into the safe
  area; keep each layout as it is.

Still open: the one aspect policy (`Runtime/Viewport.cs`) for 3D maps, battles and cutscenes (Vert- under 4:3,
the cutscene cap and its setting), the UI safe area (`Ui.SafeArea`, clamped 4:3..21:9) used by every screen, the
movie pillarbox fill, and the black frame on a live resize. Pictures and the live resize run on the test boxes via
`tools/xleft.sh` (x-left windowed, or hidden on x-boss), never on this machine's desktop.

## Why

The owner, 2026-12-03:

> "if i resize the window, it updates live (good) but there's a black flash for a frame most of the time."

> "the UI must have good ultrawide support and support a wide range of resolutions (like you can limit max aspect
> (and min aspect) at some point and the UI layout doesn't change go past that)."

> "when the game is 16:9, we should keep that viewport on the screen even when aspect is less than 16:9 ... The
> always-visible-box probably doesn't need to be 16:9 (could be down to 4:3) because the game was originally made
> for ps2 ... So at lower aspects than that we increase vertical FoV so the horizontal FoV stays fixed."

## Scope

1. **The aspect policy.** One place (`Runtime/Viewport.cs`) decides the projection for the window's aspect. Every
   view uses it: 3D maps, battle, 2D rooms, effects, the distortion grid, the shot and sweep cameras.
   - **Between 4:3 and 16:9:** keep the game's vertical FoV. The horizontal FoV narrows, but never below the 4:3
     box, so the PS2 framing is always visible.
   - **Narrower than 4:3** (portrait, 1:2): fix the horizontal FoV at the 4:3 box's width and widen the vertical
     FoV (Vert-). Everything the original showed stays on screen.
   - **Wider than 16:9** (ultrawide, 21:9 and 32:9): widen horizontally (Hor+), with the vertical FoV fixed.
   - **Where widening reveals what the game never meant to show, cap it:**
     - In 2D rooms, the painted background ends at its edges. Cap at the painting's width, and fill the sides
       tastefully (an extended, blurred and darkened continuation of the edge columns, or an ambient gradient).
       Never use hard black bars unless there's no better option.
     - In cutscenes, actors may be staged off screen. Detect the game's event camera and cap at 16:9 there, with a
       setting: Cutscene width: 16:9 / 21:9 / Full.
     - Movies are 16:9. Pillarbox them, with the sides filled as for 2D rooms.
   - The game's own screen-space effects (fades, filters, the distortion grid) must cover the whole window at any
     aspect. Check these against lane R1, which owns `Runtime/Effects/`. Make the change in a small, named hook,
     coordinated through the lead.
   - **Settings (lane B7's Display page):** a field-of-view preference (Classic or Wide) and the cutscene cap.
     Bind them through `UserSettings`.
2. **The UI safe area.** The UI lays out inside a safe-area container.
   - Its aspect is clamped between a minimum (about 4:3; or 9:16 when the window is portrait, with a vertical
     layout if one is needed) and a maximum (about 21:9).
   - On a wider screen, the HUD sits in the 21:9 area, centred, so menus and the CTB bar don't drift to the far
     edges of 32:9. On a narrower one, it stays within the 4:3 box, with the scale adjusted.
   - The scale covers 720p to 8K. Text stays crisp at every size (UI Toolkit's scale mode and reference resolution,
     and the font sizes).
   - Every screen uses this container: the welcome, the Esc menu, the battle HUD, the field menu, messages, saves
     and the overlays (F9, F12, the FPS HUD).
   - Lanes B7, B8, B9 and B10 own those screens. You provide the container (`Ui.SafeArea`) and move the roots into
     it. They keep their layouts. Tell the lead which screens break at 32:9 or 9:16.
3. **No black flash on resize.**
   - Find the cause. A first guess: ClassicPost's intermediate targets and the camera's RTs are reallocated on
     resize, and the frame after that presents an empty target.
   - Fix it so every frame during a live resize shows the picture: allocate the new targets before releasing the
     old ones, render into them the same frame, use `RTHandles` with dynamic scaling, or keep the targets at the
     largest size seen and draw a viewport into them. Choose what is clean and cheap.
   - The welcome and the UI too: no flash, no layout jump.

## Checks

- **Aspect pictures:** for 4:3, 16:9, 21:9, 32:9, 1:2 (portrait) and 9:16, take pictures at Besaid (`--devsave=7`,
  3D), in a 2D room, in a battle, in a cutscene and during a movie. Put them in `.scratch/b11/`. Each must show
  everything the 4:3 box shows, and no bare black bars where filling was possible.
- **UI pictures:** the same aspects with the Esc menu, the battle HUD and the welcome.
- **Resize:** a scripted live resize on a test box (`Screen.SetResolution` in a loop from a self-test flag, or the
  box's window manager), checking every frame. Zero black frames over 100 resizes, with the count logged.
- **Tests:** EditMode tests for the projection maths at every aspect, and for the safe-area clamp.
- **Sweep:** the 3-save sweep stays exact at 16:9 (the game's camera, default settings change nothing there).
- **Cost:** main-thread work, render thread and GPU (mean and p95) at 16:9 and 32:9 on x-left with `--exclusive`
  (at most 300 s), before and after. The policy itself should cost nothing measurable per frame.
- **Builds:** Linux. The privacy check passes.

## Files

You own `Runtime/Viewport.cs` and the safe-area container. You may make small, named changes in:
- `StateView3D` (projection only);
- `ClassicPost` (targets only);
- `Ui.cs` (the root);
- `MovieView` (pillarbox);
- each screen's root, to move it into the safe area (no layout changes beyond that).

Other open lanes touch nearby code: B70 click-to-move (screen-to-world picks; your projection must keep
`Camera.ScreenPointToRay` right), B72 graph-keys and B73 atel-breaks (dev overlays), B67 live-look (`Look/`). Merge
`ffxu-dev` before you start each slice and before you report.

Commit in your worktree, `lane(viewport): ...`. When a slice is green, ask the lead to land it. Report at most 400
words.
