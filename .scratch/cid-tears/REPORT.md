ready 3df5ee3f0

## Diagnosis
Cid's crying in `hiku08` (`hi/hiku0800`, `n257`) is not a particle or hidden mesh: his head material (`mat 4`, glTF `3`) uses `PhyreChrLitShader.fx` with `CHR_TEXTURE_ANIMATION` (`Mat_CTA`), driven by `textureAnimationChar.ags.phyre` in `g_TextureAnimationManager` (`+0x64/+0x68` texture sets, `+0x6c/+0x70` live instances). During motion `1643646998` (~940 frames), the game composites 2 layers on Cid's face: base eye (`n0`/`n1`) plus crying/teary-eyed squinting frames (`n257_anim_n8_p0` and `n9_p0`, deeply arched brows and glistening lower eyelids) at `t=(0.000,0.105) s=(0.188,0.359)`. FFXU lost it because lane B19 only implemented map texture animations (`+0x7c/+0x80`) and never read or rendered character `Mat_CTA` layers.

## Fix & Census
Implemented general-class `CHR_TEXTURE_ANIMATION` (up to 6 ordered overlay layers) and `CHR_TEXTURE_ANIMATION_UV` (GAME `+0x38/+0x50` and Maya `+0x68/+0x6c` eye rects, skipping if absent):
- Importer (`native/ffx-import/src/texanim.rs`, `lib.rs`): emits format-2 `<chr>.texanim.json` mapping archive texture sets and `(mesh, mat)` to glTF materials.
- Native (`native/ffx-unity-core/src/char_texanim.rs`, `abi/texanim.rs`, `game.rs`, `ffx_unity_texanim.h`): read-only 4-update `CTXA` ring buffer keyed by drawn update (no drops at ×1–×4).
- Unity (`CharacterTextureAnimations.cs`, `ClassicMaterials.cs`, `ClassicCharacter.shader`, `ClassicCloth.shader`, `ClassicSurface.hlsl`, `StateView3D.cs`): `FFX_CHAR_CTA` fragment compositing via per-submesh `MaterialPropertyBlock` (preserves stone/hidden/cloth/hair; skips HD model swaps whose UVs differ). Stayed in C#/HLSL rather than Lua because it binds 6 per-submesh shader textures/rects at frame rate from native snapshot memory.

Archive census (`char_texture_animations_of_the_players_archive`): 427 models, 407 with `Mat_CTA` (545 targets, 33 UV-mode), 3,530 textures, 0 missing. Live x-left census (Remastered & Classic): `hiku08` (9 models: `c001/c003/c004/c005/c006/c007/n257/n334/n081`; Cid 118 transitions at ×2, 69 at ×4, `tex=[0,1,8,9]`), `bsil00` (6 models), `klyt00` (5), `lchb00` (5).

## Evidence & Checks
- Pictures (`.scratch/cid-tears/shots/`, `hiku08` `ef=3582`, game camera & close-up):
  - Before (`--no-char-texanim`): `cid-before-main-remastered-f3582.png`, `cid-before-main-classic-f3582.png`, `cid-before-main-closeup-remastered-f3582.png`
  - After: `cid-after-crycam-remastered-f3582.png`, `cid-after-crycam-classic-f3582.png`, `cid-after-crycam-closeup-remastered-f3582.png`, `cid-after-crycam-closeup-classic-f3582.png`, `cid-after-cry1-remastered-f3088.png` (Rikku `c006` Maya UV eye rect)
- Native: `tools/native.sh clippy`, `tools/native.sh test linux` (all pass, 0 skipped), `tools/native.sh test linux texanim` (4+6 pass), `build`/`install-unity` pass.
- Unity: `tools/unity.sh check` ok; `tools/unity.sh test EditMode "CharacterTextureAnimation|TextureAnimation"` 20/20 pass; `HdFace|ModelDetail|...` 62/65 (0 fail).
- Sweep: `sweep 7 15 27` 3/3 PASS exact (`7: 9.220`, `15: 6.888`, `27: 6.681`; median `6.888`, worst `9.220`).
- Follow-up: `SelfTestRetapGuardTests` fails on `PoseSelfTest.cs:1161` merged from `ffxu-dev` (`yunalesca-eyes`, untouched here).
- Owner check: try in next build: load save 470, walk in `zkrn06` into the Airship Bridge scene (`hiku08`) in Remastered or Classic (×1–×4), and watch Cid's eyes/brows cry during his talk with Yuna.
- Left in `.scratch/cid-tears/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and the 8 cited PNGs in `shots/`. Both boxes cleaned (including save 470 copy).
