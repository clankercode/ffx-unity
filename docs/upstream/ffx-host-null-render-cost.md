# On the null graphics back end, the game's render pass still costs more than its update

Observed with ffx-rust `0bdfabe4`, embedded in FFXU on the real clock, null graphics back end (test-box, 2026-12-05, lane
N3). Method and figures: `docs/performance.md`.

**What it costs.** A frontend that draws the game itself (FFXU, gd-ffx) runs ffx-host with `gfx::Null`: the draws the
game records go nowhere. Yet the game's main thread still runs the whole render pass every frame
(`FFXApplication_render` `0x0042f930` → `PhyreScene_render` `0x00668930`), and it is the largest part of a frame: 62%
of a Baaj frame (53.7 of 86.0 ms), 67% in Kilika's woods (31.0 of 46.3 ms), 64% in Besaid, 53% in a battle, more than
the game's update (`updateFFX`) in each. In Kilika's woods that pushes the frame past 33 ms, and `Sg_CanSpeedUp`
refuses catch-up there, so the game runs at about 0.7× real time.

**Where.** The host's sampler (`FFX_HOST_SAMPLE`, main thread), inclusive share of a frame:

- `PRenderer::renderWorldCulledSorted` (`0x009f3c30`): 53.9% in Kilika's woods. The visibility jobs, the merge and
  `renderMeshInstanceList`, whose `renderMeshInstance` computes each instance's joint matrices
  (`PMeshInstance_computeJointMatrix` 16.9%), its skin and parameter buffers and its draw commands.
- `PhyreScene_DrawMostVFX` (`0x00650670`): 42.5% in Baaj. The effects' meshes drawn, interleaved with their draw events.

The CPU samples show no single hot function: arena reads and writes, `Exec::call` and port dispatch are about 40% of the
main thread. Less work is the lever.

**What FFXU does (no host patch).** FFXU chains `renderWorldCulledSorted` and returns 0 without drawing
(`native/ffx-unity-core/src/world_skip.rs`). Nothing the game's logic or the frontend reads comes from it: the
snapshot's bones are the element records, the effect capture is in `DrawMostVFX` and the cloth capture in
`graphicCharacterInstanceSetClothVertexBuffers`. Kilika's woods went from 21.7 to 30.0 updates a second, a Baaj frame
from 86 to 59 ms; the 3-save sweep matches exactly.

**Suggested upstream change (for the owner to choose):** an `Options` switch (or a property of the null back end) for
"no frame is shown", under which ffx-host skips the parts of the render pass whose only product is draw commands:

- `renderWorldCulledSorted` (as FFXU does now; `PhyreScene_Draw3DWorld`'s camera update kept);
- in `DrawMostVFX`, each VFX mesh's `renderMeshInstance` (after the effect capture's read), keeping the draw events,
  which run the effects' own callbacks;
- likely others measured smaller here (the UI and post passes), each to be checked the same way.

The default stays as now; gd-ffx and FFXU would turn it on. Measured in FFXU behind its own flag (`--skip-vfx-draw`):
skipping the effect meshes' `renderMeshInstance` takes a Baaj frame from 59 to 31 ms (36 to 13 ms of render), 17 to 29
updates a second, one tick an update; elsewhere it saves up to 2.5 ms of render. Its audit is identical in Baaj and two
attack-only battles.

**A second finding: a spell is not deterministic under the harness's lockstep.** In Kilika's woods battle 10,0,1
(save 15), from the frame magic `0x4e` starts, two runs with the same seed, lockstep on and nothing skipped differ in
one character (`c002`, slot 2): its bone matrices in the snapshot by up to 4e-4 and its cloth capture, on 77 and 109 of
300 updates. Everything else, including the effect capture, is identical. The seeded jobs and the cloth order
(`docs/host.md`, "The cloth race") cover the field and attack-only battles, but something in this spell's path still
depends on thread timing. Worth finding upstream: it is what keeps the effect-draw skip from being proven exact there.
