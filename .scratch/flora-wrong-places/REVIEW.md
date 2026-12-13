land with follow-ups
reviewed head b1a8d3933

# B295 flora-wrong-places — review (Opus, high)

Lane head reviewed: 032c521f6 (report to 4012fd0db, review prompt c5fe43593). ffxu-dev was merged twice:
28237776d (d4b181130) and b1a8d3933 (5a5ccd956). Neither merge touches flora, foliage or water files.

## Findings

1. **The rules are general. None of them is a room list.**
   - `FoliageRules.IsSandSurface` keys only on the ground texture's measures:
     - colour share in the sand hue band (25-56°, saturation .12-.75, value > .30) ≥ .85;
     - mean luminance ≥ .44 and saturation ≥ .22;
     - crevice share < .03 and dark-tail ratio ≥ .75.
     It reads no room data.
   - `FloraBiomeRules.IsDesertRoom` keys on mesh data: no grass-ground parts, and sand covers ≥ 75% of the level
     floor area (faces with |n.y| > .7).
   - `AllowsSeaFlora` keys on the room's live signals: R12's indoor factor (< .85), and either a sky or wind > .05.
   - False positives of `IsSandSurface` are harmless. Light planks, fabric and stone (Luca, Besaid huts) can pass,
     but sand only refuses room moss. Most hits refuse 1-15 mats in beach rooms where moss on sand was wrong anyway.
   - False negatives: none seen. Dirt paths (lum .41) keep their moss (mihn06, the test
     `SandNeverTakesMossButDirtStillDoes`).
2. **Gagazet cave (mtgz06): the lane's claim was wrong; nothing is lost.**
   - The lane's census and report said mtgz06/07 lose their seabed plants. The census copies B126's *offline*
     indoor factor, 1.0.
   - Live, mtgz06 has indoor 0.00 [sky=False, ceil=0.05] and wind 0.66 (Exposed), so `AllowsSeaFlora` is true.
   - x-boss before/after runs both give underwater 24,309 (20,248 sea grass, 1,777 kelp, 789 coral, 1,495 motes).
   - So the cave pool keeps its plants. That is right: it is a natural pool open to the mountain wind. No code fix
     is needed.
   - The README said "Gagazet caves get none". **Fixed in 275050a00**: the README now says the gate reads the live
     indoor factor, names the rooms it really refuses (bvyt10, lchb04/05), and says mtgz06 keeps its plants.
   - Owner check 4 in REPORT.md is wrong for the same reason. The owner-check text below replaces it.
3. **Census sea column ≠ live, both ways.**
   - Census says sea refused, but live it is allowed: mtgz06. Live indoor is 0.00, not 1.0.
   - Census says refused, live agrees, and nothing visible changes:
     - dome07 (indoor 1.00) and mcyt02: 0 underwater items before and after.
     - mcyt02's live indoor factor read 0.00 in the legacy run and 1.00 in the new run. This is a load-timing
       wobble in R12's ceiling probe, outside this lane.
     - lchb04: 0 items before and after.
   - Live, the lane's change to the sea gate shows only in bvyt10: 1,749-2,054 → 0. That is the room the owner
     reported.
   - Follow-up (a): regenerate the census sea column from live indoor factors.
4. **FloraViewFade is cheap and correct.**
   - It is per vertex, with one `UNITY_MATRIX_P[1][1]` read and no texture reads. It scales geometry, so MSAA
     resolves it like any other edge.
   - Flora shaders have no ShadowCaster pass. DepthOnly and DepthNormals use the same vertex function, so a faded
     plant leaves no depth or SSAO ghost.
   - It works from the drawing camera's lens, so third person, first person and cutscene cameras all follow it.
   - bvyt10 (owner cameras own1/own2, x-left): no flora wall, with or without the legacy flag. With the legacy flag
     the owner views look the same: the 2,054 legacy sea items are not in those two shots.
   - mihn02 first person, new vs legacy, looks the same. The 9% pixel difference is sway between frames; near grass
     is still drawn. The fade only bites for an item that fills > 40% of the view height.
5. **Classic pays nothing.**
   - `Tick` returns on Classic/Off before the global `_FloraViewFadeOff` is set.
   - The rules run only in the Remastered room build. The flora shaders draw only on the Remastered path.
6. **Dev flags.**
   - `--flora-legacy-b295` reads as `BuildFlavor.IsDev && Flag(...)`.
   - `--foliage-any-state` lives in FoliageSelfTest, which runs only under `--selftest-foliage`.
   - Both are documented in docs/dev-tools.md. Neither is set or read in a normal run.
7. **Tests.**
   - Mutation: I replaced `AllowsSeaFlora` with `true`. FloraWrongPlaces then ran 6 tests: 5 passed, and
     `SeaFloraOnlyUnderOpenWater` failed (exit 8). After restoring, all pass.
   - The lane's own neg/ run: 5 of 6 tests fail with their rule stubbed. The negatives test passes either way by
     design.
   - `EveryFloraShaderFadesItemsThatFillTheView` is a source-text check: it catches a shader losing the call, not a
     wrong constant. That is acceptable.

## Fixes

- 275050a00 `lane(flora-wrong-places): README sea gate keeps Gagazet's open cave pool`: docs only. The README
  sea-gate paragraph now matches the live behaviour.

## Census (224 rooms, 22 change) — verdicts

| Room | Change | Verdict |
|---|---|---|
| bika00 (Oasis) | desert → not natural, moss 32 → 0 | right (owner report 1); x-left picture: sand bare, palms/pond plants kept |
| bvyt10 (Via Purifico) | sea refused | right (owner report 2); live 1,749-2,054 → 0, own1/own2 pictures clean |
| bvyt09 (Via Purifico) | sea refused (census) | right: same tunnels, no sky, wind .04 |
| bjyt03, bjyt08 (Baaj) | sea refused (census) | right: flooded indoor halls, no sky, wind .04 |
| dome07 (Zanarkand dome) | sea refused | right; live 0 items before and after (no visible change) |
| mcyt02 (Macalania temple) | sea refused | right; live 0 items before and after |
| lchb04, lchb05 (Luca pools) | sea refused | right: covered stadium pools; live lchb04 0 before and after |
| mtgz06 (Gagazet cave) | sea refused (census only) | **census wrong**: live allowed, 24,309 items kept |
| mtgz07 (Gagazet) | sea refused (census only) | not run live; same family and wind as mtgz06, so expect allowed |
| bsil00/01/02 (Besaid beach) | moss 43→31, 89→74, 35→31 | right: the refused mats sit on the beach sand; meadows untouched |
| bsvr00/01 (Besaid village) | moss 82→80, 94→89 | right: sand patches; village stays green (lane pictures) |
| genk00/01/15 (Moonflow) | moss −1, −2, −4 | right: sandy banks; riverside green kept |
| kino04 (Mushroom Rock) | moss 28→24 | right: sandy ledges; live 23,990 sea items kept |
| klyt01 (Kilika) | moss 42→41 | right: one beach mat |
| lchb13 (Luca) | moss 235→225 | harmless: pale paving read as sand; it only loses 10 moss mats in a city |

Besaid (8/8 natural), Mi'ihen (moss 467 → 467), Kilika (64 → 63), Macalania woods (mcfr06 live: unchanged), Calm
Lands and the Gagazet slopes keep their greenery.

## Checks

- On 28237776d: `tools/unity.sh check` compile ok; `test EditMode "Flora|Foliage|Underwater|Water"` 228/228.
  (Try 1 died in Unity's bee_backend with "closed pipe", a known flake; the rerun passed.)
- On b1a8d3933 (after the second merge): compile ok; the same filter 228/228.
- Live x-left, synced from c5fe43593. The lane code is unchanged since then; the merges brought in no flora
  changes.
  - bika00, bvyt10 own1/own2 (new + legacy), mihn02 third person, mihn02 first person (new + legacy):
    selftest PASS. I looked at the pictures myself.
- Live x-boss: mtgz06, kino04, lchb04, dome07, mcyt02 and mcfr06, before/after. mtgz06 was also run with 4 pool
  cameras: underwater count kept; the pool is barely in frame.
- Cost: bika00, x-left windowed `--exclusive`, `--foliage-cost=10`. Before = `--flora-legacy-b295` in the same
  player. Main-thread work and GPU, mean (p95), ms:

  | run | off: main | off: GPU | all flora (+detail): main | all flora: GPU | GPU others |
  |---|---|---|---|---|---|
  | before | 2.886 (4.861) | 2.800 (3.590) | 2.891 (4.430) | 2.881 (4.625) | 4.6% |
  | after | 2.689 (4.222) | 2.604 (3.577) | 2.782 (4.266) | 2.663 (3.638) | 4.7% |
  | before2 | 3.608 (6.224) | 3.182 (3.604) | 2.702 (5.341) | 2.854 (4.764) | 9.7% |
  | after2 | 1.873 (2.854) | 2.242 (3.439) | 1.966 (2.997) | 2.364 (3.577) | 0.4% |

  - With all flora on, after is cheaper in both pairs: GPU −0.22 and −0.49 ms, main −0.11 and −0.74 ms. Part of
    that is fewer sand moss mats.
  - before2 had 9.7% other GPU use (headless Chrome), so pair 1 is the cleaner comparison. There is no regression.
- Sweep 7 15 27 (`FFXU_XLEFT_DIR=…/flora-wrong-places-review`): 3/3 PASS, checkpoint matched, exact map/update
  matches; mean RGB 9.3 / 6.9 / 6.7.
- Both boxes cleaned (`--host x-left clean --all`, `--host x-boss clean --all`).

## Follow-ups

a. `tools/foliage-census.py` / the lane's `census_b295.py` take the sea gate's indoor factor from B126's offline
   signals. Live R12 differs (mtgz06 1.0 vs 0.00). Feed the census the live factor, or mark that column as an
   estimate.
b. R12's ceiling probe reads mcyt02 as 0.00 in one run and 1.00 in another. The indoor factor is not stable across
   loads; the sea gate and joint plants both depend on it.
c. `IsSandSurface` also passes pale planks, fabric and paving (lchb13 −10 moss). It is harmless today. A
   flatness or tile-pattern term would tighten it if sand ever gates more than moss.
d. `EveryFloraShaderFadesItemsThatFillTheView` is a text check. A shader-math EditMode test of
   `FloraViewShare` at the .40/.70 edges would catch wrong constants.

## Owner check (replaces REPORT owner check 4)

1. Oasis (bika00), Remastered: the dunes, in shade or sun, stay sand-coloured with no green moss. The palms and the
   plants at the pond edge are still there.
2. Via Purifico (bvyt10), Remastered: no sea grass, kelp or coral in the flooded tunnels.
3. Via Purifico entry cutscene, Remastered: nothing green covers the camera.
4. Besaid, Kilika woods, Mi'ihen, Macalania forest: flora as before; Besaid's beach sand has a few fewer moss
   patches.
5. Gagazet's underwater cave (mtgz06): it **keeps** its sea grass, kelp and coral. The live room reads as open to
   the mountain wind (indoor 0.00, wind 0.66), so the rule treats it as natural water. The lane's report wrongly
   said it would lose them. If you would rather the cave pool were bare, say so: that would need a "no sky" rule,
   which would also strip some open-water rooms.
