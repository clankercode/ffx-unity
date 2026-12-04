# Screen passes: the game's own full-screen effects (lane B23)

Full-screen passes that the game's state drives, drawn on the world camera through `LookPasses`.

## The flashback ("dream") filter

The game draws a filter over flashbacks on its dream maps (0x86, 0xa5 = 165 Baaj's fire, 0xbf, 0xf9, 0xfc,
0x129, 0x187). `graphicDrawDream` (0x0063df70) runs only while `g_DreamPhase` (0x012fb8f4) is 5. It draws four
UI quads: a tiled grain (`Noise.dds`, grey 0xbe), a flat sepia quad (0xba 0x9e 0x55), a vignette
(`Vignette.dds`, grey 0x80) and, every third frame, three dirt sparks. Their alphas are 0x1e, 0x5a, 0xc8 and
0x6e, each times 1 minus the fade (f32 0x012ffaf4). While the game is paused it redraws the four records it saved.
The map is ff33's: `research/ffx/2026-12-02-widerscreen-step4.md`.

| Part | File | What it does |
| --- | --- | --- |
| Capture | `native/ffx-unity-core/src/dream.rs` | Chained hooks on `graphicDrawDream` and `graphicDrawUIElement` note every quad the game draws inside the dream call (before the game's remap: PS2 units, 512 x 416), with the phase, fade, pause and map. Filed per update at the snapshot boundary; the last four updates are kept. Reads only. |
| ABI | `native/include/ffx_unity_screen.h` | `ffxu_dream_filter(g, update, out)`: the "DRMF" encoding. |
| Decode | `DreamFilter.cs` | The encoding as quads; `Place` maps a quad onto the window. |
| Runtime | `ScreenPassesRuntime.cs` | Reads the filter for each decoded update. Under Classic it loads the game's textures from the player's install (never copied into the repo) and adds the pass while the game draws the filter. |
| Pass | `DreamPass.cs`, `Resources/FFXUDreamFilter.shader` | One draw after the game's screen fades and filters, in gamma space. |
| Check | `DreamSelfTest.cs` | `--selftest-dream` (below). |

**Classic** draws the game's quads in the game's order, with the game's menu shader arithmetic. Textured
(`MenuDefaultShader`): `c = 2 x texel x vertex colour`, output `(c.rgb x c.a, c.a)`. Untextured
(`MenuDefaultShaderNT`): `(v.rgb x v.a, v.a)`. Both go into an 8-bit target with blend `ONE, INV_SRC_ALPHA`;
each output is clamped first. (Translated from the shaders in the player's archive with ffx-rust's `ffx-dxbc`.)

**Remastered** is FFXU's own: a photographic sepia (an umber-to-paper-white map with a gentle S-curve), a fine
grain that changes 12 times a second and is strongest in the mid-tones, and a soft round vignette. It fades with
the game's own fade.

**Any aspect.** At 16:9 every quad lands where the game puts it. At other aspects the full-screen layers
stretch over the whole window (ff33's rule: the filter covers 100% of the target). The sparks keep their 16:9
shape, sized by the window's height, at their places stretched across the width.

**Look switch.** The pass follows `--look=classic`. `--dream-look=classic|remastered` overrides it for a run.

## The check

```sh
tools/test-box.sh (not published) run --timeout 300 -- --devsave=2 --dream-walk=7.06,-2.24 --dream-face=0.288,0.079 \
    --selftest-dream --dream-shots=.scratch/dream --dream-bench=.scratch/dream/bench.json
```

Developer save 2 is Baaj's room 63 before the flashback. The core refuses map jumps, so the check starts the
flashback as a player does: it walks to the fire pit (`--dream-walk`, the game's field units, over the walk
mesh) and examines it (`--dream-face`). It then confirms the game's messages until the game draws its dream
(about 45 s later, in room 165). It fails in these cases:
- the player stops getting nearer the marker, or the examine never starts the event;
- the game is stuck (no new update for 5 s);
- the time runs out;
- the game's grain, sepia or vignette is missing from what it drew;
- FFXU draws no dream layer within 5 s under either look;
- the picture does not change, or does not warm, with the filter;
- the filter stops while the game is held.

`--dream-shots` writes `dream-off.png`, `dream-classic.png` and `dream-remastered.png` of one held frame.
`--dream-bench` writes each look's GPU time against no filter, with the game held.
