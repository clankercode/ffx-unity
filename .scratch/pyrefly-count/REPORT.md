ready f12705db

# B109 pyrefly-count

Bigger fiends now release more Remastered pyreflies. Small fiends stay at about the approved dozen, Lord Ochu releases the 64-fly maximum, and the shared cap keeps at most three maximum-size deaths active. Sinspawn Geneaux's missing native death is also covered: all three of its deaths go to Remastered in Remastered and stay the game's effect in Classic, and its body fades instead of popping out. Classic's own effect is untouched.

## What the game's own death does

The game does not scale its Classic death by monster size.

- `upstream/ffx-rust/crates/ffx-battle/src/death.rs` (`ms_death_effect_start`) chooses only the death part and sound from the death kind: 0x29-0x2c for the four fades, 0x39 for shattering. The effect id is `MsGetEffID(counter, group, actor)`, with group 4 (0xf for shattering), the actor index and a per-actor counter. There is no monster size, model scale, bounds or radius input.
- `native/ffx-unity-core/src/fxevents.rs` (`death_of`) recognizes those calls. A traced ordinary fiend's part 0x2a effect owns about 65 additive particle draws an update for about four seconds; those are the effect record's particles, not a count computed from the fiend.
- The monster record supplies the death kind (`+0x3f5`), not a pyrefly count. The count is in the fixed effect/particle data. So there is no game size-to-count rule to copy; using the body sampler's radius is the FFXU rule.
- Classic captures confirm the routing: with `effects=classic`, the selftest reports `0 taken, 0 shown`, and the game's own effect plays. Remastered captures report the same events as `1 taken, 1 shown` (Geneaux: `3 taken, 3 shown`) and skip the Classic draws.

Formations used (developer saves only):

| Clip | Developer battle | Fiend |
| --- | --- | --- |
| small | save 15, `--battle=93,0,9` | Dingo (monster 9) |
| medium | save 15, `--battle=93,0,16` | Water Flan (monster 16) |
| big | save 15, `--battle=10,0,0` | Lord Ochu (monster 153) |
| Geneaux | save 15, `--battle=11,0,0` | Sinspawn Geneaux, Kilika woods |

Names were checked with `ffx monster list --game-dir /data/shared/ffx-game`. The cost runs use save 7 and `--battle=3,0,0`, with synthetic deaths at the same fixed sizes for the before/after comparison.

## Count, timing and budgets

`PyreSmoke.CountForRadius`:

```
radius <= 12 or NaN: 12
otherwise: 12 + floor((radius - 12) * 3)
cap: 64; +Infinity: 64
```

Examples: 12 -> 12, 16 -> 24, 20 -> 36, 30 -> 64, 200 -> 64. Live final captures: Dingo body 12.6 -> 13 flies, Water Flan 9.1 -> 12, Lord Ochu 77.2 -> 64, Geneaux boss 89.0 -> 64.

The release keeps the approved 12-fly pattern and stretches it by `sqrt(count / 12)`, so 64 flies leave over about 2.31 times as long rather than as a denser puff. `PyreFlight.LeaveAt` is unchanged for a dozen.

- One death: 64 flies maximum.
- Active death-fly budget: 192 = three maximum-size deaths. A fourth big death ends the oldest burst early; the same oldest-first rule applies when a battle has many deaths. This was chosen from the measured cost: three big deaths at once total 11.203 ms GPU mean (12.188 p95, 12.246 p99), inside the 16.67 ms frame at 60 fps. Geneaux's two tentacles and body fit exactly at 192/192.
- Arrays and the mesh are preallocated for eight 64-fly bursts (the battle maximum); no per-frame arrays are allocated. The active cap bounds the render work, while the larger backing arrays keep a new death from resizing anything.
- Allocated bytes in the cost runs: 0.0 B a frame with and without.

## Geneaux / boss death fallback

`FFXU_FX_DEATH_TRACE` tracing showed that Geneaux's two tentacles call the native `op_et_eff` death path, but the main battler does not: its actor alpha stays 1, the battler disappears, and the actor is then hidden. There was therefore no native death event for PyreSmoke to take, and no native body alpha curve to follow.

The fix is battle-state based, not an HP write or forced target:

- `ActorDeathWatch` maps monster battlers to monster actors by order, waits two updates for a native death call, suppresses slots that did get one, and fires once per battler.
- `RemasterRuntime` synthesizes the missing `FxEvent.Death` and offers it to `EffectReplacements.Take`, so the normal Remastered replacement path handles it. Native `death_of` is unchanged.
- `StateView3D.FadeActor(slot, update, 16)` supplies the missing body fade. `ActorFader` clones only that actor's character/cloth materials, drives `_ActorAlpha` with alpha-over blending and no depth write, and restores the originals afterward. Classic gets the same fallback fade while its own death effect continues.
- The unused `MsDeathEffectStart` hook was removed; `fx_hooks()` remains 15.

Live final Geneaux, Remastered: `3 event(s) from the game, 3 taken, 3 shown`, 192/192 active flies, `ffx actor fade: slot 11 starts at update 1177 over 16 updates (the game gave no alpha)`. Classic: `3 event(s) ... 0 taken, 0 shown`, actor fade at update 1175, the game's own effect. No HP writes or target forcing are used.

## Clips

All clips are 240 frames at 60 fps (4.000 s), captured on x-left with developer saves. Side-by-side movies are 3722x1024; the single Classic movies are 1862x1024 (a two-pixel pad for H.264); the sandbox is 3840x720.

| File | Contents |
| --- | --- |
| `clips/small-before-after.mp4` | Dingo, fixed 12 before / dynamic after, Remastered |
| `clips/medium-before-after.mp4` | Water Flan, before / after, Remastered |
| `clips/big-before-after.mp4` | Lord Ochu, before / after, Remastered |
| `clips/big-remastered-classic.mp4` | Lord Ochu, final Remastered beside the game's Classic effect |
| `clips/big-classic.mp4` | Lord Ochu, Classic alone |
| `clips/geneaux-before-after.mp4` | Geneaux, before (two native deaths, boss missing) / after (three deaths, body fade), Remastered |
| `clips/geneaux-remastered-classic.mp4` | Geneaux, final Remastered beside Classic |
| `clips/geneaux-classic.mp4` | Geneaux, Classic alone, with the fallback body fade |
| `clips/sandbox-three-sizes.mp4` | Sandbox radii 12 / 16 / 30 side by side: 12 / 24 / 64 flies, same camera |

Raw 60 fps PNGs are beside them under `clips/<name>/{before,after,classic}/` and `clips/sandbox/r{12,16,30}/`. Every directory has 240 frames. The final capture logs, including the boss fallback and active-cap figures, are in `.scratch/xleft/`.

## Cost

Method: `--fx-cost=1 --fx-cost-radius=30` for one big death, `--fx-cost=8 --fx-cost-radius=10.5` for eight small deaths, ten alternating with/without segments at 60 fps, 1861x1024. "With/without" are mean/p95/p99 milliseconds. The fixed-12 baseline player was rebuilt from the same final merged source and cost tooling with only `CountForRadius` pinned to 12. Logs are `cost/before-*.log` and `cost/after-*.log`.

| Case | Main with | Main without | Render with | Render without | GPU with | GPU without | GPU delta |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Big before | 4.013 / 4.507 / 4.742 | 2.642 / 3.006 / 3.299 | 1.179 / 1.368 / 1.638 | 0.866 / 1.181 / 1.255 | 3.718 / 4.727 / 4.967 | 2.958 / 3.343 / 3.357 | 0.792 |
| Big after | 6.918 / 7.959 / 8.414 | 2.683 / 3.232 / 3.482 | 1.208 / 1.391 / 1.489 | 0.889 / 1.246 / 1.365 | 7.337 / 7.351 / 7.728 | 3.142 / 4.187 / 4.413 | 3.894 |
| 8 small before | 9.151 / 10.782 / 12.711 | 2.500 / 2.906 / 3.087 | 1.182 / 1.382 / 1.522 | 0.907 / 1.203 / 1.306 | 6.150 / 6.460 / 7.245 | 3.301 / 4.040 / 4.309 | 2.760 |
| 8 small after | 9.233 / 11.181 / 12.738 | 2.519 / 3.020 / 3.419 | 1.154 / 1.339 / 1.563 | 0.846 / 1.162 / 1.264 | 6.182 / 6.635 / 7.319 | 3.047 / 3.354 / 4.329 | 3.068 |
| 3 big after (cap) | 9.919 / 11.710 / 13.996 | 2.619 / 2.996 / 3.167 | 1.226 / 1.615 / 1.723 | 0.881 / 1.212 / 1.292 | 11.203 / 12.188 / 12.246 | 3.127 / 4.030 / 4.335 | 8.234 |

The eight-small case is within the existing 4.0 ms GPU budget (3.068 ms), with no allocation. The 64-fly big case is deliberately more expensive than the old 12-fly effect; the cost harness still prints its legacy 0.5 ms-per-burst budget as `NOT within` (the fixed-12 big baseline, at 0.792 ms in this final run, does too). That label is a measurement against the old small-death budget, not a pass/fail check in the brief. The active-fly cap is the crowd budget: three max-size deaths are 192/192 active and total GPU mean/p95/p99 11.203 / 12.188 / 12.246 ms; a fourth ends the oldest burst instead of adding more work.

## Checks

- `tools/unity.sh check`: passed (`FFXU compile ok`).
- `tools/unity.sh test EditMode PyreSmokeTests`: 43/43 passed, including count rules, longer release timing, and the shared cap.
- `tools/native.sh test`: 308 passed, 0 failed, 4 ignored (305 in `ffx-unity-core` plus the small suites).
- Final `tools/unity.sh build linux64`: succeeded, 0 errors.
- `python3 -I tools/check-privacy.py`: clean before each commit.
- `ffxu-dev` is merged at `f12705db`; the final player is `.build/player/linux64`.
- Clips and cost runs were made on `690e6908`; the later drops-3d merge only added results-screen UI/tests/docs and does not touch effects, rendering, battle code or this cost harness. The final build and checks include it.

The lane is committed on `lane/pyrefly-count`; nothing was pushed and `tools/wt.sh land` was not used. Temporary run folders and copied capture frames were removed from x-left and x-boss after the evidence was copied here.