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
tools/test-box.sh (not published) run --headless --timeout 300 -- --loadpack=PACK --loadpack-book=classic --language=en \
    --dream-walk=7.06,-2.24 --dream-face=0.288,0.079 --selftest-dream --dream-shots=DIR --dream-bench=FILE
```

The core refuses map jumps, so the check starts the flashback as a player does: from Baaj's room 63 it walks to
the fire pit (`--dream-walk`, the game's field units, over the walk mesh) and examines it (`--dream-face`). Room
63's script (worker 31 in `bjyt0400`) starts the flashback only when the save bytes at storage 0 offsets 0x180
and 0x181 (file 0x3ac/0x3ad) are both 1. Those are the two items found in the neighbouring rooms. Developer save 2
(story 52) has neither, so its examine only prints the pit's line. The pack is a scratch copy of the owner's
room-63 save with the story set back to 52 and the CRC rewritten; it is never committed.

The check then confirms the game's messages until the game draws its dream (about 45 s later, in room 165). It
fails in these cases:
- the player stops getting nearer the marker, or the examine never starts the event;
- the game is stuck (no new update for 5 s);
- the time runs out;
- the game's grain, sepia or vignette is missing from what it drew;
- FFXU draws no dream layer within 5 s under either look;
- the picture does not change, or does not warm, with the filter;
- the filter stops while the game is held.

`--dream-shots` writes `dream-off.png`, `dream-classic.png` and `dream-remastered.png` of one held frame.
`--dream-bench` writes each look's GPU time against no filter, with the game held. `--screen-bench` (below) measures
the same on any field, from a stand-in of the game's state.

## The battle-entry transition

A random encounter breaks the last field frame into glass that falls away (`opu_encount` ops 8-11:
`opus_encount4_init` 0x007f8930, `opus_encount4_calc` 0x007f8570, the draw steps 0x007f75e0/0x007f7a40). The
game draws it through the `BrokenScreenEffect` singleton (0x00cdec98):
- `captureFrame` (0x006d4e20) grabs the frame;
- `render` (0x006d5680) draws the frame quad, darkened by the opacity `+8`, and each piece's two halves: the first
  textured with the frame, the second lit;
- byte `+5` arms a draw, and `+6` makes it one draw per arming once fewer than 101 pieces remain;
- the opacity is `(n - 60) / 46` with `n` pieces alive;
- each half is drawn with its vertex colours times a colour `setColour` leaves at the half's `+0x30` (alpha
  `1.25 - (1 - opacity)^2`, at most 1, so 0.25 at opacity 0). The game's pixel shaders (PhyreBrokenScreen,
  translated with ffx-rust's `ffx-dxbc`) output `saturate(float4(frame, 1) * vertex * colour)` for the first half and
  `saturate(vertex * colour)` for the second; the vertex shader passes the position through as `(x, y, z, 1)`.
  A finished piece keeps flying past the screen (up to 3.5 screen widths) with vertex alpha 0, so the game shows
  nothing of it, and neither does FFXU: it draws the same product (`BattleShatter.Shade`). Before this, FFXU took the
  alpha from the opacity alone and smeared the glass over the whole screen for half a second (measured 2026-12-05).

ffx-rust's map: `ffx-glue-other` `h4_k3::broken_render`, `ffx-vfx` `opus.rs` and `wp5g_encount.rs`. ff33's:
`research/ffx/2026-11-28-battle-intro-shatter.md`.

| Part | File | What it does |
| --- | --- | --- |
| Capture | `native/ffx-unity-core/src/shatter.rs` | Chained hooks on `render` (thiscall; read after the game's own call, when `+0x75` says it drew), `captureFrame`, and the glass's set-up (`graphicBrokenScreenInitializeBlockDataWithGivenBuffer` 0x00639470, from `opus_encount4_init`). Notes each piece's halves (vertex count, matrix, positions, UVs, colours), the flags and opacity, and at each update boundary the battle status and pause. Reads only. |
| ABI | `native/include/ffx_unity_screen.h` | `ffxu_battle_shatter(g, update, out)`: the "BRKS" encoding. |
| Decode | `BattleShatter.cs` | The pieces, and the game's triangle lists for 6- and 8-vertex shapes. |
| Copy | `ShatterCopy.cs` | When FFXU copies its picture for the glass (below). |
| Pass | `ShatterPass.cs`, `Resources/FFXUBattleShatter.shader` | Copies FFXU's picture when `ShatterCopy` says so, then draws the pieces over it where the game put them this update, so the pieces move at the game's pace. |
| Check | `ShatterSelfTest.cs` | `--selftest-shatter --battle=F,G,N`: fails when the battle starts with no transition frames, FFXU draws none, the pieces never fall, the glass was not copied in the two updates before the first piece, or no update comes for 5 s. `--shatter-trace=FILE` writes the raw state per update. |
| Cost | `ScreenBench.cs` | `--screen-bench=FILE` on any field (below). |

### The glass

The game grabs its frame on the update it first draws the pieces. By then FFXU already draws the battle, so a copy
taken then is black. Nothing warns FFXU an update earlier. Traced at every update boundary on test-box (2026-12-05,
three battle starts):
- the glass's set-up runs in the update of the first piece (once per piece);
- the battle request byte `g_BtlExe` (0x0112a8e2) reads 0 at every boundary, even after FFXU asked: the request
  is written, the battle loaded and the byte cleared inside one update, as ff33 found for scripted battles
  (`research/ffx/2026-11-28-battle-request-byte.md`);
- the battle status reads 0 until the first piece's update.

So FFXU copies every field frame, scaled to the game's own glass: its render target for the pieces is 1280×720 at
every window size measured (1280×720 and 1861×1024 windows), so the copy is that size (the picture's aspect kept), or
the picture's own size when smaller. The pieces sample nothing finer in the game.
`--shatter-copy=full` copies at the picture's size (the first fix) and `--shatter-copy=off` never copies (the glass
is then black); both are for the cost run. A copy taken more than 30 updates before the first piece (a battle that
starts from a cutscene, another game) is not drawn: the battle shows instead of an old picture.

The game's glass UVs run a little wider than its pieces' places: at rest `u = 0.5 + 0.566 x`, `v = 0.5 + 0.424 y`
(clip space, at every window size measured), not `0.5 + p / 2`. Drawn as they are, the edge pieces sampled past the
copy and the clamp smeared its border column into a strip, and the whole glass jumped (0.88 times across, 1.18 times
up) on the first frame. The pass reads the slope from the first update's pieces (`BattleShatter.UvSlope`) and scales
the UVs about the middle so the resting glass is the field where it was.

### The cost run

```sh
tools/test-box.sh (not published) run --exclusive --timeout 240 --size 1920x1080 -- --devsave=7 --language=en --assume-focus \
    --screen-bench=FILE
```

On a held field with vsync off it times, against nothing: the field copy at the glass's size and at full size, the
flashback filter in each look (a stand-in of the game's state: its three full-screen layers as it drew them at full
strength in room 165), and eight copies a frame of a 3840×2160 picture in the camera's colour format, to 1280×720 and
at full size. The last two give one copy's own cost at 4K, which test-box's 1920×1080 screen cannot open as a window. It
fails when no GPU time is read, the game's dream textures do not read, or the field is never copied.

## The story battles' entry swirl (lane B512)

A battle whose party already stands where the fight starts (the encounter kind the field script hands
`MsBattleLabelExe`, 1-3: Sin's fins, the story bosses) does not break the screen: it swirls. `MsBtlEncountEffect`
(`0x007829b0`) starts part 1 of the encounter effect (3 under water), unit 9 of `et_ffx` (id `0xa00`), whose
`opu_encount` ops 12 and 13 do it: `opus_encount5_make` (`0x007f9280`) holds the battle's read for 90 updates
(`g_BtlReadHold` `0x0112ca64`), asks for the radial blur (`graphicActivateRadialBlur` `0x00639140`: in the HD game
the `BlurEffect`) and makes 0x740 two-vertex lines from the screen's middle to its border, 1/512 apart round the ring;
`opus_encount5_draw` (`0x007f8e80`) draws them every update: two vertices each, the screen's middle and the line's end on
the ring, where the make put them; its fade byte is its brightness, times the depths `near` and `far` at the two. The head
and the fade move texture coordinates only (`ffx-glue-other`'s `l8_vfx.rs`: the end's towards the middle's). The packet
blends as the PS2's `ALPHA` has it (`0x64a21a00`: the line's colour by its
alpha over the picture, never added: 0x740 lines over one pixel would white it out), and its vertex bytes are the PS2's
fixed point (`0x80` its 1.0: white). The HD `BlurEffect` (`BlurEffect_update` `0x006c3d40`, time +0.098 an update) blends
two accumulators with weights capped at 0.99 and resamples them zoomed about the middle; from its time 5 to 9 its
composite (`OutputScale` w = 1 - (t - 5) x 0.25) gives the picture back. Its shaders are not in the dump: FFXU's
`FFXUBattleEntry.shader` is the model its state implies (a zoom blur with a memory), not a translation.

**The white stage.** The lines meet at the middle, so there they stack to white; at the rim each pixel has one line, as
bright as `far` has it. One entry's updates (test-box, 2026-12-18): `far` rises 0 to 1 over updates 71-104, holds 1 to 132
and falls to 0 by 168: 41 updates at 0.94 or more (0.68 s at 60 a second), 65 at 0.5 or more, 96 with any line. Until
2026-12-18 FFXU moved each line's end back by its fade, as the game moves a texture coordinate: up to a third of every
line was missing, each by its own fade (steps 0.0021-0.0028), so the white came out a panel inset 128-176 px of the
half-window's 930 with a jagged edge and the battle showing round it. FFXU's lines are flat coloured: whatever the game's
line shader samples by those coordinates is not reproduced.

| Part | File | What it does |
| --- | --- | --- |
| Capture | `native/ffx-unity-core/src/entry.rs` | Chained hooks on `opu_encount` (the ops), `op_et_encount_effect_on` (the part), `opus_encount5_draw` (each line's start, end, head, fade and fade byte, read in one block) and `BlurEffect_update` (its time, weights, zooms). Nothing is written to the game, bar the checks' `--battle-entry=KIND`. |
| ABI | `native/include/ffx_unity_screen.h` | `ffxu_battle_entry(g, update, out)`: the "BENL" encoding (26 words, then 9 a line). |
| Decode | `BattleEntry.cs` | The lines, the read hold and the blur as of an update; the line quads on a window. |
| Pass | `EntryPass.cs`, `Resources/FFXUBattleEntry.shader` | While the game draws the entry: this frame's picture at half (Remastered) or a quarter (Classic) size, the blur stepped once for each of the game's updates in the frame (their pace an average that rides out a load's hitch), the trail over the picture by the game's share, and the lines over it, blended as the game's packet blends them. The trail starts on the shatter's glass (the field the player saw). Each draw sets its textures and numbers on the command buffer, as the Blitter does: set on the shared material they did not reach each draw (the probe read the trail drawing garbage into itself). |
| Check | `EntrySelfTest.cs` | `--selftest-entry --battle=8,0,4 --battle-entry=1 --devsave=7`: fails when no swirl is drawn, FFXU draws none, the lines never light, the game's blur is never on, or the start is not the field's last copy. `--entry-trace=FILE` (the decoded state an update), `--entry-shots=DIR` (a picture a frame; the battle is asked for once the field shows a picture, as a room just entered stands under its cover for a second), `--entry-probe` (the pass's buffers read back a frame: fails when the trail, while it covers the picture, is not a picture; it costs frame rate, so never in a cost run). |

Classic draws the game's line primitive (one of its 512 pixels across its 16:9 picture, hard edged) and a quarter-size
trail; Remastered thin soft lines stretched over the window and a half-size trail. `--no-battle-entry` draws none.
Nothing runs in C# but rendering: the effect has no mod-facing state, so nothing was added to the Lua API.
