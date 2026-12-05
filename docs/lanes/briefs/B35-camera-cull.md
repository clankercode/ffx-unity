# Lane B35 `camera-cull`: FFXU's own cameras show what they see

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-05: "3rd person camera (probably 1st person too, maybe freecam also) -- some items and npcs are
culled based on where the game *thinks* the camera should be, rather than based on what the camera is actually
seeing directly. So when walking around things can pop in and out based on player position (rather than the
camera)."

## The cause (from `docs/lanes/BACKLOG.md`, "UI polish", first entry)

FFXU shows a character only when the game drew it. `GameStateView.Drawn` reads `Actor.drawn`: what `Ch_DrawMain`
handed to `graphicCharacterInstanceSetVisible`, after the distance cull `Ch_CullByDistance` and flags bit `0x800`.
It shows a scene mesh only when `SceneMesh.drawn` is set (`StateView3D.cs`, `r.enabled = m.Drawn`). The game makes
both choices for its own camera.

## What to do

1. **Split the game's choice into its camera part and the rest** (native, from the inputs of `Ch_DrawMain` and the
   scene mesh draw; `upstream/ffx-rust` documents them, see `docs/state-api.md` and the ffx-state crate). The
   non-camera reasons include:
   - the hide byte;
   - `flags2` `0x20`;
   - alpha;
   - the script's own hides;
   - per-id cases.
   The camera reasons are the view frustum and the distance cull from the camera. Add whatever the snapshot needs:
   for example a `visible_any_camera` bit next to `drawn`, or the raw inputs, so C# can decide. Prefer the smallest
   addition. Tests for the split.
2. **In FFXU's own camera modes (Third, First, Free; `Runtime/Cameras/CameraModes.cs`, `CameraModes.Drawn`)**, show
   an actor or a scene mesh when the game would draw it if its camera were ours. That means the non-camera reasons
   say yes; Unity's own frustum culling handles the view. With the game's camera (mode Game) nothing changes: keep
   `drawn` exactly as now, so the sweep stays exact.
3. **Distance:** if the game hides far characters by distance from its camera, apply the same distance rule from
   FFXU's camera position in those modes, or keep everything the game keeps loaded. Say which one you chose and why.
   No pop-in close to the camera is the goal.
4. **Don't change the game's run.** This is a drawing choice in Unity, not a write to the game's memory.

## Checks

- EditMode: the choice per mode (Game keeps `drawn`; Third, First and Free use the non-camera reasons), and the
  native split's tests.
- On the test box (`tools/xleft.sh`, x-left only): Besaid village (developer save 7, then walk to the village, or a
  village save from `tools/sweep.py`'s list) in Third person and in Free. Turn the camera so NPCs and props behind
  Tidus (out of the game's view) come into ours. Take pictures before and after the fix at the same spot: they
  should be missing before and shown after. Also a 60 fps clip of walking past them with the camera turned.
- `--selftest-ops-cameras --devsave=7 --assume-focus` still passes.
- The 3-save sweep (7, 15, 27) stays exact at ×1 with the game's camera.
- Cost with the change in Third person (`--exclusive`, at most 300 s): small is fine; report it.
- Gates: `tools/native.sh test`, `tools/native.sh clippy` (if native changed), `tools/unity.sh check`,
  `tools/unity.sh test` (0 failed).

## Files you own

The native snapshot reader where `drawn` is made (and its ABI and generated C#, if that's where the field goes),
`Runtime/GameStateView.cs` and `Runtime/StateView3D.cs` (the visibility choice only), `Runtime/Cameras/CameraModes.cs`
(exposing the mode, if needed), and your tests. Merge `ffxu-dev` before you start and again before you say ready.
Unity re-saves settings assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/camera-cull`, then message the lead "ready camera-cull <sha>" with the split you made, the rule
per mode, the before and after pictures and the clip (paths), the checks with their numbers, and the cost.
