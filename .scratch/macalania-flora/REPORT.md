ready 448656d76

## Round 4 (lead look on round 3: flat, dark, untextured; vines gone)
- **Textured.** Every piece wears a window cut from the room's own crystal/leaf textures (`TextureWindows`);
  cut-out texels take the mean, so no face is flat. All palette colours textured (12/12, 10/10, 9/9).
- **Lit like the room's crystal.** Ground light raised toward the room's crystal-card light (`Lift`: leaves 0.7,
  shards 0.3). Leaves tone against their texture's mean (lit windows glow); shards against their own windows.
- **Vines back** as thin crystal strands with the room's texture and tint.
- **More at the sides and in the distance**, still off the path: 10.5-12k → 14.2-15.7k pieces per room.

Tone took three builds; mcfr12 changed-pixel brightness: r4 1.98× (lamps), r4b 0.70× (black blades), r4c 1.28×.

## Rooms (r4c; brightness of changed pixels after / before)
| Room | Pixels changed | Brightness |
|---|---|---|
| mcfr00 | 1.3% | 0.88× |
| mcfr00, owner camera | 7.0% (vines) | 1.27× |
| mcfr03 | 0.6% | 1.11× |
| mcfr04 | 2.9% | 0.75× |
| mcfr12 | 2.4% | 1.28× |
| mcfr13 | 6.6% (Kilika leaves gone) | 0.70× |

Kilika klyt01 unchanged: 36,676 blades, no Macalania pieces, 1.01× (run noise).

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
- mcfr04: shards behind the save sphere are darker than the glowing ground (0.75×); findable next to Classic.
- mcfr00: sprays in front of the sphere's glow read dark, as Classic's roots do there.

## Tests
Compile OK; lane filter 221/221 on the merged tree (RealDataIsolation teardown inconclusive: owner's live player).
