land
reviewed head 700fd58fd

## Findings

1. **Over-aggressive outlier pruning in `da3c97c32` (`CoreKeepScale = 2.2f`):**
   Triggering the O(n²) density filter whenever any vertex exceeded `2.2×` median radius dropped real anatomy on **9/10 aeons** (all except Yojimbo), Gold Element (`184–189/192`), and most fiends. Per-portrait assessment of `census-aeons.png` and `census-fiends.png` (noting that `da3c97c32` also added `AeonSettled`, so `PRE` in `census-aeons.png` was captured mid-summon while `AFTER` was settled):
   - **Anima (`22%→83%` Rem/Classic, `22%→82%` `sins02_02`):** **Better** — chains (`290×39×259`, `3.5–7.1×` median radius) drop cleanly (`148/192` core pts), restoring `humanoid` head-and-shoulders framing (`radius 169.2→22.6`).
   - **Valefor (`57%→88%`):** **Worse (fixed)** — `Core` dropped 21 wing vertices (`171/192`), cutting rest wingspan `58.5→34.6` (`-41%`) and shrinking `radius` to `15.6`, turning her into a cramped torso/wing-joint crop.
   - **Mindy (`43%→74%`):** **Worse (fixed)** — `Core` dropped 17–21 wing/body vertices, regressing her mode `midpoint→humanoid` (`11.0/8.5 = 1.29`) and framing an off-center `radius 2.0` helmet crop (`TL 97% BL 99% BR 31%`).
   - **Ixion (`87%→80%`):** **Worse (fixed)** — `Core` dropped 7 tail vertices at rest (`length 47.6→35.5`), regressing `quadruped→midpoint` (missed by `REPORT.md`) and cropping tightly onto his mane/neck.
   - **Bahamut (`61%→84%`):** **Same once settled, over-trimmed in `da3c97c32` (fixed)** — `da3c97c32` dropped 15 outer wing/wheel vertices (`177/192`, `height 82.3→53.9`, `length 64.3→47.4`). After our fix he keeps `192/192` points (exact B37 rest shape `82.3×64.3×41.9`); the `61%→84%` visual delta from `PRE` was mid-summon landing pose vs settled combat stance (recognizable crossed-arms body + wings).
   - **Ifrit (`57%→75%`):** **Same/better once settled (fixed at rest)** — `da3c97c32` dropped 31 rest vertices (`161/192`), though posed was `191/192`. After our fix (`192/192` rest & posed) he shows a clear settled head-horns-and-shoulders frame (`75%`, identical to B37 settled).
   - **Shiva (`47%→45%`), Cindy (`47%→47%`), Sandy (`53%→54%`):** **Same** — `da3c97c32` trimmed 17–26 vertices on each; all now stay `192/192` with clean silhouettes (Sandy's pose change was `AeonSettled`).
   - **Yojimbo (`68%→49%`):** **Same** — `192/192` points before and after; the narrower fill is his settled side-facing battle stance vs mid-summon front-facing pose.
   - **Fiends (`census-fiends.png`):** **Piranha B (`31%→25%`)** is **same** (`192/192` pts; pre-existing swim-cycle phase). **Larva, Gold Element, Dingo, Water Flan, Aerouge, Geneaux, Tentacle A, Qactuar** are **same** (though Gold Element lost up to 8 pts at wider orbit angles under `2.2×`, now `192/192`). **Condor (`52%→59%`), Melusine (`50%→62%`), Kusariqqu (`45%→51%`), Buer (`57%→69%`), Piranha A (`76%→85%`), Adamantoise (`50%→60%`)** were slightly tighter (`same`/`better`), though `2.2×` trimmed 8–35 normal wing/tail vertices on each; gating at `CoreTriggerScale = 4.0f` restores B37's `192/192` fast path on normal bodies while still pruning true far thin outliers (`> 4.0×` median radius).
2. **Party members (all 7, FFX + FFX-2 models, HD on/off, both looks):**
   Confirmed unchanged in code (`BattlePortraits.Aim` routes `b.Index < 8` through `PersonFrame` and never calls `PortraitFraming`) and visually across all 7 party members + FFX-2 Yuna/Rikku in Remastered (HD off / HD on) and Classic (`.scratch/ctb-chains/party-sheet-review.png`, plus final-build spot check on `700fd58fd`).
3. **Cost & allocations:**
   - **Found & fixed:** `BattlePortraits.Modes` called `Core` twice per frame for every `Quadruped` (`CoreCentre` + `Fit`), `Fit`'s `n < 6` fallback called `Core` a second time, `Core` ran `float.IsFinite` 4× per point plus inside the O(n²) inner loop, and scratch arrays started at 256 (below `Posed`'s 320-point rigid-box ceiling).
   - **Measured after fixes:** EditMode microbenchmark (`FitFallbackRunsCoreOnceAndSteadyStateAllocatesZeroBytes`, 192-point bodies): **`55.0 us/call`** on the O(n) fast path (used by 9/10 aeons and normal fiends), **`97.4 us/call`** on Anima's O(n²) outlier density pass, **`0 B` allocated** across 400 calls plus a 320-point rigid box. Live `BattlePortraits.Render` `own` CPU time on `x-boss` hidden (`--portrait-cost=3`, `x-left`'s GPU benchmark lock was held by another lane, so `x-boss` GPU/frame times are not cited as benchmarks): `0.4864 ms/f` across 5 non-party avatars/f (Magus Sisters + Larva + Gold Element, all fast path) and `0.4516 ms/f` across 3 avatars/f with Anima's outlier pass active every frame (`PortraitFraming` adds `0 B/f`; the `336`/`528 B/f` in `BattlePortraits.Render` is pre-existing `48 + 96 B/avatar` outside `PortraitFraming`).

## Fixes

- `e5f123324` — Merge `ffxu-dev` into `lane/ctb-chains`.
- `3b74a3216` — `PortraitFraming.CoreTriggerScale = 4.0f` gate: normal winged/tailed/limbed/orb bodies stay on the O(n) fast path (`192/192` pts, preserving Valefor's wings `radius 15.6→21.4`, Mindy's `midpoint` mode `radius 2.0→7.6`, Ixion's full rest length `47.6`, Bahamut/Shiva/Ifrit/Cindy/Sandy/Gold Element `192/192`) while Anima's chains (`3.5–7.1×`, `148/192`, `humanoid`, `83%`) and far thin outliers still prune cleanly. Fail-first tests `WingedBodyKeepsFullWingspanAndMidpointFraming`, `QuadrupedWithNaturalTailKeepsQuadrupedMode`, and `CompactWingedBodyDoesNotFlipFromMidpointToHumanoid` failed before (`29/31`) and passed after (`47/47` with `WeaponGroupTests`).
- `700fd58fd` — Single-pass `Core` + `FitCore` + `MeanPoint` (eliminates duplicate `Core` calls in `BattlePortraits.Modes` quadruped yaw and `Fit` `FrameAll` fallbacks), single finite-point compaction into pre-sized 512-element scratch for a branch-free O(n²) density loop and `0 B` steady-state allocation. Fail-first test `FitFallbackRunsCoreOnceAndSteadyStateAllocatesZeroBytes` failed before (`CoreCalls = 2`, expected `1`) and passed after (`82/82`).

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Portrait|BattleHud|Ctb|WeaponGroup"`: **82/82 passed** (0 failed).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live checks (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains-review`, developer saves only, player `700fd58fd`):
  - Full 10-aeon census + Anima Classic (`devsave=109 --battle=34,0,0`), visually inspected in `.scratch/ctb-chains/census-aeons-review.png`: all 9 non-Anima aeons `192/192` pts with B37 modes/silhouettes intact (Valefor full wings, Mindy restored to `midpoint`, Ixion full body), Anima `humanoid` `83%` in both Remastered and Classic, Larva & Gold Element unchanged.
  - Thunder Plains fiends (`devsave=12 --battle=34,0,1`): visually inspected, clean.
  - Party portrait sheet (all 7 party members + FFX-2 Yuna/Rikku, Remastered HD off/on and Classic), visually inspected in `.scratch/ctb-chains/party-sheet-review.png`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ctb-chains-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches (`7: 9.22`, `15: 6.895`, `27: 6.68`; median / worst `6.895 / 9.220` <= 12).
- Cleanup: `x-left clean --all` (removed `295M`), `x-boss clean --all` (removed `361M`), and local temporary logs/fetches removed. Left in `.scratch/ctb-chains/`: the implementer's files plus `census-aeons-review.png`, `party-sheet-review.png`, and `REVIEW.md`.

## Follow-ups

- None blocking landing.
- Out-of-scope pre-existing observation: `--look=classic --x2-rikku=on` frames Rikku's boot (`person`, `y=0.0`) because `FindHead` misses the head bone when the X-2 retargeted rig is unmapped in Classic look (Remastered HD off/on frames her face cleanly via `person (rig)`).
- Out-of-scope pre-existing observation: `BattlePortraits.DrawCell` allocates ~`96 B/avatar/frame` (`foreach` over `IReadOnlyList<Actor>`), unrelated to `PortraitFraming` (`0 B`).

## Owner check

Summon Anima, Valefor, Ixion, Bahamut, and the Magus Sisters in battle (Remastered and Classic): Anima's CTB portrait is a tight head-and-shoulders close-up free of chains, while Valefor keeps her full wingspan, Mindy stays a full wasp silhouette, Ixion keeps his full silhouette, and all 7 party members (FFX and FFX-2, HD on/off) remain unchanged.
