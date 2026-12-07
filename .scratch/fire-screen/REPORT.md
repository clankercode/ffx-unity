ready fe2226d3

# B136 fire-screen

**Measure.** `FireScreenProbe` renders each catalogued fire's own Classic draws, with the game's materials, into a
48 px tile. Each fire is drawn twice, once over black and once over grey 0.2, and both are read back asynchronously.
Over black gives the light the fire adds: mean, 95th-percentile peak, coverage and hue. Over grey gives opacity,
darkening (dark smoke) and dim grey light (pale smoke). Rendering is used rather than vertex colours weighted by
texture, because the effect textures can't be read on the CPU and only a render reproduces stacked additive
saturation. Each fire gets 6 probes once its slot settles, the median locks for the visit, and flicker is the CV
across those probes. At most 8 fires go in a batch, one batch in flight. Probes run under Remastered only, never
under Classic. `--no-fire-screen` turns them off.

**Rule.** `ApplyStrengthRule` is now one rule: gain = the inverse of seen = 1 − exp(−k·gain), from the mean and the
peak (k = 1.885 / 3.392, fitted on the census). Alpha comes from opacity and temperature from the peak. Smoke is
added only where the game's fire darkens or shows grey (≥ 0.12): nagi06, lchb06, guad07 and bsvr06 get it, klyt05
and klyt01 don't. The faint-wisp guess survives only in `--fire-rule=b131`. Hue is a shader input (TEXCOORD3 tint);
`--fire-hue=game` tints a fire toward its measured hue, and orange stays the default (OWNER-CHECKS 127).
`DetectExtraFires` measures its peak per triangle and flicker over time, replacing mean×1.6 and 0.08.

**Census.** Every reachable catalogued room: before 117 fires in 30 rooms, after 120 in 29. The census compares
screen pixels per fire box from one paused frame. Classic is compared with the bare room; Remastered is compared
with its firelight-only frame. Median |ln(Rem/Cla)| fell from 0.280 to 0.217 for the mean and from 0.316 to 0.150
for the peak. Fires within ±25% of Classic's peak went from 35/85 to 50/81.

| room | Classic peak | B131 peak (×Cla) | B136 peak (×Cla) |
|---|---|---|---|
| klyt05 | 0.84 | 0.51 (0.61) | 0.70 (0.84) |
| bsyt04 | 0.34 | 0.66 (1.97) | 0.36 (1.08) |
| bsyt05 | 0.76 | 0.53 (0.69) | 0.67 (0.87) |
| nagi06 | 0.22 | 0.54 (2.40) | 0.21 (0.93) |
| azit03 | 0.32 | 0.42 (1.32) | 0.54 (1.69) |
| klyt01 | 0.52 | 0.16 (0.31) | 0.77 (1.49) |
| bika04 | 0.31 | 0.30 (0.96) | 0.33 (1.06) |

**Pictures.** `pictures/<room>.png` stacks Classic, B131 and B136 for klyt05, bsyt04, bsyt05, nagi06, azit03,
bika04 and klyt01.

**Cost.** x-left `--exclusive`, mean/p95/p99 ms, bypass on:
- azit03 (24 fires):
  - main: 2.230/3.175/5.874 → 2.360/5.780/6.675
  - render: 0.878/1.208/1.412 → 0.903/1.233/1.419
  - GPU: 2.547/4.073/4.953 → 2.694/4.531/5.223
- klyt01:
  - main: 3.078/5.084/5.399 → 3.184/5.250/5.586
  - render: flat
  - GPU: 2.909/4.444/5.137 → 2.988/4.633/5.142

Each fire is measured in one 20–40-frame window after room entry (azit03 frames 674–1080). The only hitches are the
game's own load stalls, the same before and after. EditMode `Fire|IntroFire|TorchBob` passes 47/47 and
`sweep 7 15 27` gives 3/3 exact.

**Left.**
- azit03 and klyt01 now read brighter than Classic. In klyt01 against daylight the flame looks pale; the shader's
  flame ramp is whiter than the game's orange.
- The per-room census numbers vary run to run (azit03 Classic peak 0.32–0.48).
- Warp 17:295 is unreachable (`_CIatan` is unported).
- Hue tinting stays off pending the owner's decision (OWNER-CHECKS 127).
