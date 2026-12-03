# Porting gd-ffx's C# to Unity

Every Unity lane ports gd-ffx's views (`upstream/gd-ffx/godot/src`) the same way. This guide is
the shared decision list; when a case is not covered, choose the closest rule, write the case
down here in your lane's commit, and say so in your report.

## Goals of a port

- **Same structure, same names.** A gd-ffx file `Foo.cs` becomes `Foo.cs` in the matching FFXU
  assembly, with the same class name, the same public members where they still make sense, and
  the same doc comments (edited for Unity). A reviewer reads the two side by side.
- **Same behaviour.** The game's values are interpreted exactly as gd-ffx does (gd-ffx is the
  reference; ffx-rust's `docs/state-api.md` is the reference behind it). Do not "fix" behaviour
  while porting; note suspected bugs in your report.
- **Licence.** Each ported file keeps a header:

  ```csharp
  // Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/<path>.
  // Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
  // (see THIRD-PARTY-NOTICES.md). Changes for Unity: <one line>.
  ```

- **Namespace.** `GdFfx` becomes `FFXU` (sub-namespaces follow the folders: `FFXU.Remaster`,
  `FFXU.Characters`, `FFXU.Remake`, `FFXU.Launcher`); `GdFfx.Api` becomes `FFXU.Api`.

## Where things go

| gd-ffx | FFXU assembly | Folder |
|---|---|---|
| `Api/` | `FFXU.Api` (generated; do not edit by hand) | `Assets/FFXU/Api` |
| `FfxGame.cs` | `FFXU.Interop` | `Assets/FFXU/Interop` |
| math helpers you need (`Transform3D`, `Basis`, `Aabb`, `Quaternion` helpers) | `FFXU.Gd` | `Assets/FFXU/Gd` |
| views, host, settings, UI, `Characters/`, `Remaster/`, `Remake/`, `Launcher/` | `FFXU.Runtime` | `Assets/FFXU/Runtime/<same subfolder>` |
| `*Test.cs` self-checks (`--selftest-*`) | `FFXU.Runtime` (`SelfTests/`) | they run in the player |
| `DebugView.cs`, `FpsView.cs`, `GcTrace.cs` | `FFXU.Runtime` (`Debug/`) until `FFXU.DevTools` exists | |
| `addons/ffx_remaster` (editor plugin) | `FFXU.Editor` (later milestone) | |

## Engine mapping

| Godot | Unity |
|---|---|
| `Node` with `_Ready`, `_Process`, `_ExitTree` | `MonoBehaviour` with `Awake`/`Start`, `Update` (or `LateUpdate` where gd-ffx relies on running after `GameHost`), `OnDestroy` |
| a plain helper class owned by a view | a plain C# class (keep it plain; only scene objects are `MonoBehaviour`s) |
| `Node3D` hierarchy built in code | `GameObject` + `Transform` hierarchy built in code |
| `MeshInstance3D`, `ArrayMesh` | `MeshFilter` + `MeshRenderer`, `Mesh` (use `Mesh.SetVertexBufferData` and friends with `NativeArray` for per-frame meshes; `MeshUpdateFlags.DontRecalculateBounds` and set bounds yourself) |
| `Skeleton3D` + bone poses | `SkinnedMeshRenderer` with bone `Transform`s, or (preferred for many actors) a skinning matrix palette uploaded per frame; decide in the characters lane and document it |
| `Camera3D` | `Camera` (URP); FOV is vertical in both; set `nearClipPlane`/`farClipPlane` from the snapshot |
| `Control` tree built in code | UI Toolkit `VisualElement` tree built in code, on a runtime `UIDocument` (one `PanelSettings` per layer: game UI, overlays, dev tools) |
| `Control._Draw` + `QueueRedraw` | `VisualElement.generateVisualContent` (`Painter2D`) + `MarkDirtyRepaint()` |
| `Label`, `RichTextLabel` | `Label` (rich text tags where needed) |
| theme overrides (`AddThemeColorOverride`, font size, outline) | inline `style` values or a shared USS (`Assets/FFXU/Runtime/UI/ffxu.uss`) |
| `CanvasLayer` order | `PanelSettings.sortingOrder` |
| `Viewport`/`SubViewport` | a `RenderTexture` and a camera, or a URP renderer feature |
| `ShaderMaterial` with code built at run time | **a shader file with keywords** (below) |
| `GltfDocument.AppendFromFile` | glTFast (`GLTFast.GltfImport.Load` + `InstantiateMainSceneAsync`) |
| `ResourceLoader`, `res://` | `Resources`/Addressables for FFXU's own assets; files of the data folder by path |
| `user://` | the data folder (`FFXU.Runtime.Paths.Data`: `--data-dir`, `FFXU_DATA_DIR`, else `Application.persistentDataPath`) |
| `AudioStreamGenerator` | `AudioSource` + `OnAudioFilterRead` (the audio thread) |
| `Input` events, `_UnhandledInput` | the Input System: actions where they are the game's controls; raw `Keyboard.current`, `Mouse.current`, `Touchscreen.current` for the forwarding to the game |
| `DisplayServer.Window*`, `Engine.MaxFps`, vsync | `Screen.SetResolution`, `Screen.fullScreenMode`, `Application.targetFrameRate`, `QualitySettings.vSyncCount` |
| `GetTree().Quit()` | `Application.Quit()` (and `EditorApplication.isPlaying = false` in the editor) |
| `OS.GetCmdlineUserArgs()` (after `--`) | `Environment.GetCommandLineArgs()`; FFXU's flags keep gd-ffx's names (`--devsave=7`, `--selftest-besaid`), passed on the player's command line directly |
| `GD.Print`, `GD.PushWarning`, `GD.PushError` | `Debug.Log`, `Debug.LogWarning`, `Debug.LogError`, keeping gd-ffx's `ffx: ...` prefixes (the checks grep them) |
| `CallDeferred`, signals, `ToSignal` | a queued action run in the next `Update`, C# events, coroutines or `Awaitable` |
| `Engine.GetFramesPerSecond` | the FPS overlay's own measure (`FFXU.Runtime.FrameStats`) |
| Godot `Color` (sRGB values) | `Color` with the same values; in Linear colour space, a colour that gd-ffx gives a material in gamma is converted with `.linear` only where gd-ffx's Forward+ path would decode it; classic shaders take gamma values as they are (below) |

## Space

- The game's render space is gd-ffx's space (right-handed, y up, camera along −z). Unity is
  left-handed. **Mirror X.** `FFXU.Gd.Space` holds the only conversions:
  `Point(Vector3 g) => new(-g.x, g.y, g.z)`, `Direction` likewise,
  `Rotation(Quaternion g) => new(g.x, -g.y, -g.z, g.w)`, `Matrix(Matrix4x4 g) => S*g*S`,
  `Camera(world matrix) => (position, rotation)` with `LookRotation(S·forward, S·up)`.
  Unit tests check them against hand-computed cases.
- glTF files (the classic import) are right-handed y-up like gd-ffx's space; glTFast already
  mirrors X and flips the winding, so a loaded classic map is in Unity space as it is. Do not
  convert it again.
- Scale: gd-ffx's `ClassicLibrary.MapScale` (10) and `GameStateView.Scale` keep their values.

## Shaders

Unity players cannot compile shader source at run time, and gd-ffx builds its shaders as
strings (render modes and `#define`s per material). Port each family to **one `.shader` file**
under `Assets/FFXU/Runtime/Shaders/` with:

- `#pragma multi_compile_local` / `shader_feature_local` keywords for gd-ffx's `#define`s
  (UV animation, vertex colour, alpha test, fog, water, morph);
- render state from material properties instead of render modes: `[Enum(UnityEngine.Rendering.CullMode)] _Cull`,
  `_ZWrite`, `_ZTest`, `_SrcBlend`, `_DstBlend`, `_BlendOp`, and `AlphaToMask` as a property;
- global values (`ffx_colour_scale`, `ffx_fog_colour`, `ffx_fog`, `ffx_time`, `ffx_linear_out`) as
  `Shader.SetGlobalVector`/`SetGlobalFloat`, the same names with a leading underscore
  (`_ffx_fog`);
- URP passes: `UniversalForward` (`LightMode` tag) for lit/unlit forward, `DepthOnly`, and
  `ShadowCaster` where the remastered path casts shadows; SRP Batcher compatible
  (`CBUFFER_START(UnityPerMaterial)`).

**Classic colour.** The game computes and blends in gamma. The project is in Linear colour
space, so the classic path renders to an intermediate colour target **without sRGB conversion**
(an `R8G8B8A8_UNorm` target written and blended as-is), and a final pass (gd-ffx's `ClassicPost`
role, as a URP renderer feature) decodes it to the linear back buffer and adds the glow.
Classic shaders therefore take texture values without sRGB decode (import the classic textures
as linear: `sRGBTexture = false`) and write gamma values. The remastered path uses sRGB
textures and linear lighting as usual; `ffx_linear_out` keeps its meaning.

## The native boundary

- Only `FFXU.Interop.FfxGame` calls the library; views call `FfxGame`'s methods, named as in
  gd-ffx's `FfxGame.cs` (`SnapshotUpdate`, `Snapshots`, `RequestDevsave`, ...).
- Held buffers (`ffxu_buf`) are copied into reused `byte[]` buffers (`Marshal.Copy` or
  `UnsafeUtility.MemCpy`) before the next library call; never keep the pointer.
- JSON results are read with `System.Text.Json` if Unity's Mono profile has it, else with
  Unity's `JsonUtility` into small `[Serializable]` record classes, or a tiny reader in
  `FFXU.Interop`; pick one in the interop lane and use it everywhere.
- Strings: the library writes UTF-8 into a caller buffer (`ffxu_*(…, byte* buf, uint cap)`
  returns the length or the length needed): a shared helper retries with a larger pooled buffer.

## Performance rules (the >100 fps budget)

- No allocation per frame on the main thread in the steady state (pool lists, reuse arrays,
  no LINQ in `Update`, no `string` building per frame except in dev overlays).
- Decode snapshots once per game update, not per frame.
- Bone posing and other per-actor math in Burst jobs where it shows in the profiler; split poses
  once per update (gd-ffx's `StateView3D.Locals` change) and only interpolate per frame.
- Static map meshes are static (`StaticBatchingUtility` or the GPU Resident Drawer); per-object
  transforms only for the objects the snapshot moves.

## Tests

- Pure code (math, decoding, path-finding, layout) gets EditMode tests.
- A view gets a PlayMode test with a recorded snapshot where possible (`.scratch/`-only fixtures
  made from the game are never committed: tests that need them skip when `FFX_GAME_DIR` is
  unset).
- gd-ffx's self-checks (`--selftest-*`) are ported as player self-checks with the same names and
  the same log lines, so the reference oracle's scripts compare both.
