# B414 loading-showcase-models — REPORT

Lane: `lane/loading-showcase-models` in this worktree, off ffxu-dev at bb9f481d3.

## What landed

**Part 1 — resident party model cache** (brief commit bb9f481d3):

- `ResidentModelCache` (`Runtime/Debug/EnemyEditor/ResidentModelCache.cs`): the aeon cache's machinery
  (queue, parallel reads, incremental framing, borrow/return, yield rules, metrics) extracted into one
  shared instance class, used by both caches.
- `AeonModelCache` is now a static facade over a `ResidentModelCache` (s001-s011); its public API and
  `StagedEntry` type are unchanged, so AeonsPage/EnemyModelPreview/AeonPreviewPane needed no edits.
- `PartyModelCache` (`Runtime/Debug/EnemyEditor/PartyModelCache.cs`): same facade over c001-c007
  (Tidus, Yuna, Auron, Kimahri, Wakka, Lulu, Rikku), preload flag `--no-party-preload`
  (aeons keep `--no-aeon-preload`). Both tick from `StateView3D` (party after aeons) and dispose on
  world teardown; entries nobody borrows sit disabled with zero per-frame work.
- Party picker / menu model views get resident imports for free: they call the same
  `library.Load("chr", ...)`, which now completes on the spot once the preload finished.

**Loading-screen showcase** (owner: "stuff we always have loaded ... different poses at random"):

- `ShowcasePicker` (`Runtime/Setup/ShowcasePicker.cs`): three resident pools — gear (as before),
  staged aeons (`AeonModelCache.CollectFree`), held party members (`PartyModelCache.CollectFree`).
  Random pool, random model, never the same model twice in a row; busy (borrowed) entries are
  skipped, never stolen; zero allocation per frame (pool lists reused).
- `LoadingView` borrows the picked entry from its cache and returns it the moment the screen hides
  (Release branches on `_aeonIsParty`), so the Aeons page / enemy preview / party picker can borrow
  again immediately. Random battle-idle clip at a random, seeded start frame, blended by real time.
- Metrics: `ffx aeon-preload:` / `ffx party-preload:` lines log ready count, seconds, alloc/gfx/managed
  MB and max tick.

## Verification

- Compile: `tools/unity.sh check` → "FFXU compile ok" (`.scratch/loading-showcase-models/check-5.log`).
- EditMode filter `LoadingScreen|LoadingView|Showcase|AeonModelCache|ReserveIdle|PartyPicker|AeonsPage|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  → **191 passed / 0 failed** (`.scratch/unity-EditMode.lskw9uQt.xml`, run log test-4), including 9 new
  `ShowcasePickerTests` (three-pool rotation + no immediate repeat, unstaged/busy aeon and busy party
  member skipped not stolen, returned entries rejoin, whole party stages, nothing resident → no pick,
  seeded pose start repeats and stays in-loop, `--no-showcase` stages nothing, borrowed aeon/party
  member return on screen hide).
- Player build: linux64 (`tools/unity.sh build linux64`, `.scratch/loading-showcase-models/build-1.log`).
- Live `--loading-check` on x-left (devsave 7, post-Valefor): see below.

## Live `--loading-check` (x-left)

- **Baseline (ffxu-dev, a66a0ff2 player, same command, `--fresh`)**: first visit to `bsil06` 1.74 s, screen
  up 1.22 s, 79 files listed; showcase is the gear pool alone (w041 spare staged 11.8 ms); PASS on the
  old base check (`.scratch/xleft/20261216-012948-2545425.log`).
- **Lane run (this player, `--fresh`, run 6)**: **PASS** — first visit 1.50 s, screen up 0.99 s (faster
  than baseline despite +2 resident caches ticking), 87 files listed; change back 0.19 s and revisit
  0.03 s, no screen either time (`.scratch/xleft/20261216-020009-3343676.log`).
- **All three pools pictured in one run**: base pick `6-showcase-party-c001-1280x720.png`, then extras
  `6-showcase-aeons-s006-1280x720.png` and `6-showcase-gear-f029-1280x720.png` (`.scratch/xleft/showcase/`).
  6 showcase screens total, never the same model twice: c004 → s006 → f029 → c001 → s008 → c003.
- **Preloads**: aeons 10/10 ready in 6.36 s (+65.5 MB alloc, max-tick 81.5 ms, yielded 250), party 7/7 in
  6.20 s (+65.5 MB, max-tick 24.3 ms, yielded 250) — both finish before the first loading screen needs them.
- **Showcase render cost** (`ffx showcase render:` per screen hide): 0.13-0.93 ms main-thread mean across
  11 draws, max 7.03 ms on one first frame of c003 (party); gear cheapest (0.13-0.16 ms). No baseline
  comparison exists (the metric is this lane's addition); the first-visit load itself got faster than
  ffxu-dev's.
- **Check fix that made this deterministic**: the base wait's list/showcase picture gates were 1.2 s/1.5 s
  after the screen came up, but a cold first-visit screen lasts ~1.0-1.3 s, so they never fired and the
  base pool pick was never seeded into the pictured-pools set — all pool evidence came from the extras
  draws. Both gates are now 1.0 s (matching the extras loop), so `1-first-visit-list`, the base `2-showcase`
  log and the base pool still fire on every cold run (runs 4-5 failed or missed pools because of this).

## Notes

- The static-facade refactor moved the model arrays above the `Cache` field in both facades:
  C# runs static initializers in declaration order (found by the EditMode suite, all 191 red).
- PartyModelCache deliberately reuses `AeonModelCache.StagedEntry` as its entry type so the loading
  view, previews and caches share one borrow/return contract (`IAeonBorrower`).
