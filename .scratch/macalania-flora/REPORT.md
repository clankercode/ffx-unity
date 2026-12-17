ready 448656d76

## Round 4 (lead look on round 3: flat, dark, untextured; vines gone)
- **Textured.** Each piece (cover, spray, flower, shard) wears a window cut from the room's own crystal/leaf
  textures (`TextureWindows`, up to 6 per texture). Cut-out texels take the texture's mean colour, so no face is
  left flat. Every palette colour is textured (12/12, 10/10 and 9/9 rooms).
- **Lit like the room's crystal.** Light is the ground's baked colour, raised toward the light baked into the
  room's crystal cards (`Lift`: leaves 0.7, shards 0.3).
  - Leaves, sprays and flowers tone against their texture's mean, so the lit windows glow.
  - Shards tone against the windows they wear, so they average out to their ground.
- **Vines back** as thin crystal strands with the room's texture and tint.
- **More at the sides and in the distance**, still off the path: 10.5-12k → 14.2-15.7k pieces per room.

The tone took three builds. In mcfr12, changed pixels measured r4 1.98× as bright as before (lamps), r4b 0.70×
(black blades) and r4c 1.28×.

## Rooms (r4c; brightness of changed pixels after / before)
| Room | Pixels changed | Brightness |
|---|---|---|
| mcfr00 | 1.3% | 0.88× |
| mcfr00, owner camera | 7.0% (vines) | 1.27× |
| mcfr03 | 0.6% | 1.11× |
| mcfr04 | 2.9% | 0.75× |
| mcfr12 | 2.4% | 1.28× |
| mcfr13 | 6.6% (Kilika leaves gone) | 0.70× |

Kilika klyt01 is unchanged: still 36,676 blades, no Macalania pieces, 1.01× (run noise).

## Cost (x-left, exclusive; before = `+detail`, after = `+crystal`)
| Room | GPU | Main-thread work | Render thread | Set's own GPU |
|---|---|---|---|---|
| mcfr00 (densest) | 2.451 → 2.660 ms | 2.14 → 2.26 ms | 0.96 → 1.05 ms | +0.230 ms |
| mcfr03 | 2.364 → 2.575 ms | 2.01 → 2.08 ms | 1.04 → 1.19 ms | +0.217 ms |

Within the +1.0 ms target. The worker takes 61-247 ms per room, off the main thread.

## Pictures
http://x-boss:10435/ffxu/macalania-flora/index.html. Round 4 is first, with its cost table; the page is listed
in galleries.html. Shots: `runs/r4c-*`. Composites: `view/r4c-*`.

## Open
- mcfr04: the shards behind the save sphere are darker than the glowing ground behind them (0.75×), so a
  comparison with Classic can still pick them out.
- mcfr00: the sprays in front of the sphere's glow read dark, as Classic's roots do there.

## Tests
- Compile OK.
- The lane filter passes 221/221 on the merged tree.
- RealDataIsolation teardown: inconclusive, because the owner's live player was writing the real data folder.
