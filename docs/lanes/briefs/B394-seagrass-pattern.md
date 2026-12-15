# B394 seagrass-pattern: underwater grass shows diagonal stripes

Owner reports, build 193/194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15c/reports/2026-12-15_1752_bjyt02/` (Baaj Ruins Underwater Hall, map 49 `bjyt02`): "the strips on the underwater grass all make it
   seem like it's lined up or there's a pattern there. It shouldn't do that. the lines are at like a 30 degree angle
   going from top left to bottom right."

## What is known

- FFXU's grass: `Runtime/Look/Foliage/` (`FoliageGrass`, `FoliageGrass.shader`, R6/B141), underwater flora
  `Runtime/Look/Flora/FloraUnderwater.cs` (R9, B381 baaj-underwater). A visible diagonal pattern points at placement
  on a regular grid/hash with too little jitter, or a wind/sway phase that is a linear function of position.

## Do

1. Find the source of the alignment (placement, rotation, height, colour or sway phase); break it with proper
   per-blade randomness (blue-noise or hashed jitter, random yaw, phase from a hash) for every grass and flora kind, not
   just underwater.
2. A test that fails first: a statistic over placements/phases that a regular pattern fails (e.g. a directional
   autocorrelation or FFT peak).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora"`; live before/after pictures at the owner's view
  and one land grass room, both looks; cost unchanged; sweep 7 15 27 exact.
