ready 3377bc42f
# B271 summon-looks: report

Lane branch `lane/summon-looks`, head 3377bc42f before this report. Owner reports from build 150, mcyt06 (Seymour),
save ffx_284, Remastered. Pictures and clips are in `.scratch/summon-looks/live/` and are not tracked.

## Code commits
- 235548452..3deffa86a: summon bench. `--bench-aeon=NAME|ROW` (0-based rows) presses Summon and records a clip.
  Also `--loadpack`, `--bench-summon-after`, `--bench-fast-speed`, a speed log line, and
  `--bench-fx-census[-verts]`, which lists every drawn effect vertex.
- a2e29cba1, then 3377bc42f (the review fix): GrowthHold's cross-fade exception (the 1606_2 fix).
- ebe060d94: the census logs distortion, scenery clips and the camera. Adds the `--fx-skip=TEXT` dev flag.
- 8d961d006: `--fx-hold-last-only` (the old rule, for A/B runs) and docs/dev-tools.md "Summon bench and effect
  diagnostics (lane B271)".

## 1606_2: Shiva's cold air flickers. FIXED
- **Cause.** Shiva's cold air (texture 15456_19) is drawn as sprites that cross-fade between animation frames. A
  sprite is one quad on a frame and two quads at the same place between frames, so its vertex count runs
  4, 8, 8, 4, 4, 8. GrowthHold (B248/B261) holds the new slots of every draw that grew since the last update. It held
  each 4→8 regrowth, which hid half the sprite's light on every cross-fade: an every-update flicker, most visible
  at 1.5×.
  - Census (v-rem, every vertex, 97 updates): 396 holds, all on 15456. All 406 held vertices were valid game data.
- **Fix** (GrowthHold.Visible + Overlaps, 3377bc42f). A regrowth is drawn whole only when both hold:
  1. Its count equals the most the draw was drawn whole with in the last `RecentlyWhole` = 8 updates.
  2. Every new vertex k lies on kept vertex k, within `SamePlace` = 1e-3 per axis.

  That pattern is a cross-fade. Every other growth is held as before.
  - The first version (a2e29cba1) used rule 1 alone. The Opus-high review showed that rule 1 proves nothing, because
    the game's fill buffers are a ring that resets each frame. It could have re-opened B248's kami00 bars.
  - Rule 2 matches 401 of the 406 held cold-air vertices, and 0 of the kami00 mist growths in B248's censuses 3-9.
  - This is the class fix: it applies to all effects, not to Shiva by id.
- **Classic vs Remastered.** Both looks had the flicker; GrowthHold runs in both. The census share of cross-fade
  draws held:

  | Run | Held |
  |---|---|
  | Before (old rule) | 64% (401/625) |
  | After, Remastered | 19% (94/506) |
  | After, Classic | 4% (24/663) |

  - What is still held is first growths with no recent whole size. That is B248's protection, kept on purpose.
  - Alternation metric (updates 250-420): Classic 1.17 → 0.81. Remastered 0.73 → 0.94 is noisy (scene
    brightness changes) and inconclusive. An earlier interim Remastered run showed 1.16 → 0.72.
- **Pictures.** Before and after, old above new:
  - Owner's shot: `owner/1606_2-crop.jpg`.
  - Strips of 4 consecutive updates (u+330..333): `live/coldair-cla-ab.jpg` and `live/coldair-rem-ab.jpg`.
  - 60 fps clips: `live/coldair-cla-ab-60fps.mp4` and `live/coldair-rem-ab-60fps.mp4`. The before runs used
    `--fx-hold-last-only`; the after runs are ab-*-new2.

## 1606: Anima's floor graphics glitch. NOT A PORT BUG (no change)
- **Cause.** The sharp, full-width horizontal edges early in Anima's summon are the game's own geometry:
  magic_0601's flat additive rings (texture 14112_19, One/One Add, depth test on, cull off, address wrap) at y 7-21
  around Seymour. The summon camera is parked at (-31.1, 20, 79.6) at ring height, so it sees rings edge-on. The
  port matches gd-ffx on cull, blend, depth, address and form.
  - Bisect: `--fx-skip=14112_19` removes the edge. Each of these leaves it: `--no-fx-blend`,
    `--fx-skip=FrameBuffer` (the DTT ring draws), 13312, 14080, 14496 and 15008.
  - The distortion grid is off in every census frame.
- **Classic vs Remastered.** Both looks show the same edge, as the game would.
- **Pictures.** Owner's shot: `owner/1606-floor.jpg`. Edge with 14112 and without it: `live/s14112-vs-nb.jpg`. Other
  bisect runs: `live/floor-nb-vs-skip.jpg`.
- **Minor.** Two things seen while bisecting; neither causes the edge:
  - The DTT ring draws (FrameBuffer) and 14496's outer rings hold some unwritten-slot junk that passes
    ValidVertex: the B248 class, with no growth in count.
  - Anima still has 26 first-time growth holds (14080, 14752).

  Both are left for a follow-up.

## 1604 / 1605: ice shard glitch, Shiva's face upside down in shard reflections. NOT REPRODUCED on head
- Tested both looks, Shiva intro and shards:
  - OpenGL: x-left windowed, `--api glcore`, FSR1 + FXAA.
  - Vulkan: x-boss at the owner's 2465×1364, FSR1 + FXAA.

  Shards are clean and the face is upright in every run. The owner's 1605 shot is mid-intro.
- **Probable cause, already fixed:** d607d4852 (effect-hold, landed after build 150). It withholds grown slots in
  EffectBlend and AtOne. The shard draws 13312, 14272 and 14400 grow up to 15× during the intro, and their junk
  colours are now rejected by Unset().
- **Pictures:**
  - Owner's shots: `owner/1604-crop.jpg` and `owner/1605-crop.jpg`.
  - Head: `live/shard-s109{cla,rem}.jpg`, `live/face-s109{cla,rem}.jpg` and `live/facez-*.jpg`.
  - OpenGL: `live/gl-rem-face.jpg` and `live/gl-rem-shards.jpg`.
  - x-boss, Classic: `live/xb-cla2-sheet.jpg`.
- Owner save 284 has no Shiva in its Summon list, so these runs used developer save 109 (Shiva on row 3).

## Tests
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "FxCaptureCost|GameFrames|EffectDraw|FallingWater|Underwater"`: 150/150.
- New tests in FxCaptureCostTests:
  - `ACrossFadeGrowingBackToARecentWholeSizeIsNotHeld`: cross-fade shown whole. Non-overlapping growth, a partial
    regrowth, and growth without positions all stay held. A rebuild of the same update gives the same result.
  - `ACrossFadeIsRememberedForRecentlyWholeUpdatesExactly`: shown whole at 8 updates, held at 9.
  - `OverlapsNeedsEveryNewPointOnTheKeptOne`.
  - `LastOnlyFlagHoldsEveryRegrowthAsBefore` keeps the old rule pinned.
- **Fails without the fix:** with the exception mutated off, both new behaviour tests fail
  (`test-mut.log`, `test-nofix.log`).

## Cost
Remastered, Shiva summon, developer save 109. x-left, exclusive, Vulkan, 1861×1024, the same build. "Before" is
`--fx-hold-last-only`. Values are mean/p95 in ms.

| Run | Main-thread work | Render thread | GPU |
|---|---|---|---|
| before (old3) | 4.10/5.48 | 1.19/1.70 | 3.09/4.38 |
| after (new3) | 4.08/5.39 | 1.20/1.70 | 3.08/4.40 |

- Earlier pairs (old1/2 vs new1/2): work 5.30-5.39 vs 5.01-5.46 mean.
- The effect is flat: Overlaps runs only on a draw that grew, over its added vertices.

## Sweep
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/summon-looks tools/xleft.sh sweep 7 15 27` on 3377bc42f: 3/3 PASS, 3 exact
map/update matches, worst mean RGB 9.295/255.

## Review (Opus high)
1. The RecentlyWhole-only rule is a guess and could re-open B248. Fixed: the exact-overlap rule, checked against the
   cold-air and kami00 censuses.
2. The n-th draw key can collide for up to 8 updates. Fixed by the same change: a collided draw must also overlap
   exactly.
3. `--bench-aeon` is 0-based but the docs said otherwise. Docs and BenchTest comment fixed.
4. Doc errors. Fixed: section rewritten (frames.csv columns, `--fx-skip` scope, every bench flag).
5. Test gaps. Fixed: the cross-fade, window, overlap and rebuild tests above.

## Owner checks
- **1606_2 cold air:** mcyt06 Seymour, your save ffx_284, any build with this lane, at 1.5×. Summon Shiva. The cold
  air around her should glow steadily, with no every-frame flicker. Check both looks (F7).
- **1606 Anima floor:** same battle, summon Anima. The straight horizontal bands early in the summon are the game's
  own fire rings seen edge-on from the summon camera. Say if you still see something else, ideally with a
  screenshot.
- **1604/1605 shards and face:** same battle, summon Shiva, on a build after this lane lands. Shards should be clean
  and her face upright in their reflections, at 2465×1364 FSR1 + FXAA. Please also check once on OpenGL. Neither
  reproduced on head; the likely fix d607d4852 landed after build 150.

## Lua first
This is C# effect-capture render code on the per-update draw path, so there is nothing for Lua here and nothing was
exposed. The new switches are developer command-line flags.

## Left open
- No live kami00 (Thunder Plains) rerun. The B248 safety argument comes from the existing B248 census dumps (0 mist
  growths overlap); a live run needs an owner save this lane may not open.
- The Remastered alternation metric is noisy (0.73 → 0.94), though Classic and the census show the fix.
- First-time growth holds remain on purpose (B248 class): about 19% of cold-air cross-fade draws on Remastered and
  26 Anima holds.
- Unwritten-slot junk in DTT and 14496 rings that passes ValidVertex, for a follow-up.
