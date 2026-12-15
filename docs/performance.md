# Performance: what a game update costs

FFXU shows only the game updates the core hands it. When the game's main thread takes longer than the game's 33 ms
frame, `Sg_FrameSync` folds several logic ticks into one update (or, where `Sg_CanSpeedUp` refuses, lets game time fall
behind), and the frames in between never exist to draw. This page is how that cost is measured and what lane N3
(`host-cost`, 2026-12-05) found and changed.

## How to measure

For live per-frame telemetry without restarting under `--host-cost`, press **Shift+F9** (or `~` › **Frame telemetry**,
lane B433) or pass `--telemetry` / `--telemetry-csv=PATH`. The six `host_cost.rs` hooks are chained at boot behind a
relaxed atomic toggle (`ffxu_telemetry_set_enabled`: off = zero recording) feeding a lock-free 512-row ring alongside
Unity's 600-frame main-thread breakdown, render thread, GPU, and per-mod Lua timings (`docs/dev-tools.md`).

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
Kilika's woods are one of eight levels where `Sg_CanSpeedUp` refuses while the player has control; above x1 FFXU now
answers yes there as the PC booster does (lane B351, `docs/dev-tools.md`, "Game speed folds ticks in every room").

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

The workers aren't paced. With the fills gone they have little left to wake for, and since lane B82 a signal wakes
only the waits it can satisfy (below). The main thread's frame limiter really sleeps.

## Targeted wake-ups in ffx-host (lane B82)

ffx-host's sync objects shared one condition variable, and every `SetEvent`, `ReleaseSemaphore` or section leave
woke every blocked game thread. At Besaid that was about 2,000 wake-ups a second that found nothing. The carried patch
`docs/upstream/ffx-host-targeted-wakes.patch` gives each blocked wait its own condition variable and wakes only the waits
a change can satisfy. Futile wake-ups are now 0. The write-up has the design and the tests:
`docs/upstream/ffx-host-targeted-wakes.md`.

The saving is smaller than the counts suggest, because a futile wake costs only a few microseconds. On test-box, before
and after, same commit otherwise:

- **Minimized** (real iconify, 60 s, Save power): the whole process went from 86.6 / 88.3% to 85.3 / 83.6% of a
  core, and `game thread 0x1*` from 32.2 / 32.7% to 29.2 / 30.1%. What's left there is the game's own job work (four
  workers, about 40 jobs a second each) and the update (`ffx-game`, ~45%), not wake-ups.
- **Focused, Classic Besaid** (`--exclusive`, quiet box): main-thread work (less its waits) went from
  3.41-3.42 / 7.36-7.41 / 7.97-8.01 ms to 3.40 / 7.23-7.39 / 7.87-7.90 ms (mean / p95 / p99). Render and GPU are
  unchanged (0.73 / 1.05 and 1.85 / 1.88 ms, mean / p99). In the same runs, at the 90 fps cap, `game thread 0x1*`
  used 8 points of a core less (74-77% → 67-68%).
- **The game's update** (`update_ms`) is unchanged: 13.2-13.5 ms mean, p95 17.4-18.0, both ways.

So the minimized floor isn't the wake-ups. Lowering it further means less of the game's own work while hidden: B69's
list (`PMeshInstance_updateBoundsFromSkeleton`, or slowing the update, which is the owner's call).

## What is left

- **The effects' draw.** `--skip-vfx-draw` takes Baaj to full speed (above) and audits identical in Baaj and two
  battles; in a battle with a spell the run-to-run noise in one character's bones and cloth hides whether it is exact.
  Making that spell deterministic under ffx-rust's lockstep comes first, then the audit again, then default on.
- **The game's update** (`updateFFX`, 30-37% of a frame) is the game's own logic, run as ports; the CPU profile shows
  the executor's floor (arena access and dispatch), not one function. Faster ports are ffx-rust's work.
- **`Sg_CanSpeedUp`** refuses catch-up on some maps (Kilika's woods) by design: there a frame over 33 ms always slows
  the game, so those maps need the frame under 33 ms, which they now have.

## Unity's frame at HEAD (lane B71)

Measured 2026-12-06 on test-box: `--exclusive`, 1920×1080 fullscreen, the bench's 10-second uncapped
window (`docs/dev-tools.md`, "Standalone options"). Every run's "GPU during the run" line showed
other processes at 2.0-2.3% of the GPU. Box CPU was 26-34% except where noted (above ~40% counts as contended). The HEAD
numbers are from the a8d0d8c player (ffxu-dev 6008f0a plus the bench changes). Targets (REQUIREMENTS, design §12):
Classic at least 160 fps, Remastered at least 100 fps, frame mean at most 6.5 ms, 1% low above 100 fps (frame p99 under
10 ms), no frame over 33 ms outside map loads.

**Work** is the main thread's player loop less Unity's frame-limit sleep and present waits
(`main_work_minus_present_wait`). **Render** is Unity's render thread and **GPU** the GPU frame. The gap between frames
is beside them only. All values are ms.

### Every scene, both looks (HEAD, two runs each)

Classic:

| scene | fps r1 / r2 | work mean/p95/p99 | render mean/p99 | GPU mean/p99 | draws | GC/s | gap p99/max |
|---|---|---|---|---|---|---|---|
| Besaid beach (save 7) | 255 / 257 | 3.67/8.38/9.06 | 0.69/1.10 | 1.96/2.00 | 201 | 0.0 | 9.11/41 |
| Besaid walk, room change | 343 / 343 | 2.75/3.54/9.09 | 0.58/1.00 | 1.64/2.08 | 163 | 2.1 | 9.20/158 |
| Luca (save 22), r1 only | 239 / 216 | 3.99/9.03/10.01 | 0.62/1.03 | 1.67/1.84 | 213 | 1.2 | 10.26/75 |
| Battle (save 7) | 307 / 313 | 3.03/4.59/5.16 | 0.73/1.19 | 1.88/1.92 | 264 | 0.1 | 5.46/36 |
| kami01, 2D room (dev 52) | 222 / 222 | 4.37/9.56/10.24 | 0.54/0.93 | 1.24/1.29 | 202 | 0.1 | 10.32/50 |
| Valefor summon (dev 12, battle 34) | 319 / 314 | 2.94/5.33/6.43 | 0.72/1.19 | 1.77/2.45 | 197 | 0.3 | 6.66/45 |

Remastered (default preset):

| scene | fps r1 / r2 | work mean/p95/p99 | render mean/p99 | GPU mean/p99 | draws | GC/s | gap p99/max |
|---|---|---|---|---|---|---|---|
| Besaid beach (save 7) | 219 / 222 | 4.19/9.35/10.15 | 0.84/1.36 | 2.98/4.02 | 313 | 0.1 | 10.29/44 |
| Besaid walk, room change | 263 / 268 | 3.43/4.36/21.63 | 0.87/1.35 | 2.39/4.49 | 236 | 3.0 | 21.70/172 |
| Luca (save 22) | 232 / 234 | 4.04/9.27/10.35 | 0.74/1.17 | 2.33/2.61 | 261 | 1.2 | 10.47/75 |
| Battle (save 7) | 283 / 284 | 3.27/4.81/5.40 | 0.87/1.33 | 2.38/3.46 | 309 | 0.1 | 5.65/36 |
| kami01, 2D room (dev 52) | 212 / 213 | 4.50/9.59/10.46 | 0.69/1.41 | 2.82/2.94 | 611 | 0.1 | 10.51/34 |
| Valefor summon (dev 12, battle 34) | 288 / 293 | 3.17/5.67/6.86 | 0.83/1.30 | 2.19/2.74 | 240 | 0.3 | 7.07/33 |

Values are the mean of the two runs. The repeats agree within 1-3%. The exception is Classic Luca r2 (216 vs 239 fps):
test-box's CPU was at 43% during it, so that row gives r1 only. Per-frame managed allocation (`gc_alloc_kb_per_frame`)
was unavailable in the release Mono player when these numbers were taken (`GC.GetAllocatedBytesForCurrentThread()`
returns 0 on Mono; the profiler counter requires a development player). Lane B133 replaced both with the shared
`AllocCounter` (Boehm's cumulative total in Mono and IL2CPP players), so later runs report a real number. `GC/s`
is Unity's Mono Gen-0/1/2 collections (0.0-0.3/s in steady scenes, 1.2-3.0/s in Luca and during room changes).

What it says:

- **Both looks clear their fps targets and the 6.5 ms mean everywhere.** Classic runs at 222-343 fps, Remastered at
  212-293 fps.
- **Every scene is bound by the main thread, not the GPU.** Work is 3-4.5 ms against a render thread under 0.9 ms and
  a GPU at 1.2-3.0 ms.
- **The 1% low is the miss.** Besaid, Luca and kami01 sit at a work p99 of 9-11 ms in both looks, about 100 fps.
- **The spikes are the game's updates.** Work is bimodal. The frames that take a new game update (30 a second)
  carry 8.4-9.4 ms of work, p99 10-11.3 (Remastered, the runs below). The frames between only interpolate, at about
  3 ms (bench fields `work_update_frames` and `work_between_frames`).
- **Besaid walk's p99 is its room change** (bsil00 → bsil02) inside the window. In Remastered that change costs one
  frame of 61 ms in `FoliageRuntime`'s room set-up, and one of 60-103 ms of async continuations
  (`ScriptRunDelayedDynamicFrameRate`). Map-load frames are exempt from the 33 ms rule.

### Where an update frame's time goes

The release player has no per-script profiler markers. The bench wraps Unity's loop systems; for diagnosis, scratch
builds (never committed) wrapped each script's `LateUpdate` and the suspects inside it in `BenchProbe` spans. Those
runs were hidden on local-box, which is faster than test-box, so only the shares count. The p99 is the update frame's cost;
the mean is spread over every frame. ms, mean/p99 per frame, before the fixes:

| item | Classic Besaid | Classic kami01 | Remastered Besaid | owner file |
|---|---|---|---|---|
| characters: bone locals twice + setting bones | 0.23/1.12 | 0.32/2.12 | 0.25/1.26 | `StateView3D.cs` (BoneDriver) |
| effects capture (FX.DrawTick): build p99 1.4-1.7, blended upload 0.8-0.9, read 0.5 | 0.12/1.98 | 0.02/0.28 | 0.15/2.25 | `Effects/EffectDrawView.Rendering.cs` |
| cloth | 0.01/0.17 | 0.10/1.59 | 0.01/0.20 | `Effects/ClothView.cs` |
| blob shadows (skeleton copy each frame) | 0.12/0.26 | 0.21/0.46 | | `Look/GroundShadows/GroundShadowView.cs` |
| map objects, all placed each frame (43 of 73 parts at Besaid never move) | 0.17/0.39 | | 0.17/0.38 | `StateView3D.cs` (UpdateObjects) |
| `GameStateView.Actors()` rebuilt for each caller | 0.07/0.13 | 0.06/0.11 | | `GameStateView.cs` |
| Unity FinishFrameRendering | 0.59/1.29 | 0.51/1.22 | 0.77/1.71 | engine |
| Unity UpdateAllRenderers + skinned meshes | 0.16 | 0.35 | 0.17 | engine |

The scripts run on Mono (the Linux IL2CPP module isn't installed), so plain C# loops over bones, vertices and cloth
points are several times slower than compiled code.

### Cost by feature (Remastered Besaid; HEAD + bench split, 7c597ba; two runs each)

| run | fps | work mean/p99 | update frames mean/p99 | render mean | GPU mean/p99 | draws |
|---|---|---|---|---|---|---|
| Remastered Besaid, all on | 224 | 4.15/10.13 | 8.90/11.22 | 0.84 | 2.95/4.01 | 312 |
| shadows and blob shadows off | 244 | 3.77/9.51 | 8.68/10.20 | 0.77 | 2.67/3.57 | 206 |
| foliage off | 239 | 3.92/9.73 | 8.77/10.35 | 0.77 | 2.59/2.85 | 306 |
| anti-aliasing (SMAA) off | 233 | 4.02/9.87 | 8.87/10.52 | 0.76 | 2.81/3.80 | 310 |
| remastered effects off | 226 | 4.08/9.47 | 8.37/10.05 | 0.84 | 2.93/4.02 | 312 |
| smooth 3D off | 235 | 3.95/8.57 | 7.70/9.24 | 0.83 | 2.85/4.02 | 312 |
| Remastered kami01, all on | 211 | 4.54/10.36 | 9.41/11.22 | 0.68 | 2.83/2.93 | 617 |
| flora and foliage off (kami01) | 213 | 4.51/10.29 | 9.41/11.34 | 0.67 | 2.83/2.93 | 618 |

Each feature's cost in Remastered Besaid (all on, less the feature off):

| feature | work | GPU mean | note |
|---|---|---|---|
| shadows (R7) + blob shadows (B57) | +0.38 | +0.28 | 106 draws: the shadow map's casters |
| foliage (R6) | +0.23 | +0.36 | GPU p99 +1.2 ms: the grass's heavier frames |
| anti-aliasing (SMAA, B63) | +0.13 | +0.14 | |
| smooth 3D (B36) | +0.20 | +0.10 | p99 +1.6: blending the effects capture in each update frame (blended upload, starts) |
| remastered effects (R1) | +0.07 | +0.02 | |
| flora (R9) at kami01 | +0.03 | 0.00 | a 2D room: nothing grows |
| blob shadows (B57), Classic kami01 | +0.48 | +0.07 | 3 + 3 alternating runs, 54f4821a: 235 vs 268 fps |

### What this lane fixed (one commit each)

Before and after on test-box, exclusive, same scene. Values are work mean/p99 (fps):

| fix | scene | before | after |
|---|---|---|---|
| **Bones reuse the last update's locals as the past** (257f0e1a, `StateView3D.cs` BoneDriver): each update worked out every bone's local pose twice, the second time for the update before, which the last decode had already done. | Classic Besaid | 3.85/9.67 (245) | 3.62/8.41 (259) |
| | Classic kami01 | 4.37/10.12 (222) | 4.16/8.74 (232) |
| | Remastered Besaid | 4.15/10.13 (224) | 4.04/9.24 (230) |
| **Cloth measures its motion only for the effects check** (54f4821a, `Effects/ClothView.cs`): two inverse matrices a character and two transforms a cloth point every update, for numbers only `--selftest-effects` reads. | Classic kami01 | 4.16/8.74 (232) | 4.07/8.21 (237) |

Both together, against HEAD:

| scene | HEAD work mean/p99 (fps) | after (54f4821a + ffxu-dev) |
|---|---|---|
| Classic Besaid | 3.67/9.06 (256) | 3.67/8.25 (255) |
| Classic Luca | 3.99/10.01 (239, r1) | 3.73/8.56 (254) |
| Classic kami01 | 4.37/10.24 (222) | 4.11/8.57 (235) |
| Remastered Besaid | 4.19/10.15 (221) | 4.05/9.22 (229, 2 runs) |
| Remastered Luca | 4.04/10.35 (233) | 3.88/9.00 (242) |
| Remastered kami01 | 4.50/10.46 (212) | 4.17/8.57 (228) |

Every Classic and Remastered scene now has a work p99 under 10 ms, so the 1% low clears 100 fps (room changes
excepted). The full after table (one run each) is in `.scratch/frame-audit/REPORT.md` on the lane branch. Checks:
`tools/test-box.sh (not published) sweep 7 15 27` exact 3/3; EditMode 1269 of 1276 passed, 0 failed (7 skipped);
`--selftest-effects --devsave=7` PASS with cloth still measured.

### Follow-ups, by gain

1. **Done by lane B76** (below, "The effects capture (lane B76)"): the capture's tick went from 3.3-3.4 ms to about
   1.0 ms of each update frame in Besaid without a worker. What is left of it (the native re-encode, the decode,
   the upload) is listed there.
2. **IL2CPP for the Linux and Windows players** (build settings, `tools/unity.sh` build; the Linux IL2CPP module needs
   installing). The hot paths are plain C# loops on Mono. Expect a large cut on every update frame; it needs a measured
   trial and a check that native plug-in calls and reflection-based settings survive stripping.
3. **Spread BoneDriver over the frames between updates, or move it to jobs** (`StateView3D.cs`). After fix 1, posing
   is still 1-2 ms of each update frame (probe p99). `Locals` could run for the next update on the frames between,
   or as a Burst job over all characters.
4. **Done by lane B83** (below, "Blob shadows, foliage room set-up and `Actors()` (lane B83)"): casters cache their
   5-8 sampled bone transforms per model and rebuild shapes only on a game update or caster transform change.
5. **Done by lane B83** (below): `FoliageRuntime` spreads main-thread work under a ~2 ms/frame budget, batches texture
   probes via `AsyncGPUReadback`, runs classification and flora scatter on a worker thread, and reveals all layers
   atomically (bsil02 max foliage frame 2.1-2.5 ms vs 65-74 ms `SetRoom` + 29-32 ms `BuildGrass` before).
6. **Map objects re-placed every frame** (`StateView3D.cs`, `UpdateObjects`, 0.17 ms/frame at Besaid): skip parts
   whose world matrix matches the update before once their transform holds it.
7. **Done by lane B83** (below): `GameStateView.Actors()` caches a strictly read-only `ActorFrameList` view per frame
   (and snapshot/alpha/camera tuple) and shares it across all callers.

## The effects capture (lane B76)

Measured 2026-12-06 on test-box as in B71 above (`--exclusive`, 1920×1080 fullscreen, 10-second bench window). The
before runs are ffxu-dev d08f798d plus the bench split. The two quiet runs were at box CPU 20-27%, other GPU work
0.1%. The after runs are three runs on 5fef9145 and 3fdc0109 (the lane after merging ffxu-dev), at box CPU 21-29%.
The battle is developer save 7 `--battle=8,0,4 --bench-auto-battle` (F4 auto-battle, Remastered). Values are ms.

The bench now splits every probe into **update frames** (frames that take a game update) and **frames between**.
The `fx.*` probes split `EffectDrawView.Tick` (`docs/dev-tools.md`, "Lane B76 added").

| scene | fps | work mean/p95/p99 | update frames mean/p99 | render mean/p99 | GPU mean/p99 | fx tick, update frames mean/p95/p99 | fx share of an update frame |
|---|---|---|---|---|---|---|---|
| Classic Besaid before | 265 | 3.52/7.53/8.24 | 7.53/9.38 | 0.71/1.06 | 1.95/1.98 | 3.40/3.87/4.06 | 45% |
| Classic Besaid after | 285 | 3.29/5.16/5.73 | 5.20/6.51 | 0.68/1.09 | 1.95/1.99 | 1.01/1.13/1.28 | 19% |
| Remastered Besaid before | 238 | 3.83/8.15/8.94 | 7.95/9.71 | 0.84/1.28 | 2.87/4.00 | 3.32/3.85/4.02 | 42% |
| Remastered Besaid after | 259 | 3.56/5.80/6.33 | 5.77/7.73 | 0.82/1.24 | 2.66/3.99 | 0.99/1.12/1.23 | 17% |
| Battle before | 325 | 2.82/4.13/4.88 | 4.59/22.87 | 0.69/1.10 | 2.03/2.42 | 0.60/0.74/0.96 | 13% |
| Battle after | 316 | 2.94/4.03/4.88 | 4.47/21.56 | 0.69/1.15 | 2.06/2.44 | 0.28/0.28/0.31 | 6% |

The battle's fps and work are within run-to-run noise (its update-frame p99 is the battle's own spikes); its fx tick
halves.

Per step, Remastered Besaid, update frames mean/p95/p99:

| step | before | after |
|---|---|---|
| read: native copy | 0.26/0.30/0.33 | 0.27/0.31/0.34 |
| read: decode | 0.46/0.52/0.59 | 0.26/0.32/0.36 |
| owners, blend begin, materials | 0.05 | 0.06 |
| build: primitives | 0.61/0.72/0.76 | 0.03/0.04/0.04 |
| Sanitise | 0.44/0.53/0.54 | 0.00 (skipped: no point out of range) |
| blend starts | 1.29/1.59/1.63 | 0.17/0.21/0.23 |
| upload | 0.11/0.13/0.15 | 0.12/0.14/0.15 |

What changed (`Effects/EffectDrawView.cs`, `EffectDrawView.Rendering.cs`, `EffectBlend.cs`):

- **The decode works out each vertex's flags once**: point in range, colour set. It block-copies positions, colours,
  UVs and indices and mirrors X in one loop. It also counts the points out of range.
- **Primitives, Sanitise and the blend's starts read those flags** instead of calling `ValidPoint` and `Unset` per
  corner (Mono doesn't inline them). Sanitise runs only when a point is out of range. The blend keeps the flags of the
  update it blends from, and the colour-start copy is one block copy.
- **The picture is unchanged.** EditMode tests check each fast path against the old code on synthetic captures
  (NaN, out of range, unset colours). `--fx-verify` runs the old paths beside the new ones on live captures and
  compares them bit for bit: 0 mismatches over 720 captures each in Besaid and a battle.

**What is left**: the native read (0.27 ms) re-encodes the capture on every call
(`ffxu_effect_draws_with_topology_held`, `fxglow::encode_with_topology`). Caching the encoded bytes per update in the
plug-in would save most of it. Then the decode (0.26 ms; a worker could take it, with the main thread as fallback),
the starts (0.17) and the upload (0.12; one interleaved `SetVertexBufferData`, or no upload when the bytes match the
last update's).

## Blob shadows, foliage room set-up and `Actors()` (lane B83)

Measured 2026-12-06 on test-box (`--exclusive`, 1920×1080 fullscreen, 10-second uncapped bench window, two runs each).
Before is commit `1f9b82aa`; after is commit `60058b4f` (same base before B76/B77 landed on `ffxu-dev`). Values are
ms.

| scene | fps r1 / r2 | work mean/p95/p99 | update / between mean | render mean/p95/p99 | GPU mean/p95/p99 | gap p99 / max |
|---|---|---|---|---|---|---|
| Classic kami01 (save 52) before | 253.6 / 252.6 | 3.81/7.31/7.75 | 7.22 / 3.35 | 0.53/0.70/0.77 | 1.23/1.27/1.28 | 7.88 / 43.7, 32.7 |
| Classic kami01 (save 52) after | 282.1 / 284.5 | 3.37/6.94/7.37 | 6.90 / 2.95 | 0.55/0.70/0.77 | 1.23/1.26/1.28 | 7.49 / 31.1, 50.0 |
| Classic Besaid (save 7) before (r1 quiet) | 277.9 | 3.32/7.11/7.71 | 7.06 / 2.87 | 0.71/0.94/1.01 | 1.95/1.98/1.99 | 7.91 / 46.1 |
| Classic Besaid (save 7) before (r2, 49% CPU) | 252.1 | 3.74/8.06/9.16 | 7.90 / 3.18 | 0.69/0.98/1.15 | 1.95/1.98/1.99 | 9.29 / 31.3 |
| Classic Besaid (save 7) after | 299.6 / 298.5 | 3.06/6.95/7.56 | 6.91 / 2.64 | 0.72/0.94/1.02 | 1.95/1.98/1.99 | 7.74 / 44.7, 22.8 |
| Remastered Besaid walk before | 277.8 / 278.4 | 3.23/3.88/20.56 | 7.10 / 2.81 | 0.88/1.20/1.34 | 2.35/3.78/4.32 | 20.53 / 158.6, 161.8 |
| Remastered Besaid walk after | 284.4 / 273.9 | 3.22/4.15/19.68 | 6.80 / 2.83 | 0.87/1.20/1.39 | 2.35/3.93/4.39 | 19.76 / 151.0, 152.2 |

GPU during the runs: others 0.1% avg (0.4-0.6% max) on all 12 runs; shader 800-1140 MHz (kami01), 800-805 MHz (Besaid),
800-2020 MHz (Besaid walk), mem 100-875 MHz; box CPU busy 22-24% avg (26-35% max) on quiet runs, except Classic Besaid
before r2 (30% avg / 49% max) and Remastered walk after r2 (28% avg / 42% max).

- **Classic kami01** cut work mean by **0.44 ms** (3.81 → 3.37 ms; +30.2 fps, 253.1 → 283.3 fps) and work p99 by
  **0.38 ms** (7.75 → 7.37 ms). Between-update frames fell by 0.40 ms (3.35 → 2.95 ms) from reusing cached shadow
  shapes/boxes/property blocks and sharing the cached `Actors()` list.
- **Classic Besaid** cut work mean by **0.26 ms** (3.32 → 3.06 ms vs quiet r1; +21.2 fps, 277.9 → 299.1 fps) and work
  p99 by **0.15 ms** (7.71 → 7.56 ms).
- **Remastered Besaid walk (`bsil00` → `bsil02`):** before, foliage produced two single-frame main-thread hitches in
  `bsil02` — `SetRoom` took **64.9 / 73.5 ms** (93 synchronous `ReadPixels`, `PreLateUpdate` spikes of **75.00 /
  82.19 ms** in `slowest_frames`) and `BuildGrass` took **32.4 / 28.5 ms** (`bsil00`: 158.7-161.9 ms + 137.6-140.9 ms).
  After, `bsil02` foliage totals **6.4 / 6.9 ms** main-thread with a **worst single frame of 2.1 ms `[Assets:cover]` /
  2.5 ms `[Assets:walkField]`** (50 deduplicated async texture reads; `bsil00` worst frame **6.3 / 6.7 ms**), well
  under 16 ms. Zero foliage frames appear in `slowest_frames`; the worst frame of the room change is now **145.83 /
  151.13 ms**, almost all in `Update/ScriptRunDelayedDynamicFrameRate` (141.70 / 147.17 ms, glTFast async room/character
  continuations; `LateUpdate` is 0.30 ms). Foliage and flora counts match bit-for-bit, and `bsil02` foliage becomes
  visible atomically in **136-143 ms** wall (35-37 uncapped frames on test-box; 11 frames / 181 ms at 60 fps on quiet
  local-box).

What changed:

- **`GameStateView.Actors()` (`GameStateView.cs`):** double-buffered, strictly read-only `ActorFrameList`
  (`IReadOnlyList<ActorFrame>` with struct enumerator; not `IList`/`ICollection`), cached per `(frame, Decoded,
  Current, Previous, Alpha, OwnCamera)` with snapshot-level transform lookup reuse.
- **Blob shadows (`Look/GroundShadows/GroundShadowRule.cs`, `GroundShadowView.cs`):** one-time skeleton scan per
  `(Model, Root)` selects the 5-8 anchor bones (`SelectSampledBones` + `BuildShapeFromSampled`); per-caster
  `CasterCache` reuses `Shape`, `Box`, and `MaterialPropertyBlock` when neither the game update nor the caster's
  root/light changed (`ShouldRebuildShape`, `ShouldRebuildBox`), keeping smooth 60 fps interpolation while walking.
- **Foliage room set-up (`Look/Foliage/FoliageRuntime.cs`, `FoliageBudgetSplitter.cs`, `FoliageGrass.cs`,
  `Flora*.cs`):** 6-phase setup under a 2 ms/frame main-thread budget (`ExtractParts` → 1D-strip `AsyncGPUReadback`
  `ProbeTextures` → `WaitGpuAndFloor` → off-thread `WorkerCompute` for classification, weights, edge map, grass, cover,
  bushes, underwater and detail → budgeted `CreateUnityAssets` → single-frame atomic `Reveal`), with flora layers
  pre-created in `Awake()`.

## Cutscene host speed & interpolation smoothness (lane B195)

Profiled on Mushroom Rock Ridge (`kino02`, devsave 41 crusade gathering and devsave 42 25-actor command center) and
across a 15-scene cutscene census (10 areas), "framiness" in cutscenes at ×2 had three shared root causes:

1. **Host CPU bottleneck in skinned character updates:** `Phyre_PRendering_PMeshInstance_updateBoundsFromSkeleton`
   (`0x004f96a0`, 43–50% of `FFXApplication_animate` via `PhyreMalloc` + ~100k inner `Exec::call`s/update) and
   `Ch_CalcElement` (`0x00832760`, 34–44% of `FFXApplication_animate` spent in `JobScheduleWait_Ch_CalcMiddle_Batch`
   waiting on 4 worker threads making ~26k `FFXVu0*`/`_CIcos`/`_CIsin` `Exec::call`s/update). Pushing host `frame_ms`
   above 16.7 ms at ×2 triggered a tick-folding spiral (`2.5–5.1` ticks/update, collapsing host rate to 11–24 upd/s) or,
   where `Sg_CanSpeedUp` refuses catch-up (`kino02` s42, `mihn06`), capped game speed at ~30 ticks/s (half speed at ×2).
   - Fixed with bit-exact native Rust fast paths in `native/ffx-unity-core/src/skeleton_bounds.rs`
     (`FFXU_FAST_SKELETON_BOUNDS=0` to disable) and `native/ffx-unity-core/src/calc_element.rs`
     (`FFXU_FAST_CALC_ELEMENT=0` to disable), using `ffx_bridge::x87`, `ffx_system::math`, and
     `ffx_host::crt_math::intrinsic` with zero arena allocations and atomic pre-validation fallback.
2. **Snapshot interval EMA poisoning (`native/ffx-unity-core/src/snapshots.rs`):** the `0.9 / 0.1` EMA let a single
   200–500 ms cutscene character-load hitch (`TkCh_Allocate2` / `Ch_ReadSync`) inflate `interval` for 30+ updates,
   causing `Alpha` to crawl `0..0.3` and jump forward on every snapshot. Replaced with a 5-sample outlier-rejecting
   trimmed-median `IntervalTracker` that resets on room change.
3. **Unblended cutscene screen fades/filters and lighting/fog:** `ScreenFilterView.Tick` (`Effects/ScreenFilterView.cs`,
   `EffectsRuntime.cs`) and `ClassicMaterials.SetLook` (`ClassicMaterials.cs`, `StateView3D.cs`) updated only on snapshot
   arrival (44–83% still frames during fades). Both now blend smoothly by `view.Alpha` between `Previous` and `Current`
   and snap cleanly on `view.Cut` or subtract-mode change.

Measured on test-box (`--exclusive`, Remastered, 60 fps cap, Vulkan). GPU during the runs:
- Before Run 1 (`20261210-033309-3703144`): others 0.8% avg, 1.1% max (43 samples); GPU busy 26% avg; shader 800-800 MHz, mem 100-875 MHz; box CPU busy 15% avg, 32% max.
- Before Run 2 (`20261210-035241-7683`): others 0.8% avg, 1.1% max (55 samples); GPU busy 24% avg; shader 800-800 MHz, mem 100-875 MHz; box CPU busy 27% avg, 43% max.
- After Run 1 (`20261210-042654-1119315`): others 0.7% avg, 1.0% max (41 samples); GPU busy 21% avg; shader 800-800 MHz, mem 100-875 MHz; box CPU busy 14% avg, 22% max.
- After Run 2 (`20261210-042332-1000223`): others 0.8% avg, 1.4% max (70 samples); GPU busy 22% avg; shader 800-800 MHz, mem 100-875 MHz; box CPU busy 16% avg, 30% max.

| Scene | Host upd/s | ticks/upd | host update_ms | host frame_ms | Unity work mean/p95/p99 | render mean/p95/p99 | GPU mean/p95/p99 |
|---|---|---|---|---|---|---|---|
| `kino02` gather ×1 | 30.1 → 29.9 | 1.01 → 1.01 | 20.6 → **10.6** | 27.6 → **17.1** | 6.14/9.73/11.02 → 6.42/8.32/9.29 | 1.11/1.48/1.87 → 1.22/1.53/1.92 | 4.23/5.04/5.45 → 4.12/5.29/5.40 |
| `kino02` gather ×2 | 23.8 → **59.0** | 2.53 → **1.03** | 34.7 → **9.3** | 42.0 → **16.1** | 5.79/9.87/10.83 → 7.80/11.11/15.38 | 1.13/1.63/1.85 → 1.16/1.57/2.03 | 4.53/6.00/6.14 → 4.20/5.05/5.52 |
| `kino02` gather ×4 | 18.5 → **33.1** | 4.53 → **3.68** | 48.4 → **23.6** | 54.3 → **30.2** | 5.99/9.22/11.22 → 7.50/13.87/16.48 | 1.19/1.57/1.86 → 1.15/1.63/1.80 | 4.19/4.79/5.27 → 4.47/5.22/6.16 |
| `kino02` s42 ×2 | 30.0 → **60.0** | 1.01 → 1.01 | 28.0 → **9.8** | 33.3 → **15.1** | 6.71/9.85/10.09 → 8.25/9.81/10.99 | 1.16/1.47/1.57 → 1.16/1.48/1.83 | 4.02/5.08/5.34 → 4.04/5.10/5.38 |
| `kino02` s42 ×4 | 29.7 → **64.7** | 1.01 → 1.00 | 28.4 → **10.1** | 33.6 → **15.4** | 6.26/10.00/10.34 → 7.73/10.62/12.80 | 1.13/1.47/1.65 → 1.18/1.50/1.71 | 3.99/5.06/5.15 → 3.96/4.31/5.11 |
| `s44` (`kino07` ×2) | 11.2 → **44.6** | 5.07 → **1.34** | 82.2 → **16.3** | 96.0 → **23.2** | 5.94/11.81/16.19 → 8.03/12.06/17.15 | 1.08/1.47/1.75 → 1.05/1.38/1.89 | 4.23/5.29/5.36 → 4.26/5.19/5.37 |
| `s39` (`kino01` ×2) | 20.1 → **45.5** | 2.42 → **1.07** | 55.1 → **18.5** | 68.7 → **27.5** | 6.40/12.36/44.76 → 8.04/14.52/41.87 | 0.99/1.42/1.85 → 0.99/1.58/2.57 | 3.62/4.76/5.11 → 3.78/4.72/5.14 |
| `s36` (`mihn06` ×2) | 31.5 → **55.4** | 1.01 → 1.01 | 23.8 → **8.8** | 31.7 → **14.2** | 8.96/22.89/53.68 → 8.97/14.98/35.87 | 1.35/1.83/4.48 → 1.23/1.70/2.02 | 4.59/4.93/5.32 → 4.55/5.10/5.38 |
| `s30` (`luca01` ×2) | 21.5 → **48.9** | 2.50 → **1.09** | 53.6 → **17.1** | 63.9 → **23.5** | 6.90/13.95/32.94 → 7.87/14.34/41.77 | 1.09/1.51/2.18 → 1.08/1.70/2.11 | 4.88/5.36/6.07 → 5.02/5.57/6.07 |
| `s24` (`lchb13` ×2) | 20.3 → **36.1** | 2.28 → **1.48** | 44.6 → **10.8** | 67.9 → **28.4** | 7.30/20.49/34.67 → 8.02/17.17/31.23 | 1.40/1.93/3.12 → 1.40/2.01/2.29 | 5.32/5.84/6.61 → 5.31/5.83/6.46 |
| `s17` (`klyt01` ×2) | 20.6 → **41.2** | 2.86 → **1.37** | 39.4 → **15.2** | 56.1 → **25.3** | 6.57/11.73/15.67 → 7.54/10.87/15.34 | 1.49/2.03/2.72 → 1.43/1.84/2.04 | 5.80/6.22/6.69 → 5.72/6.23/6.60 |
| `s72` (`bvyt05` ×2) | 45.0 → **59.9** | 1.34 → **1.01** | 15.5 → **6.8** | 22.0 → **12.5** | 6.41/8.89/10.90 → 7.21/8.66/9.39 | 0.88/1.17/1.22 → 0.91/1.15/1.23 | 4.77/5.21/5.71 → 4.95/5.84/5.96 |
| `s4` (`cdsp07` ×2) | 33.7 → **48.8** | 1.49 → **1.07** | 15.9 → **7.2** | 32.2 → **18.9** | 5.32/7.41/9.52 → 6.08/7.73/9.10 | 1.12/1.55/1.72 → 1.08/1.41/1.78 | 5.60/6.09/6.35 → 5.35/5.72/5.82 |
| `s1`/`s2` (Baaj ×2) | 11.0/7.2 → **16.6/10.2** | 5.25/8.31 → **3.59/6.08** | 49.8/91.8 → **27.3/56.5** | 101.8/150.3 → **61.1/105.7** | 6.21–6.31 → 6.60–6.68 mean | 1.08–1.72 → 1.11–1.76 mean | 4.80–5.49 → 4.97–5.44 mean |



