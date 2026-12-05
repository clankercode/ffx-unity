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

**Repeated** (test-box, exclusive, about 90 minutes later; the same 6 s windows): after again on all five (stamp
`20261205-120949-1326597`; GPU during the run: others 3.1% on average, 3.7% at most, shader clock 800 MHz; box CPU busy
23% on average, 28% at most), then before and after once more on Besaid and the battle (stamps
`20261205-121415-1450371` and `20261205-122023-1628158`; GPU: others 3.0% on average, 3.8% at most in both; box CPU busy
21% on average, 29% and 28% at most; their second ×4 battle, a repeat in the same run, did not start and is not counted).

| Scene | frame ms | render ms | update_ms mean / p95 | updates/s | ticks/update | `Sg_CanSpeedUp` yes/no |
|---|---|---|---|---|---|---|
| Baaj ×1, after | 59.1 | 36.1 | 22.5 / 33.4 | 17.0 | 1.75 | 101/0 |
| Kilika ×1, after | 25.5 | 10.1 | 14.9 / 17.6 | 30.0 | 1.00 | 4/173 |
| Besaid ×1, before → after | 34.1 → 21.1 | 21.9 → 7.2 | 11.9 / 13.6 → 13.4 / 18.9 | 29.3 → 30.0 | 1.02 → 1.00 | 162/0 → 180/0 |
| Battle ×1, before → after | 30.5 → 21.8 | 16.1 → 5.8 | 14.0 / 19.0 → 15.4 / 19.6 | 29.5 → 30.0 | 1.03 → 1.01 | 174/0 → 180/0 |
| Battle ×4, before → after | 15.7 → 14.3 | 6.6 → 6.2 | 8.6 / 40.9 → 7.6 / 8.6 | 64.4 → 69.8 | 1.40 → 1.35 | 18/369 → 17/402 |

The first pair holds: Kilika's woods at 30 updates and 30 ticks a second (`Sg_CanSpeedUp` still says no there, and no
longer has to), Besaid's and the battle's frames 9-13 ms shorter. The game's update per tick is a little slower with
the skip at ×1 (Besaid 11.6 → 13.3 ms a tick, the battle 13.5 → 15.2; not explained; the update itself is unchanged, see
the proof below) and a little faster at ×4 (6.1 → 5.6 ms). At ×4 the battle's `update_max` is 106.9 → 102.8 ms: its
slow run of updates is the game's own update in both, and the p95 again only says where in the window it fell.

The 3-save sweep (`tools/test-box.sh (not published) sweep 7 15 27`) passes with every checkpoint exact (7: 9.282, 15: 6.904, 27: 6.668
mean difference, within the 12/255 tolerance and within the ranges earlier lanes measured for the same saves). The wider
set passes too, every checkpoint exact: 1: 6.49, 18: 7.61, 22: 10.15, 45: 9.19, 53: 14.81 (53 is one of the sweep's
noisy saves, below the 15.5-17.9 earlier lanes measured on it).

## The proof that the skip changes nothing the game or FFXU reads

**The audit** (`native/ffx-unity-core/src/world_audit.rs`, run by the `#[ignore]`d
`native/ffx-unity-core/tests/world_skip_audit.rs`; nothing of it runs without `FFXU_AUDIT`). The core runs headless
(no window, no audio device) on ffx-host's virtual clock, with a fixed random seed and ffx-rust's lockstep
(`FFX_HARNESS`: its seeded character jobs and cloth order), and is driven by update count alone: the developer save at
update 60, then the scene's keys or battle at fixed updates. From update 400, at each of 300 updates' boundaries, it
writes the CRC-32 of everything FFXU publishes for that update (the snapshot's encoding with every actor's bones and
face elements, the effect capture, the cloth capture, the texture animations, the hidden parts, the flashback filter,
the battle shatter, the effect owners, the battle view) and of every mapped arena region but the threads' stacks,
1 MB at a time. Three runs per scene: the draw kept (twice, for the noise) and the draw skipped from update 400
(`FFXU_AUDIT_SKIP_FROM`, so both have the same heap layout until the window). Built on this machine
(`cargo test --no-run`), run on test-box against its read-only game folder, one process per run, 410-565 MB of memory
each.

| Scene | Updates | What happens | Published, skip vs kept | Ticks |
|---|---|---|---|---|
| Save 1, Baaj (bjyt02) | 400-699 | the scene plays itself | identical, all 300 | identical |
| Save 15, Kilika's woods (klyt00) | 400-699 | walking, Enter taps; a message window 232 of 300 | identical, all 300 | identical |
| Save 7, Besaid (bsil00) | 400-699 | walking, Enter taps | identical, all 300 | identical |
| Save 7, battle 3,0,0 (cdsp00_a) | 400-699 | auto-battle, attacks, Overkill | identical, all 300 | identical |
| Save 24, Luca (lchb13), talking | 400-699 | a message window 251 of 300 | identical, all 300 | identical |

**The noise.** Without ffx-rust's lockstep two identical runs already differ, in the cloth capture and about 120 MB of
the arena: the cloth race (ffx-rust `docs/host.md`, "The cloth race") and the job threads' unseeded `rand`. With it,
everything published is identical between two runs of the draw kept, and 107-209 megabytes of arena still differ
between them (the job threads' scheduling: which worker took which job, its scratch and the render thread's rings).

**What the skip changes in memory, beyond that noise** (named from byte-level dumps at the window's end, Baaj and the
battle): only the renderer's own data.

- Heap blocks of the drawn mesh instances' skin and parameter buffers (`PMeshInstance_uploadSkinMatrices`, called only
  from `renderMeshInstance`, `renderBatch` and a third render function): the joint matrices from `+0x280`/`+0x540` and
  the time a parameter at `+0x1cc` was last set (21.29 s kept, 11.31 s skipped: 300 updates apart);
- the renderer's index and vertex rings (VirtualAlloc megabytes 12, 32 and 38 from `0x30000000`): the effects' indices
  now start where the world's did;
- render globals in `FFX.exe`'s data: the sampler cache, VU0 scratch, the render interface's counters, the shadow
  splits' camera objects at `0x00ca8548`, and pointers that moved with the heap (`g_pppFpPacketBuf`, the save manager's
  callback buffer);
- one byte of two job threads' blocks: which worker ran last.

**Render-to-update dependencies checked.** The game's logic and FFXU read none of the above:

- visibility: `PRenderer`'s check object and the visibility jobs live and die inside the call; the characters' own
  culling and bounds (`h2_more10`, `m5r_n`) compute their own matrices;
- "was drawn": the only per-instance mark the call writes is `+0x80` (the skin upload's frame), read only by
  `renderMeshInstance` itself;
- joint matrices: `computeJointMatrices` writes only the array it is passed (a scratch block); the snapshot's bones are
  the game's element records (`ffx_state`), not Phyre's matrices;
- the effect capture reads at `DrawMostVFX`'s entry; its material reads fall back without the cached hint;
- the cloth capture reads the live buffer in `graphicCharacterInstanceSetClothVertexBuffers`; the draw's submit fills a
  staging copy that only the render thread's stage reads;
- Atel and the update read no renderer state: no field above is in the game's work memory, and the tick counts and
  every published byte agree for 1,500 updates across the five scenes.

**The pictures** (test-box, shared GPU: not timing runs). Clips of every rendered frame at 60 fps, 5 s each, draw kept
then skipped, in Kilika's woods and the save 7 battle: `--selftest-host-cost=15@1,7b@1 --host-cost-clip=DIR`
(`--game-world-render` for the kept). Tidus walks and the save sphere turns in the woods; the battle's attacks, damage
numbers and Overkill burst play in both. In a crop around the characters the picture changes on 265-297 of each clip's
~299 frames, and it never stands still for more than 2 frames.

## The effects' mesh draws (an experiment, off)

`--skip-vfx-draw` (`FFXU_SKIP_VFX_DRAW=1`) also skips each effect mesh's `renderMeshInstance` inside `DrawMostVFX`, on
the main thread, after the capture's read; its draw events still run between them
(`native/ffx-unity-core/src/world_skip.rs`).

**Its cost** (test-box, exclusive, stamp `20261205-121151-1382668`, against the after run above, `20261205-120949-1326597`,
the world draw skipped in both; GPU during the run: others 3.0% on average, 3.8% at most, shader clock 800 MHz; box CPU
busy 23% on average, 32% at most):

| Scene | frame ms | render ms | update_ms mean / p95 | updates/s | ticks/update | effect draws skipped |
|---|---|---|---|---|---|---|
| Baaj ×1 | 59.1 → **31.2** | 36.1 → 13.3 | 22.5 / 33.4 → 17.3 / 22.3 | 17.0 → **29.2** | 1.75 → **1.02** | 104,034 |
| Kilika ×1 | 25.5 → 23.6 | 10.1 → 7.6 | 14.9 / 17.6 → 15.6 / 20.4 | 30.0 → 30.0 | 1.00 → 1.00 | 115,207 |
| Besaid ×1 | 21.0 → 20.5 | 7.3 → 5.8 | 13.3 / 17.7 → 14.3 / 19.2 | 30.0 → 30.0 | 1.01 → 1.01 | 121,736 |
| Battle ×1 | 20.8 → 20.5 | 5.3 → 4.6 | 14.9 / 19.2 → 15.4 / 21.0 | 30.0 → 30.0 | 1.01 → 1.01 | 125,080 |
| Battle ×4 | 14.9 → 14.9 | 6.4 → 6.4 | 8.1 / 10.4 → 8.0 / 9.0 | 67.1 → 68.0 | 1.36 → 1.36 | 127,064 |

Baaj, where the effects are most of the picture, runs at full speed with it: one tick an update, a 31 ms frame.
Elsewhere it saves up to 2.5 ms of render (none in the ×4 battle). (The count is cumulative over the run's scenes.)

**Its audit** (as above, but both runs chain the hooks and keep the world draw; one never skips, the other skips the
effects' meshes from update 400, `FFXU_AUDIT_VFX_FROM`; the log carries the battle effect's magic ID, `0x00c64ca0`):

| Scene | Effect draws skipped | Published, skip vs kept |
|---|---|---|
| Save 1, Baaj (bjyt02), 400-699 | 206,973 | identical, all 300 (the effect capture changes every update) |
| Save 15, Kilika's woods battle 10,0,0 (klyt00_a) | 7,861 | identical, all 300 (attacks, no spell) |
| Save 15, battle 10,0,2 | 11,961 | identical, all 300 (attacks, no spell) |
| Save 15, battle 10,0,1: a spell (magic `0x4e`) from update 586 | 17,544 | the effect capture identical, all 300; snapshot and cloth differ |

In the spell battle the difference is not the skip's: three more runs of it (two kept, one skipped) differ from each
other the same way, kept against kept included (snapshot on 77 updates, cloth on 109). The first pair parts at update
659; every other pair of the five runs parts at 586 or 591, where the spell starts. Only one actor differs (slot 2,
model `c002`): its bone matrices, by up to 4e-4 in the dumped updates, and its cloth. The skipped run's snapshot matched
the first kept run's exactly at updates 640, 658, 659 and 699, and the two kept runs' snapshots differed at all but 699.
So ffx-rust's lockstep does not hold this spell's character jobs (or its cloth) fixed
(`docs/upstream/ffx-host-null-render-cost.md`), and the audit cannot show the skip byte-identical there; it shows it
within the noise two kept runs already have.

The flag stays off by default until that noise is gone and the spell battle audits identical, or the lead accepts the
result as it stands.

## While minimized (lane B69)

Unity sets `ffxu_set_hidden(g, 1)` while the window is minimized with Save power (`BackgroundPower`, lane B61) and
clears it on restore. The flag takes effect at the game's frame boundary (`FFXApplication_animate`, `0x0042f520`), so a
frame's update and draw are both hidden or both shown. On a hidden frame the main thread skips only the draw leaves
that feed the null device (`native/ffx-unity-core/src/hidden.rs`, with each skip's safety argument):

| Skipped | Why it is safe |
|---|---|
| `JobSchedule_pppPart_fillBuffer_Kick` (`0x0071edb0`), `updateFFX`'s tail call | The particle fill jobs write only the effects' dynamic vertex buffers. The next update clears the requests and the dynamic geometry before it refills. `JobScheduleWait_pppPart_fillBuffer` then finds no job. |
| `renderMeshInstance` (`0x005b9a90`) | The same audit as N3's world draw above: the renderer's own buffers only. The snapshot's bones come from the game's element records, and the cloth capture reads the live buffer outside the call. |
| `PhyreScene_RenderShadow` (`0x00653600`) | The shadow manager's state feeds only the shadow draw. The next shown frame recomputes it. Returns 0 as the original does. |

Everything around these keeps running: `PhyreScene_render`'s bookkeeping, the Iggy menus, the loading screen, the menu
capture's state and the cameras. While a frame is hidden (without `--hidden-keep-draw`), `ffx_host::vfx`'s effect
capture pauses at the boundary too so `PhyreScene_DrawMostVFX` doesn't read cleared dynamic vertex buffers or push
empty particle draws; on restore, `ffxu_set_hidden(g, 0)` waits briefly (at most 50 ms) for the first shown frame to
run `FILL_KICK` and publish its fresh effect capture, so the first restored picture never shows missing effects.
`--hidden-keep-draw` (`FFXU_HIDDEN_KEEP_DRAW=1`)
keeps the draw while hidden, for an A/B. `ffxu_hidden_state` gives the counters, and `--selftest-background` checks
them (docs/dev-tools.md).

The workers aren't paced. Their wake-ups come from ffx-host's one shared condition variable (every signal wakes every
waiter), not from a spin, and with the fills gone they have little left to wake for. The main thread's frame limiter
really sleeps.

## What is left

- **The effects' draw.** `--skip-vfx-draw` takes Baaj to full speed (above) and audits identical in Baaj and two
  battles; in a battle with a spell the run-to-run noise in one character's bones and cloth hides whether it is exact.
  Making that spell deterministic under ffx-rust's lockstep comes first, then the audit again, then default on.
- **The game's update** (`updateFFX`, 30-37% of a frame) is the game's own logic, run as ports; the CPU profile shows
  the executor's floor (arena access and dispatch), not one function. Faster ports are ffx-rust's work.
- **`Sg_CanSpeedUp`** refuses catch-up on some maps (Kilika's woods) by design: there a frame over 33 ms always slows
  the game, so those maps need the frame under 33 ms, which they now have.
