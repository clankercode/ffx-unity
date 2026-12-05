# Performance: what a game update costs

FFXU shows only the game updates the core hands it. When the game's main thread takes longer than the game's 33 ms
frame, `Sg_FrameSync` folds several logic ticks into one update (or, where `Sg_CanSpeedUp` refuses, lets game time fall
behind), and the frames in between never exist to draw. This page is how that cost is measured and what lane N3
(`host-cost`, 2026-12-05) found and changed.

## How to measure

`--selftest-host-cost=PLAN` (`Runtime/SelfTests/HostCostTest.cs`) runs one measurement per entry of PLAN, each
`save[b]@speed`: a developer save, `b` for a fresh battle there (`--host-cost-battle=FIELD,GROUP,FORMATION`, default `3,0,0`, fought by
the game's auto-battle), at a game speed, for `--host-cost-seconds` (default 6). It implies `--host-cost`, which sets
`FFXU_HOST_COST=1` before the boot:

- the native side (`native/ffx-unity-core/src/host_cost.rs`) times the parts of each frame of `Game_Main`'s loop on the
  main thread: `PApplication::frame` (`frame`), `FFXApplication_animate` (`animate`: the host's boundary, FFXU's
  observers, then the update), `updateFFX` (`update`: the game's update), `FFXApplication_render` (`render`: the game's
  draw recording) and `PRenderer::flip` (`flip`), the time outside the frame (the limiter's sleep), the main thread's
  CPU, and `Sg_CanSpeedUp`'s answers;
- ffx-host's own sampler runs on the main thread (`FFX_HOST_SAMPLE`, its files under the run's data folder,
  `host-cost/samples.<entry>.{entries,pc,cpu}.tsv`): host entries every 1 ms of wall time, CPU addresses every 1 ms of
  CPU time. `upstream/ffx-rust/tools/host-profile.py` names the addresses (point its rows at a local copy of the
  plug-in).

Each entry logs one line, `ffx selftest host-cost: ...`, with the host's `update_ms` (mean, and p95 over the frames that
ran one update), updates and ticks per second, and the parts above. `--host-hitch-ms=N` adds the host's hitch lines
(updates over N ms with where the main thread was). Run it on test-box with `--exclusive` for any figure you cite:

```bash
tools/test-box.sh (not published) run --exclusive --timeout 290 -- --devsave=1 --language=en --assume-focus --selftest-timeout=270 \
  --selftest-host-cost=1@1,15@1,7@1,7b@1,7b@4 --host-cost-seconds=6 --host-hitch-ms=40
tools/test-box.sh (not published) fetch STAMP/data/host-cost
```

## What a frame cost (before N3)

test-box, exclusive, stamp `20261205-103755-2851910`. GPU during the run: others 3.0% on average, 4.1% at most; shader
clock 800 MHz; box CPU busy 29% on average, 47% at most. Per frame of the main loop, ms:

| Scene | frame | update | render | updates/s | ticks/s | ticks/update | `Sg_CanSpeedUp` yes/no |
|---|---|---|---|---|---|---|---|
| Save 1, Baaj, ×1 | 86.0 | 31.5 | 53.7 (62%) | 11.7 | 30.2 | 2.59 | 70/0 |
| Save 15, Kilika's woods, ×1 | 46.3 | 14.8 | 31.0 (67%) | 21.7 | 22.6 | 1.05 | 16/114 |
| Save 7, Besaid, ×1 | 34.1 | 11.7 | 21.9 (64%) | 29.3 | 29.8 | 1.02 | 165/0 |
| Save 7, battle, ×1 | 31.2 | 14.0 | 16.7 (53%) | 29.5 | 30.3 | 1.03 | 173/0 |
| Save 7, battle, ×4 | 15.7 | 8.1 | 6.8 | 64.6 | 90.5 | 1.40 | 18/370 |

The flip (0.01 ms), the time outside the frame (about 0) and FFXU's observers (`animate` less `update`, about 0.3 ms)
are not the cost. The game's **render pass** is: more than half of every field frame, more than the update itself, and
FFXU never shows it. FFXU runs ffx-host on the null graphics back end; Unity draws the world from the snapshots.

Where the render went (the sampler, inclusive share of a frame):

- Kilika: `PRenderer::renderWorldCulledSorted` 53.9% (its visibility jobs, sort and `renderMeshInstanceList` 50%,
  `PMeshInstance_computeJointMatrix` 16.9%); `updateFFX` 31.8%; `PhyreScene_DrawMostVFX` 6.6%.
- Baaj: `PhyreScene_DrawMostVFX` 42.5% (the effects drawn; the host's effect capture reads them at its entry);
  `renderMeshInstance` over all passes 50.7%; `updateFFX` 36.6%; the world 17%.

The CPU samples have no hot spot: the arena's reads and writes, `Exec::call` and the ports' dispatch are about 40% of
the main thread. That is the cost of running the game's code as ports, so the lever is less work, not faster work.

**Kilika at 21 ticks a second.** Its frame took 46 ms, past the 33 ms frame, and `Sg_CanSpeedUp` answers no on that map
(114 of 130 updates), so `Sg_FrameSync` holds one tick per update and game time falls behind (0.7× real time).
Besaid's frame was 34 ms, about at the limit, and there `Sg_CanSpeedUp` says yes, so it keeps 30 ticks a second.

**The battle's ×4 spikes.** At ×4 the slow updates come in runs: updates 777 to 800 took 80 to 106 ms each. The hitch
sampler puts them in the game's own update (the effects' particles `pppDrawShapeCamera*`, `Ch_CalcMiddle`'s jobs, the
battle's effects), each folding about five ticks: once one frame runs long, the next update has more ticks to run, which
makes it long again, until `Sg_CanSpeedUp` refuses (370 of 388 updates). A cheaper frame shortens these runs.

## What N3 changed: the game's world draw is skipped

`native/ffx-unity-core/src/world_skip.rs` chains `renderWorldCulledSorted` (`0x009f3c30`) and returns its only result,
0, without drawing. `PhyreScene_Draw3DWorld` around it still runs, so the camera's view matrices update as before. The
call writes only the renderer's state (its preprocess ring, taken and given back within the call; the visibility jobs,
freed within the call; command buffers; each drawn instance's skin buffers and `+0x80`; and, for a cloth character,
`ClothInstancingDynamicMesh`'s submit into the renderer's staging copy, which only the render thread's stage reads: the
simulation and the cloth capture read the live buffer). Nothing FFXU reads comes from
it: the snapshot's bones are the game's element records (`ffx_state`), the effect capture runs in
`PhyreScene_DrawMostVFX`, and the cloth capture in `graphicCharacterInstanceSetClothVertexBuffers`, both outside it.
`--game-world-render` (`FFXU_GAME_WORLD_RENDER=1`) keeps the game's draw, for an A/B.

After, same plan, stamp `20261205-104355-3017089`. GPU during the run: others 3.0% on average, 3.8% at most; shader
clock 800 MHz; box CPU busy 23% on average, 28% at most.

| Scene | frame ms | render ms | update_ms mean / p95 | updates/s | ticks/s | ticks/update |
|---|---|---|---|---|---|---|
| Baaj ×1 | 86.0 → 58.6 | 53.7 → 35.4 | 31.6 / 37.8 → 22.6 / 34.8 | 11.7 → 17.2 | 30.2 → 29.6 | 2.59 → 1.73 |
| Kilika ×1 | 46.3 → 25.3 | 31.0 → 10.0 | 14.9 / 19.4 → 14.9 / 18.4 | 21.7 → **30.0** | 22.6 → **30.0** | 1.05 → 1.00 |
| Besaid ×1 | 34.1 → 21.0 | 21.9 → 7.1 | 11.8 / 13.8 → 13.5 / 18.3 | 29.3 → 30.0 | 29.8 → 30.1 | 1.02 → 1.01 |
| Battle ×1 | 31.2 → 21.4 | 16.7 → 5.7 | 14.1 / 18.7 → 15.1 / 20.6 | 29.5 → 30.0 | 30.3 → 30.1 | 1.03 → 1.01 |
| Battle ×4 | 15.7 → 14.7 | 6.8 → 6.4 | 8.2 / 21.1 → 7.8 / 9.2 | 64.6 → 68.9 | 90.5 → 92.9 | 1.40 → 1.35 |

`update_ms` here is the host's (`FFXApplication_animate`, which includes the boundary); it is the game's own update,
which the skip does not touch. Per tick it did not fall: at ×1 it rose 5-15% (Baaj 12.2 → 13.1 ms a tick, Besaid 11.5
→ 13.3, the battle 13.6 → 15.0; one 6 s window each, not investigated). What changed is the frame around it: Kilika's
woods now run at full game speed, one tick an update, and every field and battle frame at ×1 leaves room in the 33 ms.
Baaj still folds ticks (1.73 an update): its frame is still 58.6 ms, mostly the effects (next section) and its update.

The battle at ×4 did **not** improve: its p95 fell (21.1 → 9.2 ms) only because the slow run fell differently in the
6 s window. Both runs have one run of slow updates in the game's own update (before: updates 776-811, 24 over 60 ms;
after: 850-874, 24 over 60 ms; `update_max` 97.9 → 99.7 ms). The skip saves about 0.4 ms of render a frame there.

The 3-save sweep (`tools/test-box.sh (not published) sweep 7 15 27`) passes with every checkpoint exact (7: 9.282, 15: 6.904, 27: 6.668
mean difference, within the 12/255 tolerance and within the ranges earlier lanes measured for the same saves).

## What is left

- **The effects' draw (Baaj).** `PhyreScene_DrawMostVFX` is 42% of a Baaj frame. The host reads its effect capture at
  the entry; the rest draws each effect mesh (`renderMeshInstance`), which goes nowhere. It cannot simply be skipped:
  its draw events (`PhyreScene_processVFXDrawEvent`) run the effects' own callbacks between the meshes, which build
  geometry other passes and FFXU's hooks read. Skipping only its `renderMeshInstance` calls for the VFX meshes (after
  the capture) is the next candidate; it needs its own check that no later pass reads what those draws write.
- **The game's update** (`updateFFX`, 30-37% of a frame) is the game's own logic, run as ports; the CPU profile shows
  the executor's floor (arena access and dispatch), not one function. Faster ports are ffx-rust's work.
- **`Sg_CanSpeedUp`** refuses catch-up on some maps (Kilika's woods) by design: there a frame over 33 ms always slows
  the game, so those maps need the frame under 33 ms, which they now have.
