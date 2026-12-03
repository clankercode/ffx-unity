# Phase B plan: the game running in Unity (milestones M2-M4)

Design: `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`. Porting rules:
`docs/porting-godot-to-unity.md`. Lane rules: `docs/lanes/RULES.md`.

Every lane below is one subagent (implementation: gpt-sol), followed by a review-and-fix stage run
by an Opus agent against the lane's brief, the design and the porting guide. A lane is done when
its review's findings are fixed and its checks pass.

## Phase A (running): foundation

| Lane | Delivers | Gate |
|---|---|---|
| native-core | `ffx_unity_core` C ABI, platform, game thread, snapshots, audio pull, Windows DLL | headless boot test at 30 updates/s; devsave 7 through the ABI; C smoke test; clippy |
| native-import | `ffx-import`, `ffx-state-cs` (→ `FFXU.Api`), classic/media/flash modules, `ffxu` CLI | imports of `bsil00` and `c001`; generated bindings up to date |
| unity-scaffold | assemblies, settings, boot scene, build checks, `tools/unity.sh` | Windows and Linux players build; Linux player logs `FFXU boot ok` |
| ref-oracle | gd-ffx built and run headless; reference pictures, self-checks, benchmarks | manifest of the 110 developer saves' pictures |

## Phase B lanes

### B1 interop-keystone (starts now; everything else needs it)

Port `FfxGame.cs` → `FFXU.Interop.FfxGame` (P/Invoke over `native/include/*.h`), `GameStateView.cs`,
`GameHost.cs` (without the launcher and mod packs: `--game-dir`/`FFX_GAME_DIR`, `--devsave=N`,
`--no-game`), `GameSettings.cs`/`UserSettings.cs` (the subset `GameHost` needs), `FFXU.Gd.Space`
and the math helpers the port needs; input forwarding (keyboard scan codes, mouse, pads, focus,
window); the audio player (`OnAudioFilterRead` → `ffxu_audio_pull`); a minimal `StateDebugView`
(UI Toolkit text: update number, map, camera, actor count, audio queue) and `--selftest`
(gd-ffx's `--selftest`: boots, snapshots advance, exits 0).
Gate: the Linux player under Xvfb boots the game at devsave 7, logs advancing snapshot updates
at about 30 a second and the Besaid map's name, `--selftest` exits 0, sound frames flow; EditMode
tests for `Space` and the state reader.

### B2 world (after B1)

`ClassicLibrary` (glTFast loading of the classic cache, `GltfExtras`), `ClassicMaterials` (the
map, character, water, layer and cloth shader families as URP shader files with keywords; the
gamma intermediate target and `ClassicPost` as a renderer feature), `StateView3D` (camera, map,
objects, morphs, characters' bones with interpolation), `MapLayers` (2D rooms), `MapPrefetch`,
`TextureFetcher`. Gate: the Besaid self-check (`--selftest-besaid --devsave=7`) passes, and the
picture of devsave 7 is within tolerance of the reference oracle's classic picture.

### B3 effects (after B2's materials exist)

`EffectDrawView`, `EffectView`, `ClothView`, `DistortionView`, `ScreenFilterView`, screen
fades. Gate: the battle self-check's effect counts match gd-ffx's; pictures of devsaves with
effects within tolerance.

### B4 game UI (after B1; parallel with B2)

UI Toolkit theme and base (`Ui.cs`, `MenuList.cs`), `MessageView`, `FieldMenuView`,
`BattleHudView`, `BattleMenuView`, `BattleEndView`, `SaveLoadView`, `PauseView`, `OptionsPanel`,
`BoosterView`, `OpeningView`, `FlashScreens`, `SphereGridView` (the classic one; the rebuild is
M6). Gate: `--selftest-menu`, `--selftest-ux` and the UX pictures (compared by layout and text,
not pixels) pass.

### B5 dev overlay, launcher, checks (after B1)

`DebugView`, `FpsView` (replaces the scaffold's `FpsOverlay`), `BenchTest` (`--bench`),
`SaveTest`, `UxTest`, the sweep script (`tools/sweep.sh`, which uses B2's `tools/compare-refs.py`;
B2 owns that tool). Gate: the sweep runs over all developer saves and writes
a report; the bench prints the design's numbers.

### B6 audio and movies (after B1)

Replacement audio (`AudioReplacementView`), movies through `VideoPlayer` from the cache (the
importer extracts the game's WebM), movie sync with the game's movie state, the movie skip
(design section 9). Gate: the audio and movie self-checks.

## After Phase B

Phase C (M5-M7): the remastered path (B2's materials → PBR recipes, lights, GI, water, post,
presets, budgets), 2D rooms in 3D, the sphere grid rebuild, mouse and touch, skips, launcher,
first run and Steam detection, packages. Phase D (M8-M11): dev tools, room graph, editors,
plugin API, polish and showcase. Each gets its plan when Phase B's gates pass.

## Release checklist (items found on the way)

- The native library embeds Cargo registry paths (the builder's home folder) in panic messages:
  release builds pass `--remap-path-prefix` for `$CARGO_HOME`, the repository and the toolchain
  (`tools/native.sh build --release-paths`), and the package check greps the binaries for home
  paths. Found in progress build 001 (2026-12-03).
- Progress builds go to `/data/progress/ffxu/NNN-slug/` with a README (commit, works, not yet,
  how to run); built from HEAD into `.build/release-NNN` (`FFXU_PLAYER_DIR`), never from a lane's
  `.build/player`.
