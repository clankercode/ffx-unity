review log-exceptions: land
3f8cb026

# Review: B130 log-exceptions

Merged `ffxu-dev` (`96ba7e67` -> `ef1dd781`), audited all 4 parts, and fixed 4 real bugs (one commit each).

## Findings and fixes

1. **High — `LoadingView.cs:475`, `SpoilsModelStage.cs:413,510-524`, `BattlePortraits.cs:875,891`** — fixed in `eb9b4329`.
   - `LoadingView.CollectDraws` and `SpoilsModelStage.StageSlot` used C# pattern matching (`_materials[i] is not { } material`), which tests CLR reference null instead of Unity's overloaded `== null`. A destroyed `Material` left in `sharedMaterials` slipped into the rebuilt draw list, throwing `ArgumentNullException` in `LoadingView.Render` and triggering a `CachedDraws.Stale` rebuild every frame forever.
   - `SpoilsModelStage` keeps `slot.Draws` across frames for the spoils screen but only skipped destroyed materials instead of rebuilding via `CachedDraws`.
   - Fixed both collectors to check Unity `== null`, wired `SpoilsModelStage` into `CachedDraws` (`"spoils 3D"`), added `CachedDraws.Gone` guards right before `cmd.DrawRenderer` in all three (`BattlePortraits`, `LoadingView`, `SpoilsModelStage`), and added EditMode tests for all three (including no every-frame rebuild loop when a destroyed material stays in `sharedMaterials`).
   - **Runtime cached-object audit:** checked every `DrawRenderer`/`DrawMesh`/`DrawProcedural`/`SetTexture` and cached collection site: `BattlePortraits`, `LoadingView`, `SpoilsModelStage` (all 3 now use `CachedDraws` + draw-site `Gone`), `MapRenderer`/`SurfaceTextures` (owns its surface materials; checks `Renderer == null`, `Source == null || Copy == null`), `RoomSideFill` and `BattleTargetOutline` (re-read `GetSharedMaterials` per frame, check null), `TalkHoverOutline` and `FloraBatch` (check null at draw time), `FallingWaterRuntime` (checks `Texture != null` at draw time), `EffectDrawView`/`EffectDrawView.AtOne`, `Ui2dOverlayPass`, `Footprints`, `PyreSmoke`, `FireReplacement`, `GroundShadowView`, `ShatterPass`, `HorizonFillPass`, `AntiAliasingPass`, `CausticsTexture`, `ActorFader` (own their meshes/materials/RTs), `TextureAnimations` and `WaterRuntime` (check Unity `bool`/`== null` at use). No other site trusts a stale cache-time null check.

2. **High — `tools/release.sh:317,333` and `tools/xleft.sh:24-27`** — fixed in `39865a52`.
   - Under `set -euo pipefail`, `[[ -f $keep/$name.scan ]] && cut -c1-400 "$keep/$name.scan" | head -8` at the end of `run_check`'s summary block exited 1 whenever `.scan` did not exist (any failed self-test/crash) or 141 on SIGPIPE when `.scan` exceeded 8 lines, aborting `run_check` before writing the summary to `release.log` or running `menu-open`'s contention-WARN fallback. Also, `! python3 ... log-scan.py` treated exit 2 (unreadable/missing log) as a release failure, and retries could leave a stale try-1 `.scan`. Fixed with `if`/`|| true`, `rm -f` per attempt, `-f $plog`, and failing only on `scan_rc == 1`.
   - Moved `xleft.sh`'s 2-line log-scan usage note from under `sweep` to under `run` (where the hook runs).

3. **Medium — `tools/log-scan.py:54,72,81-83,100-105`** — fixed in `24df09c1`.
   - Used `rstrip("\n")` (CRLF broke `$` matching); continuation lines after `EXC_HEAD` swallowed consecutive stackless exceptions or unrelated lines; `Debug.LogError`/`LogAssertion` stacks documented in the header were never detected; `normalise()` ran `\d+` after `0x[0-9A-Fa-f]+`, rewriting `0xN` to `NxN`. Fixed all four and expanded `test_log_scan.py` to 13 tests (empty, truncated, CRLF, changing numbers, stackless repeats, `Debug.LogError`).
   - Allowed patterns (`VIRTUOS ERROR: Unable to get open reader stream to file `, `[Fmod Error]`, `SteamAPI_Init() failed`, `(process:N): Gtk|GLib-GObject-CRITICAL`, `Failed to load plugin 'UnityPlayer.so'`) are narrow and cannot hide C# exceptions.

4. **Medium — `AmbientOcclusionSettings.cs:58-64`** — fixed in `3f8cb026`.
   - `--ao=low` logged `ffx: --ao=low is not on or off; ambient occlusion keeps its setting (On)` **27 times** in one smoke run because `UserSettings.WithOverrides` runs repeatedly. Deduplicated per `(value, fallback)` pair and added an EditMode test; re-verified live on `x-boss`: logged exactly **1 time**, AO stayed On, exit 0.
   - Confirmed `link.xml` preserves `UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion` and `ScreenSpaceAmbientOcclusionSettings` (exact types in `Unity.RenderPipelines.Universal.Runtime` reflected on by `SsaoSelfTest`), and `TuneSettings` reports the missing field name(s).

## Checks (after fixes)

- `tools/unity.sh check`: `FFXU compile ok` (at `3f8cb026`).
- `tools/unity.sh test EditMode 'CachedDraws|BattlePortrait|Loading|Ssao|AmbientOcclusion'`: **54/54 passed** (`99/99` with `|Spoils3D` at `eb9b4329`).
- `tools/tests/`: `test_log_scan.py` **13/13 OK**, `test_xleft_tmc_retry.sh` **PASS**, `test_sweep.py` **OK**, `test_compare_refs.py` **OK**, `bash -n tools/release.sh tools/xleft.sh` **OK**, `tools/release.sh --dry-run 999 test-dry-run` **OK**.
- `log-scan.py` on kept logs:
  - Release 080 (`.scratch/release-080/`; 079's folder was already rotated out by 080): `overdrive.log` **FAIL (170 `ArgumentNullException` repeats)**; `cameras`, `menu-open`, `smoke`, `walk` **ok (0)**.
  - Census before: all 6 battle logs **FAIL (277–304)**, 5 field/menu logs **ok (0)**; census after: **11/11 ok (0)**; 30 recent landed logs: **30/30 ok (0)**.
- Live player runs (`x-boss` hidden, `FFXU_LOG_SCAN=fail`, `FFX_NO_STEAM=1`, `--mute`):
  - Battle `3,0,0` (`--selftest-battle --devsave=7 --battle=3,0,0`, build `39865a52`): **PASS**, `log-scan: ok` (**0 exceptions**, 11 allowed native, 3 `CachedDraws` rebuilds logged).
  - Garuda `8,0,4` (`--selftest-portraits --devsave=7 --battle=8,0,4`, build `39865a52`): `log-scan: ok` (**0 exceptions**, 7 allowed native, 3 `CachedDraws` rebuilds logged; pre-existing scripted-battle phase-1 timeout noted in BACKLOG).
  - `--ao=low` smoke (`--selftest-devsave --devsave=7 --ao=low`, build `3f8cb026`): **PASS**, `ao_warn_count=1`, `log-scan: ok` (**0 exceptions**, 6 allowed native).
- `tools/xleft.sh sweep 7 15 27` (`x-left`, build `39865a52`): **3/3 PASS**, **3/3 exact** map/update matches, mean RGB diff `9.168` / `6.897` / `6.667` (median `6.897`, worst `9.168`), **0 exceptions** in all sweep logs.

## Follow-ups

- Minor/non-blocking: update `docs/dev-tools.md:713` to mention `SpoilsModelStage` alongside `BattlePortraits` and `LoadingView`; B105 (`build-speed`) may add a unit test for `release.sh`'s `run_check` log-scan/summary path.
