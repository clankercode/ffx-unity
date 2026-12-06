review texture-high: land
51d05682

## Summary

Independent review of lane B112 `texture-high` from head `d90e01ca` (code `e78dcdb6`), after merging `ffxu-dev` (`ba1dc931`) in `d2c1bce5`. One medium finding in `GameSettings.cs` was fixed in `51d05682`. All six review checks passed with zero regressions.

## Findings and fixes

### Medium

1. **Incomplete sandbox isolation and BOM/exception guards in `PrepareGameSettings`** — `GameSettings.cs:52-129`, `GameHost.cs:197` — **Fixed (`51d05682`)**
   - `ClaimSandbox` accepted any existing `.ffxu-sandbox` file without verifying its magic bytes (`"FFX Unity private documents v1\n"`) or rejecting symlinks (`ReparsePoint`), and did not reject relative/`..` paths, Steam folders (`steamapps`/`compatdata`/`userdata`), the user's Documents folder, or folders overlapping `gameDir` (unlike native `prepare_documents` in `game.rs:218-276`), allowing `PrepareGameSettings` to create `.ffxu-sandbox` and `GameSetting.ini` there before `Game.Start` rejected it.
   - `GameSettingIni(documents)` sat outside the `try` block and only `IOException`/`UnauthorizedAccessException` were caught; stray `\uFEFF` characters after a stripped BOM were not trimmed from key names; symlinked `GameSetting.ini` was not refused.
   - Fix: Matched `prepare_documents` isolation checks in `ClaimSandbox` (magic-byte + non-symlink validation, forbidden path segments, `gameDirectory` overlap, exact `MyDocuments` check), refused symlinked `GameSetting.ini`, trimmed `\uFEFF`, expanded path-exception catches inside `try`, passed `gameDir` from `GameHost`, and added 5 EditMode tests (invalid marker, Steam/game/relative/`..` paths, read-only file, locked file, BOM + unknown `Quality`).

## Verification of review items

1. **Where it writes:** Verified by unit tests (13/13) and live x-boss boots. Failures (invalid marker, non-empty non-sandbox, read-only, locked, Steam/game/relative paths) return an error, leave files untouched, and log without crashing boot.
2. **`VQ_CUSTOM` and keys 11–18:** Verified in `upstream/ffx-rust` (`l11_settings.rs:187-195`, `platform.md:403-432`) and on a fresh x-boss sandbox: `g_SettingsPresets[k][VQ_CUSTOM]` matches `VQ_LOW` for every key except `TextureQuality` (`Anisotropic=1`, `Shadow=0`, `MSAA=0`, `ColorCorrection=On`, `PostAA=PAA_OFF`, `UnSharpMask=Off`, `HDAO=Off`; `TextureQuality=TQ_HIGH`). Classic crops and sweep match `ffxu-dev`.
3. **Memory & host heap headroom (x-boss hidden runs):**
   - Multi-enemy battle (`devsave=7`, `--battle=3,0,0`, `/btlmap/cdsp/cdsp00_a/`, 7 models): `heap_used=79.65 MB / 512 MB` (15.6%), `mapped=1329.94 MB`, `largest_gap=2560 MB`, `cloth_empty=0`, `render_q=0 settings_quality=3 settings_tq=0`.
   - 4-room session (`27 lchb00` → `82 nagi00` → `68 hiku00` → `7 bsil00`): heap `90.44 → 99.06 → 99.06 → 99.06 MB` (19.3% peak, flat across subsequent loads, `cloth_empty=0`).
   - Calm Lands (`devsave=82`, `/map/nagi/nagi00/`): `heap_mb=94.66`, RSS `1207.7 MiB`, VRAM `669.2 MiB`, GTT `136.3 MiB`.
4. **Read-back & logger:** `ffxu_host_memory` JSON fields match header (`ffx_unity_diagnostics.h`), Rust (`diagnostics.rs`), and C# (`HostMemoryWatch.Reading`, polled every 5 s, `ReadText` pooled/growing buffer). `tex_audit.rs` registers zero hooks when `FFXU_LOG_TEX_SIZES != "1"`; C# checks a `static readonly bool` once.
5. **General rule (texture audit):** Confirmed across `native/ffx-import`, `native/ffx-unity-core`, `unity/FFXUnity/Assets/FFXU`, and `QualitySettings.asset` (`globalTextureMipmapLimit: 0`). Only `FFX.exe`'s `Phyre_PBinary_loadClusterTextures`/`reloadClusterTextures` read `PRenderInterface::getTextureQuality` (`+0x1340`); all FFXU archive/effect/UI/SWF paths already load mip 0.

## Checks

- `tools/native.sh test`: `303 passed; 0 failed` (+ 3 integration passed); `tools/native.sh clippy`: 0 warnings.
- `tools/unity.sh check`: `FFXU compile ok` (before and after fix).
- `tools/unity.sh test EditMode GameSettingsIniTests`: `8/8` before fix; `13/13` after fix.
- `tools/unity.sh test EditMode` (full suite at `51d05682`): `1675 passed, 0 failed, 7 skipped` (9.94 s).
- `tools/xleft.sh sweep 7 15 27` (at `51d05682`): `3/3 PASS`, 3/3 exact checkpoints, mean RGB save 7 `9.166`, save 15 `6.897`, save 27 `6.668` (median/worst `6.897 / 9.166`).
- Hidden x-boss boots (`51d05682`):
  - Fresh sandbox (`--fresh --devsave=7 --language=en`): wrote `Quality=VQ_CUSTOM`, `TextureQuality=TQ_HIGH`, all keys 11–18 at `VQ_LOW` defaults; read-back `render_q=0 settings_quality=3 settings_tq=0`.
  - Old sandbox (`Quality=VQ_LOW`, `TextureQuality=TQ_LOW`, `MasterVolume=80`): upgraded to `Quality=VQ_CUSTOM` and `TextureQuality=TQ_HIGH` while keeping `Language=en`, `MasterVolume=80`, and all other lines; read-back `render_q=0 settings_quality=3 settings_tq=0`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Follow-ups

None.
