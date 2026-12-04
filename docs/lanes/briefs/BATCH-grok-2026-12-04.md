# Batch for grok-4.7 (2026-12-04): four bugs from the owner's build-020 run, in three lanes

The owner (Max) asked for these four bugs on 2026-12-04, while playing build 020, and asked that grok-4.7 (not the
fast one) take them. The lead (the `ffx-unity` session) lands each lane into `ffxu-dev`.

## Rules for every lane

Read `AGENTS.md` and `docs/lanes/RULES.md` first, and follow them exactly. The ones that bite most:
- **Worktrees:** one per lane at `/data/projects/ffx-unity-wt/<lane>`, on branch `lane/<lane>`. Work only there. Never
  commit on `ffxu-dev` and never land.
- **Builds:** take the build lock through `tools/unity.sh check`, `test` (not "test editmode") and `build linux64`.
  Wait for 8 GB of free memory before each heavy step. After changing `native/`, or after merging a change to it, run
  `tools/native.sh build linux`, then `install-unity linux`, before a player build.
- **Player runs** go only through `tools/xleft.sh` (x-left, RX 5700 XT). Never run `FFXUnity.x86_64` on this machine
  or on x-alpha, and never set `FFXU_LOCAL_PLAYER`.
  - Every run uses `FFX_NO_STEAM=1` and its own `--data-dir`.
  - Quote each run's `GPU during the run:` line.
  - Any clip is 60 fps.
  - A self-check that walks or presses must fail after about 5 s without progress.
- **Nothing of the game** is ever committed or shipped. The game folder, Steam and `upstream/` are read-only. Never
  read or write the owner's Steam saves or the owner's FFXU saves. No home paths, user names or e-mails in tracked
  files, and no GPL or LGPL code.
- **Processes:** kill only your own, by exact PID; wait on runs by PID, never `pgrep -f` or `pkill -f`. Never close
  the Unity Hub editor.
- **Commits:** `lane(<lane>): ...`, with no attribution or co-author lines. Run `python3 -I tools/check-privacy.py`
  and wait for its result before each commit.
- **Before "ready":**
  - run an independent review-and-fix pass with an Opus reviewer (the Agent tool, `model: "opus"`, `effort: "high"`,
    never `xhigh`), and fix what it finds;
  - merge `ffxu-dev` into your branch and rerun check and test.
- **The ready report** goes to the lead: `ready <lane> <sha>`, what changed (file:line), test counts, the x-left
  result lines with their GPU lines, and anything the owner should try. At most 400 words.
- Keep `.scratch/` uncommitted. Clean your x-left folders with `tools/xleft.sh clean --all` when done.

## 1. `display-saves`: the chosen resolution is kept; the load prompt defaults to Load

### The resolution

**What the owner saw:**
- The game doesn't remember a resolution chosen in Settings.
- It also changed away from the resolution given on the command line: build 020's `ffx.sh` passes
  `-screen-width 1920 -screen-height 1080`, and the game overrode it.

**Where to start:**
- `Runtime/UserSettings.cs` holds `Width`/`Height` (0 means "Current") and `WindowMode`.
- `Runtime/UI/OptionsPanel.cs` has the Resolution row (about line 104) and `ApplyWindow`, which calls
  `Screen.SetResolution` (about line 476).
- Unity's player also keeps its own screen size in PlayerPrefs (`Screen.width` at start).

**Find out** where the chosen size is lost (not saved, saved but not applied at start, or overwritten by Unity's own
PlayerPrefs) and where the command line loses. Then make these rules hold:
1. **The command line wins for that run:** `-screen-width`, `-screen-height` and `-screen-fullscreen` (and FFXU's own
   flags, if any) override the saved setting, and a run started that way doesn't overwrite the saved choice.
2. **A choice made in Settings is kept:** saved, and applied at the next start without a visible resize or flash.
3. **"Current"** keeps whatever size the window opens at.
4. **The window mode and the monitor** follow the same rules.

**Proof:**
- EditMode tests for the rules.
- An x-left run that starts with `-screen-width 1920 -screen-height 1080` and a saved 1280×720, and logs 1920×1080.
- A run that sets 1600×900 in Settings, quits and restarts, and logs 1600×900.
- Each run with its GPU line.

### The load prompt

**What the owner saw:** on the load-save screen, after choosing a save, the confirm prompt selects "Cancel"; it should
select "Load".

**Where to start:** `Runtime/UI/AnywhereLoadView.cs` (its confirm actions, about lines 131-150 and 722) and the
title's `Runtime/UI/SaveLoadView.cs`.

**What to do:** the confirm action ("Load") is selected first, on keyboard, mouse and pad alike. Esc and B still
cancel. Do the same for every confirm prompt that loads a save.

**Proof:** an EditMode test of the initial selection, and a picture of the prompt.

### A hand resize is a choice

A window resized by hand, in windowed mode and with no command-line size this run, updates the Resolution row, and that size is saved once it has held for about half a second (not on every frame of a drag). The next start opens at it. A command-line run never saves over the choice, even if the window manager gives a different size. Current stays Current until the player resizes. A fullscreen or borderless size is not saved.

### Game messages under the menu

The owner (build 020, with a picture): a tutorial line ("Glyph Spheres open the way to the Chamber of the Fayth.") drew on top of the Saves page and covered its key hints. The game's text windows (`MessageView`) are added to the UI root as they appear, after the Esc menu, so they paint over it. The menu, every page, and its toasts are kept after those windows, so the menu draws over them. The windows are not hidden or moved: closing the menu shows them as they were. (The battle HUD is still moved off screen, because the glass is too clear to hide it.)

**Proof:** an EditMode test of the draw order, and a picture of the Saves page over a field message.

## 2. `no-pop-in`: the loading screen's model, and characters entering a room, are ready before they show

**What the owner saw:** "loading screen item pops in (many things do actually, like npcs when entering rooms like the
side rooms in besaid temple or village huts). WRT the loading screen, let's just keep the item loaded in advance so we
can draw it immediately without lag."

### The loading screen

`Runtime/Setup/LoadingView.cs` draws a showcase model. It is instantiated only when the screen appears
(`asset.Instantiate`, about line 209), so it pops in.
- **Keep the next showcase model loaded in advance**, instantiated and hidden on the layer the world camera skips, so
  the screen draws it on its first frame.
- Choose the next one when the current one is shown, or during play, and hold at most one spare.
- Measure what the spare costs in memory and in frame time. Nothing may hitch during play: the game must keep over
  100 fps.

### Characters entering a room

**Find out why NPCs appear a moment after a room shows.** Check Besaid Temple's side rooms (`bsyt`) and the village
huts (`bsvr`); developer saves 7 and 8 reach Besaid. Likely causes are character models or textures loaded
asynchronously after the room's first frame, or the room revealed before its characters exist.

**Then fix it the principled way:** don't show a room until the characters the game has placed in it are ready to
draw. That means holding the existing loading fade or cover a little longer, or preloading. Keep the room change no
slower than today when nothing is missing.

**Proof:**
- A self-check that enters a hut and a temple side room, and fails if any character the game has placed draws a
  frame later than the room's first frame.
- A 60 fps clip of each, before and after.
- The loading screen's first frame showing its model.
- Frame times on x-left with GPU lines.

## 3. `cloister-doors`: no wall where the cloister's doors open

**What the owner saw:** "when entering the cloister of trials in besaid, tidus runs up the stairs through doors. When
he opens them to go through, the unity version has a wall there (but there shouldn't be one) and tidus runs through
it."

**Likely cause:** the doors opening is drawn in the game by a room animation, a model's animation, or a layer the
game switches, and FFXU keeps drawing the closed door. The Besaid temple and cloister are `bsyt`; developer save 8
reaches room 146 (`bsyt03`). The owner may hand over a cloister save later; until then, reach it from a developer
save or a map jump (`docs/dev-tools.md`).

**Overlap:** lane `room-animations` (B19, branch `lane/room-animations`, not landed yet) adds the game's room texture
animations and parked its cloister check.
1. First, build and run with that branch merged into your worktree. If the wall disappears there, report that
   (`room-animations` fixes it), and stop; don't duplicate its work.
2. Otherwise, find what the game does to open those doors (a map part's visibility, a model's motion, a layer
   switch), and make FFXU draw it the same way, in both looks.

**Proof:** pictures of the doors, closed and opened, beside the reference pictures if the sweep has that room, and a
60 fps clip of Tidus going through, on x-left with GPU lines.

## 4. `fx-reflections`: effects that sample the screen show the wrong place, or upside down

**What the owner saw** (2026-12-04, build 020): "some of the reflection-type effects (sinspawn in zanarkand during game
tutorial, some of the effects around cloister spheres and glyphs) don't match the base game in that it's like they are
rendering the camera for reflections in the wrong place, or taking textures from the wrong place (maybe flipped upside
down)."

**The lead's first look, a hypothesis to test, not a finding:**
- The game draws some effects from a copy of the screen (texture name `FrameBuffer`). `Runtime/Effects/EffectDrawView.Rendering.cs` sets `NeedsCopy` for them. `Runtime/Effects/EffectRenderPasses.cs` blits the camera target into `_ffx_effect_copy`.
- `Runtime/Shaders/Resources/ClassicEffect.shader` (`FFX_FRAME_BUFFER`, about line 56) samples that copy at the effect's own UVs, and flips V only `#if !UNITY_UV_STARTS_AT_TOP`.
- `ClassicScreenEffects.shader`'s distortion `Grid` does the same.

**Questions to settle:**
1. Are the game's UVs for a framebuffer draw in texture space, or in screen space? The game's renderer may compute them from screen position.
2. Does Vulkan on x-left (where UV starts at the top) need the flip that only OpenGL gets now?
3. Is the blit's copy itself flipped on Vulkan or D3D when the camera target is an intermediate texture?
4. Does the copy cover the same region the game samples? Check the viewport against the full target, the 4:3 box, render scale and any letterbox.

**Where the truth is:**
- ffx-rust's renderer (`upstream/ffx-rust`, read-only) and gd-ffx (`upstream/gd-ffx`, read-only): how they build and sample the framebuffer copy, and their effects-draw docs.
- The reference pictures (`tools/xleft.sh sweep`).

**What to do:**
- Fix FFXU's framebuffer sampling so these effects read the same screen region the game does, the right way up, in both looks, on Vulkan (x-left) and in the other APIs FFXU builds for. Don't break the distortion grid or the effects that already match.
- Find the reaching saves:
  - the Sinspawn tutorial is in Zanarkand (the opening; no developer save is that early, so check `docs/dev-tools.md` for a map jump, or the earliest save);
  - the cloister spheres and glyphs are in Besaid's cloister of trials. The owner's save 8, just inside the cloister, is a read-only copy at `/data/projects/ffx-unity/.scratch/owner-2026-12-04/cloister/ffx_008-in-cloister`. Load it with `--loadpack`, never write to it, and delete any copies on x-left afterwards.

**Proof:**
- Pictures of each case before and after, beside the reference pictures where the sweep has them.
- One EditMode or self-check test that would catch a flipped copy: draw a known gradient, sample it through the same path, and compare.
- The sweep's scores for any saves that show framebuffer effects, on x-left with GPU lines.
