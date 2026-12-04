# Lane B23 `screen-passes`: the flashback filter and the battle-entry effect

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 020:
- **Baaj's fire (room 165) should be sepia, with a vignette.** This is the burning-temple cutscene before the
  fight, and FFXU draws it in full colour.
- **The battle-entry screen effect is missing.** Its sound plays, but nothing shows. The game breaks or swirls the
  field picture into the battle.

Both are full-screen passes the game's own state drives. Backlog: `docs/lanes/BACKLOG.md`, "Baaj's fire (room
165) should be sepia" and "The battle-entry screen effect is missing".

## What the lead found

**The flashback ("dream") filter is already mapped.** ff33 mapped it, in
`/data/projects/ff33/research/ffx/2026-12-02-widerscreen-step4.md` (the "Dream / flashback filter" row) and
`2026-12-02-widerscreen-step6.md`.
- **Who draws it:** `graphicDrawDream` (0x0063df70), called from `drawDreamEffect` (0x008223a0, in
  `Sg_MainLoop`), on maps 0x86, 0xa5 (165, Baaj), 0xbf, 0xf9, 0xfc, 0x129 and 0x187.
- **When:** only while `g_DreamPhase` (0x012fb8f4) is 5.
- **Its four layers:**
  - a tiled grain (`Noise.dds`, grey 0xbe);
  - a flat sepia quad (colour 0xba 0x9e 0x55);
  - a vignette (`Vignette.dds`, grey 0x80);
  - three dirt sparks, every third frame.
- **Alphas:** they come from one imm32 at 0x0063df89 (sparks 0x6e, grain 0x1e, vignette 0xc8, sepia 0x5a), times
  (1 - the fade at f32 0x012ffaf4).
- **Where the records sit:** 0x00ccb470 (spark), 0x00ccb508 (grain), 0x00ccb5a0 (vignette), 0x00ccb638 (sepia).
  While the game is paused they're drawn again from there.
- **FFXU today** draws one game screen filter (`Effects/EffectRenderPasses.cs` ~99, "FFX screen filter", a colour
  overlay) but not the dream layers.

**The battle-entry transition isn't mapped yet.** Find its state: start, progress and kind (break, swirl or
others). Look in ffx-rust's `ffx-battle` (`upstream/ffx-rust/crates/`, read-only), the ff33 knowledge index
(`/data/projects/ff33`), and gd-ffx (`upstream/gd-ffx`), which may draw it.

## What to build (in this order; ask the lead to land each part when it's green)

1. **The flashback filter.**
   - Read the dream state into the snapshot: the phase, the fade, which of the four layers draw and their
     alphas, and the spark positions. Use the native `ffx-unity-core` state, then `Api/GameStateApi.g.cs` through
     its generator, or a side reader like the texture-animation and hidden-parts ones. Read game memory only.
   - **Classic look:** draw it as the game does, with the game's own `Noise.dds` and `Vignette.dds` from the
     player's install (never committed), the sepia quad's colour and alpha, and the sparks.
   - **Remastered look:** a shader pass with a sepia grade, soft film grain and a vignette, driven by the same
     phase and fade. It must look modern and calm, not noisy.
   - Cover the whole window at every aspect (ff33's note: the filter must cover 100% of the target).
   - It must hold while paused, as the game redraws it.
2. **The battle-entry transition.** Find its state, add it to the snapshot, and draw it as a full-screen pass over
   the last field frame, Classic and Remastered, timed by the game's own progress so game speed scales it.

## Checks

- **Pictures, before and after:** room 165's flashback, Classic and Remastered. Reach it with the owner's Baaj save
  (`.scratch/owner-2026-12-04/baaj/ffx_019-klikk` in the main tree, read-only: copy it into your worktree,
  `--loadpack`, delete the x-left copies after), a developer save, or a map jump. Add one more dream map if a save
  reaches one.
- **A 60 fps clip** of a battle starting from the field, in both looks.
- **A self-check that fails** if the dream phase is 5 but no dream layer draws, or a battle starts with no
  transition frames. It must stop in about 5 s when stuck (RULES).
- **Cost** on x-left with `--exclusive`, 1080p: each pass's GPU time. The game must stay over 100 fps.
- **x-left runs** with their GPU lines. Sweep only the saves on dream maps, if the sweep has any. No full sweep.
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check.

## Files

- **You own:** a new `Runtime/Look/ScreenPasses/` folder (or similar) with the passes, their shaders, a self-check
  and tests.
- **Small, named changes allowed in:**
  - the snapshot or a native side reader;
  - `ClassicPost.cs`, or the URP renderer feature list, to add the passes;
  - `Effects/EffectRenderPasses.cs`, only if the existing screen filter must order with yours.
- **Coordinate:** `baaj-models` (B22) uses the same owner save for Klikk and Rikku. Don't change its model code.

Commit in your worktree as `lane(screen-passes): ...`. Before "ready", run a review-and-fix pass with an
independent Opus reviewer at effort high or medium (never xhigh). Report only at milestones, in at most 400 words.
