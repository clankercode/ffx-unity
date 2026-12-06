ready e78dcdb6

# Lane B112 `texture-high`: only the game's high texture variants

## Audit (all FFXU texture paths)

Every shipped `.dds.phyre` in `FFX_Data.vbf` stores a single mip chain (no separate low/med/high files); `TextureQuality` (`TQ_HIGH`=0, `TQ_MEDIUM`=1, `TQ_LOW`=2) only tells `Phyre_PBinary_loadClusterTextures` (`0x00465ab0`) how many top mip levels to drop.

- **Depends on `GameSetting.ini` (`TQ_LOW` before, `TQ_HIGH` after):**
  - Game core cluster loader (`FFX.exe` in `ffx-host`: `Settings_Load` `0x00401cb0` → `*g_Settings +0x34` → `Phyre_PRenderInterface +0x1340` at `0x00c96240` → `Phyre_PBinary_loadClusterTextures` `0x00465ab0` → `PTexture2DD3D11_CreateDeviceTexture` `0x0058fc20`). Previously booted at `VQ_LOW`/`TQ_LOW` (2 levels dropped: 4× smaller per side).
- **Already always full mip 0 (independent of `GameSetting.ini`):**
  - 3D maps, 2D painted layers, characters/weapons/monsters (`ClassicLibrary.cs` → `native/ffx-import/src/lib.rs` `encode_texture_png` → `ffx_phyre::Texture::to_png` / `face_rgba(0)`).
  - Water/cubemap/extra material textures (`TextureFetcher.cs` → `Importer::texture_rgba`).
  - Effects (`EffectDrawView.Rendering.cs`), UI2D VFX (`Ui2dOverlayPass.cs`), Dream filter (`ScreenPassesRuntime.cs`), Texture animations (`TextureAnimations.cs`) — all fetch by archive name via `Importer::runtime_texture_rgba` → `tex.to_rgba()`.
  - Battle portraits (`BattlePortraits.cs`), loading showcase (`LoadingView.cs`), minimap (`MapRenderer.cs`), Remastered Look passes, Editor `LevelImport.cs`: sample `ClassicLibrary`/procedural/RTs. `QualitySettings.asset` has `globalTextureMipmapLimit: 0`.
  - Flash UI (`ffx-import/src/flash.rs`) & save pictures (`classic/save_picture.rs`): SWF JPEG/zlib bitmaps, not `.dds.phyre`.
  - `native/` never uses `ffx_scene::live`, `SceneInputs::texture_quality`, or `TextureQuality::Low` (those live only in read-only `upstream/ffx-rust`).

## What changed

- `unity/FFXUnity/Assets/FFXU/Runtime/GameSettings.cs`: added `PrepareGameSettings` (and routed `SetGameLanguage` through it) to always write `Quality=VQ_CUSTOM` (required by `Settings_Parse` so preset overrides do not clobber keys 11–18) and `TextureQuality=TQ_HIGH`, preserving every other key, order, and LF/CRLF endings, and claiming/validating `.ffxu-sandbox`. No setting row added.
- `unity/FFXUnity/Assets/FFXU/Runtime/GameHost.cs`: calls `GameSettings.PrepareGameSettings(Paths.Documents, preferences.TextLanguage)` on every boot (even when language is `"Game default"`), upgrading old sandbox files too; wires `--log-tex-sizes` → `FFXU_LOG_TEX_SIZES=1`.
- `native/ffx-unity-core/src/abi/diagnostics.rs`, `native/include/ffx_unity_diagnostics.h`, `HostMemoryWatch.cs`: `ffxu_host_memory` reads back `render_texture_quality` (`Phyre_PRenderInterface +0x1340`), `settings_quality` (`*g_Settings +0x0c`), and `settings_texture_quality` (`*g_Settings +0x34`).
- `native/ffx-unity-core/src/tex_audit.rs`, `ClassicLibrary.cs`, `TextureFetcher.cs`, `BesaidTest.cs`: opt-in `FFXU_LOG_TEX_SIZES=1` / `--log-tex-sizes` diagnostic logger (zero hooks/overhead when unset).
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/GameSettingsIniTests.cs`: 8 EditMode tests for the ini writer. `docs/building.md` updated.
- **Lua API:** stayed in C#/Rust because `GameSetting.ini` is written before boot and exposes no user-facing setting or UI.

## Live read-back & texture sizes (before vs after, x-left `--exclusive`)

- **Read-back** (`Phyre_PRenderInterface +0x1340`, `*g_Settings +0x0c`, `*g_Settings +0x34`):
  - Before: `render_q=2` (`TQ_LOW`), `settings_quality=0` (`VQ_LOW`), `settings_tq=2` (`TQ_LOW`)
  - After: `render_q=0` (`TQ_HIGH`), `settings_quality=3` (`VQ_CUSTOM`), `settings_tq=0` (`TQ_HIGH`)
- **Texture sizes (`W×H`, mips):**
  - `c001.dds.phyre` (Tidus, save 7): game `PTexture2D` **256×256 (9)** → **1024×1024 (11)**; Unity `ClassicLibrary` **1024×1024 (11)** → **1024×1024 (11)**.
  - `bsil00` `16128_19_000_000_8_256_256.dds.phyre` & `13440_20_000_000_4_256_256.dds.phyre` (save 7): game **256×256 (9)** → **1024×1024 (11)**; Unity **1024×1024 (11)** both.
  - `klyt00` `00000_27_000_000_8_256_256.dds.phyre` (save 15): game **512×128 (10)** → **2048×512 (12)**; Unity **2048×512 (12)** both.
  - `lchb00` `Lchb00_BrickGround_06.dds.phyre` & `Lchb00_Sky_01.dds.phyre` (save 27): game **256×256 (9)** → **1024×1024 (11)**; Unity **1024×1024 (11)** both.

## Cost (x-left, `--exclusive`, warm import cache, Vulkan 1861×1024)

| Save / Room | Phase | Ready (s) | Map read (s) | Host heap (MB) | RSS (MiB) | VRAM / GTT (MiB) | GPU during the run |
|---|---|---:|---:|---:|---:|---:|---|
| 7 `/map/bsil/bsil00/` | Before | 14.809 | 0.41 | 79.64 | 985.2 | 624.4 / 102.7 | others 0.7% avg (1.2% max), GPU 14%, 800–800 / 100–875 MHz, CPU 16% avg |
| 7 `/map/bsil/bsil00/` | After | 14.551 | 0.39 | 79.65 | 998.8 | 644.4 / 102.7 | others 0.7% avg (1.2% max), GPU 14%, 800–800 / 100–875 MHz, CPU 15% avg |
| 15 `/map/klyt/klyt00/` | Before | 18.783 | 0.64 | 99.48 | 1148.5 | 631.9 / 102.7 | others 2.4% avg (16.1% max), GPU 13%, 800–800 / 100–875 MHz, CPU 18% avg |
| 15 `/map/klyt/klyt00/` | After | 18.699 | 0.58 | 99.48 | 1146.5 | 629.4 / 102.7 | others 2.5% avg (16.5% max), GPU 12%, 800–800 / 100–875 MHz, CPU 17% avg |
| 27 `/map/lchb/lchb00/` | Before | 15.696 | 0.41 | 90.44 | 1077.3 | 620.7 / 102.7 | others 0.7% avg (1.1% max), GPU 13%, 800–800 / 100–875 MHz, CPU 15% avg |
| 27 `/map/lchb/lchb00/` | After | 15.790 | 0.41 | 90.62 | 1047.2 | 620.7 / 102.7 | others 0.7% avg (1.1% max), GPU 14%, 800–800 / 100–875 MHz, CPU 17% avg |

**Frame work (`--bench=besaid --look=remastered`, x-left `--exclusive`, 10 s uncapped):**
- **Before** (2916 frames, 291.5 fps; `GPU during the run: others 0.5% on average, 1.4% at most, GPU busy 52%, shader 800-2020 MHz, mem 100-875 MHz, box CPU 23% avg, 33% max`):
  - `main_work`: mean **3.38 ms**, p95 **5.21 ms**, p99 **5.61 ms** (`less present`: mean **3.11**, p95 **4.89**, p99 **5.36 ms**)
  - `render_thread`: mean **0.84 ms**, p95 **1.14 ms**, p99 **1.22 ms**
  - `gpu_frame`: mean **2.42 ms**, p95 **3.80 ms**, p99 **3.83 ms** (`frame_gap`: mean 3.43 ms, p99 5.55 ms)
- **After** (2920 frames, 292.0 fps; `GPU during the run: others 0.5% on average, 1.0% at most, GPU busy 51%, shader 800-2020 MHz, mem 100-875 MHz, box CPU 23% avg, 29% max`):
  - `main_work`: mean **3.37 ms**, p95 **5.19 ms**, p99 **5.62 ms** (`less present`: mean **3.09**, p95 **4.92**, p99 **5.32 ms**)
  - `render_thread`: mean **0.84 ms**, p95 **1.16 ms**, p99 **1.27 ms**
  - `gpu_frame`: mean **2.41 ms**, p95 **3.80 ms**, p99 **3.84 ms** (`frame_gap`: mean 3.42 ms, p99 5.56 ms)

## Pictures (x-left, Classic & Remastered crops)

Because Unity's `ClassicLibrary` already loaded full mip-0 textures directly from `FFX_Data.vbf`, before/after rendered frames match in sharpness (`room-classic` mean RGB diff 0.23/255, particles only):
- `.scratch/texture-high/pics/crop-char-classic.png` (Tidus `c001` close-up, Classic)
- `.scratch/texture-high/pics/crop-char-remastered.png` (Tidus `c001` close-up, Remastered)
- `.scratch/texture-high/pics/crop-room-classic.png` (Besaid `bsil00` cliff/tent/sphere, Classic)
- `.scratch/texture-high/pics/crop-room-remastered.png` (Besaid `bsil00` cliff/tent/sphere, Remastered)

## Checks & cleanup

- `tools/native.sh clippy`: 0 warnings. `tools/native.sh test`: 303 unit + 3 integration passed, 0 failed.
- `tools/unity.sh check`: `FFXU compile ok` (pre- and post-merge).
- `tools/unity.sh test EditMode GameSettingsIniTests`: 8/8 passed (pre- and post-merge).
- `tools/unity.sh test EditMode` (full suite): 1630 passed, 0 failed, 7 skipped.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3/3 exact checkpoints, 3/3 within 12/255 (save 7: 9.554, save 15: 6.904, save 27: 6.669; median/worst 6.904/9.554).
- Independent review (`research` subagent): clean; all 5 minor nits addressed in `60322802`.
- `python3 -I tools/check-privacy.py`: clean. Remote run folders cleaned on both `x-left` and `x-boss`.
- Left in `.scratch/texture-high/`: `PROMPT.md`, `REPORT.md`, `before-runs.log`, `after-runs.log`, `before-besaid.json`, `after-besaid.json`, `sweep-report.md`, and `pics/crop-*.png` (cited evidence only).
