# Deep-crack area before (r7m) and after (r9 rule, r9m), game camera, share of the frame

Hue classifier (deep = magenta: R and B high, G low; the sky is none). tools/crack_table.py r7m r9m r9p.

| room | cracks before (r7m) | cracks after (r9m) | lost | gained | lake ice at floor height kept | lost texels: height above floor p10/50/90 |
|---|---|---|---|---|---|---|
| maca00 | 37.3% | 27.8% | 9.5% | 0.0% | 96.8% (of 17.2%) | 0.8 m / 1.4 m / 2.5 m |
| maca02 | 53.7% | 52.0% | 1.7% | 0.0% | 98.1% (of 10.5%) | 0.4 m / 1.7 m / 4.5 m |
| maca03 | 2.9% | 3.0% | 0.0% | 0.2% | 98.9% (of 2.5%) | 0.2 m / 0.4 m / 1.4 m |
| maca04 | 44.8% | 44.6% | 11.3% | 11.1% | none in frame | 2.0 m / 2.1 m / 2.3 m |
| maca05 | 0.1% | 0.1% | 0.1% | 0.1% | 0.1% (of 0.0%) | 0.0 m / 0.0 m / 0.5 m |

- maca00: the 9.5% lost is all on raised banks and hills (median 1.4 m above the walk floor); lake ice at floor height keeps 97%.
- maca02: lost 1.7% are floe faces; floor-height ice keeps 98%.
- maca04: the census frame is an overhead cutscene under a grey fade; loss = gain (11.3/11.1) is frame noise, not the rule.
- maca05: losses are a 1-2 px rim on cliff tops.
- Owner camera (maca00, r8 -> r9): deep 15.6% -> 13.5%; far-lake band (rows 30-50%) keeps 99.3%; the ridge band 3.1% -> 1.2%.
- Sloped shore ice (tilt > 10 deg within 40 px of snow) keeps 59-98% per room; the owner-camera shore window (0,301)
  keeps 82% of it and 99% of all cracks: sheets/shore-owner-r9.jpg (3x crops; only a steep floe face loses).
