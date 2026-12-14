# Review and fix B341 keeper-battlefield (agy Gemini 4 Neon, high)

You own the independent review of lane B341 in `/data/projects/ffx-unity-wt/keeper-battlefield` (branch
`lane/keeper-battlefield`). The implementer reported `ready 29be1ce81`; its report is
`.scratch/keeper-battlefield/REPORT.md`; the brief is `docs/lanes/briefs/B341-keeper-battlefield.md`. The diff is
`git diff ffxu-dev...29be1ce81`: a new `FLAG_LAYERS_UNLINKED` in `native/ffx-unity-core/src/layer_state.rs` (from the
map's rcbgScene bit 0 or every shown 2D layer's draw record unlinked), read by `MapLayers.ShouldDrawLayers` and
`RebuiltRoom.Tick`, plus `_LayerAlpha` in `ClassicSurface.hlsl`'s depth-normals branch.

This changes what every room draws, so a false "unlinked" hides a room's whole background: correctness first.

## Do

1. **The flag.** Read `layer_state::read_into` line by line: the memory reads (null/garbage pointers, a map still
   loading, a room change mid-read, battles vs field), when bit 0 is 0 in rooms that do draw their 2D layers (any
   room where the game clears bit 0 but still shows layers would now go blank), and the "every shown layer unlinked"
   test (a room with no shown layers must not count as unlinked). Check `Native_802c`/`linkMapObjects` restores.
   ABI: `ffx_unity_classic.h`, `FfxGame.LayerStates.cs` and the version bump agree; no struct size change unflagged.
2. **What hides.** `MapLayers.ShouldDrawLayers` and `RebuiltRoom.Tick(..., layersDrawn)`: 2D planes, RoomSideFill,
   SceneryClipBounds, rebuilt floors and SSAO suppression. Nothing else should hide; no per-frame allocation; the
   look switch (F7) and room changes restore cleanly.
3. **Census.** Re-check the claim that only `dome02` among field-map battles has real 2D layers, and that the 3
   event scripts calling 0x802d/0x802c (`dome0200`, `dome0500`, `ikai0100`) still look right in the field.
4. **Shader.** `_LayerAlpha` in `FFXU_DEPTH_NORMALS`: faded layers stop writing depth/normals; unfaded ones unchanged.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "MapLayers|Rooms3D|LayerState|RebuiltRoom|Ssao"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/keeper-battlefield-review`, developer saves only, both
  looks: Spectral Keeper (`--battle=71,0,0`), one ordinary field room with 2D layers (devsave 7), and the field rooms
  `dome0200`/`dome0500` if a developer save reaches them. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/keeper-battlefield-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

`.scratch/keeper-battlefield/REVIEW.md`: line 1 `land`, `land with follow-ups` or `not ready`; line 2
`reviewed head <sha>`; then findings, fixes with commits, checks, pictures, follow-ups, owner-check line. Commit it
last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; never `.scratch/owner-*` saves or `~/.config/unity3d/`; nothing derived from
  the game in git; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
