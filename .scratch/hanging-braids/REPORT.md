ready 8fd5d8383

# B305 hanging-braids: report

**Design.** After B245's refine, `HairStrands.Solve` finds up to 8 chains of 6 nodes per part, only for strands
hanging off the head: tip (centre of the last 20%) below the head centre, further out than the root, ≥1.25 radii
away; root ≤0.5 radii above the centre. Scalp and crown locks stay on B185. `PartyHairRuntime` steps chains in
world space per drawn frame, substeps ≤1/60 s:
- target = rest shape turned by a share of head tilt (40°–80°: a nod or 35° battle stance keeps it);
- spring damped against the target's velocity (no trailing at a run), PBD lengths;
- head sphere, neck, shoulder and torso capsules; floor = lower of root and head bottom;
- paused clock: nodes keep their offset from their target (battle close-ups still animate).

The shader blends segment matrices by u, normals and tangents too. Classic: gated off.

**Reset.** Room change, cut, game-time gap >0.35 s, new model, head jump >10 units, node >3 lengths off, strands off.

**Rest-shape error.** Standing HD Rikku: hang 0.00, offset 0.01–0.02. Battle: hang 0.00, Yuna 0.3 (1.0 before the
pause fix).

**Pictures** (`sheets/`): `c107-lie-before-after-r3` (lying: braids fall groundward, no loops),
`c107-stand-before-after`, `yuna-battle-*`, `kimahri-battle-*`, `classic-lie90-t180` (0 strands). Running: no live
close-up; see `WalkingAtASteadySpeedKeepsTheAuthoredShape`.

**Tests.** `check` ok (and on 8fd5d8383); `Hair|Cloth|ModelDetail|PartyHair` 236/236 (census dir);
HairStrandTests 20/20; 11 mutations each fail their test (`mutations.txt`).

**Cost** (x-left exclusive, b5f79baa3, on − off, ms):

| Scene | Driver | Main mean / p95 | GPU mean / p95 | Alloc |
|---|---|---|---|---|
| Battle, 3 chars | +0.21 | +0.22 / +0.18 | +0.05 / 0.00 | 0 B |
| Field HD | +0.19 | +0.28 / +0.77 (noisy) | +0.12 / +0.03 | 0 B |

Main is just over the +0.2 aim.

**Sweep.** 7/15/27: 3/3 exact (b5f79baa3).

**Correction.** 735d41c27's message says Yuna's tie vanished: a misread half-size sheet (tie pixels 181 off / 176
on). The fix stands (test, live offset).

**Follow-ups.** WriteRows roll near 180°; culling bounds when lying; `--pose-lie` + `--pose-head`; no runtime glue
test. B302's rest target needs bone chains, so it can't drive bone-less HairSurface sheets; c007's ribbon braid
is game cloth.

**Owner check.** Remastered, azit04 (HD Rikku): standing, braids keep their shape; lying or upside down, they fall
to the ground, no loops over the head. Yuna's ties and Kimahri's mane look as before in battle. Classic unchanged.
