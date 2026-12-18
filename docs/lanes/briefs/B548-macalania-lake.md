# B548 macalania-lake: deep ice, wind and better snow on Lake Macalania

Round 3 of B532, built from the owner's picks on the redesign gallery
(http://x-boss:10435/ffxu/macalania-redesign/index.html, answers in
`~/served-html/ffxu/macalania-redesign/answers.json`, 2026-12-18 01:51):

- Lake: **L3 "Deep ice + wind"**. The owner's note: "can we not enhance the snow etc too?"
- Build: **"Shader work first, keep the current look until it lands"**. Note: "you can also use blender (it's available
  locally) and make some hero meshes. use opus xhigh subagents for blender work." Blender hero meshes are a separate
  lane (B550). This lane is shaders, surfaces and air only.

Work in the B532 worktree `/data/projects/ffx-unity-wt/macalania-crystal-look` (branch `lane/macalania-crystal-look`,
already merged with ffxu-dev at f1eb5ecd0). The Forest is B549, a separate lane; leave `mcfr*` rooms alone.

## Read first

- `docs/lanes/briefs/B532-macalania-crystal-look.md`: the owner's two reports and the visual-only rule.
- `.scratch/macalania-crystal-look/fable/REVIEW.md`: the art-direction review the owner answered. Its verdict holds:
  the scattered pieces were the problem; work on surface, light and air, and don't stand new objects on the lake.
- The mockups the owner picked: `fable/out/L3-maca00.png`, `L3-maca02.png` (and `L2-*`, `L1-*`, which L3 combines),
  made by `fable/mock.py`. The Classic frames are `runs/census-current-r2-<room>/shots/00-map-*-classic.png`.
- `.scratch/macalania-crystal-look/DESIGN.md`: the earlier lane's notes on the rooms and textures.
- Code: `Runtime/Look/Flora/FloraMacalania.cs`, `Resources/FloraCrystal.shader`, the `--crystal-look=` switch and
  the region gate `FloraMacalania.Look` (commit ca85560b2).

## Do

1. **Deep ice.** A shader effect on the lake's own ice surfaces in every `maca*` room: fracture planes seen down into
   the ice (a thin bright line with a soft blue-green curtain below it), a broken network of smaller plates, frost
   feathering along the cracks, and a sky sheen at grazing angles. World-space and parallax, so it stays put as the
   camera moves and reads as depth, not a decal. Find the ice materials per room reliably (by texture or surface
   class, not hand-picked mesh ids), and keep cracks sane on slopes and at mesh seams.
2. **Wind.** Snow snaking low over the ice in gusts, plus light distance haze. It must read as wind-blown snow, not
   fog: thin, streaky, moving along a prevailing direction, denser near the ground, with gust rhythm. Keep the
   overdraw cost small.
3. **Snow (the owner's note).** Enhance the snow and frosted surfaces too: the banks, ridges and snowy ground of the
   lake rooms. For example: fine sparkle at grazing light, soft cold subsurface brightening, a detail normal so the
   snow isn't flat paint, wind-scoured drifts along edges, and snow lifting off ridges in the wind. Keep the game's
   painted colours as the base; ours adds detail, never a new palette.
4. **Replace the current look in the lake rooms only when the new one lands.** Once the new look is in, the old
   scattered shards and motes of ours go from `maca*` (the region gate returns 0 pieces there). Until then the
   current look stays the default. Keep the old looks behind `--crystal-look=` for comparison.
5. **Fix the class.** Every `maca*` room the biome covers (B532 census: maca00, maca02-maca05), and check whether the
   other icy rooms with the same textures should share it. Write a census of which surfaces got ice, snow and wind in
   each room.
6. **The bar is high.** The owner called round 2 "20% of the way". Look at your own frames often and critically, at
   the game camera, against Classic and the L3 mockups. If a piece looks cheap, cut it or fix it before showing it.

## Owner gallery

When the look is ready, make a choice gallery (choice-gallery skill: per-shot compare viewer, Classic as reference
media, not a question), at `~/served-html/ffxu/macalania-lake/`, listed in `~/served-html/ffxu/galleries.html`
under the B532 lines. Shots: maca00 and maca02 at the owner's/game cameras, plus one more lake room; a short 60 fps
clip of the wind. Options: the new look, any strength variants worth asking about, and the current look as a
baseline. Run its server with `setsid` on a fixed free port, logging to `~/served-html/ffxu/.macalania-lake-server.log`,
so it outlives you. Tell the lead the URL; don't wait for answers.

## Checks

- `tools/unity.sh check`; filtered EditMode (Flora|Foliage|Macalania + `AllocationWindowsRuleTests|UiOrderTests`),
  with `tools/check-test-filter.py`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-lake`, developer saves only; pictures on x-left (GPU).
  Sweep `7 15 27`. Cost before/after (GPU, main thread, mean and p95) in maca00 and maca02.
- Classic look unchanged (byte-equal or near-equal frames).

## Owner rule

Visual only (owner, 12-18): no colliders, walk-mesh, camera-collision, map or game-state change.

## When done

`.scratch/macalania-lake/REPORT.md`: first line `ready <sha>` or `blocked <sha>`; what was built per piece, the
census, cost, the gallery URL and the stills you'd show the owner.
