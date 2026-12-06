review torch-bob: land
23a277067d4118b216fb2533f51b14eb78d9ef77

Independent review of `lane/torch-bob` (brief `docs/lanes/briefs/B97-torch-bob.md`, report at `a610a02d`). Merged `ffxu-dev` up to `5d93c209` (`23a27706`), rebuilt/installed native Linux `libffx_unity_core.so`, fixed 3 real bugs in one commit each, and verified all checks, detector parity, speeds/frame rates, sweep, and exclusive before/after cost on `23a27706`.

## Findings and fixes (one commit per fix)

- `c4552375` (**High** — `FireAnchor.cs:143-225, 261-336`, `IntroFireTests.cs`): Fixed three `FireAnchor` bugs:
  1. `StepMoving` checked fast-smoothed `_centerY` (`tau=0.08 s`) against `restV=max(0.45, h*0.08)` and raw `|_latest.CenterY - _centerY| > lagV`, which broke on real 1.4–1.9 u Kilika torch puff sawtooths (leaving a torch stuck in `Moving` forever after unlocking) while falsely re-locking mid-motion on slow carries (`<0.9 u/s`) and large-brazier lifts (`restV=1.44 u` at `h=18`). Replaced with time-weighted consecutive `RestEpochSeconds=0.35 s` epoch means (`restH=max(0.24, r*0.12)`, `restV=clamp(h*0.06, 0.45, 0.85)`) and tighter `MoveSmoothTau=0.05 s`.
  2. `Settling` checked `IsOutsideEnvelope` against drifting `_centerY` while only latching `_targetMinY` downward, so an emitter already rising at spawn (`+4 u/s`) dragged `_centerY` up and locked permanently low (`-3.13 u`). Fixed with a frozen settle reference (`_settleRefX/Z/CenterY`) and a late-window `_lateMinY` re-settle check.
  3. `Step` and `SmoothAlpha` did not guard `NaN`/`Infinity` `dt`. Added finite positive `dt` guard. Validated on all 108 real `klyt05`+`ptkl01` JSONL traces across all speeds plus a new EditMode test.
- `318aaa4a` (**High** — `FireDetector.cs:244-282`, `FireRuntime.cs:198-226`, `IntroFireTests.cs`): In rooms with `>MaxDetected` (16) fires, `DetectExtraFires` emitted buckets in raw draw order without preferring already-owned (`bk.Own`) fires, churning locked anchors when draw order shifted. Worse, `HideCards` kept evicted or dropped fire IDs in `_hidden` for `HoldCaptures=30` captures, leaving them completely invisible (classic card skipped, no Remastered flame). Fixed with a two-pass owned-first emit in `DetectExtraFires` and immediate release of any `_hidden` key where `!Fire.HasTracked(id)` in `HideCards`, covered by an 18-fire EditMode test.
- `0042a657` (**Medium** — `FireReplacement.cs:161-168`, `IntroFireTests.cs`): `SuspendExtraFires()` left parked slots at `MissedCaptures=0`, so a fire extinguished during Classic survived resume as a ghost Remastered flame (for 2 captures unpaused, or indefinitely on a held `dt=0` frame). Fixed by priming active parked slots to `MissCapturesToDrop - 1` so burning fires match in Pass 1 (keeping exact locked anchors) while extinguished fires expire immediately in Pass 2; covered by a `dt=0` F7 EditMode test.
- Verified clean: adjacent torches match strictly by unique `-fpN` ID (`EffectOwners.IdAt`) and cannot swap anchors; zero per-frame managed allocation confirmed by code audit (cached `IdOf`/`IsOwnCard` delegates, fixed 16-slot `TrackedFire[]` pool, bounded `_hidden`) and `Allocations.None` EditMode test; `upstream/` untouched; privacy clean.

## Cost (`x-left --exclusive`, Kilika dock `devsave=13`, Vulkan `1861×1024`, Remastered)

| Metric (mean / p95 / p99 ms) | Before (`ffxu-dev` `5d93c209`, 12 fires + churn, 2,567 frames) | After (`lane/torch-bob` `23a27706`, 15/15 locked, 2,581 frames) | Delta |
|---|---:|---:|---:|
| Main-thread work minus present wait | `3.593 / 4.709 / 5.352` | `3.535 / 4.597 / 5.162` | `-0.057 / -0.113 / -0.190` |
| Render thread | `0.861 / 1.195 / 1.319` | `0.874 / 1.178 / 1.325` | `+0.012 / -0.016 / +0.005` |
| GPU | `2.716 / 4.093 / 4.119` | `2.704 / 4.138 / 4.158` | `-0.011 / +0.044 / +0.039` |
| Frame gap (context) | `3.897` mean (`256.6 fps`, p99 `5.673`, `400.2` draws) | `3.875` mean (`258.1 fps`, p99 `5.563`, `395.3` draws) | `-0.022` (`-4.9` draws) |

- Before `GPU during the run: others 0.5% on average, 0.8% at most (18:03:14 gnome-shell:0.8), over 10 samples; GPU busy 47% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 43% on average, 56% at most`
- After `GPU during the run: others 0.4% on average, 0.9% at most (18:14:44 gnome-shell:0.9), over 9 samples; GPU busy 47% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 26% at most`

## Checks (on `23a27706`)

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "IntroFireTests|LiveLookTests"`: `48/48 passed` (`IntroFireTests` 25/25 including `Allocations.None` and 3 new review tests, `LiveLookTests` 23/23, 0 failed).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.904 / 9.466 (0–255)` (`7`: `9.466`, `15`: `6.904`, `27`: `6.667`).
- Detector comparison (`ffxu-dev` `5d93c209` vs `23a27706`): exact match on Zanarkand campfire + opening (`znkd06-fp0`, `fp8/9/11`), Besaid village (`bsvr00`, `8/8`), Kilika temple (`klyt05`, `10/10`), Kilika cloister (`klyt10`, `6/6` locked despite 33.2 u spark spike); Kilika dock (`ptkl01`, `devsave=13`) improved from `12` churning (`fp6` toggling, `fp7/8` dropped) to `15/15` locked; negative controls clean (`slik04` `0/9` square lamps, `bsyt03` `0/5` `AlwaysAtOne` candles, `bsyt01` `0`).
- Live speed, frame rate, F7 & room change (`x-boss` headless): `ptkl01` (`devsave=13`) at 60 fps (`×0.5/×1/×2/×4/×8`, Always 1× on & off) and 144 fps (`×0.5–×8`) — all `15/15` torches `dY=0.0000 u`, `0.00 px`; `ptkl10` uncapped (`296.7–375.9 fps`, `×0.5–×8`) after room change `ptkl01 -> ptkl10` — `ptkl01` anchors cleanly wiped, all `11/11` `ptkl10` torches `dY=0.0000 u`, `0.00 px`; `--selftest-live-look` F7 round-trip on held `dt=0` frame (`ptkl01`) `PASS` (`mean RGB start→press 2.065, press→after2 0.000, start→back2 0.000`). Existing `.scratch/torch-bob/clips/{before,after}-{dock,square}-x{1,2,4}.mp4` verified (`1860×1024`, 60 fps) and visually inspected.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Follow-ups

None.
