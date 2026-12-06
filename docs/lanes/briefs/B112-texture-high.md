# B112 texture-high: only the game's high texture variants

## The owner's ask (2026-12-06)

> "the base game has low/med/high gfx and idk if they matter for models but they do for textures. We should only
> support the high variants. It's still very low resource use as far as I can tell."

## What the lead found

- The game's `GameSetting.ini` key `TextureQuality` (`TQ_HIGH` 0, `TQ_MEDIUM` 1, `TQ_LOW` 2) is the number of top
  mip levels `Phyre_PBinary_loadClusterTextures` (`0x00465ab0`) drops from every texture cluster it loads
  (`upstream/ffx-rust/docs/formats/platform.md` "The settings file", key 13; `crates/ffx-phyre/src/texture.rs`
  `created_size`, `crates/ffx-scene/src/assets.rs` `texture_start_level`). Keys 11-18 (`Anisotropic` .. `HDAO`) take
  the `Quality` preset (`VQ_LOW`/`MEDIUM`/`HIGH`/`CUSTOM`) whatever the file says, unless `Quality=VQ_CUSTOM`.
- FFXU's sandbox file today (`~/.config/unity3d/ffx-unity/FFX Unity/documents/Square Enix/FINAL FANTASY X&X-2 HD
  Remaster/GameSetting.ini`) says `Quality=VQ_LOW`, `TextureQuality=TQ_LOW`, `Anisotropic=1`, `Shadow=0`: the game's
  first-run defaults. FFXU only writes `Language=` into it (`GameSettings.SetGameLanguage`, `GameSettings.cs`).
- FFXU's own textures (`ffx_import::Importer::texture_rgba` / `runtime_texture_rgba`, `TextureFetcher.cs`) already
  read the archive's full top level. What still follows the game's setting: anything that takes its textures from
  the game's loaded copies or from `SceneInputs::texture_quality` (`ffx-scene` `live.rs` maps the live value to
  `TextureQuality`; `chars_build.rs` and `build.rs` drop levels by it). Find out exactly which FFXU paths do (Classic
  look, the classic library, effects capture, portraits, anything reading `Phyre_PRenderInterface +0x1340`).

## What to do

1. **Audit** (general, not one path; RULES "Fix the general problem"): list every FFXU path whose texture size depends
   on the game's texture quality, with the code location and what it shows. Measure, on one developer save, the
   sizes those paths get today (e.g. a character and a room texture: W×H at TQ_LOW vs TQ_HIGH).
2. **Always high.** Before the boot, FFXU writes `TextureQuality=TQ_HIGH` into the sandbox's `GameSetting.ini`
   (next to `Language=`, same writer, keeping the file's other lines), and `Quality=VQ_CUSTOM` if that is what it
   takes for the key to stick (check the preset rule; keep keys 11-18 at their current values unless the owner's
   settings decide them elsewhere: FFXU has its own AA, shadows and anisotropy, and the game's own passes are not
   drawn). Do it on every boot, so an old sandbox file is fixed too. Any FFXU code that maps the game's quality
   (`SceneInputs::texture_quality`, `TextureQuality::Low` fallbacks) takes high. No setting row: high is the only
   variant (the owner's call).
3. **Check it held:** read the live value back (`Phyre_PRenderInterface +0x1340` at `0x00c96240`, or the game's
   `g_Settings +0x34`) after boot = 0, and show the same texture's size before and after.
4. **Cost:** VRAM/RAM (process RSS and the GPU memory the boxes report) and room load time on 2-3 rooms before and
   after (x-left, `--exclusive` ≤300 s), plus main-thread work / render thread / GPU (mean, p95, p99) in one room.
   A higher load time or memory is fine within reason; say the numbers.
5. **Pictures:** one before/after crop where the difference shows (a character close-up and a room texture), both
   looks, on x-left.

## Checks

- An EditMode test for the ini writer: a file with `TextureQuality=TQ_LOW` (and `Quality=VQ_LOW`) comes out high and
  keeps every other line; a missing file gets both keys plus `Language`.
- `tools/native.sh test` if you touch native code; `tools/unity.sh check`; `tools/unity.sh test EditMode <filter>`.
- `tools/xleft.sh sweep 7 15 27` (the picture comparison will change where textures got sharper: report it, don't
  hide it).

## When done

Write `.scratch/texture-high/REPORT.md` in the worktree, first line `ready <sha>`: the audit list, what changed, the
read-back, sizes before/after, cost numbers, picture paths, test counts. Commit it last with `git add -f` and stop.
