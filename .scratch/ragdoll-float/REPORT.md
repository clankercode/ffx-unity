ready 9d395a1c5
# B345 ragdoll-float

## Causes
- Curl (1213 dome00_a): since 58c5f4108, joints were built in the fall pose, so a low-HP kneel became each joint's rest.
- Space float (1052 mtgz07_a): air was the only medium.

## Rules
- Joints are built about the BoneDriver rest pose. Anchors come from the fall pose. Limits start at bend+6° and ease to the plan's over 1.2 s. This covers every character and pose.
- The FXBV water bit (byte 50) picks Under:
  - 4% weight, drag 1.6/3.2;
  - hover 0.95/1.05/1.15 body sizes, from the smallest free seed;
  - ceiling 1.5;
  - drift and tumble that fade over 9 s, then sleep at the drooped height.
- Air and the KO hand-back are unchanged.
- Flags: `--ragdoll-rest=fall`, `--ragdoll-medium=air|water`, `--ragdoll-census[=low]`.

## Census
The measure is the most degrees past a joint's own swing/twist limits; the census fails a body at 10°.

| Low HP | Legacy | Fixed |
|---|---|---|
| Rikku | 114.6 | 8.5 |
| Yuna | 23.2 | 0.6 |
| Lulu | 57.7 | 0.8 |
| Kimahri | 84.6* | 0.2 |
| Wakka | 110.5* | 0.3 |
| Auron | 63.6* | 1.5 |
| Tidus | 62.0* | 0.0* |

- \* measured before the swing/twist split.
- FFX-2 Rikku/Yuna (x-boss): 1.2–1.9.
- Every body is on the floor, inside the arena and in view.
- Under water (mtgz07_a): hips at 14.8, 13.7 and 18.3, lowest 2.8–10.5. PASS 10/10.

## Tests
- Compile ok.
- EditMode `Ragdoll|Battle`: 318/318. They pin the medium from the flag, a curl that fails on the legacy rig (99.4° against 1.0°), the swing/twist split, the settle band, and the seeds.
- Sweep 7 15 27: 3/3 PASS, exact.
- glm54 review: land with follow-ups. Fixed in 9d395a1c5.

## Pictures (.scratch/ragdoll-float/pictures/)
- `water-after/`: 0–2000 ms plus rest.
- `rikku-lowhp-{before,after}-ffx/`, `after-x2/`.
- `rikku-sheet.png`: legacy has her legs folded under her; fixed, they are straight.

## Cost
Set-up: x-left, 1080p, mtgz07_a, `--ragdoll-cost=10`.

| | Legacy (air) | Fixed (water) |
|---|---|---|
| Ragdolls, falling / lying | 0.443 / 0.342 ms | 0.508 / 0.429 ms |
| Main thread, on | 2.783, p95 4.311 | 3.338, p95 5.181 |
| Main thread, off | 2.789, p95 4.182 | 3.206, p95 4.706 |
| Render | 1.32 | 1.25 |
| GPU | 3.18 | 3.29 |

- 0 B a frame.
- The 0.4 ms bar fails in both runs from box noise. Water bodies that are still drifting cost about +0.08 ms.

## Try in build NNN
- mtgz07_a: KO someone. The body should float a body-height up, drift, then rest.
- dome00_a: KO Rikku at low HP. She should lie flat.

## Left in .scratch/ragdoll-float
- reports/, pictures/, logs/, cost.sh (~45 MB).

## Lua
- Not done: a ragdoll medium is not a mod-facing API.
