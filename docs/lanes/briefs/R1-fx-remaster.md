# Lane R1 `fx-remaster`: recreated effects (pyreflies and sand footsteps first)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`: sections 2a, 7.2, 7.3 ("Recreated effects") and 12;
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/` (README, `EffectsRuntime`, `EffectView`, `EffectDrawView*`,
  `EffectRenderPasses`);
- `StateView3D.cs`, and the snapshot reader `Api/GameStateApi.g.cs`;
- ffx-rust's `docs/formats/vfx.md`, `effects-draw.md`, `chara.md` (`Ch_SoundFootEffect`), `sound.md` (footsteps,
  `Snd3dFootRequest`) and `battle.md` (death: `MsDamageCheckDeath`, `MsSetDeath`, `death_pattern`).

Write in English.

## Why

The owner, 2026-12-03:
> "some are glitchy like footsteps on sand, or the pyreflies that evaporate out when killing fiends. We could fix
> them, but some of them are a great chance to start upgrading the game graphically. like the pyreflies, let's
> recreate those ourselves so they can be absolutely gorgeous (and work at any fps). And the footsteps on sand:
> we could do the same for like particle effects from footsteps instead of bothering to fix the textures."

## Goal

Two effects recreated as FFXU's own, beautiful, smooth at any frame rate (30 to 240+ fps), and driven by the game's
own events, on top of a replacement seam that later effects and mods reuse.

## Scope

1. **The replacement seam (`Runtime/Effects/Remaster/`).**
   - `EffectReplacements` is a registry from a game effect key to an FFXU replacement factory. Keys are:
     - the effect's stable id from `EffectView` (`level-fpN`, `magic-xxxx`), and
     - game events you surface (a footstep with its actor, foot, surface and position; a fiend's death with its
       actor and the death pattern).
   - When a replacement is active for an id, `EffectDrawView` skips that id's classic FXDR draws. Its logic, sound
     and timing still run in the game.
   - A replacement gets:
     - its anchor, the effect's or actor's world matrix (interpolated between snapshots, as the characters are);
     - the game's time scale (the boosters' speed, the pause from lane B7: no update means a frozen game, so
       particles pause too);
     - a start, stop and kill lifecycle with pooling, and no allocation per frame in steady state.
   - A settings switch: "Effects: Classic / Remastered", plus one per effect, read through the settings model in
     `Runtime/UserSettings.cs` (lane B7 is extending it; add your two keys and say so).
   - Document the seam in the effects README, so Lua mods (later) and content packs can register their own.
2. **Pyreflies.** These are the drifting lights that rise when a fiend dies; find the death effect's id or ids in
   the game (FXDR ids and the battle death path).
   - Recreate them with **VFX Graph** (`com.unity.visualeffectgraph`, built into the editor; add it to the manifest).
   - They should be gorgeous:
     - soft glowing motes in the fiend's colours, or the classic warm and cool palette;
     - curl-noise drift upward;
     - light trails;
     - a gentle swirl around the body as it dissolves;
     - motes that fade out and, if cheap enough, light the surroundings a little;
     - HDR, so the bloom catches them.
   - Spawn shape: the fiend's mesh surface. Sample the skinned mesh, or its bones, when the death starts.
   - The fiend's own fade (the classic alpha fade or dissolve) stays the game's; only the pyrefly particles are
     ours.
   - Budget: under 0.3 ms of GPU time for a 4-fiend kill at 1080p on the development machine, with no CPU spikes.
3. **Footsteps in sand.**
   - Hook the game's footstep events: `Ch_SoundFootEffect` / `Snd3dFootRequest`, the foot position and the
     surface kind from the footstep sound's kind.
   - Surface them as events: a native call or a snapshot field, whichever is cleaner. Native changes go in your
     own ABI file, with a header block. Find out whether the game's own sand puff is an FXDR effect id and
     replace it.
   - On sand:
     - small puffs and kicked grains (VFX Graph, lit by the scene's light colour);
     - footprints that fade over about 8-15 s, as URP decals (`DecalProjector`, Screen Space or DBuffer, whichever
       works with the classic camera pass), pooled, at most ~40 alive.
   - Other surfaces (grass, water splashes, stone dust) come later. Build the event plumbing so they slot in, but
     ship sand only.
4. **Both render paths.** The effects must look right in the classic camera's gamma pipeline (they composite with
   the classic effects, before or after ClassicPost as needed) and must be ready for the remastered path's HDR.
   Note what you chose and why.

## Checks

- **EditMode tests:** the registry, the skip-classic logic, the settings switch, the event decoding.
- **Native tests** for any new calls.
- **Self-tests**, both with `--shot` pictures in `.scratch/r1/`, and a short capture or contact sheet of frames:
  - `--selftest-fx-pyreflies`: a battle kill. Use the effects lane's `--selftest-effects-battle` route, or a
    battle request, and force the kill.
  - `--selftest-fx-footsteps --devsave=7`: walk Tidus on Besaid's beach for a few seconds.
- **Any frame rate:** capture the same moment at a 30 fps cap and at 144+ fps. The motion must be smooth at both,
  with no 30 Hz stepping at 144.
- **Visual review:** run the `visual-review-and-fix` skill on the pictures until both of its reviews pass. The bar
  is "gorgeous", not "works".
- **GPU cost:** measured on the real GPU, through the isolation skill's Agent desktop.
- **Builds and privacy:** Linux and Windows builds; the privacy check passes; nothing of the game in git (no
  textures taken from the game; every texture and noise is made by us or procedural).

## Files

You own:
- `Runtime/Effects/Remaster/`;
- the VFX assets under `Assets/FFXU/Effects/` (new);
- your native ABI file.

Small, named changes are fine in:
- `EffectDrawView` (the skip);
- `EffectsRuntime` (the registry hook);
- `UserSettings.cs` (two keys);
- `Packages/manifest.json` (VFX Graph).

Report problems in other files instead of fixing them.

Commit in your worktree, `lane(fx-remaster): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
