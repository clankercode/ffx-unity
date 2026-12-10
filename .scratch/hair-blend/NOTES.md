# B225 hair-blend: working notes (lane scratch, not committed)

- `tools/unity.sh quickbuild` is only a .NET compile check: it does NOT change the player. A player with new code comes from
  `tools/unity.sh build linux64 --scripts-only` (after `tools/unity.sh csproj` when files were added). Every "after" run
  taken before 2026-12-11 05:00 used the base player by mistake (identical files, `diff -rq` empty) and is void.
- The pose check's clip JPEGs have their rows bottom first: flip them up-down before reading (the PNG stills are upright).
- Branch order: a7b3d1a6 -> e84cd5c3 (pose close-up from behind and above + material dump) -> 69c2c846 (card rule) -> docs -> reports.
  `.build/player/base-linux64` = a7b3d1a6, `.build/player/basecam-linux64` = e84cd5c3, `.build/player/linux64` = tip.
- Owner's view: `--pose-closeup=c002 --pose-closeup-turn=180 --pose-closeup-lift=50 --pose-closeup-distance=150 --pose-closeup-sweep=30 --pose-clip=60`
  (still `closeup-c002-02-t180.png` = behind and above; `clip-closeup-c002-02/0000.jpg` = same camera, settled).
- Sway seam (the lead's (a)): PartyHairMeshPrep.AnalyzeStrands, lines 651-692: each strand card gets its own field,
  `t = geodesic / maxGeo of that card`, `cant = t * t * lenScale`, `lenScale = clamp01(maxGeo / 0.75)`, and its top band
  (`band = clamp(h * 0.15, 0.04, 0.16)`) is pinned as roots whether or not it touches the scalp. A short outer card over a
  long inner card therefore swings more at the overlap than the card under it, and an inner card that starts under an outer
  card is pinned where it should follow it. Fix idea: one amplitude for a position (stacked cards take the inner card's
  level at the overlap; a root band that lies under another card inherits that card's motion instead of being pinned).
- 2026-12-11 06:3x state: real players exist now (full builds: `.build/player/basecam-linux64` = e84cd5c3 with the close-up camera,
  `.build/player/linux64` = lane tip fe9edfe7 with the card rule; both verified by DLL strings). `tools/unity.sh build linux64 --full`
  takes ~6 min; `--scripts-only` works only when no asset changed since the last full build (shaders count as assets).
  Chain master6 (pid in master6.pid, log logs/chain5.log: BUILD OK, SWEEP FIX exit=0, then OWNER VIEW DONE, BOSS RUNS DONE, ROUND3 DONE)
  runs all "after" sets (ob-*/oa-* owner's view, after*, afterpc-*, chk-*-after, benches, sweep-fix).
- Sway seam data (scratch EditMode HairStackScratchTests, logs/stack-census.txt): c002 has 14 cards and no card contact within 0.1;
  c102 has 53 cards, 1137 roots; back = top cap cards 15/16 (y -16.45..-15.74) over long strands (cards 20-26, tops at y -15.6..-15.06,
  4-8 pinned roots, w 0..1). First rule tried (a far-from-head root end under another card follows it) inflates through the dense
  crown cluster (followed roots end at w 1.0): not safe as written; PartyHairMeshPrep.cs currently holds that patch (uncommitted).
