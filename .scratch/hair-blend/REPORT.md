ready cf9981ad7

**Cause.** The game draws a character's `ALPHA_ENABLED` materials blended (cards: 1225 materials in 609 models; 110 more with alpha-to-coverage, the HD hair among them). FFXU drew every character material opaque and cut at `AlphaThreshold` (0.8 on c102's hair). Evidence: the GLBs' `ffx_passes`; before, the pose dump lists her 14 cards `b=1/0 cut=0.40..0.80 q2000`.

**Changes.** `ClassicMaterials.cs`: cards blend SrcAlpha/OneMinusSrcAlpha with the pass cut or `CoverageFloor` 0.125, depth written, the pass cull, one queue each in model order (3020-3099), no ShadowCaster. Also `ClassicLibrary.cs`, `ShadowSettings.cs`, both character shaders. `PoseSelfTest.cs`: close-up from behind and above (`--pose-closeup-turn|lift|distance|sweep`) and a material dump. 12 `HairBlendTests`, 1 `PoseCloseUpTests`.

**Not done: the sway seam you read (a).** On the real models: c102's two cap cards over the skull swing at their lower edge (lowest quarter 0.37 and 0.86) over long strands rooted on the nape (0 at the top); c002 has no two cards within 0.1. My rule "a root end under another card follows it" inflated to 1.0 through the dense crown (776 pinned roots within 0.1 of swinging vertices): dropped, nothing of it is in the branch. BACKLOG has the entry and two directions.

**Checks.** `tools/unity.sh check` ok; EditMode `ClassicMaterials|Material|Hair|HairBlend` exit 0 (46 passed, 0 failed, 2 skipped). Pose and battle-portrait dumps list every card `b=5/10 ... GLASS`. Self-tests PASS: portraits x2, picker, SSAO, shadows. Owner's view, clip frame 0 (luma whole/centre before > after; centre pixels changed > 8/255), sway off: Remastered standard 28/33 > 28/34, 1.3 %; HD 29/32 > 29/33, 4.4 %; sway on 9.0 % and 10.6 % (sway phase); Classic 32/39 > 32/39, 0.8 %: no darkening, the change is at the edges. Sheets: `sheets/sheet-owner-*.png` (`PICTURES.md`).

**Cost** (x-left exclusive, guad06 with the whole party; main work, render thread, GPU, mean/p95 ms): base 2.93/4.41, 0.93/1.28, 2.36/3.42, 372 draws; fix 2.93/4.41, 0.94/1.28, 2.37/3.46, 373 draws. Field and battle within 0.05 ms. GPU others 0.4 % mean, 1.3 % at most. Sweep 7 15 27: 3/3, maps and held updates unchanged; picture mean RGB 6.895 / 6.681 / 9.301 against 6.895 / 6.681 / 9.224: save 7 moved 0.08/255 (no character posed).

**Owner check.** guad06, Remastered, free camera behind Yuna, HD and standard: fringe edges soft, hair not darker; say whether a seam shows at the back with sway on.

Lua: nothing to expose (a load-time material rule). Scratch kept: `pics/`, `sheets/`, `logs/`, `NOTES.md`, the A/B players. My error: `quickbuild` only compiles, so the first "after" sets were the base player; all were retaken on players built in full.
