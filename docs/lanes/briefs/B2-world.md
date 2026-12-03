# Lane B2 `world`: the classic world drawn in Unity

Read, in order: `docs/lanes/RULES.md` (follow it throughout), `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
(sections 3, 7.1), `docs/porting-godot-to-unity.md` (follow it exactly: shaders, space, glTF),
`docs/superpowers/plans/2026-12-03-phase-b-unity-runtime.md` (B2), `docs/reference-oracle.md`, and B1's
`unity/FFXUnity/Assets/FFXU/Interop/README.md`. Write in English.

## Goal

Developer save 7 (Besaid beach) drawn in the Unity player by the classic path: the map, its moving objects, the
characters posed from the live snapshots, through the game's camera, at display rate with interpolation, and close
to the reference oracle's classic picture of save 7.

## What you build on

- B1 (`interop-keystone`): `GameHost.Instance.Game` (`FFXU.Interop.FfxGame`, the library's calls with gd-ffx's
  names) and `.View` (`GameStateView`: `Current`, `Previous`, `Alpha`, `Cut`, `Decoded`), `FFXU.Gd.Space`
  (the only space conversion), the player's flags (`--devsave=N`, `--data-dir=`), `Paths.Data`.
- The classic import in the library (`ffxu_classic_open`, `ffxu_classic_request`, `ffxu_classic_finished`,
  textures: `native/include/ffx_unity_classic.h`), writing `.glb` files with `ffx_*` extras into the cache.
- The reference pictures: `.scratch/refs/gd-ffx/classic/devsave-7.png` and `devsave-7-map.png`, with
  `manifest.json` (held update, camera). They are local only and never committed.

## Scope: port from `upstream/gd-ffx/godot/src`

- `ClassicLibrary.cs` (the cache, requests, loading) with **glTFast** (`com.unity.cloud.gltfast` 6.21.0: add it
  to `Packages/manifest.json`); `GltfExtras.cs` (`System.Text.Json` or the reader B1 chose).
- `ClassicMaterials.cs`: the map, water, character, layer and projected-layer shader families as URP `.shader`
  files with keywords (the guide's "Shaders"), the global look values (`_ffx_colour_scale`, `_ffx_fog_colour`,
  `_ffx_fog`, `_ffx_time`, `_ffx_linear_out`), render states from the effect variants' extras. Not the cloth
  shader (B3).
- **The classic colour pipeline**: a URP renderer feature that renders the classic path into a non-sRGB
  intermediate colour target and decodes it to the output at the end, plus the glow (`ClassicPost.cs`'s job).
  Classic textures load as linear (no sRGB decode).
- `StateView3D.cs`: the camera (position, rotation, vertical FOV, near/far from the snapshot), the map (load,
  hold the last frame across transitions, park and pool), the map's objects the game moves (`IndexObjects`,
  `UpdateObjects`), morphs, the characters (models from the classic library, bones from the snapshot: split into
  local poses once per update, interpolate per frame), cuts and warps. Leave out everything remaster, rebuild
  and overrides (`RemasterLighting`, `RebuiltRoom`, `MapOverrideRuntime`, `LookAt*`, `WriteCapture`) behind
  clearly marked seams for Phase C; leave cloth and effects to B3.
- `MapLayers.cs` (2D rooms: projected layer quads with the original camera), `MapPrefetch.cs`, `TextureFetcher.cs`.
- `--selftest-besaid` (gd-ffx's `BesaidTest` checks: map and characters shown, bones posed, objects placed; same
  log lines), and `--shot=PATH --hold-shot` (hold the current snapshot, render, save a PNG, exit), so the oracle
  comparison can run.
- `tools/compare-refs.py`: compare a Unity PNG with a reference PNG (resize to the same size, mean absolute
  difference per channel on 0-255, and a diff image), exit nonzero above a tolerance.

## Gate

- `tools/unity.sh check` and `test` green on HEAD (`FFXU_UNITY_SOURCE=head`); EditMode tests for the pure parts
  (extras parsing, pose splitting, material state mapping).
- The Linux player under Xvfb: `--selftest-besaid --devsave=7` passes; `--devsave=7 --shot=.scratch/b2/devsave-7.png
  --hold-shot` writes a picture; `tools/compare-refs.py` against `devsave-7-map.png` (characters hidden: add
  `--hide-actors`) reports the mean difference. The bar is a mean difference under 12/255 on the map-only
  picture at 1280x720; if it is not met, say what differs (camera, colour, missing parts) with the diff image.
- Frame time of the Besaid scene in the overlay (F3): report mean and p99 ms at 1920x1080 (llvmpipe under Xvfb
  is CPU rendering: give its numbers as they are, labelled).
- Privacy clean; nothing of the game in git (the cache, pictures and logs stay under `.scratch/`).

Commit on `ffxu-dev`, path-scoped, `lane(world): ...`. Report: at most 400 words, as RULES.md says.
