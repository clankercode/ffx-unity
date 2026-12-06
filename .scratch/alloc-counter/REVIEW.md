review alloc-counter: land with follow-ups
25ee9c91

# Review of lane B133 alloc-counter

Reviewer: Opus (high). Reviewed the branch at 6ce6f0fb (code bbad63d4, merged 4c223bb7). I merged ffxu-dev
twice (2557fbdc: B134 enemy-editor, native rebuilt and installed; 25ee9c91: B138 brief, docs only) and made three
fixes, one commit each.

## Fixes

1. **9119c928** `review: ragdoll zero-alloc check fails when not measurable`.
   - Bug: RagdollDirector skipped readings the counter could not take (-1), so a build without a source summed to
     0 B and the "nothing allocated a frame" check passed.
   - Fix: any unmeasured frame makes the phase's bytes -1. The verdict then fails with "not measurable in this
     build", and the cost line says the same.
2. **68642623** `review: --shot --loadpack fails when the room never draws`.
   - Bug: the lane's new readiness rule waits for the fade, the black cover and the load/hold flags to clear. A
     pack that lands in a battle, in a cutscene that keeps its fade, or on the title would wait silently until
     `--selftest-timeout`.
   - Fix: once the startup pack has answered, the shot fails after 60 s with no change to the map, the drawn
     level or the pending models. This is B128's room-load stall limit, `SceneLoadStallSeconds`; any change
     restarts the window. The failure names every flag it waited on.
3. **084af6bc** `review: no fake 0 or -1 bytes in three moved reports`.
   - BattleCameraSelfTest: subtracted two raw counter reads, so it printed -1 - -1 = 0 B. Now uses
     `AllocCounter.Since`.
   - MapSelfTest: divided a -1 cost by the frame count, giving a negative bytes-per-frame figure. Now reports -1.
   - ClickToMoveSelfTest: the idle gate failed with "-1 bytes allocated". It still fails, now with "not
     measurable in this build".

## Findings by question

### 1. The counter is right in every build

- **IL2CPP:**
  - IL2CPP compiles `[DllImport("__Internal", EntryPoint="GC_get_total_bytes")]` into a direct C call.
  - `GC_get_total_bytes` is a local symbol (`t`) in the built player's GameAssembly.debug (0x3380d20) and is not
    in GameAssembly.so's dynamic table (`nm -D`: 0).
  - The static link means no runtime lookup, no `EntryPointNotFoundException`, and nothing for managed or
    IL2CPP stripping to remove.
  - The `GameAssembly.so` dlopen fallback can never find the symbol, so it is dead code (follow-up).
- **Planted 8 MiB, measured live:**

  | Player | Host | Measured | Source |
  |---|---|---|---|
  | Mono | x-boss | 8,388,656 B | Boehm via libmonobdwgc-2.0.so |
  | IL2CPP (my build of 084af6bc) | x-boss | 8,388,656 B | `__Internal` Boehm, "IL2CPP GameAssembly, all threads" |

  Both PASS within 5%. The census matches the lane's report: profiler invalid; thread counter 0; Boehm
  8,388,656; heap growth 8,392,704; `il2cpp_gc_get_used_size` 8,392,704.
- **Across threads:** bdwgc's `GC_get_total_bytes` is `GC_bytes_allocd + GC_bytes_allocd_before_gc`, global to
  the process. Neither the Mono nor the IL2CPP bdwgc build uses thread-local allocation, so the count is
  process-wide and exact.
- **No allocation of its own:** in the editor, 1,000,000 `TotalBytes()` calls took 3.9 ms (about 4 ns a call)
  and added 48 B, which was the probe's own byte[8]. `AllocCounterTests` cover the same.
- **Mono:** the `libmonobdwgc-2.0.so` path is gated to `RuntimePlatform.LinuxPlayer` and the Linux editor.
- **Windows/macOS:**
  - Mono players report "not measurable" through that gate.
  - The IL2CPP `__Internal` call is static there too. It depends on bdwgc keeping `GC_get_total_bytes` linkable
    in those GameAssembly builds, which I could not build here (follow-up).

### 2. No moved user lost a real check

I read all 24 moved users old against new. Three wrongly turned -1 into a number and are fixed above; the
ragdoll check was the one that could pass. The rest are correct:

- They print `AllocCounter.NotMeasurable` or -1 and do not pass a zero-byte gate on -1: Formation, Shop,
  BattleUi, Spoils3D, Foliage, IntroFire, LookTest, ModsSelfTest, BenchTest (`gc_alloc_kb_per_frame` = -1),
  LiveLook, BattlePortraits, BattleHudView, ClickToMoveController, MapView, FpsHud, FpsOverlay.
- **FxSelfTest** passes its alloc gate when the counter is unavailable (`!_allocKnown || alloc < 1`). Its line
  still says not measurable. Both Linux backends have a source, so this matters only on other platforms
  (follow-up).
- **PcMenuMeasurements:** `BeginWindow`/`EndWindow` restore `GarbageCollector.GCMode`, and `Dispose` ends an open
  window. Every exit path (exception, early return, test teardown) turns the collector back on.
- **Real allocation now visible:** the ragdoll self-test fails its zero-alloc check in the Mono player:
  1,968 B, all in the first frame of the falling phase; lying 0 B. This is real. Before the lane, the gate read
  the profiler counter, which is invalid in players, so it always saw 0. Cost passes: 0.312/0.249 and
  0.360/0.290 ms falling/lying, under 0.4 ms. Ragdoll code is another lane's, so this is a follow-up rather than
  a fix here.

### 3. Hot paths

- **Cost:** about 4 ns and 0 B a call, so FpsHud, FpsOverlay, BattlePortraits, RagdollDirector,
  ClickToMoveController and MapView cost nothing measurable. Most of them call it only while a HUD or a
  `Measure` flag is on.
- **In release players:**
  - FpsHud is compiled out (`!FFXU_RELEASE || UNITY_EDITOR`).
  - ModRuntime and EffectsRuntime still call it once a frame unconditionally: about 8 ns a frame. Not worth a
    gate today; noted as a follow-up.

### 4. `--shot --loadpack`

| Run | Result |
|---|---|
| With a developer-save pack (devsave-7 Classic save, made with `--selftest-saves --fresh`) | PASS at /map/bsil/bsil00/: 11 models, 73 objects, 98.5% non-black, mean RGB 131.6/129.6/107.2. Picture: Tidus at the save sphere (`review/shot-pack.png`). |
| `--shot` alone and `--devsave=7 --shot` | PASS on the title (titl02), 0% non-black. |
| `--shot` alone on the pre-lane 083 player | Byte-identical PNG, so `--shot` alone is unchanged by the lane. |

The black title picture predates the lane (follow-up). The hang case is closed by fix 2.

### 5. Checks

| Check | Result |
|---|---|
| `tools/unity.sh check` | "FFXU compile ok" before and after the fixes |
| Full EditMode at 084af6bc | 1960 total, 1952 passed, 0 failed, 8 skipped |
| Planted self-test | Mono PASS, IL2CPP PASS (numbers in section 1) |
| drops-3d (`--devsave=79 --battle=17,0,1 --drops-3d-cost`, x-left) | PASS; GC 163.0 → 163.2 B a frame (lane: 162.6); main-work +0.277 ms, render +0.047, GPU −0.050 |
| Besaid bench (`--bench=besaid --devsave=7`, x-left) | PASS; 202.8 fps, p99 8.16 ms, 0.7 KB GC a frame (lane: 0.629) |
| Shop (`--selftest-shop=weapon --devsave=55`, x-left, twice; once with `--shop-choice=1`) | FAIL before the shop opens: "shop did not open (map=221, msgs=0)". The pre-lane 083 player fails identically on x-boss, so this predates the lane: O'aka's talk never starts from devsave 55 (follow-up). |
| Release: cameras | PASS, 59.9 fps |
| Release: smoke | PASS, map 70 bsil00 |
| Release: overdrive | PASS |
| Release: walk (x-boss) | PASS, 46.1 units |
| Release: menu-open | x-boss: FAIL on timing only (open_warm 10.9 ms > 6) while x-boss was held and busy. x-left `--exclusive` rerun: PASS, open_cold 2.79 / open_warm 2.89 / open_scaled 0.63 ms. |
| `tools/xleft.sh sweep 7 15 27` | 3/3 PASS, 3 exact map/update matches, median/worst 6.897/9.207 out of 255 |

## Follow-ups

1. **Ragdoll first-fall allocation, 1,968 B**: the ragdoll self-test now fails on it. The allocation is real
   (first falling frame only) and the old gate could not see it. Ragdoll lane, or owner to decide: remove the
   allocation, or allow a one-frame warm-up.
2. **IL2CPP on Windows/macOS:** a static `__Internal` link to `GC_get_total_bytes` is unverified. Check it in
   the first Windows IL2CPP build.
3. **Dead fallback:** remove the `GameAssembly.so` dlopen fallback in AllocCounter and its comment.
4. **FxSelfTest:** its alloc gate passes when not measurable. Make it fail, like the other zero-alloc gates, if
   other platforms matter.
5. **Release cost:** ModRuntime and EffectsRuntime read the counter every frame in release players (about 8 ns a
   frame). Gate it behind their cost flags when convenient.
6. **Black title picture:** plain `--shot` gives an all-black titl02 picture (pre-lane, same in 083).
7. **Shop self-test from devsave 55:** the talk never starts in mcfr04 (pre-lane, same in 083). Check the shop
   harness's merchant approach.
8. **Shot hold:** the lane's `StartupPackPending`/`LoadHolding` return before the shot applies to every
   `--shot` run, not only pack runs. It is harmless (plain shots are unchanged), but worth a comment.

Evidence: `.scratch/alloc-counter/review/` (logs and pictures).
