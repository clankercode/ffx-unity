blocked 51d15e80

**State.** The rule is in, built, tested and measured. Whether the owner's picture is fixed needs eyes: I have none; no reading of the sheets came back.

**Cause (material data).** Build 119 drew the high-detail field model c102. Its hair (m22) and head parts (m16-m20) are drawn by the game with alpha-to-coverage and no discard; FFXU forced the alpha test on every character material and cut them at 0.8. The 1225 `ALPHA_ENABLED` cards of 609 models are blended by the game (SRC_ALPHA/INV_SRC_ALPHA, depth write, cut at `AlphaThreshold`) and were drawn opaque with the cut. In Remastered the opaque cards took SSAO and shadowed each other: back of the head 38 with SSAO, 41 without (Classic 41-43).

**Change** (8f7630ba). A card is a character material whose mapped pass blends, or has alpha-to-coverage and a program that reads no `AlphaThreshold`. Cards draw blended with their own alpha, depth written, the pass's culling; cut at the pass's threshold or at 0.125. One render queue per card in model order (3020-3099). No shadow caster, no SSAO; the body's received shadow stays. `ClassicMaterials.cs`, `ClassicLibrary.cs` (`CardRank`), `ShadowSettings.cs`, `ClassicCloth.shader`, `ClassicCharacter.shader`, `ClassicSurface.hlsl`. Docs 51d15e80.

**Census** (829 models, 3144 materials): 1225 opaque-cut -> blended (609 models), 110 -> coverage (22), 86 lenses and 1723 opaque parts unchanged.

**Checks.** EditMode `ClassicMaterials|Material|Hair|HairBlend|Backface|ShadowRule|PortraitOutline|ClassicWorld`: 94 run, 92 passed, 0 failed, 2 skips; `HairBlendTests` 12/12; compile ok. Sweep 7 15 27 on x-left, base and fixed: 3/3, map and update exact; pictures 9.224 > 9.263, 6.895 > 6.889, 6.681 > 6.681 (no character posed there).

**Cost** (x-left, `--exclusive`, 20 s, guad06 with c001-c008): main work mean/p95/p99 2.93/4.41/4.93 > 2.93/4.41/4.98 ms; render thread 0.93 > 0.94; GPU 2.36/3.42/4.14 > 2.37/3.46/4.10. GPU others 0.4 % mean, 1.3 % at most.

**Open (why blocked).**
1. HD back view: 38/38 before and after; SSAO off 43/41 both; 12.8 % of the head box differs. Read `sheets/sheet-after-hd-back.png`, `sheet-after-back.png`, `sheet-party-back-{remastered,classic}.png` (PICTURES.md): what does the back look like now, and which switch removes the rest?
2. Battle: Yuna's 22 draws list the same opaque, cut materials before and after (`pics/chk-portraitsy-*/player.log`).
3. Wakka's close-up is missing; portraits, picker, SSAO and shadow checks passed on both players (logs only).

**Lua:** nothing to expose; a material state rule.

**Owner check:** Behind Yuna in guad06 (both looks, high-detail on and off): wedges gone, edges soft? Same for Tidus, Lulu, Kimahri.

**Scratch kept** (not committed): `.scratch/hair-blend/` (sheets, pics, logs, census) for the reading and a next round; `.build/player/base-linux64` for A/B runs. Boxes cleaned.
